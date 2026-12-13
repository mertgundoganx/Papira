using static Papira.Tests.CssPages;

namespace Papira.Tests;

/// <summary>
/// The selectors print templates and CSS frameworks are written with: attribute selectors, the sibling
/// combinators, the structural and logical pseudo classes, escapes in names. Every page here was printed
/// by Chrome from the same markup; the words a test expects in red are the words Chrome printed red.
/// </summary>
public class CssSelectorTests
{
    /// <summary>Lays out <paramref name="body"/> under <paramref name="css"/> and returns the words drawn red.</summary>
    private static HashSet<string> RedUnder(string css, string body) =>
        Red($"<!DOCTYPE html><html><head><style>{css}</style></head><body>{body}</body></html>");

    // ---- attribute selectors ----

    [Fact]
    public void Each_attribute_operator_matches_as_it_does_in_a_browser()
    {
        var red = RedUnder(
            """
            [data-a] .w1 { color: #ff0000 }
            span[data-b="v"] { color: #ff0000 }
            span[data-c~="two"] { color: #ff0000 }
            span[lang|="fr"] { color: #ff0000 }
            span[data-d^="pre"] { color: #ff0000 }
            span[data-e$="fix"] { color: #ff0000 }
            span[data-f*="mid"] { color: #ff0000 }
            """,
            """
            <div data-a><span class="w1">w1</span></div>
            <span data-b="v">b1</span> <span data-b="vv">b2</span>
            <span data-c="one two three">c1</span> <span data-c="onetwo">c2</span>
            <span lang="fr-CA">l1</span> <span lang="fr">l2</span> <span lang="french">l3</span>
            <span data-d="prefix">d1</span> <span data-d="xpre">d2</span>
            <span data-e="suffix">e1</span> <span data-e="fixx">e2</span>
            <span data-f="amidb">f1</span> <span data-f="ami">f2</span>
            """);

        Assert.Equal(["b1", "c1", "d1", "e1", "f1", "l1", "l2", "w1"], red.Order());
    }

    [Fact]
    public void Attribute_values_may_be_quoted_or_bare_and_matched_regardless_of_case()
    {
        var red = RedUnder(
            """
            span[data-g="ABC" i] { color: #ff0000 }
            span[data-i='q u'] { color: #ff0000 }
            span[data-x=bare] { color: #ff0000 }
            span[DATA-J] { color: #ff0000 }
            span[data-k=""] { color: #ff0000 }
            span[data-l^=""] { color: #ff0000 }
            input[type="TEXT"] + span { color: #ff0000 }
            """,
            """
            <span data-g="abc">g1</span> <span data-i="q u">i1</span> <span data-x="bare">x1</span> <span data-j>j1</span>
            <span data-k="">k1</span> <span data-l="x">l1</span> <input type="text"><span>t1</span>
            """);

        // An empty value for ^=, $= and *= matches nothing, as CSS says; [type] values ignore case in HTML.
        Assert.Equal(["g1", "i1", "j1", "k1", "t1", "x1"], red.Order());
    }

    [Fact]
    public void A_flag_Chrome_does_not_know_drops_the_rule()
    {
        var red = RedUnder("""span[data-h="ABC" s], .other { color: #ff0000 }""", """<span data-h="ABC">h1</span> <span class="other">o1</span>""");

        Assert.Empty(red);
    }

    [Fact]
    public void Attribute_selectors_weigh_as_much_as_a_class()
    {
        var red = RedUnder(
            "span[data-a] { color: #ff0000 } span.b { color: #000000 } span[data-c][data-c] { color: #ff0000 } span.c { color: #000000 }",
            """<span data-a class="b">a1</span> <span data-c class="c">c1</span>""");

        // [data-a] and .b weigh the same, so the later rule wins; two attribute tests outweigh one class.
        Assert.Equal(["c1"], red.Order());
    }

    // ---- combinators ----

    [Fact]
    public void The_adjacent_sibling_combinator_matches_only_the_next_element()
    {
        var red = RedUnder(
            ".h2 + .t1 { color: #ff0000 } .h4 + .t3 { color: #ff0000 }",
            """<p class="h2">h2</p><p class="t1">t1a</p><p class="t1">t1b</p><p class="h4">h4</p><!-- note --> text <p class="t3">t3a</p>""");

        // Text and comments between two elements do not keep them from being next to each other.
        Assert.Equal(["t1a", "t3a"], red.Order());
    }

    [Fact]
    public void The_general_sibling_combinator_matches_every_later_sibling()
    {
        var red = RedUnder(
            ".h3 ~ .t2 { color: #ff0000 } .list li:first-child + li ~ li { color: #ff0000 }",
            """
            <div><p class="t2">t2x</p><p class="h3">h3</p><p>no</p><p class="t2">t2a</p><p class="t2">t2b</p></div>
            <ul class="list"><li>li1</li><li>li2</li><li>li3</li><li>li4</li></ul>
            """);

        Assert.Equal(["li3", "li4", "t2a", "t2b"], red.Order());
    }

    [Fact]
    public void Sibling_and_descendant_combinators_combine_in_one_selector()
    {
        var red = RedUnder(
            "h2 + div p { color: #ff0000 } .a > .b ~ .c > span { color: #ff0000 }",
            """
            <h2>head</h2><div><section><p>p1</p></section></div><div><p>p2</p></div>
            <div class="a"><div class="b"></div><div></div><div class="c"><span>s1</span><em><span>s2</span></em></div></div>
            """);

        Assert.Equal(["p1", "s1"], red.Order());
    }

    // ---- structural pseudo classes ----

    [Fact]
    public void Nth_child_reads_every_form_of_its_formula()
    {
        var red = RedUnder(
            """
            .s1 li:nth-child(2n+1) { color: #ff0000 }
            .s2 li:nth-last-child(2) { color: #ff0000 }
            .s8 li:nth-child(-n+2) { color: #ff0000 }
            .s9 li:nth-child(n+4) { color: #ff0000 }
            .s10 li:nth-child( 3 ) { color: #ff0000 }
            .s11 li:nth-child(odd of .k) { color: #ff0000 }
            .s12 li:nth-last-child(1 of .k) { color: #ff0000 }
            .s13 li:nth-child(2n - 1):not(:first-child) { color: #ff0000 }
            """,
            """
            <ul class="s1"><li>n1</li><li>n2</li><li>n3</li><li>n4</li><li>n5</li></ul>
            <ul class="s2"><li>m1</li><li>m2</li><li>m3</li></ul>
            <ul class="s8"><li>y1</li><li>y2</li><li>y3</li></ul>
            <ul class="s9"><li>r1</li><li>r2</li><li>r3</li><li>r4</li><li>r5</li></ul>
            <ul class="s10"><li>p1</li><li>p2</li><li>p3</li></ul>
            <ul class="s11"><li class="k">k1a</li><li>k1b</li><li class="k">k1c</li><li class="k">k1d</li></ul>
            <ul class="s12"><li class="k">k2a</li><li class="k">k2b</li><li>k2c</li></ul>
            <ul class="s13"><li>q1</li><li>q2</li><li>q3</li></ul>
            """);

        Assert.Equal(
            ["k1a", "k1d", "k2b", "m2", "n1", "n3", "n5", "p3", "q3", "r4", "r5", "y1", "y2"],
            red.Order());
    }

    [Fact]
    public void The_of_type_pseudo_classes_count_only_elements_of_the_same_name()
    {
        var red = RedUnder(
            """
            .s3 span:first-of-type, .s3 span:last-of-type { color: #ff0000 }
            .s4 abbr:only-of-type { color: #ff0000 }
            .s6 li:nth-of-type(even) { color: #ff0000 }
            .s7 time:nth-last-of-type(1) { color: #ff0000 }
            """,
            """
            <div class="s3"><abbr>x</abbr> <span>o1</span> <abbr>x</abbr> <span>o2</span> <span>o3</span> <abbr>x</abbr></div>
            <div class="s4"><abbr>q1</abbr> <time>x</time></div><div class="s4"><abbr>q2</abbr> <abbr>q3</abbr></div>
            <ul class="s6"><li>v1</li><li>v2</li><li>v3</li><li>v4</li></ul>
            <div class="s7"><time>u1</time> <abbr>x</abbr> <time>u2</time> <abbr>x</abbr></div>
            """);

        Assert.Equal(["o1", "o3", "q1", "u2", "v2", "v4"], red.Order());
    }

    [Fact]
    public void Only_child_empty_and_root_ask_about_the_element_itself()
    {
        var red = RedUnder(
            """
            .s5 abbr:only-child { color: #ff0000 }
            .s13 span:empty + span { color: #ff0000 }
            :root .rt { color: #ff0000 }
            html:root > body > .rt2 { color: #ff0000 }
            """,
            """
            <div class="s5"><abbr>z1</abbr></div><div class="s5"><abbr>z2</abbr> <time>x</time></div>
            <div class="s13"><span></span><span>e1</span> <span> </span><span>e2</span> <span><!-- only a comment --></span><span>e3</span></div>
            <p class="rt">rt1</p><p class="rt2">rt2</p>
            """);

        // A space is something; a comment is not.
        Assert.Equal(["e1", "e3", "rt1", "rt2", "z1"], red.Order());
    }

    [Fact]
    public void A_fragment_without_its_own_html_element_still_has_a_root()
    {
        var red = Red("<style>:root { --accent: #ff0000 } html .a { color: var(--accent) }</style><p class='a'>alpha</p><p>beta</p>");

        Assert.Equal(["alpha"], red.Order());
    }

    [Fact]
    public void Lang_matches_the_language_an_element_inherits()
    {
        var red = RedUnder(
            ".s14 :lang(en) .lg1 { color: #ff0000 } .s14 :lang(de) .lg2 { color: #ff0000 } .lg3:lang(en-gb) { color: #ff0000 }",
            """<div class="s14"><div lang="en-GB"><span class="lg1">lg1</span><span class="lg2">lg2</span><span class="lg3">lg3</span></div></div>""");

        Assert.Equal(["lg1", "lg3"], red.Order());
    }

    // ---- logical pseudo classes ----

    [Fact]
    public void Not_is_and_where_take_lists_of_selectors()
    {
        var red = RedUnder(
            """
            .s15 span:not(.a, .b) { color: #ff0000 }
            .s16 :is(.a, .b) { color: #ff0000 }
            .s17 :where(.a) { color: #ff0000 }
            .s17 .a { color: #000000 }
            .s21 :is(div .deep) { color: #ff0000 }
            """,
            """
            <div class="s15"><span class="a">nt1</span> <span class="b">nt2</span> <span class="c">nt3</span></div>
            <div class="s16"><span class="a">is1</span> <span class="c">is2</span></div>
            <div class="s17"><span class="a">wh1</span></div>
            <div class="s21"><div><span class="deep">dp1</span></div></div><span class="deep">dp2</span>
            """);

        Assert.Equal(["dp1", "is1", "nt3"], red.Order());
    }

    [Fact]
    public void Is_weighs_as_its_heaviest_argument_and_where_weighs_nothing()
    {
        var red = RedUnder(
            """
            .s25 :where(#id1) { color: #ff0000 }
            .s25 span { color: #000000 }
            .s26 :is(#id2, span) { color: #ff0000 }
            .s26 span.cls { color: #000000 }
            .s27 span:nth-child(1 of #id3) { color: #ff0000 }
            .s27 span.cls.cls2 { color: #000000 }
            """,
            """
            <div class="s25"><span id="id1">sp1</span></div>
            <div class="s26"><span id="id2" class="cls">sp2</span></div>
            <div class="s27"><span id="id3" class="cls cls2">sp3</span></div>
            """);

        Assert.Equal(["sp2", "sp3"], red.Order());
    }

    [Fact]
    public void Has_looks_at_children_descendants_and_later_siblings()
    {
        var red = RedUnder(
            """
            .s18 div:has(> .hit) { color: #ff0000 }
            .s19 span:has(+ .nx) { color: #ff0000 }
            .s20 div:not(:has(abbr)) { color: #ff0000 }
            .s22 p:has(~ .later) { color: #ff0000 }
            .s23 section:has(.deep abbr) { color: #ff0000 }
            """,
            """
            <div class="s18"><div>ha1 <span class="hit">x</span></div><div>ha2 <span><span class="hit">x</span></span></div></div>
            <div class="s19"><span>hs1</span><span class="nx">x</span> <span>hs2</span></div>
            <div class="s20"><div>hn1 <abbr>x</abbr></div><div>hn2</div></div>
            <div class="s22"><p>pl1</p><p>pl2</p><p class="later">x</p><p>pl3</p></div>
            <div class="s23"><section>sc1 <div class="deep"><p><abbr>x</abbr></p></div></section><section>sc2 <abbr>x</abbr></section></div>
            """);

        Assert.Equal(["ha1", "hn2", "hs1", "pl1", "pl2", "sc1"], red.Order());
    }

    // ---- what a printed page cannot answer ----

    [Fact]
    public void A_pseudo_class_nobody_knows_drops_the_whole_rule()
    {
        var red = RedUnder(
            """
            .s22 span:hover, .s22 .ok { color: #ff0000 }
            .s23 span:foo, .s23 .bad { color: #ff0000 }
            .s24 span:-moz-focusring, .s24 .moz { color: #ff0000 }
            .s25 :is(.fine, .fine:foo) { color: #ff0000 }
            .s26 :not(.x, :foo) { color: #ff0000 }
            .s27 .wk, .s27 span::-webkit-scrollbar { color: #ff0000 }
            .s28 .fl, .s28 span::first-line, .s28 span::marker { color: #ff0000 }
            """,
            """
            <div class="s22"><span class="ok">ok1</span></div><div class="s23"><span class="bad">bad1</span></div>
            <div class="s24"><span class="moz">moz1</span></div><div class="s25"><span class="fine">fine1</span></div>
            <div class="s26"><span>neg1</span></div><div class="s27"><span class="wk">wk1</span></div>
            <div class="s28"><span class="fl">fl1</span></div>
            """);

        // :hover is known and simply never holds on paper; :foo is unknown and drops its rule, unless
        // it stands inside :is(), which forgives it. Pseudo elements Papira does not draw match nothing.
        Assert.Equal(["fine1", "fl1", "ok1", "wk1"], red.Order());
    }

    [Fact]
    public void The_states_of_links_and_form_fields_are_read_from_the_markup()
    {
        var red = RedUnder(
            """
            a:link { color: #ff0000 } a:visited { color: #000000 }
            :checked + span, :disabled + span, :required + span, :placeholder-shown + span { color: #ff0000 }
            .ro:read-only, .rw:read-write { color: #ff0000 }
            """,
            """
            <a href="#top">lk1</a> <a>lk2</a>
            <input type="checkbox" checked><span>ch1</span> <input type="checkbox"><span>ch2</span>
            <input disabled><span>di1</span> <input required><span>rq1</span> <input placeholder="name"><span>ph1</span>
            <input placeholder="name" value="x"><span>ph2</span> <span class="ro">ro1</span> <span class="rw">rw1</span>
            """);

        Assert.Equal(["ch1", "di1", "lk1", "ph1", "ro1", "rq1"], red.Order());
    }

    // ---- names ----

    [Fact]
    public void Escapes_in_class_and_id_names_are_read()
    {
        var red = RedUnder(
            """.s24 .c\:d { color: #ff0000 } .s24 .\31 23 { color: #ff0000 } .s24 #\33 x { color: #ff0000 } .s24 .w-1\/2 { color: #ff0000 } .s24 .md\:p-4 { color: #ff0000 }""",
            """<div class="s24"><span class="c:d">es1</span> <span class="123">es2</span> <span id="3x">es3</span> <span class="w-1/2">es4</span> <span class="md:p-4">es5</span> <span class="md">es6</span></div>""");

        Assert.Equal(["es1", "es2", "es3", "es4", "es5"], red.Order());
    }

    [Fact]
    public void Class_names_are_matched_with_their_case_in_a_document_with_a_doctype()
    {
        var red = RedUnder(".Upper { color: #ff0000 } .lower { color: #ff0000 }", """<span class="upper">up1</span> <span class="lower">lo1</span>""");

        Assert.Equal(["lo1"], red.Order());
    }

    [Fact]
    public void What_a_rule_puts_before_an_element_still_works_with_the_new_combinators()
    {
        var pdf = Render("<style>h2 + p::before { content: 'Note: ' } p[data-x]::after { content: attr(data-x) }</style><h2>Title</h2><p data-x='!'>body</p>");

        Assert.Contains("Note:", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("!", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
