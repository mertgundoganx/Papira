using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// Sizes that depend on more than a length. What a percentage of a height means: CSS makes it a share of the height of the box the element stands
/// in, and only where that box was given a height that is known before what it holds is laid out; anywhere
/// else the element is as tall as what it holds. Whether a box was given such a height is known while the
/// document is composed, so a percentage that can mean nothing is dropped then. And the widths named by
/// what a box holds, and the height a ratio gives a box.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>Whether the box the element being composed stands in was given a height that is known.</summary>
    private bool _definite;

    /// <summary>The box with the percentages of its height dropped, where the box it stands in has no height they could be a share of.</summary>
    private HtmlBox Contained(HtmlBox box)
    {
        // An element placed against its container is measured against that box, whose size is known by then.
        if (_definite || box.Absolute)
            return box;

        return box with
        {
            Height = Shareless(box.Height),
            MinHeight = Shareless(box.MinHeight),
            MaxHeight = Shareless(box.MaxHeight),
        };

        static CssLength? Shareless(CssLength? length) => length is { Percent: not 0 } ? null : length;
    }

    /// <summary>
    /// The box of the body. The document itself stands in the page, whose height is known, and the body
    /// stands in the document, whose height is known where it was given one — which is what a template that
    /// fills the page with <c>html, body { height: 100% }</c> relies on. The body is then at least that tall;
    /// what it holds beyond that carries on over the pages, as a browser prints it, rather than being cut off.
    /// </summary>
    private HtmlBox Root(Dictionary<string, string>? document, HtmlBox body, float fontSize)
    {
        _definite = document != null && HtmlValues.Measure(document.GetValueOrDefault("height"), fontSize) != null;
        body = Contained(body);
        if (body.Height is not { } height)
            return body;

        _definite = true;
        return body with
        {
            Height = null,
            MinHeight = body.MinHeight is { } least && least.IsAbsolute && height.IsAbsolute ? CssLength.FromPoints(Math.Max(least.Points, height.Points)) : height,
        };
    }

    /// <summary>The width a keyword names by what the box holds, or null for a length or anything else.</summary>
    private static ContentSizing? Fit(string? width) => width?.Trim().ToLowerInvariant() switch
    {
        "min-content" => ContentSizing.MinContent,
        "max-content" => ContentSizing.MaxContent,
        "fit-content" or "-moz-fit-content" or "-webkit-fit-content" => ContentSizing.FitContent,
        _ => null,
    };

    /// <summary>
    /// The ratio an <c>aspect-ratio</c> states, as width over height: "16 / 9", "1.5", or either after
    /// "auto". Null for "auto" alone and anything that is not a positive ratio.
    /// </summary>
    private static float? AspectRatio(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim().ToLowerInvariant();
        if (text.StartsWith("auto", StringComparison.Ordinal))
            text = text[4..].Trim();
        else if (text.EndsWith("auto", StringComparison.Ordinal))
            text = text[..^4].Trim();

        var slash = text.IndexOf('/', StringComparison.Ordinal);
        var width = Number(slash < 0 ? text : text[..slash]);
        var height = slash < 0 ? 1 : Number(text[(slash + 1)..]);
        return width is > 0 and < 1e6f && height is > 0 and < 1e6f ? width / height : null;

        static float? Number(string text) =>
            float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number) ? number : null;
    }
}
