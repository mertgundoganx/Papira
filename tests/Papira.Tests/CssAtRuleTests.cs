using Papira.Infrastructure;

namespace Papira.Tests;

/// <summary>
/// The at-rules a style sheet is read for and kept, for the parts of Papira that act on them:
/// <c>@font-face</c>, <c>@page</c> with the boxes in its margins, and <c>@property</c>. Nothing is drawn
/// from them here, so these tests look at what the sheet holds once it has been read.
/// </summary>
public class CssAtRuleTests
{
    private static StyleSheet Read(string css)
    {
        var sheet = new StyleSheet();
        sheet.Add(css);
        return sheet;
    }

    [Fact]
    public void Font_faces_are_kept_in_order_with_their_sources_as_written()
    {
        var sheet = Read("""
            @font-face { font-family: "Brand Sans"; src: url(fonts/brand.woff2) format("woff2"), url('fonts/brand.ttf') format("truetype"); font-weight: 400 }
            p { color: red }
            @font-face { font-family: Brand Sans; font-weight: bold; src: local("Brand Sans Bold"), url(data:font/ttf;base64,AAEAAA==) }
            @font-face nonsense { font-family: Wrong; src: url(x.ttf) }
            """);

        Assert.Equal(2, sheet.FontFaces.Count);
        var first = sheet.FontFaces[0].Declarations;
        Assert.Equal("\"Brand Sans\"", first["font-family"]);
        Assert.Equal("url(fonts/brand.woff2) format(\"woff2\"), url('fonts/brand.ttf') format(\"truetype\")", first["src"]);
        Assert.Equal("400", first["font-weight"]);
        Assert.Equal("local(\"Brand Sans Bold\"), url(data:font/ttf;base64,AAEAAA==)", sheet.FontFaces[1].Declarations["src"]);
        Assert.Null(sheet.FontFaces[0].Location);
    }

    [Fact]
    public void Font_faces_are_kept_only_where_their_conditions_hold_and_know_the_sheet_they_came_from()
    {
        var sheet = new StyleSheet
        {
            Loader = (string href, string? from, out string? location) =>
            {
                location = "fonts/" + href;
                return href == "faces.css" ? "@font-face { font-family: Imported; src: url(a.ttf) }" : null;
            },
        };
        sheet.Add("""
            @import "faces.css";
            @media screen { @font-face { font-family: Screen; src: url(s.ttf) } }
            @media print { @font-face { font-family: Print; src: url(p.ttf) } }
            @supports (display: flex) { @font-face { font-family: Never; src: url(n.ttf) } }
            @layer fonts { @font-face { font-family: Layered; src: url(l.ttf) } }
            """);

        // Without a reader to ask, no property is supported, so the @supports block is left out.
        Assert.Equal(["Imported", "Print", "Layered"], sheet.FontFaces.Select(face => face.Declarations["font-family"]));
        Assert.Equal("fonts/faces.css", sheet.FontFaces[0].Location);
    }

    [Fact]
    public void Page_rules_keep_their_selectors_declarations_and_margin_boxes()
    {
        var sheet = Read("""
            @page { size: A4; margin: 2cm }
            @page :first { margin-top: 4cm; @top-center { content: "Title" } @bottom-right { content: counter(page); font-size: 9pt } }
            @page :left, :right { margin-left: 1cm !important; margin-left: 3cm }
            @page chapter:right:first { @left-middle { content: "x" } @nonsense { content: "y" } }
            """);

        var rules = sheet.PageRules;
        Assert.Equal(5, rules.Count);

        Assert.Null(rules[0].Name);
        Assert.Empty(rules[0].PseudoClasses);
        Assert.Equal("A4", rules[0].Declarations["size"]);
        Assert.Equal("2cm", rules[0].Declarations["margin"]);

        Assert.Equal(["first"], rules[1].PseudoClasses);
        Assert.Equal("4cm", rules[1].Declarations["margin-top"]);
        Assert.Equal("\"Title\"", rules[1].MarginBoxes["top-center"]["content"]);
        Assert.Equal("9pt", rules[1].MarginBoxes["bottom-right"]["font-size"]);

        // A list of selectors becomes a rule for each, and an important declaration is not undone later in the block.
        Assert.Equal(["left"], rules[2].PseudoClasses);
        Assert.Equal(["right"], rules[3].PseudoClasses);
        Assert.Equal("1cm", rules[3].Declarations["margin-left"]);

        Assert.Equal("chapter", rules[4].Name);
        Assert.Equal(["right", "first"], rules[4].PseudoClasses);
        Assert.Equal(["left-middle"], rules[4].MarginBoxes.Keys);

        // The name weighs most, then :first, then :left and :right.
        Assert.True(rules[4].Specificity > rules[1].Specificity);
        Assert.True(rules[1].Specificity > rules[2].Specificity);
        Assert.True(rules[2].Specificity > rules[0].Specificity);
        Assert.Equal([0, 1, 2, 3, 4], rules.Select(rule => rule.Order));
    }

    [Fact]
    public void A_page_rule_with_a_selector_nobody_knows_is_dropped()
    {
        var sheet = Read("@page :hover { margin: 1cm } @page :first, :foo { margin: 2cm } @media screen { @page { margin: 3cm } } @media print { @page { margin: 4cm } }");

        Assert.Equal("4cm", Assert.Single(sheet.PageRules).Declarations["margin"]);
    }

    [Fact]
    public void Registered_properties_are_kept_when_they_are_complete()
    {
        var sheet = Read("""
            @property --tw-shadow { syntax: "*"; inherits: false; initial-value: 0 0 #0000 }
            @property --angle { syntax: "<angle>"; inherits: true; initial-value: 0deg }
            @property --broken { syntax: "<length>"; inherits: false }
            @property --nosyntax { inherits: false; initial-value: 1px }
            @property not-custom { syntax: "*"; inherits: false }
            """);

        Assert.Equal(["--angle", "--tw-shadow"], sheet.RegisteredProperties.Keys.Order());
        Assert.False(sheet.RegisteredProperties["--tw-shadow"].Inherits);
        Assert.Equal("0 0 #0000", sheet.RegisteredProperties["--tw-shadow"].InitialValue);
        Assert.True(sheet.RegisteredProperties["--angle"].Inherits);
    }
}
