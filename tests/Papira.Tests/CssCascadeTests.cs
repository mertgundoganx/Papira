using static Papira.Tests.CssPages;

namespace Papira.Tests;

/// <summary>
/// How the rules that match an element are weighed against each other — <c>!important</c>, cascade
/// layers, the style attribute — and what custom properties, <c>var()</c>, the keywords every property
/// takes, <c>@media</c> and <c>@supports</c> make of them. Every page here was printed by Chrome from the
/// same markup; the words a test expects in red are the words Chrome printed red.
/// </summary>
public class CssCascadeTests
{
    private static HashSet<string> RedUnder(string css, string body) =>
        Red($"<!DOCTYPE html><html><head><style>{css}</style></head><body>{body}</body></html>");

    // ---- !important and the style attribute ----

    [Fact]
    public void Important_declarations_win_over_specificity_order_and_the_style_attribute()
    {
        var red = RedUnder(
            """
            .i1 { color: #ff0000 !important } #x1 { color: #000000 }
            .i2 { color: #ff0000 ! important }
            .i3 { color: #000000 !important }
            .i4 { color: #ff0000 !important; color: #000000 }
            .i5 { color: #ff0000 } .i5 { color: #000000 !IMPORTANT }
            """,
            """
            <span class="i1" id="x1">i1</span> <span class="i2" style="color:#000000">i2</span>
            <span class="i3" style="color:#ff0000 !important">i3</span> <span class="i4">i4</span> <span class="i5">i5</span>
            """);

        Assert.Equal(["i1", "i2", "i3", "i4"], red.Order());
    }

    [Fact]
    public void A_declaration_with_a_stray_exclamation_mark_is_dropped()
    {
        // The "!ie" hack of old style sheets: a browser drops the declaration, and the one before it stands.
        var red = RedUnder(".h1 { color: #ff0000 } .h1 { color: #000000 !ie } .h2 { color: #ff0000; *color: #000000 }", "<span class='h1'>h1</span> <span class='h2'>h2</span>");

        Assert.Equal(["h1", "h2"], red.Order());
    }

    // ---- cascade layers ----

    [Fact]
    public void A_later_layer_wins_whatever_the_specificity()
    {
        var red = RedUnder(
            """
            @layer base, components;
            @layer components { .l1 { color: #ff0000 } }
            @layer base { #l1 { color: #000000 } }
            @layer x { @layer y { .l5 { color: #000000 } } .l5 { color: #ff0000 } }
            @layer m.n { .l6 { color: #000000 } } @layer m { .l6 { color: #ff0000 } }
            @layer { .l7 { color: #000000 } } @layer { .l7 { color: #ff0000 } }
            """,
            """<span class="l1" id="l1">l1</span> <span class="l5">l5</span> <span class="l6">l6</span> <span class="l7">l7</span>""");

        // A layer's own rules come after the layers inside it; two layers without a name are two layers.
        Assert.Equal(["l1", "l5", "l6", "l7"], red.Order());
    }

    [Fact]
    public void Rules_outside_every_layer_win_unless_the_layered_ones_are_important()
    {
        var red = RedUnder(
            """
            @layer a { #l2 { color: #000000 } } .l2 { color: #ff0000 }
            @layer a { .l3 { color: #ff0000 !important } } @layer b { .l3 { color: #000000 !important } }
            @layer a { .l4 { color: #ff0000 !important } } .l4 { color: #000000 !important }
            """,
            """<span class="l2" id="l2">l2</span> <span class="l3">l3</span> <span class="l4">l4</span>""");

        // Important declarations weigh the layers the other way round: the first layer wins, and any layer
        // wins over the rules in none.
        Assert.Equal(["l2", "l3", "l4"], red.Order());
    }

    // ---- custom properties ----

    [Fact]
    public void Var_reads_a_custom_property_its_fallback_or_one_inside_that()
    {
        var red = RedUnder(
            """
            :root { --c: #ff0000; --Cc: #ff0000 }
            .v1 { color: var(--c) }
            .v2 { color: var(--missing, #ff0000) }
            .v3 { color: var(--m1, var(--m2, #ff0000)) }
            .v7 { color: var(--cc) }
            .v8 { --e: var(--c); color: var(--e) }
            .v10 { color: VAR(--c) }
            .v11 { --g: ; color: var(--g) #ff0000 }
            """,
            """
            <span class="v1">v1</span> <span class="v2">v2</span> <span class="v3">v3</span> <span class="v7">v7</span>
            <span class="v8">v8</span> <span class="v10">v10</span> <span class="v11">v11</span>
            """);

        // Names of custom properties are matched with their case: --cc is not --Cc.
        Assert.Equal(["v1", "v10", "v11", "v2", "v3", "v8"], red.Order());
    }

    [Fact]
    public void Custom_properties_are_inherited_and_a_cycle_makes_them_invalid()
    {
        var red = RedUnder(
            """
            .v4p { --d: #ff0000 } .v4 { color: var(--d) }
            .v5 { --a: var(--b); --b: var(--a); color: var(--a, #ff0000) }
            .v6p { color: #ff0000 } .v6p span { color: var(--nope) }
            .v9 { --f: #ff0000 } .v9 span { --f: initial; color: var(--f, #000000) }
            .v12 { --h: #ff0000 } .v12 span { --h: inherit; color: var(--h) }
            """,
            """
            <div class="v4p"><p><span class="v4">v4</span></p></div> <span class="v5">v5</span> <div class="v6p"><span>v6</span></div>
            <div class="v9"><span>v9</span></div> <div class="v12"><span>v12</span></div>
            """);

        // A var() with nothing to stand for leaves the property unset, so v6 inherits its parent's red.
        Assert.Equal(["v12", "v4", "v5", "v6"], red.Order());
    }

    [Fact]
    public void Var_works_in_the_style_attribute_and_in_what_a_rule_puts_before_an_element()
    {
        var pdf = Render(
            """
            <style>:root { --accent: #ff0000; --label: 'Total: ' } .sum::before { content: var(--label) }</style>
            <p style="color: var(--accent)">styled</p><p class="sum">42</p>
            """);

        Assert.Contains("styled", Red(pdf));
        Assert.Contains("Total:", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_custom_property_sizes_a_box_as_well_as_it_colours_text()
    {
        var pdf = Render(
            """
            <style>:root { --gap: 30pt; --size: 20pt } .indented { margin-left: var(--gap); font-size: var(--size) }</style>
            <p>plain</p><p class="indented">indented</p>
            """);

        Assert.Equal(30, Place(pdf, "indented").X - Place(pdf, "plain").X, 0.5);
        Assert.Equal(20, Sizes(pdf)["indented"], 0.01);
    }

    [Fact]
    public void A_registered_property_starts_from_its_initial_value_and_may_not_be_inherited()
    {
        var red = RedUnder(
            """
            @property --tone { syntax: '<color>'; inherits: false; initial-value: #ff0000 }
            @property --shade { syntax: '*'; inherits: true }
            .r1 { color: var(--tone) }
            .r2 { --tone: #000000 } .r2 span { color: var(--tone) }
            .r3 { --shade: #ff0000 } .r3 span { color: var(--shade) }
            """,
            """<span class="r1">r1</span> <div class="r2"><span>r2</span></div> <div class="r3"><span>r3</span></div>""");

        // r2 does not inherit the black its parent sets: --tone is registered as not inherited.
        Assert.Equal(["r1", "r2", "r3"], red.Order());
    }

    // ---- inherit, initial, unset ----

    [Fact]
    public void The_keywords_every_property_accepts_are_answered()
    {
        var red = RedUnder(
            """
            span { color: #000000 }
            .k1 { color: #ff0000 } .k1 span { color: inherit }
            .k2 { color: #ff0000 } .k2 span { color: initial }
            .k3 { color: #ff0000 } .k3 span { color: unset }
            .k4 { color: #ff0000 } .k4 span { color: revert }
            """,
            """<div class="k1"><span>k1</span></div> <div class="k2"><span>k2</span></div> <div class="k3"><span>k3</span></div> <div class="k4"><span>k4</span></div>""");

        Assert.Equal(["k1", "k3", "k4"], red.Order());
    }

    [Fact]
    public void Inherit_copies_a_property_that_is_not_inherited_from_the_parent()
    {
        var pdf = Render(
            """
            <style>.outer { margin-left: 40pt } .inner { margin-left: inherit } .reset { margin-left: 40pt } .reset p { margin-left: initial }</style>
            <p>edge</p><div class="outer"><p class="inner">twice</p></div><div class="reset"><p>once</p></div>
            """);

        var edge = Place(pdf, "edge").X;
        Assert.Equal(80, Place(pdf, "twice").X - edge, 0.5);
        Assert.Equal(40, Place(pdf, "once").X - edge, 0.5);
    }

    [Fact]
    public void Display_initial_makes_a_block_flow_with_the_text()
    {
        var pdf = Render("<style>.flat { display: initial }</style><div class='flat'>left</div> <div class='flat'>right</div><div>below</div>");

        Assert.Equal(Place(pdf, "left").Y, Place(pdf, "right").Y, 0.1);
        Assert.True(Place(pdf, "below").Y < Place(pdf, "left").Y - 5);
    }

    // ---- @media ----

    [Fact]
    public void Media_queries_are_answered_for_a_printed_page()
    {
        var red = RedUnder(
            """
            @media print { .m1 { color: #ff0000 } }
            @media screen { .m2 { color: #ff0000 } }
            @media not screen { .m3 { color: #ff0000 } }
            @media only print and (min-width: 100px) { .m4 { color: #ff0000 } }
            @media (orientation: portrait) { .m5 { color: #ff0000 } }
            @media (min-resolution: 2dppx) { .m6 { color: #ff0000 } }
            @media print and (max-width: 100px), print and (min-width: 50em) { .m7 { color: #ff0000 } }
            @media screen, print { .m8 { color: #ff0000 } }
            @media (width >= 600px) and (width < 1000px) { .m9 { color: #ff0000 } }
            @media (400px <= width <= 500px) { .m10 { color: #ff0000 } }
            @media print and(min-width: 1px) { .m11 { color: #ff0000 } }
            @media (foo: bar) or (color) { .m14 { color: #ff0000 } }
            @media (color) and (min-width: 1px) or (color) { .m15 { color: #ff0000 } }
            @media unknowntype, (hover: hover) { .m16 { color: #ff0000 } }
            @media (prefers-color-scheme: dark) { .m17 { color: #ff0000 } }
            @media (min-width: calc(100px + 10px)) { .m18 { color: #ff0000 } }
            """,
            """
            <span class="m1">m1</span> <span class="m2">m2</span> <span class="m3">m3</span> <span class="m4">m4</span> <span class="m5">m5</span>
            <span class="m6">m6</span> <span class="m7">m7</span> <span class="m8">m8</span> <span class="m9">m9</span> <span class="m10">m10</span>
            <span class="m11">m11</span> <span class="m14">m14</span> <span class="m15">m15</span>
            <span class="m16">m16</span> <span class="m17">m17</span> <span class="m18">m18</span>
            """);

        // "and(" is a function, not the keyword, and "and" and "or" may not be mixed without brackets.
        Assert.Equal(["m1", "m14", "m16", "m18", "m3", "m4", "m5", "m6", "m8", "m9"], red.Order());
    }

    [Fact]
    public void A_query_about_the_height_of_the_page_applies_neither_way()
    {
        var red = RedUnder(
            "@media (min-height: 1px) { .h1 { color: #ff0000 } } @media not (min-height: 1px) { .h2 { color: #ff0000 } } @media (aspect-ratio: 1/1) { .h3 { color: #ff0000 } }",
            """<span class="h1">h1</span> <span class="h2">h2</span> <span class="h3">h3</span>""");

        // Chrome knows how high the page is; the markup is read before Papira does, so a rule that asks is
        // left out rather than applied on a guess, and so is one that asks the opposite.
        Assert.Empty(red);
    }

    [Fact]
    public void A_style_sheet_meant_for_a_screen_is_not_read_for_a_page()
    {
        var red = RedUnder(
            string.Empty,
            """
            <style media="print">.pm { color: #ff0000 }</style><style media="screen">.sm { color: #ff0000 }</style>
            <link rel="stylesheet" media="screen" href="data:text/css,.lm%20%7B%20color%3A%20%23ff0000%20%7D">
            <span class="pm">pm</span> <span class="sm">sm</span> <span class="lm">lm</span>
            """);

        Assert.Equal(["pm"], red.Order());
    }

    // ---- @supports ----

    [Fact]
    public void Supports_is_answered_with_what_Papira_reads()
    {
        var red = RedUnder(
            """
            @supports (display: flex) { .p1 { color: #ff0000 } }
            @supports not (display: flex) { .p2 { color: #ff0000 } }
            @supports (foo: bar) { .p3 { color: #ff0000 } }
            @supports selector(:has(a)) { .p4 { color: #ff0000 } }
            @supports (display: grid) and (gap: 1px) { .p5 { color: #ff0000 } }
            @supports (--x: y) { .p6 { color: #ff0000 } }
            @supports selector(:foo) { .p7 { color: #ff0000 } }
            @supports (display: flex) or (foo: bar) { .p8 { color: #ff0000 } }
            @supports display: flex { .p9 { color: #ff0000 } }
            @media print { @supports (color: red) { @layer q { .n1 { color: #ff0000 } } } }
            """,
            """
            <span class="p1">p1</span> <span class="p2">p2</span> <span class="p3">p3</span> <span class="p4">p4</span> <span class="p5">p5</span>
            <span class="p6">p6</span> <span class="p7">p7</span> <span class="p8">p8</span> <span class="p9">p9</span> <span class="n1">n1</span>
            """);

        Assert.Equal(["n1", "p1", "p4", "p5", "p6", "p8"], red.Order());
    }

    // ---- reading ----

    [Fact]
    public void Comments_strings_and_escapes_do_not_end_a_rule_early()
    {
        var red = RedUnder(
            """
            <!-- .c1 { color: #ff0000 } -->
            .c2 /* a comment { with a brace } */ { color: /* here too */ #ff0000 }
            .c3::before { content: "a } and a ; in a string" } .c3 { color: #ff0000 }
            .c4[data-x="}"] { color: #ff0000 }
            .c5 { color: #ff0000; .nested { color: #000000 } background: none }
            @keyframes fade { from { color: #000000 } to { color: #000000 } } .c6 { color: #ff0000 }
            @container (min-width: 1px) { .c7 { color: #ff0000 } }
            """,
            """
            <span class="c1">c1</span> <span class="c2">c2</span> <span class="c3">c3</span> <span class="c4" data-x="}">c4</span>
            <span class="c5">c5</span> <span class="c6">c6</span> <span class="c7">c7</span>
            """);

        Assert.Equal(["c1", "c2", "c3", "c4", "c5", "c6"], red.Where(word => word.StartsWith('c')).Order());
    }

    [Fact]
    public void A_bracket_left_open_swallows_what_follows_as_in_a_browser()
    {
        var red = RedUnder(
            """
            .u1 { color: #ff0000; }}} .u2 { color: #ff0000 }
            .u3 { color: #ff0000 }
            @media print, (foo { .u4 { color: #ff0000 } }
            .u5 { color: #ff0000 }
            """,
            """<span class="u1">u1</span> <span class="u2">u2</span> <span class="u3">u3</span> <span class="u4">u4</span> <span class="u5">u5</span>""");

        // The stray braces end nothing, so ".u2" is read as part of a selector that is no selector; the
        // bracket left open after "(foo" runs to the end of the sheet and takes .u4 and .u5 with it.
        Assert.Equal(["u1", "u3"], red.Order());
    }
}
