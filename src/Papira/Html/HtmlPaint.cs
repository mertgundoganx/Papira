using System.Globalization;
using Papira.Infrastructure;
using Papira.Rendering;
using Papira.Svg;

namespace Papira.Html;

/// <summary>
/// Reads what CSS says about how a box is painted: its backgrounds and gradients, its border styles and
/// colours, its corners, outline and shadows, and the transform, opacity and blend mode it is drawn with.
/// What cannot be understood is left out, as a browser leaves it out.
/// </summary>
internal static class HtmlPaint
{
    /// <summary>The most layers a background is read with; a style sheet that lists more is cut short.</summary>
    private const int MaximumLayers = 32;

    /// <summary>The most stops a gradient is read with.</summary>
    private const int MaximumStops = 256;

    /// <summary>The most functions a transform is read with.</summary>
    private const int MaximumTransforms = 64;

    private static readonly string[] Sides = ["top", "right", "bottom", "left"];

    // The properties of each side, top first, named once rather than every time a box is read.
    private static readonly string[] SideBorders = [.. Sides.Select(side => $"border-{side}")];
    private static readonly string[] SideBorderStyles = [.. Sides.Select(side => $"border-{side}-style")];
    private static readonly string[] SideBorderColors = [.. Sides.Select(side => $"border-{side}-color")];

    /// <summary>What a box with no border needs one of to paint anything or cut off what it holds; see <see cref="Box"/>.</summary>
    private static readonly string[] PaintProperties =
        ["background", "background-image", "background-color", "outline", "outline-style", "box-shadow", "filter", "overflow"];

    /// <summary>Whether any of the properties is stated.</summary>
    private static bool States(Dictionary<string, string> declarations, string[] properties)
    {
        foreach (var property in properties)
        {
            if (declarations.ContainsKey(property))
                return true;
        }

        return false;
    }

    // ---- the box as a whole ----

    /// <summary>
    /// What a box paints, or null where it paints nothing and cuts nothing off. <paramref name="border"/>
    /// holds the widths the layout gave the border; a side drawn in no style still takes no room, which
    /// <see cref="BorderStyles"/> has already told the layout.
    /// </summary>
    public static BoxPaint? Box(
        Dictionary<string, string> declarations,
        HtmlStyle style,
        Edges border,
        Edges padding,
        Func<string, BackgroundSource?> load)
    {
        // Most boxes paint nothing: no border takes room, and nothing a box could paint or cut off with is
        // stated. They are told apart before anything is worked out for them.
        if (!(border.Top > 0 || border.Right > 0 || border.Bottom > 0 || border.Left > 0) && !States(declarations, PaintProperties))
            return null;

        var size = style.FontSize;
        var current = style.Color ?? Colors.Black;

        var (backgroundColor, backgroundAlpha, layers) = Background(declarations, size, load);
        var styles = BorderStyles(declarations);
        var colors = BorderColors(declarations, current);
        var widths = (ReadOnlySpan<float>)[border.Top, border.Right, border.Bottom, border.Left];
        var sides = new BorderSide[4];
        for (var i = 0; i < 4; i++)
        {
            // A border written without a style is drawn solid, as Papira has always drawn one.
            var sideStyle = styles[i] ?? BorderStyle.Solid;
            sides[i] = sideStyle == BorderStyle.None
                ? default
                : new BorderSide(widths[i], sideStyle, colors[i].Color, colors[i].Alpha);
        }

        var (outline, outlineOffset) = Outline(declarations, size, current);
        var (outer, inset) = Shadows(declarations.GetValueOrDefault("box-shadow"), size, current);
        var clip = declarations.GetValueOrDefault("overflow") is { } overflow &&
            overflow.Trim().ToLowerInvariant() is "hidden" or "clip" or "scroll" or "auto";

        // A shadow a filter casts falls around an opaque box exactly where a box shadow would.
        if (DropShadow(declarations.GetValueOrDefault("filter"), size, current) is { } drop &&
            backgroundColor != null && backgroundAlpha >= 1)
        {
            outer = [.. outer, drop];
        }

        var paint = new BoxPaint
        {
            BackgroundColor = backgroundColor,
            BackgroundAlpha = backgroundAlpha,
            Layers = layers,
            Top = sides[0],
            Right = sides[1],
            Bottom = sides[2],
            Left = sides[3],
            Padding = (padding.Left, padding.Top, padding.Right, padding.Bottom),
            Radii = Radii(declarations, size),
            Shadows = outer,
            InsetShadows = inset,
            Outline = outline,
            OutlineOffset = outlineOffset,
            ClipContent = clip,
            Slice = true,
        };

        return paint.Empty && !paint.ClipContent ? null : paint;
    }

    // ---- borders ----

    /// <summary>
    /// The style of each side of the border — top, right, bottom, left — or null for a side that states
    /// none. A side whose style is <c>none</c> or <c>hidden</c> is not drawn and takes no room.
    /// </summary>
    public static BorderStyle?[] BorderStyles(Dictionary<string, string> declarations)
    {
        var styles = new BorderStyle?[4];
        if (declarations.TryGetValue("border", out var all) && StyleIn(all) is { } shared)
            styles.AsSpan().Fill(shared);

        for (var i = 0; i < 4; i++)
        {
            if (declarations.TryGetValue(SideBorders[i], out var side) && StyleIn(side) is { } found)
                styles[i] = found;
        }

        if (declarations.TryGetValue("border-style", out var list))
        {
            var four = Four(HtmlValues.SplitWords(list));
            for (var i = 0; i < 4; i++)
            {
                if (four?[i] is { } word && Style(word) is { } parsed)
                    styles[i] = parsed;
            }
        }

        for (var i = 0; i < 4; i++)
        {
            if (declarations.TryGetValue(SideBorderStyles[i], out var word) && Style(word) is { } parsed)
                styles[i] = parsed;
        }

        return styles;
    }

    /// <summary>The colour of each side — top, right, bottom, left — which is the colour of the text unless one is stated.</summary>
    private static (Color Color, float Alpha)[] BorderColors(Dictionary<string, string> declarations, Color current)
    {
        var colors = new (Color, float)[4];
        colors.AsSpan().Fill((current, 1));

        if (declarations.TryGetValue("border", out var all) && ColorIn(all, current) is { } shared)
            colors.AsSpan().Fill(shared);

        for (var i = 0; i < 4; i++)
        {
            if (declarations.TryGetValue(SideBorders[i], out var side) && ColorIn(side, current) is { } found)
                colors[i] = found;
        }

        if (declarations.TryGetValue("border-color", out var list))
        {
            var four = Four(HtmlValues.SplitWords(list));
            for (var i = 0; i < 4; i++)
            {
                if (four?[i] is { } word && Color(word, current) is { } parsed)
                    colors[i] = parsed;
            }
        }

        for (var i = 0; i < 4; i++)
        {
            if (declarations.TryGetValue(SideBorderColors[i], out var word) && Color(word, current) is { } parsed)
                colors[i] = parsed;
        }

        return colors;
    }

    /// <summary>
    /// The line drawn between the columns of a multi-column box, from <c>column-rule</c> and the properties
    /// it stands for. Like a border it is three pixels wide and in the colour of the text unless told
    /// otherwise, and not drawn at all unless it is given a style.
    /// </summary>
    public static BorderSide ColumnRule(Dictionary<string, string> declarations, float fontSize, Color current)
    {
        var width = 2.25f;
        var style = BorderStyle.None;
        var (color, alpha) = (current, 1f);

        if (declarations.TryGetValue("column-rule", out var shorthand))
        {
            foreach (var word in HtmlValues.SplitWords(shorthand))
            {
                if (Style(word) is { } named)
                    style = named;
                else if (Color(word, current) is { } parsed)
                    (color, alpha) = parsed;
                else if (RuleWidth(word, fontSize) is { } length)
                    width = length;
            }
        }

        if (declarations.TryGetValue("column-rule-style", out var styleText) && Style(styleText) is { } stated)
            style = stated;

        if (declarations.TryGetValue("column-rule-color", out var colorText) && Color(colorText, current) is { } colored)
            (color, alpha) = colored;

        if (declarations.TryGetValue("column-rule-width", out var widthText) && RuleWidth(widthText, fontSize) is { } wide)
            width = wide;

        return new BorderSide(width, style, color, alpha);

        static float? RuleWidth(string word, float fontSize) => word.Trim().ToLowerInvariant() switch
        {
            "thin" => 0.75f,
            "medium" => 2.25f,
            "thick" => 3.75f,
            _ => HtmlValues.Length(word, fontSize) is { } length && length >= 0 && float.IsFinite(length) ? length : null,
        };
    }

    /// <summary>The style a border shorthand such as <c>1px dashed #ccc</c> names, if it names one.</summary>
    private static BorderStyle? StyleIn(string shorthand)
    {
        foreach (var word in HtmlValues.SplitWords(shorthand))
        {
            if (Style(word) is { } style)
                return style;
        }

        return null;
    }

    private static (Color, float)? ColorIn(string shorthand, Color current)
    {
        foreach (var word in HtmlValues.SplitWords(shorthand))
        {
            if (Style(word) == null && Color(word, current) is { } color)
                return color;
        }

        return null;
    }

    private static BorderStyle? Style(string word) => word.Trim().ToLowerInvariant() switch
    {
        "none" or "hidden" => BorderStyle.None,
        "solid" => BorderStyle.Solid,
        "dashed" => BorderStyle.Dashed,
        "dotted" => BorderStyle.Dotted,
        "double" => BorderStyle.Double,
        "groove" => BorderStyle.Groove,
        "ridge" => BorderStyle.Ridge,
        "inset" => BorderStyle.Inset,
        "outset" => BorderStyle.Outset,

        // An outline may ask the browser to draw it as it likes; a plain line is what Chrome prints.
        "auto" => BorderStyle.Solid,
        _ => null,
    };

    /// <summary>
    /// A colour and how much of it shows: the colour of the text where it says <c>currentColor</c>, and
    /// nothing at all where it says <c>transparent</c>.
    /// </summary>
    private static (Color Color, float Alpha)? Color(string text, Color current)
    {
        var word = text.Trim();
        if (word.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            return (current, 1);

        return SvgValues.TryColor(word, out var color, out var alpha) ? (color, Math.Clamp(alpha, 0, 1)) : null;
    }

    /// <summary>The four sides — top, right, bottom, left — a list of one to four values stands for.</summary>
    private static string[]? Four(List<string> words) => words.Count switch
    {
        1 => [words[0], words[0], words[0], words[0]],
        2 => [words[0], words[1], words[0], words[1]],
        3 => [words[0], words[1], words[2], words[1]],
        >= 4 => [words[0], words[1], words[2], words[3]],
        _ => null,
    };

    /// <summary>
    /// The corners: <c>border-radius</c> with up to four values across, and after a slash up to four down,
    /// then each corner's own property. A percentage is a share of the width across and of the height down.
    /// </summary>
    private static readonly string[] CornerRadii = ["border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius"];

    private static CornerLengths Radii(Dictionary<string, string> declarations, float fontSize)
    {
        if (!declarations.ContainsKey("border-radius") && !States(declarations, CornerRadii))
            return default;

        var across = new CssLength[4];
        var down = new CssLength[4];

        if (declarations.TryGetValue("border-radius", out var shorthand))
        {
            var slash = shorthand.IndexOf('/', StringComparison.Ordinal);
            var horizontal = Corners(slash < 0 ? shorthand : shorthand[..slash]);
            var vertical = slash < 0 ? horizontal : Corners(shorthand[(slash + 1)..]);
            if (horizontal != null && vertical != null)
            {
                horizontal.CopyTo(across, 0);
                vertical.CopyTo(down, 0);
            }
        }

        for (var i = 0; i < 4; i++)
        {
            if (!declarations.TryGetValue(CornerRadii[i], out var corner))
                continue;

            var words = HtmlValues.SplitWords(corner);
            if (words.Count == 0 || Length(words[0], fontSize) is not { } x)
                continue;

            across[i] = x;
            down[i] = words.Count > 1 && Length(words[1], fontSize) is { } y ? y : x;
        }

        return new CornerLengths(across[0], down[0], across[1], down[1], across[2], down[2], across[3], down[3]);

        // One to four corners — top left, top right, bottom right, bottom left — the opposite one standing in
        // for a corner left out.
        CssLength[]? Corners(string text)
        {
            var words = HtmlValues.SplitWords(text);
            var values = new List<CssLength>(4);
            foreach (var word in words)
            {
                if (values.Count == 4 || Length(word, fontSize) is not { } length)
                    return null;
                values.Add(length);
            }

            return values.Count switch
            {
                1 => [values[0], values[0], values[0], values[0]],
                2 => [values[0], values[1], values[0], values[1]],
                3 => [values[0], values[1], values[2], values[1]],
                4 => [.. values],
                _ => null,
            };
        }
    }

    /// <summary>The outline: its width, style and colour, and how far outside the border it is drawn.</summary>
    private static (BorderSide Outline, float Offset) Outline(Dictionary<string, string> declarations, float fontSize, Color current)
    {
        float? width = null;
        BorderStyle? style = null;
        (Color, float)? color = null;

        if (declarations.TryGetValue("outline", out var shorthand))
        {
            foreach (var word in HtmlValues.SplitWords(shorthand))
            {
                if (Style(word) is { } parsed)
                    style = parsed;
                else if (BorderWidth(word, fontSize) is { } length)
                    width = length;
                else if (Color(word, current) is { } named)
                    color = named;
            }
        }

        if (declarations.TryGetValue("outline-style", out var styleText) && Style(styleText) is { } stated)
            style = stated;
        if (declarations.TryGetValue("outline-width", out var widthText) && BorderWidth(widthText, fontSize) is { } statedWidth)
            width = statedWidth;
        if (declarations.TryGetValue("outline-color", out var colorText) && Color(colorText, current) is { } statedColor)
            color = statedColor;

        var offset = HtmlValues.Length(declarations.GetValueOrDefault("outline-offset"), fontSize) ?? 0;
        if (style is not { } drawn || drawn == BorderStyle.None)
            return (default, 0);

        var (c, alpha) = color ?? (current, 1);

        // An outline with no width stated is a medium one, three pixels wide, as in a browser.
        return (new BorderSide(width ?? 2.25f, drawn, c, alpha), offset);
    }

    /// <summary>A width of a border or an outline, in points, including the three words CSS has for one.</summary>
    private static float? BorderWidth(string word, float fontSize) => word.Trim().ToLowerInvariant() switch
    {
        "thin" => 0.75f,
        "medium" => 2.25f,
        "thick" => 3.75f,
        _ => Length(word, fontSize) is { IsAbsolute: true } length ? Math.Max(0, length.Points) : null,
    };

    // ---- shadows ----

    /// <summary>
    /// The shadows a <c>box-shadow</c> states, those cast outside the box and those cast inside it
    /// (<c>inset</c>), each nearest the reader first.
    /// </summary>
    public static (BoxShadow[] Outer, BoxShadow[] Inset) Shadows(string? text, float fontSize, Color current)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            return ([], []);

        var outer = new List<BoxShadow>(2);
        var inset = new List<BoxShadow>();
        foreach (var piece in HtmlValues.SplitList(text))
        {
            if (outer.Count + inset.Count >= MaximumLayers)
                break;

            var inside = false;
            var lengths = new List<float>(4);
            var (color, alpha) = (current, 1f);
            foreach (var word in HtmlValues.SplitWords(piece))
            {
                if (word.Equals("inset", StringComparison.OrdinalIgnoreCase))
                {
                    inside = true;
                    continue;
                }

                if (lengths.Count < 4 && Length(word, fontSize) is { IsAbsolute: true } length)
                {
                    lengths.Add(length.Points);
                    continue;
                }

                if (Color(word, current) is { } parsed)
                    (color, alpha) = parsed;
            }

            // Without two lengths the shadow says nothing about where it falls.
            if (lengths.Count < 2)
                continue;

            var shadow = new BoxShadow(
                lengths[0],
                lengths[1],
                lengths.Count > 2 ? Math.Max(0, lengths[2]) : 0,
                lengths.Count > 3 ? lengths[3] : 0,
                color,
                alpha);

            (inside ? inset : outer).Add(shadow);
        }

        return ([.. outer], [.. inset]);
    }

    /// <summary>
    /// The shadow a <c>drop-shadow()</c> filter casts. It follows the shape of what the box draws, which for
    /// a box with an opaque background is the box itself; it has no spread.
    /// </summary>
    private static BoxShadow? DropShadow(string? filter, float fontSize, Color current)
    {
        if (filter == null)
            return null;

        foreach (var (name, arguments) in Functions(filter))
        {
            if (name != "drop-shadow")
                continue;

            var (outer, _) = Shadows(arguments, fontSize, current);
            if (outer.Length > 0)
                return outer[0] with { Spread = 0 };
        }

        return null;
    }

    // ---- opacity, blending, visibility ----

    /// <summary>
    /// How opaque the box is drawn: its <c>opacity</c>, times the <c>opacity()</c> of a filter, as a
    /// browser multiplies the two.
    /// </summary>
    public static float Opacity(Dictionary<string, string> declarations)
    {
        var opacity = declarations.TryGetValue("opacity", out var text) ? Fraction(text) ?? 1 : 1;
        if (declarations.TryGetValue("filter", out var filter))
        {
            foreach (var (name, arguments) in Functions(filter))
            {
                if (name == "opacity")
                    opacity *= Fraction(arguments) ?? 1;
            }
        }

        return Math.Clamp(opacity, 0, 1);
    }

    /// <summary>A number or a percentage as a fraction, e.g. <c>0.5</c> or <c>50%</c>.</summary>
    private static float? Fraction(string text)
    {
        text = text.Trim();
        var percent = text.EndsWith('%');
        return float.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
            ? (percent ? value / 100 : value)
            : null;
    }

    /// <summary>The PDF blend mode a <c>mix-blend-mode</c> names, or null for the normal one.</summary>
    public static string? BlendMode(Dictionary<string, string> declarations) =>
        declarations.GetValueOrDefault("mix-blend-mode")?.Trim().ToLowerInvariant() switch
        {
            "multiply" => "Multiply",
            "screen" => "Screen",
            "overlay" => "Overlay",
            "darken" => "Darken",
            "lighten" => "Lighten",
            "color-dodge" => "ColorDodge",
            "color-burn" => "ColorBurn",
            "hard-light" => "HardLight",
            "soft-light" => "SoftLight",
            "difference" => "Difference",
            "exclusion" => "Exclusion",
            "hue" => "Hue",
            "saturation" => "Saturation",
            "color" => "Color",
            "luminosity" => "Luminosity",
            _ => null,
        };

    /// <summary>True where the box keeps its place but is not seen.</summary>
    public static bool Invisible(Dictionary<string, string> declarations) =>
        declarations.GetValueOrDefault("visibility")?.Trim().ToLowerInvariant() is "hidden" or "collapse";

    // ---- backgrounds ----

    /// <summary>A layer as it is written, before what it shows has been loaded.</summary>
    private sealed class LayerText
    {
        public string? Image;
        public string? Position;
        public string? Size;
        public string? Repeat;
        public string? Origin;
        public string? Clip;
    }

    /// <summary>
    /// The background: a colour and the layers over it, from the <c>background</c> shorthand and then the
    /// properties that each say one thing about every layer, which take precedence.
    /// </summary>
    private static (Color? Color, float Alpha, BackgroundLayer[] Layers) Background(
        Dictionary<string, string> declarations,
        float fontSize,
        Func<string, BackgroundSource?> load)
    {
        // Without the shorthand or a picture there are no layers, only a colour where one is given; most
        // boxes are read this way.
        if (!declarations.ContainsKey("background") && !declarations.ContainsKey("background-image"))
        {
            var only = declarations.TryGetValue("background-color", out var stated) ? Color(stated, Colors.Black) : null;
            return only is { Alpha: > 0 } plain ? (plain.Color, plain.Alpha, []) : (null, 1, []);
        }

        var layers = new List<LayerText>();
        (Color Color, float Alpha)? color = null;

        if (declarations.TryGetValue("background", out var shorthand))
        {
            foreach (var piece in HtmlValues.SplitList(shorthand))
            {
                if (layers.Count == MaximumLayers)
                    break;

                var (layer, layerColor) = Shorthand(piece);
                layers.Add(layer);
                color = layerColor ?? color;
            }
        }

        if (declarations.TryGetValue("background-image", out var images))
        {
            var list = HtmlValues.SplitList(images);
            var count = Math.Min(list.Count, MaximumLayers);
            while (layers.Count < count)
                layers.Add(new LayerText());

            if (layers.Count > count)
                layers.RemoveRange(count, layers.Count - count);

            for (var i = 0; i < count; i++)
                layers[i].Image = list[i].Trim();
        }

        // The other properties give each layer a value from their list, starting over where it runs out.
        Spread("background-position", (layer, value) => layer.Position = value);
        Spread("background-size", (layer, value) => layer.Size = value);
        Spread("background-repeat", (layer, value) => layer.Repeat = value);
        Spread("background-origin", (layer, value) => layer.Origin = value);
        Spread("background-clip", (layer, value) => layer.Clip = value);

        foreach (var (axis, property) in PositionAxes)
        {
            if (!declarations.TryGetValue(property, out var list))
                continue;

            var values = HtmlValues.SplitList(list);
            for (var i = 0; i < layers.Count && values.Count > 0; i++)
            {
                var (x, y) = PositionWords(layers[i].Position);
                var value = values[i % values.Count].Trim();
                layers[i].Position = axis == "x" ? $"{value} {y}" : $"{x} {value}";
            }
        }

        if (declarations.TryGetValue("background-color", out var colorText))
            color = Color(colorText, Colors.Black);

        var built = new List<BackgroundLayer>(layers.Count);
        foreach (var layer in layers)
        {
            if (Layer(layer, fontSize, load) is { } ready)
                built.Add(ready);
        }

        return color is { Alpha: > 0 } c ? (c.Color, c.Alpha, [.. built]) : (null, 1, [.. built]);

        void Spread(string property, Action<LayerText, string> set)
        {
            if (!declarations.TryGetValue(property, out var list))
                return;

            var values = HtmlValues.SplitList(list);
            for (var i = 0; i < layers.Count && values.Count > 0; i++)
                set(layers[i], values[i % values.Count].Trim());
        }
    }

    private static readonly (string Axis, string Property)[] PositionAxes = [("x", "background-position-x"), ("y", "background-position-y")];

    /// <summary>The two words a position is written as across and down, for a property that changes one of them.</summary>
    private static (string X, string Y) PositionWords(string? position)
    {
        var words = position == null ? [] : HtmlValues.SplitWords(position);
        return words.Count switch
        {
            0 => ("0%", "0%"),
            1 => words[0].ToLowerInvariant() is "top" or "bottom" ? ("center", words[0]) : (words[0], "center"),
            _ => (words[0], words[1]),
        };
    }

    /// <summary>
    /// One layer of the <c>background</c> shorthand: a picture or a gradient, a position and after a slash a
    /// size, how it repeats, the edges it is placed against and cut off at — and, in the last layer, a colour.
    /// </summary>
    private static (LayerText Layer, (Color, float)? Color) Shorthand(string piece)
    {
        var layer = new LayerText();
        (Color, float)? color = null;
        var position = new List<string>(4);
        var size = new List<string>(2);
        var repeat = new List<string>(2);
        var boxes = new List<string>(2);
        var afterSlash = false;

        foreach (var token in Tokens(piece))
        {
            var word = token.ToLowerInvariant();
            if (word == "/")
            {
                afterSlash = true;
                continue;
            }

            if (word == "none" || word.StartsWith("url(", StringComparison.Ordinal) || word.Contains("gradient(", StringComparison.Ordinal))
            {
                layer.Image = token;
            }
            else if (word is "repeat" or "no-repeat" or "repeat-x" or "repeat-y" or "space" or "round")
            {
                repeat.Add(word);
            }
            else if (word is "border-box" or "padding-box" or "content-box")
            {
                boxes.Add(word);
            }
            else if (word is "scroll" or "fixed" or "local")
            {
                // Paper does not scroll: where the background stays put when a page scrolls says nothing here.
            }
            else if (afterSlash && (word is "auto" or "cover" or "contain" || IsLength(word)))
            {
                size.Add(word);
            }
            else if (word is "left" or "right" or "top" or "bottom" or "center" || IsLength(word))
            {
                position.Add(word);
            }
            else if (Color(token, Colors.Black) is { } parsed)
            {
                color = parsed;
            }
        }

        if (position.Count > 0)
            layer.Position = string.Join(' ', position);
        if (size.Count > 0)
            layer.Size = string.Join(' ', size);
        if (repeat.Count > 0)
            layer.Repeat = string.Join(' ', repeat);
        if (boxes.Count > 0)
        {
            layer.Origin = boxes[0];
            layer.Clip = boxes[^1];
        }

        return (layer, color);

        static bool IsLength(string word) =>
            word.Length > 0 && (char.IsAsciiDigit(word[0]) || word[0] is '.' or '-' or '+' || word.StartsWith("calc(", StringComparison.Ordinal));
    }

    /// <summary>The words of a layer, with a slash outside brackets as a word of its own.</summary>
    private static IEnumerable<string> Tokens(string text)
    {
        foreach (var word in HtmlValues.SplitWords(text))
        {
            if (!word.Contains('/', StringComparison.Ordinal) || word.Contains('(', StringComparison.Ordinal))
            {
                yield return word;
                continue;
            }

            var parts = word.Split('/');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                    yield return "/";
                if (parts[i].Length > 0)
                    yield return parts[i];
            }
        }
    }

    /// <summary>A layer ready to be painted, or null where it shows nothing that could be loaded.</summary>
    private static BackgroundLayer? Layer(LayerText text, float fontSize, Func<string, BackgroundSource?> load)
    {
        if (string.IsNullOrWhiteSpace(text.Image))
            return null;

        var image = text.Image.Trim();
        BackgroundSource? source;
        if (image.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var address = Url(image);
            source = address.Length == 0 ? null : load(address);
        }
        else
        {
            source = Gradient(image, fontSize) is { } gradient ? new GradientSource(gradient) : null;
        }

        if (source == null)
            return null;

        var (repeatX, repeatY) = Repeat(text.Repeat);
        var (x, y) = Position(text.Position, fontSize) ?? (default, default);
        var (sizing, width, height) = Size(text.Size, fontSize);
        return new BackgroundLayer(source)
        {
            Sizing = sizing,
            Width = width,
            Height = height,
            X = x,
            Y = y,
            RepeatX = repeatX,
            RepeatY = repeatY,
            Origin = Area(text.Origin) ?? BoxArea.PaddingBox,
            Clip = Area(text.Clip) ?? BoxArea.BorderBox,
        };
    }

    /// <summary>The address in a <c>url()</c>, without its quotes.</summary>
    private static string Url(string text)
    {
        var start = text.IndexOf('(', StringComparison.Ordinal) + 1;
        var end = text.LastIndexOf(')');
        if (end < start)
            end = text.Length;

        return text[start..end].Trim().Trim('"', '\'').Trim();
    }

    private static BoxArea? Area(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "border-box" => BoxArea.BorderBox,
        "padding-box" => BoxArea.PaddingBox,
        "content-box" => BoxArea.ContentBox,
        _ => null,
    };

    /// <summary>How a layer repeats across and down, from one keyword or two.</summary>
    private static (TileRepeat X, TileRepeat Y) Repeat(string? text)
    {
        var words = text == null ? [] : HtmlValues.SplitWords(text.ToLowerInvariant());
        if (words.Count == 0)
            return (TileRepeat.Repeat, TileRepeat.Repeat);

        if (words.Count == 1)
        {
            return words[0] switch
            {
                "repeat-x" => (TileRepeat.Repeat, TileRepeat.NoRepeat),
                "repeat-y" => (TileRepeat.NoRepeat, TileRepeat.Repeat),
                _ => (One(words[0]), One(words[0])),
            };
        }

        return (One(words[0]), One(words[1]));

        static TileRepeat One(string word) => word switch
        {
            "no-repeat" => TileRepeat.NoRepeat,
            "space" => TileRepeat.Space,
            "round" => TileRepeat.Round,
            _ => TileRepeat.Repeat,
        };
    }

    /// <summary>The size of a layer: <c>cover</c>, <c>contain</c>, or a width and a height either of which may be <c>auto</c>.</summary>
    private static (BackgroundSizing Sizing, CssLength? Width, CssLength? Height) Size(string? text, float fontSize)
    {
        var words = text == null ? [] : HtmlValues.SplitWords(text.ToLowerInvariant());
        if (words.Count == 0)
            return (BackgroundSizing.Stated, null, null);

        if (words[0] == "cover")
            return (BackgroundSizing.Cover, null, null);

        if (words[0] == "contain")
            return (BackgroundSizing.Contain, null, null);

        var width = Length(words[0], fontSize);
        var height = words.Count > 1 ? Length(words[1], fontSize) : null;
        return (BackgroundSizing.Stated, width, height);
    }

    /// <summary>
    /// A position, as <c>background-position</c> and the <c>at</c> of a gradient write one: keywords, lengths
    /// and percentages, one to four of them. A length from the right or the bottom is that far in from it.
    /// </summary>
    public static (CssLength X, CssLength Y)? Position(string? text, float fontSize)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var words = HtmlValues.SplitWords(text.ToLowerInvariant());
        return Position(words, fontSize);
    }

    private static (CssLength X, CssLength Y)? Position(List<string> words, float fontSize)
    {
        var half = new CssLength(0, 50);
        switch (words.Count)
        {
            case 1:
                return words[0] switch
                {
                    "top" or "bottom" => (half, Keyword(words[0])!.Value),
                    "left" or "right" or "center" => (Keyword(words[0])!.Value, half),
                    _ => Length(words[0], fontSize) is { } x ? (x, half) : null,
                };

            case 2:
            {
                var (first, second) = (words[0], words[1]);

                // A keyword that can only stand for one direction says which way round the two are.
                if (first is "top" or "bottom" || second is "left" or "right")
                    (first, second) = (second, first);

                if (Value(first) is { } x && Value(second) is { } y)
                    return (x, y);

                return null;
            }

            case 3 or 4:
            {
                CssLength? x = null, y = null;
                for (var i = 0; i < words.Count; i++)
                {
                    var keyword = words[i];
                    var offset = i + 1 < words.Count && Length(words[i + 1], fontSize) is { } length ? length : (CssLength?)null;
                    if (offset != null)
                        i++;

                    var value = keyword switch
                    {
                        "left" or "top" => offset ?? default,
                        "right" or "bottom" => new CssLength(0, 100) - (offset ?? default),
                        "center" => half,
                        _ => (CssLength?)null,
                    };

                    if (value == null)
                        return null;

                    if (keyword is "left" or "right")
                        x = value;
                    else if (keyword is "top" or "bottom")
                        y = value;
                    else if (x == null)
                        x = value;
                    else
                        y = value;
                }

                return (x ?? half, y ?? half);
            }

            default:
                return null;
        }

        CssLength? Value(string word) => Keyword(word) ?? Length(word, fontSize);

        static CssLength? Keyword(string word) => word switch
        {
            "left" or "top" => new CssLength(0, 0),
            "center" => new CssLength(0, 50),
            "right" or "bottom" => new CssLength(0, 100),
            _ => null,
        };
    }

    private static CssLength? Length(string word, float fontSize)
    {
        var trimmed = word.Trim();
        if (trimmed.Length == 0 || !(char.IsAsciiDigit(trimmed[0]) || trimmed[0] is '.' or '-' or '+' || trimmed.StartsWith("calc(", StringComparison.OrdinalIgnoreCase)))
            return null;

        return HtmlValues.Measure(trimmed, fontSize);
    }

    // ---- gradients ----

    /// <summary>
    /// A gradient written as CSS writes one — <c>linear-gradient()</c>, <c>radial-gradient()</c>,
    /// <c>conic-gradient()</c> and their repeating kinds, and the older forms with a <c>-webkit-</c> in
    /// front — or null where it is not one Papira can read.
    /// </summary>
    public static Gradient? Gradient(string text, float fontSize)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        if (open < 0 || !text.TrimEnd().EndsWith(')'))
            return null;

        var name = text[..open].Trim().ToLowerInvariant();
        var legacy = false;
        foreach (var prefix in (string[])["-webkit-", "-moz-", "-o-"])
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
            {
                name = name[prefix.Length..];
                legacy = true;
            }
        }

        var repeating = name.StartsWith("repeating-", StringComparison.Ordinal);
        if (repeating)
            name = name["repeating-".Length..];

        var kind = name switch
        {
            "linear-gradient" => GradientKind.Linear,
            "radial-gradient" => GradientKind.Radial,
            "conic-gradient" => GradientKind.Conic,
            _ => (GradientKind?)null,
        };

        if (kind == null)
            return null;

        var inner = text[(open + 1)..text.LastIndexOf(')')];
        var arguments = HtmlValues.SplitList(inner);
        if (arguments.Count == 0)
            return null;

        var gradient = kind switch
        {
            GradientKind.Linear => Linear(arguments[0], legacy),
            GradientKind.Radial => Radial(arguments[0], fontSize),
            _ => Conic(arguments[0], fontSize),
        };

        var first = gradient == null ? 0 : 1;
        gradient ??= new Gradient { Kind = kind.Value, Angle = kind == GradientKind.Conic ? 0 : 180, Stops = [] };

        var stops = Stops(arguments, first, fontSize, kind == GradientKind.Conic);
        if (stops == null || !stops.Exists(stop => !stop.IsHint))
            return null;

        return new Gradient
        {
            Kind = gradient.Kind,
            Repeating = repeating,
            Angle = gradient.Angle,
            Toward = gradient.Toward,
            Circle = gradient.Circle,
            Extent = gradient.Extent,
            RadiusX = gradient.RadiusX,
            RadiusY = gradient.RadiusY,
            CenterX = gradient.CenterX,
            CenterY = gradient.CenterY,
            Stops = [.. stops],
        };
    }

    /// <summary>The direction of a linear gradient, or null where the first argument is already a colour.</summary>
    private static Gradient? Linear(string first, bool legacy)
    {
        var words = HtmlValues.SplitWords(first.ToLowerInvariant());
        if (words.Count == 0)
            return null;

        if (Angle(words[0]) is { } angle && words.Count == 1)
        {
            // The older form measured angles from the right and anticlockwise, as mathematics does.
            return new Gradient { Kind = GradientKind.Linear, Angle = legacy ? 90 - angle : angle, Stops = [] };
        }

        // The older form names the side the gradient starts from; the newer the side it runs to.
        var sides = words[0] == "to" ? words.Skip(1).ToList() : legacy ? words : null;
        if (sides == null || sides.Count is 0 or > 2)
            return null;

        int x = 0, y = 0;
        foreach (var side in sides)
        {
            switch (side)
            {
                case "left":
                    x = -1;
                    break;
                case "right":
                    x = 1;
                    break;
                case "top":
                    y = -1;
                    break;
                case "bottom":
                    y = 1;
                    break;
                case "center" when legacy:
                    break;
                default:
                    return null;
            }
        }

        if (legacy)
            (x, y) = (-x, -y);

        return new Gradient { Kind = GradientKind.Linear, Toward = (x, y), Stops = [] };
    }

    /// <summary>The shape, size and centre of a radial gradient, or null where the first argument is already a colour.</summary>
    private static Gradient? Radial(string first, float fontSize)
    {
        var words = HtmlValues.SplitWords(first.ToLowerInvariant());
        var at = words.IndexOf("at");
        var shapeWords = at < 0 ? words : words[..at];
        var positionWords = at < 0 ? [] : words[(at + 1)..];

        bool? circle = null;
        RadialExtent? extent = null;
        var sizes = new List<CssLength>(2);
        foreach (var word in shapeWords)
        {
            switch (word)
            {
                case "circle":
                    circle = true;
                    break;
                case "ellipse":
                    circle = false;
                    break;
                case "closest-side":
                    extent = RadialExtent.ClosestSide;
                    break;
                case "closest-corner":
                    extent = RadialExtent.ClosestCorner;
                    break;
                case "farthest-side":
                    extent = RadialExtent.FarthestSide;
                    break;
                case "farthest-corner":
                    extent = RadialExtent.FarthestCorner;
                    break;
                default:
                    if (sizes.Count < 2 && Length(word, fontSize) is { } length)
                        sizes.Add(length);
                    else
                        return null;
                    break;
            }
        }

        if (at < 0 && circle == null && extent == null && sizes.Count == 0)
            return null;

        // A single length is the radius of a circle; two are the radii of an ellipse.
        var isCircle = circle ?? sizes.Count == 1;
        if ((isCircle && sizes.Count > 1) || (!isCircle && sizes.Count == 1) || (isCircle && sizes.Count == 1 && !sizes[0].IsAbsolute))
            return null;

        var (centerX, centerY) = (new CssLength(0, 50), new CssLength(0, 50));
        if (at >= 0)
        {
            if (Position(positionWords, fontSize) is not { } centre)
                return null;
            (centerX, centerY) = centre;
        }

        return new Gradient
        {
            Kind = GradientKind.Radial,
            Circle = isCircle,
            Extent = extent ?? RadialExtent.FarthestCorner,
            RadiusX = sizes.Count > 0 ? sizes[0] : null,
            RadiusY = sizes.Count > 1 ? sizes[1] : sizes.Count > 0 ? sizes[0] : null,
            CenterX = centerX,
            CenterY = centerY,
            Stops = [],
        };
    }

    /// <summary>The angle a conic gradient starts from and its centre, or null where the first argument is already a colour.</summary>
    private static Gradient? Conic(string first, float fontSize)
    {
        var words = HtmlValues.SplitWords(first.ToLowerInvariant());
        if (words.Count == 0 || (words[0] != "from" && words[0] != "at"))
            return null;

        var angle = 0f;
        var i = 0;
        if (words[0] == "from")
        {
            if (words.Count < 2 || Angle(words[1]) is not { } from)
                return null;
            angle = from;
            i = 2;
        }

        var (centerX, centerY) = (new CssLength(0, 50), new CssLength(0, 50));
        if (i < words.Count)
        {
            if (words[i] != "at" || Position(words[(i + 1)..], fontSize) is not { } centre)
                return null;
            (centerX, centerY) = centre;
        }

        return new Gradient { Kind = GradientKind.Conic, Angle = angle, CenterX = centerX, CenterY = centerY, Stops = [] };
    }

    /// <summary>
    /// The stops of a gradient: a colour with no, one or two positions, or a hint that is a position on its
    /// own. The positions of a conic gradient are angles, kept as shares of a turn.
    /// </summary>
    private static List<GradientColorStop>? Stops(List<string> arguments, int from, float fontSize, bool conic)
    {
        var stops = new List<GradientColorStop>(arguments.Count);
        for (var i = from; i < arguments.Count && stops.Count < MaximumStops; i++)
        {
            var words = HtmlValues.SplitWords(arguments[i]);
            if (words.Count == 0)
                return null;

            if (words.Count == 1 && Place(words[0]) is { } hint)
            {
                stops.Add(new GradientColorStop(default, 0, hint, IsHint: true));
                continue;
            }

            (Color Color, float Alpha)? color = null;
            var positions = new List<CssLength>(2);
            foreach (var word in words)
            {
                if (Place(word) is { } position && positions.Count < 2)
                    positions.Add(position);
                else if (color == null && Color(word, Colors.Black) is { } parsed)
                    color = parsed;
                else
                    return null;
            }

            if (color is not { } c)
                return null;

            if (positions.Count == 0)
                stops.Add(new GradientColorStop(c.Color, c.Alpha, null));

            foreach (var position in positions)
                stops.Add(new GradientColorStop(c.Color, c.Alpha, position));
        }

        // A hint stands between two colours, never at either end.
        while (stops.Count > 0 && stops[0].IsHint)
            stops.RemoveAt(0);
        while (stops.Count > 0 && stops[^1].IsHint)
            stops.RemoveAt(stops.Count - 1);

        return stops;

        CssLength? Place(string word)
        {
            if (conic)
            {
                if (Angle(word) is { } degrees && !word.TrimEnd().EndsWith('%'))
                    return new CssLength(0, degrees / 360 * 100);

                return word.TrimEnd().EndsWith('%') && Fraction(word) is { } share ? new CssLength(0, share * 100) : null;
            }

            return Length(word, fontSize);
        }
    }

    /// <summary>An angle in degrees, from degrees, radians, turns or gradians; a bare zero is an angle too.</summary>
    public static float? Angle(string word)
    {
        var text = word.Trim().ToLowerInvariant();
        (string Unit, float Factor)[] units = [("deg", 1), ("grad", 0.9f), ("rad", 180 / MathF.PI), ("turn", 360)];
        foreach (var (unit, factor) in units)
        {
            if (text.EndsWith(unit, StringComparison.Ordinal) &&
                float.TryParse(text[..^unit.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
                float.IsFinite(value))
            {
                return value * factor;
            }
        }

        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var bare) && bare == 0 ? 0 : null;
    }

    // ---- transforms ----

    /// <summary>
    /// The transform a box is drawn with, with the point it turns and scales about, or null where it has
    /// none. The functions of a 3D transform that come out flat on paper are read as their flat
    /// counterparts; perspective and the rest are left out.
    /// </summary>
    public static CssTransform? Transform(Dictionary<string, string> declarations, float fontSize)
    {
        if (!declarations.TryGetValue("transform", out var text))
            return null;

        var steps = new List<CssTransform.Step>();
        foreach (var (name, arguments) in Functions(text))
        {
            if (steps.Count == MaximumTransforms)
                break;

            var values = arguments.Split(',', StringSplitOptions.TrimEntries);
            if (values.Length == 1)
                values = HtmlValues.SplitWords(arguments).ToArray();

            if (Step(name, values, fontSize) is not { } step)
                return null;

            steps.Add(step);
        }

        if (steps.Count == 0)
            return null;

        var (originX, originY) = (new CssLength(0, 50), new CssLength(0, 50));
        if (declarations.TryGetValue("transform-origin", out var origin))
        {
            var words = HtmlValues.SplitWords(origin.ToLowerInvariant());
            if (words.Count == 3)
                words.RemoveAt(2);
            if (Position(words, fontSize) is { } point)
                (originX, originY) = point;
        }

        return new CssTransform([.. steps], originX, originY);
    }

    private static CssTransform.Step? Step(string name, string[] values, float fontSize)
    {
        switch (name)
        {
            case "translate" when values.Length is 1 or 2:
                return Lengths(values[0], values.Length > 1 ? values[1] : "0");
            case "translate3d" when values.Length == 3:
                return Lengths(values[0], values[1]);
            case "translatex" when values.Length == 1:
                return Lengths(values[0], "0");
            case "translatey" when values.Length == 1:
                return Lengths("0", values[0]);
            case "translatez" when values.Length == 1:
                return Plain(Matrix.Identity);

            case "scale" when values.Length is 1 or 2:
                return Numbers(values) is { } scale ? Plain(Matrix.Scaling(scale[0], scale.Length > 1 ? scale[1] : scale[0])) : null;
            case "scale3d" when values.Length == 3:
                return Numbers(values) is { } scale3 ? Plain(Matrix.Scaling(scale3[0], scale3[1])) : null;
            case "scalex" when values.Length == 1:
                return Numbers(values) is { } sx ? Plain(Matrix.Scaling(sx[0], 1)) : null;
            case "scaley" when values.Length == 1:
                return Numbers(values) is { } sy ? Plain(Matrix.Scaling(1, sy[0])) : null;
            case "scalez" when values.Length == 1:
                return Plain(Matrix.Identity);

            case "rotate" or "rotatez" when values.Length == 1:
                return Angle(values[0]) is { } angle ? Plain(Matrix.Rotation(angle)) : null;

            // Turned about an axis in the page and seen square on, without perspective, a box is only
            // narrowed or shortened, which is how Chrome prints one.
            case "rotatex" when values.Length == 1:
                return Angle(values[0]) is { } ax ? Plain(Matrix.Scaling(1, MathF.Cos(ax * MathF.PI / 180))) : null;
            case "rotatey" when values.Length == 1:
                return Angle(values[0]) is { } ay ? Plain(Matrix.Scaling(MathF.Cos(ay * MathF.PI / 180), 1)) : null;
            case "rotate3d" when values.Length == 4:
            {
                var axis = Numbers(values[..3]);
                return axis != null && axis[0] == 0 && axis[1] == 0 && axis[2] != 0 && Angle(values[3]) is { } az
                    ? Plain(Matrix.Rotation(axis[2] > 0 ? az : -az))
                    : Plain(Matrix.Identity);
            }

            case "skew" when values.Length is 1 or 2:
            {
                var x = Angle(values[0]);
                var y = values.Length > 1 ? Angle(values[1]) : 0;
                return x != null && y != null ? Plain(Matrix.Skewing(x.Value, y.Value)) : null;
            }

            case "skewx" when values.Length == 1:
                return Angle(values[0]) is { } skx ? Plain(Matrix.Skewing(skx, 0)) : null;
            case "skewy" when values.Length == 1:
                return Angle(values[0]) is { } sky ? Plain(Matrix.Skewing(0, sky)) : null;

            // The numbers of a matrix are in pixels where they move the box.
            case "matrix" when values.Length == 6:
                return Numbers(values) is { } m ? Plain(new Matrix(m[0], m[1], m[2], m[3], m[4] * 0.75f, m[5] * 0.75f)) : null;
            case "matrix3d" when values.Length == 16:
                return Numbers(values) is { } m3 ? Plain(new Matrix(m3[0], m3[1], m3[4], m3[5], m3[12] * 0.75f, m3[13] * 0.75f)) : null;

            case "perspective":
                return Plain(Matrix.Identity);

            default:
                return null;
        }

        CssTransform.Step? Lengths(string x, string y) =>
            Length(x, fontSize) is { } dx && Length(y, fontSize) is { } dy ? new CssTransform.Step(Matrix.Identity, dx, dy) : null;

        static CssTransform.Step Plain(Matrix matrix) => new(matrix, default, default);

        static float[]? Numbers(string[] values)
        {
            var numbers = new float[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                var text = values[i].Trim();
                var percent = text.EndsWith('%');
                if (!float.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) ||
                    !float.IsFinite(numbers[i]))
                {
                    return null;
                }

                if (percent)
                    numbers[i] /= 100;
            }

            return numbers;
        }
    }

    /// <summary>The functions of a value such as <c>rotate(10deg) scale(2)</c>, by lower-case name with what is in their brackets.</summary>
    private static List<(string Name, string Arguments)> Functions(string? text)
    {
        var functions = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(text))
            return functions;

        foreach (var word in HtmlValues.SplitWords(text))
        {
            var open = word.IndexOf('(', StringComparison.Ordinal);
            if (open <= 0 || !word.EndsWith(')'))
                continue;

            functions.Add((word[..open].Trim().ToLowerInvariant(), word[(open + 1)..^1]));
        }

        return functions;
    }

    /// <summary>
    /// Every address the declarations of a document name in a <c>url()</c> of a picture — of a background,
    /// a list marker, a border or a mask, or of a custom property that may stand for one — so that those
    /// pictures can be fetched with the rest. Nothing else a sheet names is a picture: an <c>@import</c>, a
    /// font or a fragment of the document is never fetched as one.
    /// </summary>
    public static List<string> Addresses(IEnumerable<KeyValuePair<string, string>> declarations)
    {
        var addresses = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (property, css) in declarations)
        {
            if (!PictureProperty(property))
                continue;

            var position = 0;
            while (addresses.Count < 1000 && (position = css.IndexOf("url(", position, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var end = css.IndexOf(')', position);
                if (end < 0)
                    break;

                var address = Url(css[position..(end + 1)]);
                if (address.Length > 0 && address[0] != '#' && seen.Add(address))
                    addresses.Add(address);

                position = end;
            }
        }

        return addresses;
    }

    /// <summary>Whether a property's <c>url()</c> names a picture.</summary>
    private static bool PictureProperty(string property)
    {
        if (property.StartsWith("--", StringComparison.Ordinal))
            return true;

        var name = property.StartsWith("-webkit-", StringComparison.OrdinalIgnoreCase) ? property[8..] : property;
        return name.StartsWith("background", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("list-style", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("border-image", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("mask", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// A CSS transform: a list of steps, each a matrix or a move whose lengths may be shares of the box, and
/// the point of the box it is applied about.
/// </summary>
internal sealed class CssTransform(CssTransform.Step[] steps, CssLength originX, CssLength originY)
{
    /// <summary>One function of a transform: a matrix, or a move by lengths that may be shares of the box.</summary>
    public readonly record struct Step(Matrix Matrix, CssLength X, CssLength Y);

    /// <summary>
    /// The transform of a box of the given size, in the box's own coordinates: moved to the point it is
    /// applied about, through each function in turn as CSS composes them, and back.
    /// </summary>
    public Matrix Resolve(Size box)
    {
        var (ox, oy) = (originX.Resolve(box.Width, default), originY.Resolve(box.Height, default));

        // CSS writes the functions as they apply to the box from the outside in, so the last applies first.
        var matrix = Matrix.Translation(-ox, -oy);
        for (var i = steps.Length - 1; i >= 0; i--)
        {
            var step = steps[i];
            var local = step.Matrix;
            if (step.X != default || step.Y != default)
                local = Matrix.Translation(step.X.Resolve(box.Width, default), step.Y.Resolve(box.Height, default));

            matrix = Matrix.Multiply(matrix, local);
        }

        return Matrix.Multiply(matrix, Matrix.Translation(ox, oy));
    }
}
