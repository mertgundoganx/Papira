using Papira.Rendering;

namespace Papira.Html;

/// <summary>What the composer needs to paint boxes: the pictures style sheets put behind them.</summary>
internal sealed partial class HtmlComposer
{
    private Func<string, BackgroundSource?>? _loadBackground;

    /// <summary><see cref="BackgroundSource"/> as the painter of a box asks for it, made once rather than for every box.</summary>
    private Func<string, BackgroundSource?> LoadBackground => _loadBackground ??= BackgroundSource;

    /// <summary>
    /// The picture a <c>url()</c> of a background names, found as a picture of an <c>&lt;img&gt;</c> is: a
    /// drawing or a raster picture, registered, in a data URI, beside the markup or over the network.
    /// Null where there is none to be had, which leaves the layer out.
    /// </summary>
    private BackgroundSource? BackgroundSource(string address)
    {
        if (options.LoadSvg(address) is { } drawing)
            return new SvgSource(drawing);

        try
        {
            return options.LoadImage(address) is { } image ? new ImageSource(image) : null;
        }
        catch (InvalidOperationException)
        {
            // A name registered for something that is not a picture is no picture to put behind a box.
            return null;
        }
    }

    /// <summary>
    /// Every declaration of the document's style rules and style attributes, with the addresses of the
    /// sheets' rules resolved from the sheet each was written in, which is where the pictures they name are.
    /// </summary>
    private IEnumerable<KeyValuePair<string, string>> PictureDeclarations(HtmlNode root)
    {
        foreach (var declaration in _sheet.Declarations())
            yield return declaration;

        var pending = new Stack<HtmlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.IsText)
                continue;

            if (node.Attribute("style") is { Length: > 0 } inline && inline.Contains("url(", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var declaration in Papira.Infrastructure.StyleSheet.ParseDeclarations(inline))
                    yield return declaration;
            }

            foreach (var child in node.Children)
                pending.Push(child);
        }
    }

    /// <summary>Everything written in CSS in or for the document: its style sheets and its style attributes.</summary>
    private IEnumerable<string> StyleText(HtmlNode root)
    {
        // The sheets have all been read by now, imported ones included; only the style attributes are left.
        foreach (var sheet in _sheetTexts)
            yield return sheet;

        var pending = new Stack<HtmlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.IsText)
                continue;

            if (node.Attribute("style") is { Length: > 0 } inline)
                yield return inline;

            foreach (var child in node.Children)
                pending.Push(child);
        }
    }
}
