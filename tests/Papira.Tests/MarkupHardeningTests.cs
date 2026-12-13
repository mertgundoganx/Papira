using System.Diagnostics;
using System.Text;
using Papira.Html;
using Papira.Infrastructure;
using Papira.Svg;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Markup that is built to make the parsers and the layout spend their time or their stack without end.
/// Each of these used to take seconds to minutes, run out of memory, or overflow the stack, which no
/// handler can catch; they must now finish quickly and draw what an honest document would.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class MarkupHardeningTests
{
    /// <summary>
    /// Generous enough for a slow build machine, yet far below what the exponential or quadratic paths
    /// these tests guard against would take.
    /// </summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static void Quickly(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    private static string DrawSvg(string body) =>
        Inspect(Generate(c => c.Width(100).Height(100).Svg(SvgImage.FromString(
            $@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"" viewBox=""0 0 100 100"">{body}</svg>"))))
        .PageContents()[0];

    private static PdfInspector Html(string html) => Inspect(Generate(c => c.Html(html)));

    private static Dictionary<string, string> Styles(StyleSheet sheet, params StyleTarget[] path)
    {
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        sheet.Apply(path, declarations);
        return declarations;
    }

    private static StyleTarget Target(string tag, params string[] classes) => new(tag, null, classes);

    // ---- SVG references ----

    [Fact]
    public void A_pattern_that_paints_with_itself_ends_instead_of_overflowing_the_stack()
    {
        // This used to recurse until the process died; finishing at all is the proof.
        var page = DrawSvg(@"
            <defs><pattern id=""p"" width=""10"" height=""10"" patternUnits=""userSpaceOnUse"">
              <rect width=""5"" height=""5"" fill=""url(#p)""/></pattern></defs>
            <rect width=""50"" height=""50"" fill=""url(#p)""/>");

        Assert.NotNull(page);
    }

    [Fact]
    public void Patterns_that_paint_with_each_other_end_instead_of_overflowing_the_stack()
    {
        var page = DrawSvg(@"
            <defs>
              <pattern id=""a"" width=""10"" height=""10"" patternUnits=""userSpaceOnUse""><rect width=""5"" height=""5"" fill=""url(#b)"" stroke=""url(#a)""/></pattern>
              <pattern id=""b"" width=""10"" height=""10"" patternUnits=""userSpaceOnUse"" href=""#a""><circle r=""3"" fill=""url(#a)""/></pattern>
            </defs>
            <rect width=""50"" height=""50"" fill=""url(#a)""/>
            <text x=""0"" y=""90"" fill=""url(#b)"">x<tspan fill=""url(#a)"">y</tspan></text>");

        Assert.NotNull(page);
    }

    [Fact]
    public void A_pattern_may_still_be_painted_with_another_pattern()
    {
        var pdf = Inspect(Generate(c => c.Width(200).Svg(SvgImage.FromString(
            @"<svg viewBox=""0 0 100 100"">
                <defs>
                  <pattern id=""inner"" width=""4"" height=""4"" patternUnits=""userSpaceOnUse""><rect width=""2"" height=""2"" fill=""#0000ff""/></pattern>
                  <pattern id=""outer"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse""><rect width=""10"" height=""10"" fill=""url(#inner)""/></pattern>
                </defs>
                <rect width=""100"" height=""100"" fill=""url(#outer)""/>
              </svg>"))));

        // One tiling pattern for each of the two, the inner one drawn inside the tile of the outer one.
        Assert.Contains("/XStep 20", pdf.Raw);
        Assert.Contains("/XStep 4", pdf.Raw);
        Assert.Contains(pdf.Streams(), stream => stream.Contains("0 0 1 rg", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mask_whose_content_is_masked_by_itself_ends()
    {
        var page = DrawSvg(@"
            <defs><mask id=""m""><rect width=""50"" height=""50"" fill=""white"" mask=""url(#m)""/><g mask=""url(#m)""><x mask=""url(#m)""/></g></mask></defs>
            <rect width=""100"" height=""100"" fill=""#ff0000"" mask=""url(#m)""/>");

        Assert.NotNull(page);
    }

    [Fact]
    public void A_use_that_leads_back_to_its_own_ancestor_draws_nothing_more()
    {
        var document = SvgImage.FromString(
            @"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 100 100"">
                <g id=""a""><rect width=""5"" height=""5"" fill=""#ff0000""/><use href=""#a""/><use href=""#a"" x=""10""/></g>
              </svg>").Document;

        // The group is drawn once, as itself; the uses inside it would draw it inside itself again, as
        // they did eight levels deep before, and a browser turns such a reference down as well.
        Assert.Equal(1, CountShapes(document.Root));
    }

    private static int CountShapes(SvgNode node) => node switch
    {
        SvgShapeNode => 1,
        SvgGroupNode group => group.Children.Sum(CountShapes),
        _ => 0,
    };

    [Fact]
    public void Use_cannot_multiply_elements_that_draw_nothing_without_bound()
    {
        // A group of a hundred thousand elements that draw nothing, drawn fifty thousand times over: none
        // of them is a shape, so only a bound on the work itself stops this.
        var markup = new StringBuilder(@"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 100 100""><defs><g id=""a"">");
        for (var i = 0; i < 100_000; i++)
            markup.Append("<x/>");

        markup.Append("</g></defs>");
        for (var i = 0; i < 50_000; i++)
            markup.Append(@"<use href=""#a""/>");

        markup.Append(@"<rect width=""10"" height=""10"" fill=""#ff0000""/></svg>");

        Quickly(() => SvgImage.FromString(markup.ToString()));
    }

    [Fact]
    public void Use_of_a_styled_group_matches_its_rules_once()
    {
        // With a style sheet, every element is matched against every rule; an element drawn through
        // thousands of uses must not be matched again each time.
        var markup = new StringBuilder(@"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 100 100""><style>");
        for (var i = 0; i < 4000; i++)
            markup.Append(".c").Append(i).Append(" g x { fill: red }\n");

        markup.Append(@"</style><defs><g id=""a"">");
        for (var i = 0; i < 1000; i++)
            markup.Append(@"<x class=""y""/>");

        markup.Append("</g></defs>");
        for (var i = 0; i < 1000; i++)
            markup.Append(@"<use href=""#a""/>");

        markup.Append("</svg>");

        Quickly(() => SvgImage.FromString(markup.ToString()));
    }

    // ---- CSS ----

    [Fact]
    public void A_selector_that_fails_deep_in_a_deep_document_is_not_backtracked_exponentially()
    {
        var html = new StringBuilder("<style>.nomatch * * * * * * * { color: red }</style>");
        for (var i = 0; i < 60; i++)
            html.Append("<div>");

        html.Append("deep");
        for (var i = 0; i < 60; i++)
            html.Append("</div>");

        Quickly(() => Assert.Contains("deep", Html(html.ToString()).ExtractText(), StringComparison.Ordinal));
    }

    [Fact]
    public void Descendant_and_child_combinators_still_match_as_before()
    {
        var sheet = new StyleSheet();
        sheet.Add("""
            .a * .b span { color: red }
            .a > .b span { margin: 1px }
            .a .x > span { padding: 2px }
            .z * * span { border: 0 }
            """);

        var path = new[] { Target("body"), Target("div", "a"), Target("div"), Target("p", "b"), Target("em"), Target("span") };
        var styles = Styles(sheet, path);

        Assert.Equal("red", styles["color"]);
        Assert.False(styles.ContainsKey("margin")); // .b is not a child of .a
        Assert.False(styles.ContainsKey("padding"));
        Assert.False(styles.ContainsKey("border"));

        var direct = Styles(sheet, Target("div", "a"), Target("p", "b", "x"), Target("span"));
        Assert.Equal("1px", direct["margin"]);
        Assert.Equal("2px", direct["padding"]);
        Assert.False(direct.ContainsKey("color")); // nothing stands between .a and .b
    }

    [Fact]
    public void A_list_of_selectors_cannot_slip_past_the_limit_on_rules()
    {
        var css = string.Join(",", Enumerable.Repeat("p", 400_000)) + " { color: red }";

        Quickly(() =>
        {
            var sheet = new StyleSheet();
            sheet.Add(css);
            for (var i = 0; i < 1000; i++)
                Assert.Equal("red", Styles(sheet, Target("p"))["color"]);
        });
    }

    [Fact]
    public void Rules_still_apply_by_specificity_then_order_when_added_later()
    {
        var sheet = new StyleSheet();
        sheet.Add("p.x { color: red } p { color: blue; margin: 1px }");
        Assert.Equal("red", Styles(sheet, Target("p", "x"))["color"]);

        // A second sheet added after the first has been used must take its place among the rules.
        sheet.Add("p { margin: 2px } .x.x { color: green }");
        var styles = Styles(sheet, Target("p", "x"));
        Assert.Equal("green", styles["color"]);
        Assert.Equal("2px", styles["margin"]);
    }

    [Fact]
    public void An_at_sign_inside_a_selector_does_not_make_it_an_at_rule()
    {
        var sheet = new StyleSheet();
        sheet.Add("""a[href*="x@y"], p { color: red } @import url(x.css); em { color: blue } @media screen { em { color: green } }""");

        Assert.Equal("red", Styles(sheet, Target("p"))["color"]);
        Assert.Equal("blue", Styles(sheet, Target("em"))["color"]);
    }

    // ---- HTML ----

    [Fact]
    public void Repeat_inside_repeat_does_not_multiply_the_columns_of_a_grid()
    {
        var nested = "repeat(64, repeat(64, repeat(64, repeat(64, repeat(64, 1fr)))))";
        var deep = string.Concat(Enumerable.Repeat("repeat(1, ", 20_000)) + "1fr" + new string(')', 20_000);

        foreach (var template in (string[])[nested, deep])
        {
            // The columns may be too narrow for a word, which then breaks between its letters.
            Quickly(() => Assert.Contains("bir", Grid(template), StringComparison.Ordinal));
        }

        // Six hundred and forty thousand columns asked for are cut to a thousand. A share of what is left
        // is never narrower than what its items need, as in a browser, so the words still fit and the grid
        // hangs over the edge of the page instead.
        var wide = "repeat(64, " + string.Join(" ", Enumerable.Repeat("1fr", 10_000)) + ")";
        Quickly(() => Assert.Contains("bir", Grid(wide), StringComparison.Ordinal));

        static string Grid(string template) =>
            Html($"<div style=\"display: grid; grid-template-columns: {template}\"><div>bir</div><div>iki</div></div>")
                .ExtractText()
                .Replace("\n", string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Many_ampersands_without_a_semicolon_are_decoded_in_linear_time()
    {
        var text = new string('&', 1_600_000);

        Quickly(() => Assert.Equal(text, HtmlParser.Decode(text)));
    }

    [Fact]
    public void Character_references_decode_as_before()
    {
        Assert.Equal("a & b < c \U0010FFFF A", HtmlParser.Decode("a &amp; b &lt; c &#x10FFFF; &#0000000065;"));
        Assert.Equal("&#00000000065;", HtmlParser.Decode("&#00000000065;"));
        Assert.Equal("&nope; & &", HtmlParser.Decode("&nope; & &"));
        Assert.Equal("x&", HtmlParser.Decode("x&"));
    }

    [Fact]
    public void A_style_element_ends_only_at_its_own_close_tag()
    {
        var root = HtmlParser.Parse("<style>p { color: red }</styled></style><p>bir</p>");

        Assert.Equal(["style", "p"], root.Children.Select(child => child.Tag));
        Assert.Equal("p { color: red }</styled>", root.Children[0].Children[0].Text);

        // A close tag with nothing after it, or with spaces inside it, still ends the element.
        Assert.Equal("a", HtmlParser.Parse("<style>a</style").Children[0].Children[0].Text);
        Assert.Equal(["style", "p"], HtmlParser.Parse("<style>a</style ><p>b</p>").Children.Select(child => child.Tag));
    }
}
