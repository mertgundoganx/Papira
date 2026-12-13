using System.Xml;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Svg;

/// <summary>An element of the XML tree; it lives only while the file is being parsed.</summary>
internal sealed class SvgXmlElement(string name)
{
    public string Name { get; } = name;

    public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);

    public List<SvgXmlElement> Children { get; } = [];

    /// <summary>The text of a &lt;style&gt; element; no other text is kept.</summary>
    public string? Text { get; set; }

    public string? Attribute(string name) => Attributes.GetValueOrDefault(name);
}

/// <summary>
/// Turns SVG markup into a tree of drawable nodes. Everything that cannot be drawn with the PDF graphics
/// operators Papira emits — text, raster images, filters, patterns, masks — is skipped rather than approximated.
/// The limits keep a hostile file from exhausting memory, in the same way the image decoders do.
/// </summary>
internal sealed class SvgParser
{
    private const int MaxElements = 200_000;
    private const int MaxNodes = 100_000;
    private const int MaxPathCommands = 200_000;
    private const int MaxDepth = 64;
    private const int MaxReferenceDepth = 8;
    private const int MaxStops = 256;

    /// <summary>
    /// How many elements may be visited in all. An element that draws nothing — an unknown tag, a shape
    /// with no paint — never counts towards <see cref="MaxNodes"/>, yet &lt;use&gt; can still ask for it
    /// thousands of times over, so the work itself is bounded as well as what it produces.
    /// </summary>
    private const int MaxVisits = 1_000_000;

    private readonly Dictionary<string, SvgXmlElement> _byId = new(StringComparer.Ordinal);
    private readonly StyleSheet _styles = new();
    private float _viewportWidth;
    private float _viewportHeight;
    private int _nodes;
    private int _visits;

    /// <summary>
    /// The elements being drawn right now, from the outermost inwards, whichever way they were reached:
    /// through the tree, a &lt;use&gt;, a mask or a pattern. Meeting one of them again means a reference
    /// leads back to where it came from, which SVG calls an error, so that branch draws nothing.
    /// </summary>
    private readonly HashSet<SvgXmlElement> _open = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What the style sheet and the style attribute give each element. It depends on nothing but the
    /// element, so an element that &lt;use&gt; draws many times over is matched against the rules once.
    /// </summary>
    private readonly Dictionary<SvgXmlElement, Dictionary<string, string>?> _declarations = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Reads a drawing. <paramref name="elementId"/> takes only the element of that name and what it
    /// contains, which is how a font stores one glyph inside a document that holds several.
    /// </summary>
    public static SvgDocument Parse(byte[] data, string? elementId = null)
    {
        var root = ReadXml(data);
        if (!string.Equals(root.Name, "svg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The root element of an SVG document must be <svg>, not <{root.Name}>.");

        var parser = new SvgParser();
        parser.Index(root);
        return parser.Build(root, elementId);
    }

    // ---- XML ------------------------------------------------------------------------------------

    private static SvgXmlElement ReadXml(byte[] data)
    {
        var settings = new XmlReaderSettings
        {
            // A DOCTYPE is skipped instead of processed, so no external or internal entity is ever resolved.
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = false,
        };

        using var stream = new MemoryStream(data, false);
        using var reader = XmlReader.Create(stream, settings);

        SvgXmlElement? root = null;
        var open = new Stack<SvgXmlElement>();
        var elements = 0;

        try
        {
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        if (++elements > MaxElements)
                            throw new InvalidDataException($"The SVG document has more than {MaxElements} elements.");

                        var element = new SvgXmlElement(reader.LocalName);
                        if (reader.HasAttributes)
                        {
                            // Local names collapse xlink:href onto href, which is what SVG 2 renamed it to.
                            while (reader.MoveToNextAttribute())
                                element.Attributes[reader.LocalName] = reader.Value;

                            reader.MoveToElement();
                        }

                        if (open.Count > 0)
                            open.Peek().Children.Add(element);
                        else
                            root ??= element;

                        if (!reader.IsEmptyElement)
                        {
                            if (open.Count >= MaxDepth)
                                throw new InvalidDataException($"The SVG document nests deeper than {MaxDepth} elements.");

                            open.Push(element);
                        }

                        break;

                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                        // Style sheets and text need what they say; keeping the rest would just cost memory.
                        if (open.Count == 0)
                            break;

                        if (open.Peek().Name == "style")
                        {
                            open.Peek().Text += reader.Value;
                        }
                        else if (open.Peek().Name is "text" or "tspan" or "textPath")
                        {
                            // A piece of text is kept as a child of its own, so that what stands before
                            // and after a nested element keeps its place.
                            open.Peek().Children.Add(new SvgXmlElement("#text") { Text = reader.Value });
                        }

                        break;

                    case XmlNodeType.EndElement:
                        if (open.Count > 0)
                            open.Pop();

                        break;
                }
            }
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException("The SVG markup is not well-formed XML.", exception);
        }

        return root ?? throw new InvalidDataException("The SVG document is empty.");
    }

    private void Index(SvgXmlElement element)
    {
        if (element.Attribute("id") is { Length: > 0 } id)
            _byId.TryAdd(id, element);

        if (element.Name == "style" && element.Text is { Length: > 0 } css)
            _styles.Add(css);

        foreach (var child in element.Children)
            Index(child);
    }

    // ---- Document -------------------------------------------------------------------------------

    private SvgDocument Build(SvgXmlElement root, string? elementId = null)
    {
        var viewBox = Numbers(root.Attribute("viewBox"));
        float x = 0, y = 0, width = 0, height = 0;
        if (viewBox.Length >= 4 && viewBox[2] > 0 && viewBox[3] > 0)
            (x, y, width, height) = (viewBox[0], viewBox[1], viewBox[2], viewBox[3]);

        // The intrinsic size: the width and height attributes, else the viewBox, else the CSS default. A
        // size given as a share of the room around the drawing is no size of its own, and where only one
        // is given, the other follows the shape of the viewBox, as a browser sizes it.
        var intrinsicWidth = Intrinsic(root.Attribute("width"));
        var intrinsicHeight = Intrinsic(root.Attribute("height"));
        var shaped = width > 0 && height > 0;
        if (intrinsicWidth <= 0)
            intrinsicWidth = shaped && intrinsicHeight > 0 ? intrinsicHeight * width / height : width > 0 ? width : 300;

        if (intrinsicHeight <= 0)
            intrinsicHeight = shaped ? intrinsicWidth * height / width : 150;

        // A size too large to be a number at all is no size.
        if (!float.IsFinite(intrinsicWidth) || !float.IsFinite(intrinsicHeight))
            (intrinsicWidth, intrinsicHeight) = (300, 150);

        if (width <= 0 || height <= 0)
            (x, y, width, height) = (0, 0, intrinsicWidth, intrinsicHeight);

        _viewportWidth = width;
        _viewportHeight = height;

        // The <svg> element itself can carry presentation attributes that its children inherit.
        var group = new SvgGroupNode();
        var style = ResolveStyle(root, Declarations(root), SvgStyle.Initial, 0, 0);
        if (elementId != null)
        {
            if (_byId.TryGetValue(elementId, out var element))
                Append(group, element, style, 0, 0);
        }
        else
        {
            foreach (var child in root.Children)
                Append(group, child, style, 0, 0);
        }

        return new SvgDocument
        {
            Root = group,
            Width = intrinsicWidth,
            Height = intrinsicHeight,
            ViewBoxX = x,
            ViewBoxY = y,
            ViewBoxWidth = width,
            ViewBoxHeight = height,
            PreserveAspectRatio = root.Attribute("preserveAspectRatio")?.Contains("none", StringComparison.OrdinalIgnoreCase) != true,
            AspectAlignment = root.Attribute("preserveAspectRatio"),
            ShapeCount = _nodes,
        };

        static float Intrinsic(string? text) =>
            text == null || text.Contains('%', StringComparison.Ordinal) ? 0 : SvgValues.Length(text, 0);
    }

    /// <summary>True once the limits are reached, after which nothing more is drawn.</summary>
    private bool Exhausted => _nodes >= MaxNodes || _visits >= MaxVisits;

    private void Append(SvgGroupNode parent, SvgXmlElement element, SvgStyle inherited, int depth, int references)
    {
        if (depth > MaxDepth || Exhausted)
            return;

        _visits++;

        // An element that is already being drawn further out has been reached through a cycle of references.
        if (!_open.Add(element))
            return;

        try
        {
            AppendElement(parent, element, inherited, depth, references);
        }
        finally
        {
            _open.Remove(element);
        }
    }

    private void AppendElement(SvgGroupNode parent, SvgXmlElement element, SvgStyle inherited, int depth, int references)
    {
        var declarations = Declarations(element);
        if (Value(element, declarations, "display")?.Trim() == "none")
            return;

        var style = ResolveStyle(element, declarations, inherited, depth, references);
        var transform = SvgValues.Transform(element.Attribute("transform"));
        var clip = ResolveClip(element, declarations, out var clipEvenOdd);
        var opacity = SvgValues.Opacity(Value(element, declarations, "opacity"));
        var mask = ResolveMask(element, declarations, style, depth, references);

        switch (element.Name)
        {
            case "text":
                AppendText(parent, element, style, declarations, transform, clip, clipEvenOdd, opacity, mask, depth, references);
                break;

            case "g" or "a":
                var group = Group(transform, clip, clipEvenOdd, opacity, mask);
                foreach (var child in element.Children)
                {
                    if (Exhausted)
                        break;

                    Append(group, child, style, depth + 1, references);
                }

                Add(parent, group);
                break;

            // Only the first alternative of a <switch> is drawn, as a viewer would do.
            case "switch":
                var chosen = Group(transform, clip, clipEvenOdd, opacity, mask);
                if (element.Children.Count > 0)
                    Append(chosen, element.Children[0], style, depth + 1, references);

                Add(parent, chosen);
                break;

            case "svg":
                var nested = Group(transform, clip, clipEvenOdd, opacity, mask);
                AppendViewport(nested, element, style, null, null, depth, references);
                Add(parent, nested);
                break;

            case "use":
                AppendUse(parent, element, style, transform, clip, clipEvenOdd, opacity, depth, references);
                break;

            case "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon":
                if (style.Hidden || (!style.Fill.Paints && !style.Stroke.Paints))
                    return;

                if (ShapePath(element) is not { Count: > 0 } path)
                    return;

                _nodes++;
                parent.Children.Add(new SvgShapeNode
                {
                    Path = path,
                    Style = style,
                    Transform = transform,
                    Clip = clip,
                    ClipEvenOdd = clipEvenOdd,
                    Opacity = opacity,
                    Mask = mask,
                });
                break;

            // defs, clipPath, mask, pattern, gradients, image, filters and metadata are not drawn here.
            default:
                break;
        }
    }

    /// <summary>A nested viewport: &lt;svg&gt; and a &lt;symbol&gt; reached through &lt;use&gt;.</summary>
    private void AppendViewport(SvgGroupNode parent, SvgXmlElement element, SvgStyle style, float? useWidth, float? useHeight, int depth, int references)
    {
        var x = SvgValues.Length(element.Attribute("x"), _viewportWidth);
        var y = SvgValues.Length(element.Attribute("y"), _viewportHeight);
        var width = useWidth ?? SvgValues.Length(element.Attribute("width"), _viewportWidth, _viewportWidth);
        var height = useHeight ?? SvgValues.Length(element.Attribute("height"), _viewportHeight, _viewportHeight);
        if (width <= 0 || height <= 0)
            return;

        // The viewport clips its contents; its viewBox then scales them into it.
        var clip = new SvgPath();
        clip.AddRectangle(0, 0, width, height, 0, 0);
        var viewport = new SvgGroupNode { Transform = Matrix.Translation(x, y), Clip = clip };

        var viewBox = Numbers(element.Attribute("viewBox"));
        var content = viewBox.Length >= 4 && viewBox[2] > 0 && viewBox[3] > 0
            ? new SvgGroupNode { Transform = ViewBoxMatrix(viewBox[0], viewBox[1], viewBox[2], viewBox[3], width, height, element) }
            : viewport;

        foreach (var child in element.Children)
        {
            if (Exhausted)
                break;

            Append(content, child, style, depth + 1, references);
        }

        if (content != viewport)
            Add(viewport, content);

        Add(parent, viewport);
    }

    private void AppendUse(
        SvgGroupNode parent,
        SvgXmlElement element,
        SvgStyle style,
        Matrix transform,
        SvgPath? clip,
        bool clipEvenOdd,
        float opacity,
        int depth,
        int references)
    {
        if (references >= MaxReferenceDepth)
            return;

        if (element.Attribute("href") is not { Length: > 1 } href || href[0] != '#')
            return;

        if (!_byId.TryGetValue(href[1..], out var target) || target == element)
            return;

        var x = SvgValues.Length(element.Attribute("x"), _viewportWidth);
        var y = SvgValues.Length(element.Attribute("y"), _viewportHeight);

        // The referenced content is placed at (x, y) inside the transform of the <use> element itself.
        var group = Group(Matrix.Multiply(Matrix.Translation(x, y), transform), clip, clipEvenOdd, opacity);

        if (target.Name is "symbol" or "svg")
        {
            var width = element.Attributes.ContainsKey("width") ? SvgValues.Length(element.Attribute("width"), _viewportWidth) : (float?)null;
            var height = element.Attributes.ContainsKey("height") ? SvgValues.Length(element.Attribute("height"), _viewportHeight) : (float?)null;
            AppendViewport(group, target, style, width, height, depth + 1, references + 1);
        }
        else
        {
            Append(group, target, style, depth + 1, references + 1);
        }

        Add(parent, group);
    }

    private SvgGroupNode Group(Matrix transform, SvgPath? clip, bool clipEvenOdd, float opacity, SvgMask? mask = null)
    {
        _nodes++;
        return new SvgGroupNode { Transform = transform, Clip = clip, ClipEvenOdd = clipEvenOdd, Opacity = opacity, Mask = mask };
    }

    private static void Add(SvgGroupNode parent, SvgGroupNode group)
    {
        // Groups that ended up empty would only cost output bytes.
        if (group.Children.Count > 0)
            parent.Children.Add(group);
    }

    /// <summary>Maps a viewBox onto a viewport, honouring preserveAspectRatio.</summary>
    private static Matrix ViewBoxMatrix(float x, float y, float width, float height, float viewportWidth, float viewportHeight, SvgXmlElement element) =>
        ViewBoxMatrix(x, y, width, height, viewportWidth, viewportHeight, element.Attribute("preserveAspectRatio"));

    /// <summary>
    /// Maps a viewBox onto a viewport as a <c>preserveAspectRatio</c> says: scaled alike both ways to fit
    /// inside it (<c>meet</c>) or to cover it (<c>slice</c>), and placed at its start, middle or end each way;
    /// or stretched to fill it where it says <c>none</c>.
    /// </summary>
    public static Matrix ViewBoxMatrix(float x, float y, float width, float height, float viewportWidth, float viewportHeight, string? alignment)
    {
        alignment ??= "";
        var scaleX = viewportWidth / width;
        var scaleY = viewportHeight / height;

        if (!alignment.Contains("none", StringComparison.OrdinalIgnoreCase))
        {
            var uniform = alignment.Contains("slice", StringComparison.OrdinalIgnoreCase)
                ? MathF.Max(scaleX, scaleY)
                : MathF.Min(scaleX, scaleY);
            scaleX = scaleY = uniform;
        }

        var offsetX = (viewportWidth - width * scaleX) / 2;
        var offsetY = (viewportHeight - height * scaleY) / 2;
        if (alignment.Contains("xMin", StringComparison.Ordinal))
            offsetX = 0;
        else if (alignment.Contains("xMax", StringComparison.Ordinal))
            offsetX = viewportWidth - width * scaleX;

        if (alignment.Contains("YMin", StringComparison.Ordinal))
            offsetY = 0;
        else if (alignment.Contains("YMax", StringComparison.Ordinal))
            offsetY = viewportHeight - height * scaleY;

        return Matrix.Multiply(
            Matrix.Multiply(Matrix.Translation(-x, -y), Matrix.Scaling(scaleX, scaleY)),
            Matrix.Translation(offsetX, offsetY));
    }

    // ---- Shapes ---------------------------------------------------------------------------------

    private SvgPath? ShapePath(SvgXmlElement element)
    {
        var path = new SvgPath();
        var diagonal = Diagonal;

        switch (element.Name)
        {
            case "path":
                if (element.Attribute("d") is not { Length: > 0 } data)
                    return null;

                SvgPathParser.Parse(data, path, MaxPathCommands);
                break;

            case "rect":
                var width = SvgValues.Length(element.Attribute("width"), _viewportWidth);
                var height = SvgValues.Length(element.Attribute("height"), _viewportHeight);
                if (width <= 0 || height <= 0)
                    return null;

                // One of rx and ry may be left out, in which case it equals the other.
                var hasRx = element.Attributes.ContainsKey("rx");
                var hasRy = element.Attributes.ContainsKey("ry");
                var rx = hasRx ? SvgValues.Length(element.Attribute("rx"), _viewportWidth) : 0;
                var ry = hasRy ? SvgValues.Length(element.Attribute("ry"), _viewportHeight) : 0;
                if (!hasRx)
                    rx = ry;

                if (!hasRy)
                    ry = rx;

                path.AddRectangle(
                    SvgValues.Length(element.Attribute("x"), _viewportWidth),
                    SvgValues.Length(element.Attribute("y"), _viewportHeight),
                    width,
                    height,
                    rx,
                    ry);
                break;

            case "circle":
                var radius = SvgValues.Length(element.Attribute("r"), diagonal);
                if (radius <= 0)
                    return null;

                path.AddEllipse(
                    SvgValues.Length(element.Attribute("cx"), _viewportWidth),
                    SvgValues.Length(element.Attribute("cy"), _viewportHeight),
                    radius,
                    radius);
                break;

            case "ellipse":
                var ellipseRx = SvgValues.Length(element.Attribute("rx"), _viewportWidth);
                var ellipseRy = SvgValues.Length(element.Attribute("ry"), _viewportHeight);
                if (ellipseRx <= 0 || ellipseRy <= 0)
                    return null;

                path.AddEllipse(
                    SvgValues.Length(element.Attribute("cx"), _viewportWidth),
                    SvgValues.Length(element.Attribute("cy"), _viewportHeight),
                    ellipseRx,
                    ellipseRy);
                break;

            case "line":
                path.MoveTo(
                    SvgValues.Length(element.Attribute("x1"), _viewportWidth),
                    SvgValues.Length(element.Attribute("y1"), _viewportHeight));
                path.LineTo(
                    SvgValues.Length(element.Attribute("x2"), _viewportWidth),
                    SvgValues.Length(element.Attribute("y2"), _viewportHeight));
                break;

            case "polyline" or "polygon":
                var points = Numbers(element.Attribute("points"));
                if (points.Length < 4)
                    return null;

                path.MoveTo(points[0], points[1]);
                for (var i = 2; i + 1 < points.Length; i += 2)
                    path.LineTo(points[i], points[i + 1]);

                if (element.Name == "polygon")
                    path.ClosePath();

                break;

            default:
                return null;
        }

        return path;
    }

    /// <summary>The length a percentage refers to when it is neither horizontal nor vertical.</summary>
    private float Diagonal => MathF.Sqrt(_viewportWidth * _viewportWidth + _viewportHeight * _viewportHeight) / MathF.Sqrt(2);

    private static float[] Numbers(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var scanner = new SvgScanner(text);
        var numbers = new List<float>(8);
        while (numbers.Count < 8192 && scanner.TryReadNumber(out var number))
            numbers.Add(number);

        return [.. numbers];
    }

    // ---- Styles ---------------------------------------------------------------------------------

    private Dictionary<string, string>? Declarations(SvgXmlElement element)
    {
        if (_declarations.TryGetValue(element, out var known))
            return known;

        var declarations = ReadDeclarations(element);
        _declarations[element] = declarations;
        return declarations;
    }

    private Dictionary<string, string>? ReadDeclarations(SvgXmlElement element)
    {
        var inline = element.Attribute("style");
        if (_styles.IsEmpty && string.IsNullOrWhiteSpace(inline))
            return null;

        // Presentation attributes are the weakest; style sheets override them and the style attribute wins.
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        _styles.Apply(new StyleTarget(element.Name.ToLowerInvariant(), element.Attribute("id"), Classes(element), Attributes: element.Attributes), declarations);
        if (!string.IsNullOrWhiteSpace(inline))
        {
            foreach (var declaration in StyleSheet.ParseDeclarations(inline))
                declarations[declaration.Key] = declaration.Value;
        }

        return declarations;
    }

    private static string[] Classes(SvgXmlElement element) =>
        element.Attribute("class")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>The value of a property, from the style sheet and style attribute first, then the attribute.</summary>
    private static string? Value(SvgXmlElement element, Dictionary<string, string>? declarations, string property)
    {
        var value = declarations?.GetValueOrDefault(property) ?? element.Attribute(property);

        // "inherit" means the parent's value, which the caller already holds.
        return value == null || value.Trim() == "inherit" ? null : value;
    }

    /// <summary>
    /// The style of an element. <paramref name="depth"/> and <paramref name="references"/> say how deep the
    /// element already is, so that a pattern it is painted with is built no deeper than the limits allow.
    /// </summary>
    private SvgStyle ResolveStyle(SvgXmlElement element, Dictionary<string, string>? declarations, SvgStyle inherited, int depth, int references)
    {
        var style = inherited;

        // The color property comes first: currentColor refers to it.
        if (Value(element, declarations, "color") is { } colorText && SvgValues.TryColor(colorText, out var color))
            style = style with { CurrentColor = color };

        if (Value(element, declarations, "fill") is { } fill)
            style = style with { Fill = ParsePaint(fill, style.CurrentColor, depth, references) };

        if (Value(element, declarations, "stroke") is { } stroke)
            style = style with { Stroke = ParsePaint(stroke, style.CurrentColor, depth, references) };

        if (Value(element, declarations, "stroke-width") is { } strokeWidth)
            style = style with { StrokeWidth = MathF.Max(SvgValues.Length(strokeWidth, Diagonal, 1), 0) };

        if (Value(element, declarations, "fill-opacity") is { } fillOpacity)
            style = style with { FillOpacity = SvgValues.Opacity(fillOpacity) };

        if (Value(element, declarations, "stroke-opacity") is { } strokeOpacity)
            style = style with { StrokeOpacity = SvgValues.Opacity(strokeOpacity) };

        if (Value(element, declarations, "fill-rule") is { } fillRule)
            style = style with { EvenOdd = fillRule.Trim() == "evenodd" };

        if (Value(element, declarations, "stroke-linecap") is { } cap)
            style = style with { LineCap = cap.Trim() switch { "round" => 1, "square" => 2, _ => 0 } };

        if (Value(element, declarations, "stroke-linejoin") is { } join)
            style = style with { LineJoin = join.Trim() switch { "round" => 1, "bevel" => 2, _ => 0 } };

        if (Value(element, declarations, "stroke-dasharray") is { } dashes)
            style = style with { Dashes = SvgValues.Dashes(dashes, Diagonal) };

        if (Value(element, declarations, "stroke-dashoffset") is { } dashOffset)
            style = style with { DashOffset = SvgValues.Length(dashOffset, Diagonal) };

        if (Value(element, declarations, "visibility") is { } visibility)
            style = style with { Hidden = visibility.Trim() is "hidden" or "collapse" };

        // The font is inherited like the paint: a group can say what size and face the text inside it is
        // written in. Text and its spans read their own as they are laid out.
        if (element.Name is not ("text" or "tspan" or "textPath"))
            style = style with { Text = ReadTextProperties(element, declarations, style.Text ?? TextProperties.Initial) };

        return style;
    }

    private SvgPaint ParsePaint(string text, Color currentColor, int depth, int references)
    {
        text = text.Trim();
        if (text.Length == 0 || text is "none" or "transparent")
            return SvgPaint.None;

        if (string.Equals(text, "currentColor", StringComparison.OrdinalIgnoreCase))
            return SvgPaint.Solid(currentColor);

        if (text.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var close = text.IndexOf(')');
            if (close < 0)
                return SvgPaint.None;

            if (Reference(text[..(close + 1)]) is { } id && _byId.TryGetValue(id, out var target))
            {
                if (Gradient(target, 0) is { } gradient)
                    return SvgPaint.FromGradient(gradient);

                if (Pattern(target, depth, references) is { } pattern)
                    return SvgPaint.FromPattern(pattern);
            }

            // A paint server may be followed by a fallback color: fill="url(#missing) blue".
            var fallback = text[(close + 1)..].Trim();
            return fallback.Length > 0 ? ParsePaint(fallback, currentColor, depth, references) : SvgPaint.None;
        }

        // Unknown keywords leave the shape unpainted.
        return SvgValues.TryColor(text, out var color) ? SvgPaint.Solid(color) : SvgPaint.None;
    }

    // ---- Text -----------------------------------------------------------------------------------

    /// <summary>
    /// Reads a piece of text: the element itself and the spans inside it, each with where it is written
    /// and what it looks like. What stands between two spans is a run of its own, in the order it appears.
    /// </summary>
    private void AppendText(
        SvgGroupNode parent,
        SvgXmlElement element,
        SvgStyle style,
        Dictionary<string, string>? declarations,
        Matrix transform,
        SvgPath? clip,
        bool clipEvenOdd,
        float opacity,
        SvgMask? mask,
        int depth,
        int references)
    {
        var runs = new List<SvgTextRun>();
        var pending = default(TextPosition);
        CollectRuns(element, style, declarations, style.Text ?? TextProperties.Initial, runs, ref pending, depth, references);
        if (runs.Count == 0)
            return;

        // Whitespace at the two ends of a piece of text is not drawn, however it was written.
        runs[0].Text = runs[0].Text.TrimStart(' ');
        runs[^1].Text = runs[^1].Text.TrimEnd(' ');
        runs.RemoveAll(run => run.Text.Length == 0);
        if (runs.Count == 0)
            return;

        _nodes++;
        parent.Children.Add(new SvgTextNode
        {
            Runs = [.. runs],
            Transform = transform,
            Clip = clip,
            ClipEvenOdd = clipEvenOdd,
            Opacity = opacity,
            Mask = mask,
        });
    }

    /// <summary>What a piece of text inherits: the font it is written in and where it is anchored.</summary>
    internal readonly record struct TextProperties(string? Family, float FontSize, FontWeight Weight, bool Italic, float LetterSpacing, SvgTextAnchor Anchor)
    {
        public static TextProperties Initial => new(null, 16, FontWeight.Normal, false, 0, SvgTextAnchor.Start);
    }

    /// <summary>Where the next run of a piece of text starts, when an element said so.</summary>
    private record struct TextPosition(float[] X, float[] Y, float[] Dx, float[] Dy);

    private void CollectRuns(
        SvgXmlElement element,
        SvgStyle style,
        Dictionary<string, string>? declarations,
        TextProperties inherited,
        List<SvgTextRun> runs,
        ref TextPosition pending,
        int depth,
        int references)
    {
        if (depth > MaxDepth || Exhausted)
            return;

        _visits++;

        var properties = ReadTextProperties(element, declarations, inherited);

        // What the element says about where it goes waits for the first run it produces, which may well
        // come from a span inside it.
        var x = Numbers(element.Attribute("x"));
        var y = Numbers(element.Attribute("y"));
        var dx = Numbers(element.Attribute("dx"));
        var dy = Numbers(element.Attribute("dy"));
        if (x.Length > 0 || y.Length > 0 || dx.Length > 0 || dy.Length > 0)
            pending = new TextPosition(x, y, dx, dy);

        foreach (var child in element.Children)
        {
            if (child.Name == "#text")
            {
                var text = Collapse(child.Text);

                // Whitespace before the first word is not a run of its own; the markup was only indented.
                if (text.Length == 0 || (runs.Count == 0 && text.AsSpan().Trim().IsEmpty))
                    continue;

                runs.Add(new SvgTextRun
                {
                    Text = text,
                    X = pending.X ?? [],
                    Y = pending.Y ?? [],
                    Dx = pending.Dx ?? [],
                    Dy = pending.Dy ?? [],
                    Family = properties.Family,
                    FontSize = properties.FontSize,
                    Weight = properties.Weight,
                    Italic = properties.Italic,
                    LetterSpacing = properties.LetterSpacing,
                    Anchor = properties.Anchor,
                    Style = style,
                });

                pending = default;
                _nodes++;
                continue;
            }

            if (child.Name is not ("tspan" or "textPath"))
                continue;

            var childDeclarations = Declarations(child);
            if (Value(child, childDeclarations, "display")?.Trim() == "none")
                continue;

            CollectRuns(child, ResolveStyle(child, childDeclarations, style, depth + 1, references), childDeclarations, properties, runs, ref pending, depth + 1, references);
        }
    }

    private static TextProperties ReadTextProperties(SvgXmlElement element, Dictionary<string, string>? declarations, TextProperties inherited)
    {
        var size = inherited.FontSize;
        if (Value(element, declarations, "font-size") is { Length: > 0 } sizeText)
            size = SvgValues.Length(sizeText, inherited.FontSize, inherited.FontSize, inherited.FontSize);

        var family = inherited.Family;
        if (Value(element, declarations, "font-family") is { Length: > 0 } familyText)
            family = FirstFamily(familyText) ?? family;

        var weight = inherited.Weight;
        if (Value(element, declarations, "font-weight") is { Length: > 0 } weightText)
            weight = Weight(weightText, inherited.Weight);

        var italic = inherited.Italic;
        if (Value(element, declarations, "font-style") is { Length: > 0 } styleText)
            italic = styleText.Trim() is "italic" or "oblique";

        var spacing = inherited.LetterSpacing;
        if (Value(element, declarations, "letter-spacing") is { Length: > 0 } spacingText && spacingText.Trim() != "normal")
            spacing = SvgValues.Length(spacingText, size, 0, size);

        var anchor = inherited.Anchor;
        if (Value(element, declarations, "text-anchor") is { Length: > 0 } anchorText)
        {
            anchor = anchorText.Trim() switch
            {
                "middle" => SvgTextAnchor.Middle,
                "end" => SvgTextAnchor.End,
                _ => SvgTextAnchor.Start,
            };
        }

        return new TextProperties(family, size, weight, italic, spacing, anchor);
    }

    /// <summary>The first family of a list that is not one of the generic names.</summary>
    private static string? FirstFamily(string text)
    {
        foreach (var part in text.Split(','))
        {
            var family = part.Trim().Trim('"', '\'');
            if (family.Length == 0 || family is "serif" or "sans-serif" or "cursive" or "fantasy" or "system-ui")
                continue;

            return family is "monospace" ? "Courier New" : family;
        }

        return null;
    }

    private static FontWeight Weight(string text, FontWeight fallback) => text.Trim() switch
    {
        "bold" or "bolder" => FontWeight.Bold,
        "normal" => FontWeight.Normal,
        "lighter" => FontWeight.Light,
        var number when int.TryParse(number, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) =>
            value switch
            {
                <= 150 => FontWeight.Thin,
                <= 250 => FontWeight.ExtraLight,
                <= 350 => FontWeight.Light,
                <= 450 => FontWeight.Normal,
                <= 550 => FontWeight.Medium,
                <= 650 => FontWeight.SemiBold,
                <= 750 => FontWeight.Bold,
                <= 850 => FontWeight.ExtraBold,
                _ => FontWeight.Black,
            },
        _ => fallback,
    };

    /// <summary>Text as it is drawn: runs of spaces, tabs and line breaks all stand for a single space.</summary>
    private static string Collapse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var builder = new System.Text.StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r')
            {
                space = true;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
        }

        // The spaces at either end are kept: they separate this run from the ones beside it, and the
        // ones at the ends of the whole piece of text are taken off later.
        if (space)
            builder.Append(' ');

        return builder.ToString();
    }

    // ---- Masks and patterns ---------------------------------------------------------------------

    /// <summary>The mask an element refers to, built from the drawing inside it.</summary>
    private SvgMask? ResolveMask(SvgXmlElement element, Dictionary<string, string>? declarations, SvgStyle style, int depth, int references)
    {
        if (depth > MaxDepth || references > MaxReferenceDepth)
            return null;

        if (Value(element, declarations, "mask") is not { Length: > 0 } text)
            return null;

        if (Reference(text) is not { } id || !_byId.TryGetValue(id, out var mask) || mask.Name != "mask")
            return null;

        // A mask whose own content asks for it again is a cycle; the inner request is turned down.
        if (!_open.Add(mask))
            return null;

        var objectBoundingBox = mask.Attribute("maskUnits") != "userSpaceOnUse";
        var content = new SvgGroupNode();
        try
        {
            foreach (var child in mask.Children)
            {
                if (Exhausted)
                    break;

                Append(content, child, style, depth + 1, references + 1);
            }
        }
        finally
        {
            _open.Remove(mask);
        }

        if (content.Children.Count == 0)
            return null;

        // The default area reaches beyond the box on every side, as the specification says.
        var (x, y, width, height) = objectBoundingBox
            ? (Fraction(mask.Attribute("x"), -0.1f), Fraction(mask.Attribute("y"), -0.1f),
               Fraction(mask.Attribute("width"), 1.2f), Fraction(mask.Attribute("height"), 1.2f))
            : (SvgValues.Length(mask.Attribute("x"), _viewportWidth), SvgValues.Length(mask.Attribute("y"), _viewportHeight),
               SvgValues.Length(mask.Attribute("width"), _viewportWidth, _viewportWidth), SvgValues.Length(mask.Attribute("height"), _viewportHeight, _viewportHeight));

        return width <= 0 || height <= 0
            ? null
            : new SvgMask { Content = content, X = x, Y = y, Width = width, Height = height, ObjectBoundingBox = objectBoundingBox };
    }

    /// <summary>
    /// A pattern, with the drawing that is repeated over and over to fill a shape. A pattern is reached from the style of a shape, which may itself sit inside a pattern, so it carries
    /// on from the depth and the count of references of that shape rather than starting afresh; a pattern
    /// that is still being built when it is asked for again is a cycle and paints nothing. Every shape gets
    /// a copy of its own rather than one shared with the others: a shared copy would be drawn once for each
    /// shape without counting towards the limits, and patterns inside patterns would then multiply freely.
    /// </summary>
    private SvgPattern? Pattern(SvgXmlElement element, int depth, int references)
    {
        if (element.Name != "pattern" || Exhausted || depth >= MaxDepth || references >= MaxReferenceDepth)
            return null;

        if (_open.Contains(element))
            return null;

        // The attributes and the content may come from another pattern through href.
        var chain = new List<SvgXmlElement> { element };
        var current = element;
        for (var i = 0; i < MaxReferenceDepth; i++)
        {
            if (Reference("url(" + (current.Attribute("href") ?? string.Empty) + ")") is not { } id ||
                !_byId.TryGetValue(id, out var referenced) || referenced.Name != "pattern" || chain.Contains(referenced))
            {
                break;
            }

            chain.Add(referenced);
            current = referenced;
        }

        string? Attribute(string name) => chain.Select(node => node.Attribute(name)).FirstOrDefault(value => value != null);

        var objectBoundingBox = Attribute("patternUnits") != "userSpaceOnUse";
        var contentObjectBoundingBox = Attribute("patternContentUnits") == "objectBoundingBox";
        var source = chain.Find(node => node.Children.Count > 0);
        if (source == null)
            return null;

        // The pattern that was asked for and the one whose content is drawn are both kept open, so that
        // the content cannot reach either of them again, however the chain of href links runs.
        if (_open.Contains(source))
            return null;

        _open.Add(element);
        _open.Add(source);
        var content = new SvgGroupNode();
        try
        {
            foreach (var child in source.Children)
            {
                if (Exhausted)
                    break;

                Append(content, child, SvgStyle.Initial, depth + 1, references + 1);
            }
        }
        finally
        {
            _open.Remove(element);
            _open.Remove(source);
        }

        if (content.Children.Count == 0)
            return null;

        var (x, y, width, height) = objectBoundingBox
            ? (Fraction(Attribute("x"), 0), Fraction(Attribute("y"), 0), Fraction(Attribute("width"), 0), Fraction(Attribute("height"), 0))
            : (SvgValues.Length(Attribute("x"), _viewportWidth), SvgValues.Length(Attribute("y"), _viewportHeight),
               SvgValues.Length(Attribute("width"), _viewportWidth), SvgValues.Length(Attribute("height"), _viewportHeight));

        if (width <= 0 || height <= 0)
            return null;

        return new SvgPattern
        {
            Content = content,
            X = x,
            Y = y,
            Width = width,
            Height = height,
            ObjectBoundingBox = objectBoundingBox,
            ContentObjectBoundingBox = contentObjectBoundingBox,
            Transform = SvgValues.Transform(Attribute("patternTransform")),
            ViewBox = Numbers(Attribute("viewBox")),
        };
    }

    /// <summary>A value given as a fraction of the bounding box, which may be written as a percentage.</summary>
    private static float Fraction(string? text, float fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
            return fallback;

        var value = SvgValues.Number(text, fallback);
        return text.Contains('%', StringComparison.Ordinal) ? value / 100 : value;
    }

    private static string? Reference(string url)
    {
        var open = url.IndexOf('(');
        var close = url.LastIndexOf(')');
        if (open < 0 || close <= open)
            return null;

        var id = url[(open + 1)..close].Trim().Trim('"', '\'');
        return id.Length > 1 && id[0] == '#' ? id[1..] : null;
    }

    private SvgPath? ResolveClip(SvgXmlElement element, Dictionary<string, string>? declarations, out bool evenOdd)
    {
        evenOdd = false;
        if (Value(element, declarations, "clip-path") is not { Length: > 0 } text)
            return null;

        if (Reference(text) is not { } id || !_byId.TryGetValue(id, out var clipPath) || clipPath.Name != "clipPath")
            return null;

        evenOdd = Value(clipPath, Declarations(clipPath), "clip-rule")?.Trim() == "evenodd";

        // The union of the shapes inside the clipPath, flattened into one path.
        var path = new SvgPath();
        foreach (var child in clipPath.Children)
        {
            if (ShapePath(child) is { Count: > 0 } shape)
                path.AppendTransformed(shape, SvgValues.Transform(child.Attribute("transform")));
        }

        return path.Count > 0 ? path : null;
    }

    // ---- Gradients ------------------------------------------------------------------------------

    private SvgGradient? Gradient(SvgXmlElement element, int depth)
    {
        if (element.Name is not ("linearGradient" or "radialGradient"))
            return null;

        // Attributes and stops may come from another gradient through href.
        var chain = new List<SvgXmlElement> { element };
        var current = element;
        while (chain.Count <= MaxReferenceDepth &&
            current.Attribute("href") is { Length: > 1 } href &&
            href[0] == '#' &&
            _byId.TryGetValue(href[1..], out var referenced) &&
            !chain.Contains(referenced))
        {
            chain.Add(referenced);
            current = referenced;
        }

        string? Attribute(string name)
        {
            foreach (var link in chain)
            {
                if (link.Attribute(name) is { Length: > 0 } value)
                    return value;
            }

            return null;
        }

        var stops = Stops(chain);
        if (stops.Length == 0)
            return null;

        var userSpace = Attribute("gradientUnits")?.Trim() == "userSpaceOnUse";
        var transform = SvgValues.Transform(Attribute("gradientTransform"));

        // In object bounding box units the coordinates are fractions of the box, so percentages are of 1.
        float horizontal = userSpace ? _viewportWidth : 1;
        float vertical = userSpace ? _viewportHeight : 1;
        var diagonal = userSpace ? Diagonal : 1;

        if (element.Name == "linearGradient")
        {
            return new SvgGradient(
                false,
                SvgValues.Length(Attribute("x1"), horizontal),
                SvgValues.Length(Attribute("y1"), vertical),
                0,
                SvgValues.Length(Attribute("x2"), horizontal, horizontal),
                SvgValues.Length(Attribute("y2"), vertical),
                0,
                stops,
                userSpace,
                transform);
        }

        var centerX = SvgValues.Length(Attribute("cx"), horizontal, horizontal / 2);
        var centerY = SvgValues.Length(Attribute("cy"), vertical, vertical / 2);
        var radius = SvgValues.Length(Attribute("r"), diagonal, diagonal / 2);
        if (radius <= 0)
            return null;

        // PDF draws a radial gradient between two circles: the focus point and the outer circle.
        return new SvgGradient(
            true,
            SvgValues.Length(Attribute("fx"), horizontal, centerX),
            SvgValues.Length(Attribute("fy"), vertical, centerY),
            0,
            centerX,
            centerY,
            radius,
            stops,
            userSpace,
            transform);
    }

    private ColorStop[] Stops(List<SvgXmlElement> chain)
    {
        List<SvgXmlElement>? elements = null;
        foreach (var link in chain)
        {
            elements = link.Children.FindAll(child => child.Name == "stop");
            if (elements.Count > 0)
                break;
        }

        if (elements is not { Count: > 0 })
            return [];

        var stops = new List<ColorStop>(elements.Count + 2);
        var previous = 0f;
        foreach (var element in elements)
        {
            if (stops.Count >= MaxStops)
                break;

            var declarations = Declarations(element);
            var offsetText = Value(element, declarations, "offset");
            var offset = SvgValues.Number(offsetText);
            if (offsetText?.Contains('%') == true)
                offset /= 100;

            // Offsets never decrease: a stop before the previous one is pulled up to it.
            offset = MathF.Max(Math.Clamp(offset, 0, 1), previous);
            previous = offset;

            var color = Colors.Black;
            if (Value(element, declarations, "stop-color") is { } text && SvgValues.TryColor(text, out var parsed))
                color = parsed;

            stops.Add(new ColorStop(offset, color, SvgValues.Opacity(Value(element, declarations, "stop-opacity"))));
        }

        return Normalize(stops);
    }

    /// <summary>
    /// A PDF stitching function needs offsets that strictly increase and span the whole domain, while SVG
    /// allows repeated offsets for a hard transition and gradients that do not reach 0 or 1.
    /// </summary>
    private static ColorStop[] Normalize(List<ColorStop> stops)
    {
        const float minimumStep = 1e-4f;

        if (stops.Count == 0)
            return [];

        if (stops.Count == 1)
            return [stops[0]];

        var normalized = new List<ColorStop>(stops.Count + 2);
        if (stops[0].Offset > 0)
            normalized.Add(stops[0] with { Offset = 0 });

        foreach (var stop in stops)
        {
            if (normalized.Count == 0)
            {
                normalized.Add(stop);
                continue;
            }

            var minimum = normalized[^1].Offset + minimumStep;
            if (stop.Offset >= minimum)
            {
                normalized.Add(stop);
            }
            else if (minimum < 1)
            {
                // A hard transition: the next color starts as close to the previous stop as the format allows.
                normalized.Add(stop with { Offset = minimum });
            }
            else
            {
                // No room left; the last color wins.
                normalized[^1] = normalized[^1] with { Color = stop.Color };
            }
        }

        if (normalized[^1].Offset < 1)
            normalized.Add(normalized[^1] with { Offset = 1 });

        return [.. normalized];
    }
}
