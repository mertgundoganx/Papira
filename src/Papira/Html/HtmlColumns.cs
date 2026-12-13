using System.Globalization;
using Papira.Elements;

namespace Papira.Html;

/// <summary>
/// Multi-column boxes: <c>columns</c>, <c>column-count</c> and <c>column-width</c> lay out what a box
/// holds in columns side by side, which the content fills one after the other and then on the next page.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>How many multi-column boxes stand around what is being laid out.</summary>
    private int _columnDepth;

    private static readonly string[] ColumnProperties = ["columns", "column-count", "column-width"];

    /// <summary>Whether the declarations ask for columns: a number of them or a width for them, other than <c>auto</c>.</summary>
    private static bool IsMultiColumn(Dictionary<string, string> declarations)
    {
        foreach (var property in ColumnProperties)
        {
            if (declarations.GetValueOrDefault(property) is { } value &&
                HtmlValues.SplitWords(value).Exists(word => !word.Equals("auto", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Lays out what the element holds in columns. A child that spans all of them (<c>column-span: all</c>)
    /// ends the columns above it, stands across the whole box, and starts new ones below it.
    /// </summary>
    private void Columns(IContainer container, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        var settings = ColumnSettings(declarations, style);
        var spans = node.Tag is "table" or "ul" or "ol" or "img" or "svg" or "hr" or "pre"
            ? null
            : node.Children.FindAll(child => !child.IsText && IsBlock(child) && StyleOf(child).GetValueOrDefault("column-span")?.Trim() == "all");

        if (spans is not { Count: > 0 })
        {
            IContainer inner = Set(container, settings).Content;
            _columnDepth++;
            var area = OpenArea(ref inner);
            try
            {
                Inside(inner, node, style, box, declarations);
            }
            finally
            {
                CloseArea(area);
                _columnDepth--;
            }

            return;
        }

        container.Column(column =>
        {
            var set = new HtmlNode { Tag = "div" };
            foreach (var child in node.Children)
            {
                if (!spans.Contains(child))
                {
                    set.Children.Add(child);
                    continue;
                }

                Flush(set);
                set = new HtmlNode { Tag = "div" };

                // A box across all the columns is laid out as a block of its own, between the columns
                // above it and those below; no margin collapses across it.
                Settle(Block(column, child, style, default));
            }

            Flush(set);

            // The children between two boxes across the columns stand in a set of columns of their own. They
            // are gathered under a stand-in for the element, which leaves them where they are in the document.
            void Flush(HtmlNode children)
            {
                if (!children.Children.Exists(child => !child.IsText || !child.Text.AsSpan().Trim().IsEmpty))
                    return;

                IContainer inner = Set(column.Item(), settings).Content;
                _columnDepth++;
                var area = OpenArea(ref inner);
                    try
                {
                    Blocks(inner, children, style);
                }
                finally
                {
                    CloseArea(area);
                    _columnDepth--;
                }
            }
        });
    }

    private static MultiColumnElement Set(IContainer container, MultiColumnElement settings) =>
        container.Assign(new MultiColumnElement
        {
            Count = settings.Count,
            Width = settings.Width,
            Gap = settings.Gap,
            Balance = settings.Balance,
            Rule = settings.Rule,
            RightToLeft = settings.RightToLeft,
        });

    /// <summary>How many columns the declarations ask for, how wide, how far apart, and what is drawn between them.</summary>
    private static MultiColumnElement ColumnSettings(Dictionary<string, string> declarations, HtmlStyle style)
    {
        var size = style.FontSize;
        int? count = null;
        float? width = null;

        if (declarations.GetValueOrDefault("columns") is { } shorthand)
        {
            foreach (var word in HtmlValues.SplitWords(shorthand))
            {
                if (Count(word) is { } number)
                    count = number;
                else if (Width(word) is { } length)
                    width = length;
            }
        }

        if (declarations.GetValueOrDefault("column-count") is { } countText)
            count = Count(countText) ?? count;

        if (declarations.GetValueOrDefault("column-width") is { } widthText)
            width = Width(widthText) ?? width;

        // The space between columns is the size of the text unless told otherwise, which is what "normal" is.
        var gap = declarations.GetValueOrDefault("column-gap") is { } gapText && HtmlValues.Length(gapText, size) is { } stated && stated >= 0 && float.IsFinite(stated)
            ? stated
            : size;

        return new MultiColumnElement
        {
            Count = count,
            Width = width,
            Gap = gap,
            Balance = declarations.GetValueOrDefault("column-fill")?.Trim().ToLowerInvariant() != "auto",
            Rule = HtmlPaint.ColumnRule(declarations, size, style.Color ?? Colors.Black),
            RightToLeft = style.RightToLeft,
        };

        static int? Count(string word) =>
            int.TryParse(word.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number > 0
                ? Math.Min(number, MultiColumnElement.MaxColumns)
                : null;

        float? Width(string word) =>
            word.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase) || HtmlValues.Length(word, size) is not { } length || !(length > 0) || !float.IsFinite(length)
                ? null
                : length;
    }
}
