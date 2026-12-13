using System.Diagnostics;
using System.Text;
using Papira.Html;
using Papira.Infrastructure;
using static Papira.Tests.CssPages;

namespace Papira.Tests;

/// <summary>
/// Style sheets written to make the reader of CSS spend its time, its memory or its stack: selectors
/// that branch at every combinator, pseudo classes nested inside each other, custom properties that
/// double at every step, imports that import themselves, brackets that never close. Each must finish
/// quickly, and what can be read of an honest sheet must still apply.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class CssHardeningTests
{
    /// <summary>Generous for a slow build machine, yet far below what the paths these tests guard against would take.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static void Quickly(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>A chain of <paramref name="depth"/> elements, each holding the next, with a span at the bottom.</summary>
    private static string Deep(int depth, string tag = "div") =>
        string.Concat(Enumerable.Repeat($"<{tag}>", depth)) + "<span>bottom</span>" + string.Concat(Enumerable.Repeat($"</{tag}>", depth));

    // ---- selectors ----

    [Fact]
    public void Many_descendant_combinators_over_a_deep_document_do_not_branch_without_end()
    {
        var failing = ".none " + string.Join(" ", Enumerable.Repeat("*", 30)) + " span { color: #ff0000 }";
        var matching = string.Join(" ", Enumerable.Repeat("div", 30)) + " span { color: #ff0000 }";

        Quickly(() => Assert.Empty(Red($"<style>{failing}</style>{Deep(60)}")));
        Quickly(() => Assert.Contains("bottom", Red($"<style>{matching}</style>{Deep(60)}")));
    }

    [Fact]
    public void Many_sibling_combinators_over_many_siblings_do_not_branch_without_end()
    {
        var siblings = string.Concat(Enumerable.Repeat("<i>x</i>", 2000)) + "<span>last</span>";
        var failing = ".none ~ " + string.Join(" ~ ", Enumerable.Repeat("*", 30)) + " ~ span { color: #ff0000 }";
        var mixed = string.Join(" ", Enumerable.Repeat("* ~ *", 15)) + " span { color: #ff0000 }";

        Quickly(() => Assert.Empty(Red($"<style>{failing}</style><div>{siblings}</div>")));
        Quickly(() => Red($"<style>{mixed}</style>" + Deep(30, "section").Replace("<span>", siblings + "<span>", StringComparison.Ordinal)));
    }

    [Fact]
    public void Pseudo_classes_nested_without_end_are_not_read_past_a_limit()
    {
        var deep = string.Concat(Enumerable.Repeat(":is(", 100_000)) + ".a" + new string(')', 100_000);
        var allowed = string.Concat(Enumerable.Repeat(":is(", 8)) + "span" + new string(')', 8);

        Quickly(() => Assert.Empty(Red($"<style>{deep} {{ color: #ff0000 }}</style><span class='a'>a1</span>")));
        Quickly(() => Assert.Contains("a2", Red($"<style>{allowed} {{ color: #ff0000 }}</style><span class='a'>a2</span>")));
    }

    [Fact]
    public void Pseudo_classes_with_combinators_nested_inside_each_other_stay_fast()
    {
        // Each level looks up the whole chain of ancestors; without remembering what it found, every level
        // would multiply the work of the one inside it.
        var selector = "span";
        for (var i = 0; i < 7; i++)
            selector = $":is(div {selector}, :not(.x) {selector})";

        Quickly(() => Assert.Contains("bottom", Red($"<style>{selector} {{ color: #ff0000 }}</style>{Deep(60)}")));
    }

    [Fact]
    public void Has_over_a_large_document_is_bounded()
    {
        var rows = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<tr><td><span>c{i}</span></td></tr>"));
        var css = "*:has(* * * em) { color: #ff0000 } tr:has(> td > span) td { color: #ff0000 } div:has(*:has(*)) { color: #000000 }";

        Quickly(() => Assert.Contains("c0", Red($"<style>{css}</style><table>{rows}</table>")));
    }

    [Fact]
    public void Lists_of_selectors_and_selectors_of_any_length_are_cut_short()
    {
        var wideIs = ":is(" + string.Join(",", Enumerable.Repeat(".x", 200_000)) + ", span)";
        var longCompound = "span" + string.Concat(Enumerable.Repeat(".a", 200_000));
        var manyRules = string.Concat(Enumerable.Range(0, 50_000).Select(i => $".r{i} {{ color: #000000 }}"));

        Quickly(() => Assert.Empty(Red($"<style>{wideIs} {{ color: #ff0000 }}</style><span>w1</span>")));
        Quickly(() => Assert.Empty(Red($"<style>{longCompound} {{ color: #ff0000 }}</style><span class='a'>w2</span>")));
        Quickly(() => Assert.Contains("w3", Red($"<style>span {{ color: #ff0000 }} {manyRules}</style><span>w3</span>")));
    }

    // ---- values ----

    [Fact]
    public void Custom_properties_that_double_at_every_step_are_cut_off()
    {
        var css = new StringBuilder(":root { --p0: lol; ");
        for (var i = 1; i <= 40; i++)
            css.Append(System.Globalization.CultureInfo.InvariantCulture, $"--p{i}: var(--p{i - 1}) var(--p{i - 1}); ");

        css.Append("} span { color: #ff0000 } .bomb { color: var(--p40, #000000); margin: var(--p40) }");

        // The value would be a trillion characters long; it is invalid instead, and the fallback stands.
        Quickly(() => Assert.Equal(["safe"], Red($"<style>{css}</style><span class='bomb'>bomb</span> <span>safe</span>").Order()));
    }

    [Fact]
    public void Custom_properties_set_on_every_element_cannot_grow_the_work_without_end()
    {
        var css = new StringBuilder("* { --a0: " + new string('x', 1000) + "; ");
        for (var i = 1; i <= 12; i++)
            css.Append(System.Globalization.CultureInfo.InvariantCulture, $"--a{i}: var(--a{i - 1}) var(--a{i - 1}); ");

        css.Append("} p { color: var(--missing, #ff0000) }");
        var body = string.Concat(Enumerable.Repeat("<p>row</p>", 2000));

        Quickly(() => Assert.Contains("row", Red($"<style>{css}</style>{body}")));
    }

    // ---- at-rules and syntax ----

    [Fact]
    public void Brackets_nested_without_end_in_a_condition_do_not_overflow_the_stack()
    {
        var media = "@media " + new string('(', 200_000) + "color" + new string(')', 200_000) + " { span { color: #ff0000 } }";
        var supports = "@supports " + new string('(', 200_000) + "display: flex" + new string(')', 200_000) + " { span { color: #ff0000 } }";
        var blocks = string.Concat(Enumerable.Repeat("@media print { ", 50_000)) + "span { color: #ff0000 }" + new string('}', 50_000);

        Quickly(() => Red($"<style>{media}</style><span>m1</span>"));
        Quickly(() => Red($"<style>{supports}</style><span>s1</span>"));
        Quickly(() => Red($"<style>{blocks}</style><span>b1</span>"));
    }

    [Fact]
    public void Brackets_strings_and_comments_left_open_end_the_sheet_quietly()
    {
        foreach (var css in (string[])[
            "span { color: #ff0000", "span { content: \"open", "span /* open", "span[data-x { color: red }", "@media (", "@import url(",
            "span { color: var(--x", "\\", "span\\", ".a\\31", "@page { @top-left {", "@font-face { src: url(", "}}}}{{{{", "<!--", "@layer a.b.c.",
            ".\\0 { color: red }", ".\\110000 { color: red }", ".\\D800 { color: red }", ":nth-child(99999999999n+1) { color: red }"])
        {
            Quickly(() => Red($"<style>{css}</style><span>open</span>"));
        }
    }

    [Fact]
    public void Garbage_never_throws_from_the_reader_of_style_sheets()
    {
        var random = new Random(1234);
        const string Pieces = "{}()[];:,.#*>+~@!\"'\\/ -_%=|^$ainotsx01\n";
        var document = HtmlParser.Parse("<div id='a' class='b c' lang='en'><p data-x='1'>t</p><span></span><ul><li>x</li><li>y</li></ul></div>");
        var elements = new List<HtmlNode>();
        Collect(document);

        Quickly(() =>
        {
            for (var i = 0; i < 2000; i++)
            {
                var text = new char[random.Next(1, 200)];
                for (var j = 0; j < text.Length; j++)
                    text[j] = Pieces[random.Next(Pieces.Length)];

                var sheet = new StyleSheet { SupportsProperty = _ => true };
                sheet.Add(new string(text));
                foreach (var element in elements)
                {
                    sheet.Apply(element, new Dictionary<string, string>(StringComparer.Ordinal));
                    sheet.Apply(element, new Dictionary<string, string>(StringComparer.Ordinal), "before");
                }

                _ = StyleSheet.ParseDeclarations(new string(text));
            }
        });

        void Collect(HtmlNode node)
        {
            if (!node.IsText)
                elements.Add(node);

            foreach (var child in node.Children)
                Collect(child);
        }
    }

    [Fact]
    public void Imports_that_branch_at_every_level_are_bounded()
    {
        var reads = 0;
        var sheet = new StyleSheet
        {
            // Every sheet imports two more; read to the end, that would be two to the sixteenth.
            Loader = (string href, string? from, out string? location) =>
            {
                reads++;
                location = href;
                var level = int.Parse(href.Split('-')[0], System.Globalization.CultureInfo.InvariantCulture);
                return $"@import '{level + 1}-a.css'; @import '{level + 1}-b.css'; .l{level} {{ color: red }}";
            },
        };

        Quickly(() => sheet.Add("@import '0-a.css';"));
        Assert.True(reads <= 512, $"{reads} sheets were read");
    }

    [Fact]
    public void A_chain_of_imports_is_followed_sixteen_levels_deep()
    {
        var sheet = new StyleSheet
        {
            Loader = (string href, string? from, out string? location) =>
            {
                location = href;
                var level = int.Parse(href, System.Globalization.CultureInfo.InvariantCulture);
                return $"@import '{level + 1}'; .l{level} {{ color: red }}";
            },
        };
        sheet.Add("@import '1';");

        var styled = new HashSet<int>();
        for (var level = 1; level < 30; level++)
        {
            var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
            sheet.Apply(new StyleTarget("p", null, [$"l{level}"]), declarations);
            if (declarations.ContainsKey("color"))
                styled.Add(level);
        }

        Assert.Equal(Enumerable.Range(1, 16), styled.Order());
    }

    [Fact]
    public void Layers_named_without_end_are_not_kept_without_end()
    {
        var names = string.Join(", ", Enumerable.Range(0, 200_000).Select(i => $"l{i}"));

        Quickly(() => Assert.Contains("kept", Red($"<style>@layer {names}; span {{ color: #ff0000 }} @layer l5 {{ span {{ color: #000000 }} }}</style><span>kept</span>")));
    }
}
