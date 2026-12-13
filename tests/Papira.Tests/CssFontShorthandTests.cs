using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// The <c>font</c> shorthand: what it sets, what it puts back, how it is weighed against the longhands, and
/// the declarations a browser does not accept. Every page here was printed by Chrome from the same markup,
/// set in the same Lato that Papira has built in, on A4 paper with margins of 40 px: the size, the face and
/// the baseline (measured down from the top of the page) asserted for each line are the ones Chrome printed.
/// </summary>
public partial class CssFontShorthandTests
{
    private const float PageHeight = 841.89f;

    internal static string Html(string css, string body) =>
        "<!DOCTYPE html><html><head><style>@page{size:A4;margin:40px}body{font-family:Lato;font-size:16px;margin:0}" +
        "p,div{margin:0}i{font-style:normal;color:red}" + css + "</style></head><body>" + body + "</body></html>";

    internal readonly record struct Run(float X, float Down, float Size, string Font, string Text);

    /// <summary>The glyph runs of the first page with the size and the face of the font each is drawn in.</summary>
    internal static List<Run> Runs(PdfInspector pdf)
    {
        var faces = Faces(pdf);
        var fonts = new List<(float Size, string Face)>();
        var current = (Size: 0f, Face: "");
        foreach (Match match in ContentRegex().Matches(pdf.PageContents()[0]))
        {
            if (match.Groups["size"].Success)
                current = (float.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture), faces.GetValueOrDefault(match.Groups["font"].Value, ""));
            else
                fonts.Add(current);
        }

        var runs = pdf.TextRuns().Where(run => run.Page == 0).ToList();
        Assert.Equal(runs.Count, fonts.Count);
        return [.. runs.Select((run, i) => new Run(run.X, PageHeight - run.Y, fonts[i].Size, fonts[i].Face, run.Text))];
    }

    /// <summary>
    /// The size, the face and the baseline of the runs of the first page drawn at a scale, as the text of a
    /// drawing is, in drawing order.
    /// </summary>
    private static List<(float Size, string Font, float Down)> Scaled(PdfInspector pdf)
    {
        var faces = Faces(pdf);
        var runs = new List<(float, string, float)>();
        foreach (Match match in ScaledRunRegex().Matches(pdf.PageContents()[0]))
        {
            var scale = float.Parse(match.Groups["scale"].Value, CultureInfo.InvariantCulture);
            var size = float.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture) * scale;
            var down = PageHeight - float.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            runs.Add((MathF.Round(size, 2), faces.GetValueOrDefault(match.Groups["font"].Value, ""), MathF.Round(down, 2)));
        }

        return runs;
    }

    /// <summary>The face each font resource of the file stands for, by the name a page draws with.</summary>
    private static Dictionary<string, string> Faces(PdfInspector pdf)
    {
        var faces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match resource in FontResourceRegex().Matches(pdf.Raw))
        {
            var font = Regex.Match(pdf.Raw, $@"(?m)^{resource.Groups["id"].Value} 0 obj\n<</Type/Font/Subtype/\w+/BaseFont/(?:[A-Z]{{6}}\+)?(?<face>[^/\s]+)");
            if (font.Success)
                faces[resource.Groups["name"].Value] = font.Groups["face"].Value;
        }

        return faces;
    }

    /// <summary>The run a line starts with, found by the word it starts with.</summary>
    internal static Run Line(List<Run> runs, string marker)
    {
        var found = runs.FindAll(run => run.Text.StartsWith(marker, StringComparison.Ordinal));
        Assert.True(found.Count == 1, $"'{marker}' was drawn {found.Count} times. Drawn: {string.Join(" | ", runs.Select(r => r.Text))}");
        return found[0];
    }

    private static void AssertLine(List<Run> runs, string marker, float size, string face, float down)
    {
        var line = Line(runs, marker);
        Assert.True(line.Size == size && line.Font == face && Math.Abs(line.Down - down) < 0.05f,
            $"'{marker}': expected {size} pt {face} at {down}, drawn {line.Size} pt {line.Font} at {line.Down}");
    }

    // ---- what the shorthand sets ----

    [Fact]
    public void The_shorthand_sets_the_style_the_weight_the_size_and_the_line_height_as_Chrome_does()
    {
        var runs = Runs(Print(Html("",
            """
            <p style="font: bold 24px Lato">A01 bold</p>
            <p style="font: italic bold 18px/30px Lato">A02 italic</p>
            <p style="font: 12px/2 Lato">A03 factor</p>
            <p style="font: 150% Lato">A04 percent</p>
            <p style="font: x-large Lato">A05 keyword</p>
            <p style="font: larger Lato">A06 larger</p>
            <p style="font: small Lato">A07 small</p>
            <div style="font-size: 10px"><p style="font: 2em/1.5 Lato">A08 em</p></div>
            <p style="font: 12px/150% Lato">A09 percent</p>
            <p style="FONT: BOLD 12PX/1.5EM Lato">A10 capitals</p>
            <p style="font: calc(10px + 6px)/calc(10px + 20px) Lato">A11 calc</p>
            <p style="font: oblique 16px Lato">A12 oblique</p>
            <p style="font: oblique 10deg 16px Lato">A13 slight</p>
            <p style="font: normal normal normal normal 16px/20px Lato">A14 normal</p>
            <p>A15 end</p>
            """)));

        AssertLine(runs, "A01", 18, "Lato-Bold", 48);
        AssertLine(runs, "A02", 13.5f, "Lato-BoldItalic", 68.25f);
        AssertLine(runs, "A03", 9, "Lato-Regular", 86.25f);
        AssertLine(runs, "A04", 18, "Lato-Regular", 110.25f);
        AssertLine(runs, "A05", 18, "Lato-Regular", 132);
        AssertLine(runs, "A06", 14.4f, "Lato-Regular", 150);
        AssertLine(runs, "A07", 9.75f, "Lato-Regular", 162.75f);
        AssertLine(runs, "A08", 15, "Lato-Regular", 182.25f);
        AssertLine(runs, "A09", 9, "Lato-Regular", 197.25f);
        AssertLine(runs, "A10", 9, "Lato-Bold", 210.75f);
        AssertLine(runs, "A11", 12, "Lato-Regular", 230.25f);

        // An oblique leans 14 degrees unless it says otherwise, and Chrome sets it in the italic face only
        // when it leans at least that far.
        AssertLine(runs, "A12", 12, "Lato-Italic", 249);
        AssertLine(runs, "A13", 12, "Lato-Regular", 263.25f);
        AssertLine(runs, "A14", 12, "Lato-Regular", 277.5f);
        AssertLine(runs, "A15", 12, "Lato-Regular", 292.5f);
    }

    [Fact]
    public void The_size_keywords_are_the_sizes_Chrome_gives_them()
    {
        var runs = Runs(Print(Html("",
            """
            <p style="font: xx-small Lato">K01 tiny</p>
            <p style="font: x-small Lato">K02 smaller</p>
            <p style="font-size: small">K03 small</p>
            <p style="font: xxx-large Lato">K04 huge</p>
            """)));

        Assert.Equal(6.75f, Line(runs, "K01").Size);
        Assert.Equal(7.5f, Line(runs, "K02").Size);
        Assert.Equal(9.75f, Line(runs, "K03").Size);
        Assert.Equal(36, Line(runs, "K04").Size);
    }

    // ---- what it puts back, and how it is weighed ----

    [Fact]
    public void The_shorthand_puts_back_what_it_does_not_name_and_is_weighed_as_its_longhands_are()
    {
        var runs = Runs(Print(Html(
            """
            .a { line-height: 2; font: 12px Lato }
            .b { font: 12px Lato; font-weight: bold }
            .c { font-weight: bold; font: 12px Lato }
            #d { font-size: 20px } p.d { font: 12px Lato }
            p.e { font: 12px Lato !important } #e { font-size: 30px }
            """,
            """
            <p class="a">B01 reset</p>
            <p class="b">B02 bold</p>
            <p class="c">B03 normal</p>
            <p class="d" id="d">B04 id</p>
            <p class="e" id="e">B05 important</p>
            <div style="font: italic bold 20px/30px Lato"><p style="font: 12px Lato">B06 child</p><p>B07 inherits</p></div>
            <div style="line-height: 3"><p style="font: 12px Lato">B08 reset</p></div>
            <p style="font: 12px Lato; line-height: 3">B09 after</p>
            <p>B10 end</p>
            """)));

        // A line height before the shorthand is put back to normal; a weight after it stands.
        AssertLine(runs, "B01", 9, "Lato-Regular", 39);
        AssertLine(runs, "B02", 9, "Lato-Bold", 50.25f);
        AssertLine(runs, "B03", 9, "Lato-Regular", 61.5f);

        // A size of a more specific rule wins over the shorthand's, and an important shorthand over that.
        AssertLine(runs, "B04", 15, "Lato-Regular", 78.75f);
        AssertLine(runs, "B05", 9, "Lato-Regular", 90.75f);

        // What the parent's shorthand set is put back by the child's, and passed on where the child says nothing.
        AssertLine(runs, "B06", 9, "Lato-Regular", 102);
        AssertLine(runs, "B07", 15, "Lato-BoldItalic", 121.5f);
        AssertLine(runs, "B08", 9, "Lato-Regular", 135.75f);
        AssertLine(runs, "B09", 9, "Lato-Regular", 154.5f);
        AssertLine(runs, "B10", 12, "Lato-Regular", 177);
    }

    [Fact]
    public void The_shorthand_puts_back_the_features_the_text_asks_the_font_for()
    {
        var pdf = Print(Html(
            """
            .onum { font-variant-numeric: oldstyle-nums }
            .tags { font-feature-settings: "onum" }
            .kern { font-kerning: none }
            .liga { font-variant-ligatures: none }
            .caps { font-variant: small-caps }
            """,
            """
            <p>F00 0123456789<i>a</i></p>
            <div class="onum"><p>F01 0123456789<i>b</i></p><p style="font: 16px Lato">F02 0123456789<i>c</i></p><p style="font-variant-numeric: normal">F03 0123456789<i>d</i></p></div>
            <div class="tags"><p style="font: 16px Lato">F04 0123456789<i>e</i></p></div>
            <p style="font: 16px Lato; font-variant-numeric: oldstyle-nums">F05 0123456789<i>f</i></p>
            <div class="kern"><p>F06 AVAVAVAV<i>g</i></p><p style="font: 16px Lato">F07 AVAVAVAV<i>h</i></p></div>
            <div class="liga"><p>F08 office office<i>j</i></p><p style="font: 16px Lato">F09 office office<i>k</i></p></div>
            <div class="caps"><p style="font: 16px Lato">F10 Small<i>l</i></p></div>
            """));

        // Where each line ends, which is where the letter after it starts: old-style figures are narrower, and
        // so are kerned capitals and joined letters.
        var runs = Runs(pdf);
        float End(string letter) => Assert.Single(runs, run => run.Text == letter).X;

        Assert.Equal(123.39f, End("a"), 0.05f);
        Assert.Equal(117.62f, End("b"), 0.05f);
        Assert.Equal(123.39f, End("c"), 0.05f);
        Assert.Equal(123.39f, End("d"), 0.05f);
        Assert.Equal(123.39f, End("e"), 0.05f);
        Assert.Equal(117.62f, End("f"), 0.05f);
        Assert.Equal(118.78f, End("g"), 0.05f);
        Assert.Equal(113.8f, End("h"), 0.05f);
        Assert.Equal(116.7f, End("j"), 0.05f);
        Assert.Equal(115.42f, End("k"), 0.05f);
        Assert.Equal(81.66f, End("l"), 0.05f);
    }

    [Fact]
    public void Small_capitals_named_in_the_shorthand_are_drawn()
    {
        var runs = Runs(Print(Html("", "<p style=\"font: small-caps 16px Lato\">Small</p>")));

        // The capital keeps its size; the small letters are drawn as smaller capitals.
        Assert.Contains(runs, run => run.Text == "S" && run.Size == 12);
        Assert.Contains(runs, run => run.Text == "MALL" && run.Size == 8.25f);
    }

    // ---- var() and the keywords every property takes ----

    [Fact]
    public void A_shorthand_with_var_is_read_once_the_custom_properties_are_known()
    {
        var runs = Runs(Print(Html(
            """
            :root { --font: italic 20px/40px Lato; --size: 30px; --family: Lato }
            .whole { font: var(--font) }
            .part { font: bold var(--size)/1 var(--family) }
            .missing { font: var(--none) }
            .fallback { font: var(--none, bold 24px Lato) }
            .later { font: var(--font); font-size: 12px }
            """,
            """
            <p class="whole">C01 whole</p>
            <p class="part">C02 part</p>
            <div style="font: bold 20px/30px Lato"><p class="missing">C03 missing</p></div>
            <p class="fallback">C04 fallback</p>
            <p class="later">C05 later</p>
            <p>C06 end</p>
            """)));

        AssertLine(runs, "C01", 15, "Lato-Italic", 51);
        AssertLine(runs, "C02", 22.5f, "Lato-Bold", 80.25f);

        // A var() with nothing to stand for leaves every longhand unset, which for a font is inherited.
        AssertLine(runs, "C03", 15, "Lato-Bold", 99.75f);
        AssertLine(runs, "C04", 18, "Lato-Bold", 123);
        AssertLine(runs, "C05", 9, "Lato-Italic", 144.75f);
        AssertLine(runs, "C06", 12, "Lato-Regular", 168.75f);
    }

    [Fact]
    public void Inherit_initial_and_unset_stand_for_every_longhand()
    {
        var runs = Runs(Print(Html("",
            """
            <div style="font: italic bold 20px/30px Lato"><p style="font: inherit">D01 inherit</p><p style="font: initial; font-family: Lato">D02 initial</p><p style="font: unset">D03 unset</p></div>
            <p>D06 end</p>
            """)));

        AssertLine(runs, "D01", 15, "Lato-BoldItalic", 47.25f);
        AssertLine(runs, "D02", 12, "Lato-Regular", 64.5f);
        AssertLine(runs, "D03", 15, "Lato-BoldItalic", 84);
        AssertLine(runs, "D06", 12, "Lato-Regular", 101.25f);
    }

    [Fact]
    public void A_system_font_is_upright_of_normal_weight_and_sixteen_pixels_whatever_is_around_it()
    {
        var runs = Runs(Print(Html("",
            """
            <div style="font: italic bold 10px/3 Lato"><p style="font: caption">D04 caption</p><p style="font: status-bar">D05 status</p></div>
            <p>D06 end</p>
            """)));

        // Chrome prints them in Arial, which is drawn where the system has it and gives way to the built-in
        // font where it does not; either way it is the size and the face Chrome gives them.
        foreach (var marker in (string[])["D04", "D05"])
        {
            var line = Line(runs, marker);
            Assert.Equal(12, line.Size);
            Assert.DoesNotContain("Bold", line.Font, StringComparison.Ordinal);
            Assert.DoesNotContain("Italic", line.Font, StringComparison.Ordinal);
        }
    }

    // ---- declarations a browser does not accept ----

    [Fact]
    public void A_shorthand_a_browser_does_not_accept_is_ignored()
    {
        var runs = Runs(Print(Html("",
            """
            <p style="font: bold Lato">E01 nosize</p>
            <p style="font: 30px">E02 nofamily</p>
            <p style="font: 30px/ Lato">E03 noheight</p>
            <p style="font: italic italic 30px Lato">E04 twice</p>
            <p style="font: 30px Lato, inherit">E05 keyword</p>
            <p style="font: 1001 30px Lato">E06 heavy</p>
            <p style="font: all-small-caps 30px Lato">E07 caps</p>
            <p style="font: 30px 'Lato' Sans">E08 mixed</p>
            <p style="font: normal normal normal normal normal 30px Lato">E09 five</p>
            <p style="font: -30px Lato">E10 negative</p>
            <p style="font: 50% 30px Lato">E11 stretch</p>
            <p style="font: 30px Lato,">E12 comma</p>
            <p style="font: bold 30px Lato !ie">E13 hack</p>
            <p>E14 end</p>
            """)));

        for (var i = 1; i <= 14; i++)
            AssertLine(runs, $"E{i:00}", 12, "Lato-Regular", 42 + ((i - 1) * 14.25f));
    }

    // ---- where else it is read ----

    [Fact]
    public void The_margin_boxes_of_a_page_read_the_shorthand()
    {
        var runs = Runs(Print(
            "<!DOCTYPE html><html><head><style>:root{--head: italic 20px/1 Lato}" +
            "@page{size:A4;margin:40px;@top-left{content:\"G01 Left\";font:bold 20px/1 Lato}@top-right{content:\"G02 Right\";font:var(--head)}}" +
            "body{font-family:Lato;font-size:16px;margin:0}p{margin:0}</style></head><body><p>G03 body</p></body></html>"));

        Assert.Equal((15f, "Lato-Bold"), (Line(runs, "G01").Size, Line(runs, "G01").Font));
        Assert.Equal((15f, "Lato-Italic"), (Line(runs, "G02").Size, Line(runs, "G02").Font));
        AssertLine(runs, "G03", 12, "Lato-Regular", 42);
    }

    [Fact]
    public void Text_in_a_drawing_reads_the_shorthand_but_not_a_font_attribute()
    {
        var runs = Scaled(Print(
            "<!DOCTYPE html><html><head><style>@page{size:A4;margin:40px}body{font-family:Lato;font-size:16px;margin:0}p{margin:0}</style></head>" +
            "<body><p>H00 start</p><svg width=\"400\" height=\"200\" xmlns=\"http://www.w3.org/2000/svg\"><style>.sheet{font: italic 24px Lato}</style>" +
            "<text x=\"10\" y=\"30\" style=\"font: bold 20px Lato\">H01 style</text>" +
            "<text x=\"10\" y=\"70\" font=\"bold 20px Lato\">H02 attribute</text>" +
            "<text x=\"10\" y=\"110\" class=\"sheet\">H03 sheet</text>" +
            "<text x=\"10\" y=\"150\" style=\"font: 10px Lato\" font-size=\"40\">H04 weaker</text></svg></body></html>"));

        // A drawing sets its text in its own units, which are pixels: each run is scaled down to points.
        Assert.Equal(
            [(15f, "Lato-Bold", 66.75f), (12f, "Lato-Regular", 96.75f), (18f, "Lato-Italic", 126.75f), (7.5f, "Lato-Regular", 156.75f)],
            runs);
    }

    private static Action<HtmlOptions> BesideTheFonts => o => o.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Fonts"));

    [Fact]
    public void A_face_whose_family_only_a_shorthand_names_is_loaded()
    {
        var sheet = Print(
            "<style>@font-face { font-family: 'Short Hand'; src: url(SourceSans3-subset.woff2) }" +
            "h1 { font: 20px/1.2 \"Short Hand\", serif }</style><h1>Hamburgefonstiv</h1>",
            BesideTheFonts);
        var attribute = Print(
            "<style>@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2) }</style>" +
            "<p style=\"font: 12px Brand, sans-serif\">Hamburgefonstiv</p>",
            BesideTheFonts);

        Assert.Contains("+SourceSans3-Regular", sheet.Raw, StringComparison.Ordinal);
        Assert.Contains("+SourceSans3-Regular", attribute.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_font_written_in_a_font_face_rule_is_not_read_as_the_shorthand()
    {
        // @font-face has no "font"; Chrome drops it, and the family the rule gives still stands.
        var pdf = Print(
            "<style>@font-face { font-family: Brand; font: 12px Other; src: url(SourceSans3-subset.woff2) }" +
            "p { font: 16px Brand }</style><p>Hamburgefonstiv</p>",
            BesideTheFonts);

        Assert.Contains("+SourceSans3-Regular", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Supports_answers_for_the_shorthand()
    {
        var runs = Runs(Print(Html("@supports (font: 12px serif) { .s { font: bold 24px Lato } }", "<p class=\"s\">S01 supported</p>")));

        AssertLine(runs, "S01", 18, "Lato-Bold", 48);
    }

    [GeneratedRegex(@"/(?<name>F\d+) (?<id>\d+) 0 R")]
    private static partial Regex FontResourceRegex();

    [GeneratedRegex(@"/(?<font>\w+) (?<size>[\d.]+) Tf\n(?<scale>0\.\d+) 0 0 [\d.]+ -?[\d.]+ (?<y>-?[\d.]+) Tm")]
    private static partial Regex ScaledRunRegex();

    [GeneratedRegex(@"/(?<font>\w+) (?<size>[\d.]+) Tf|1 0 0(?:\.2)? 1 -?[\d.]+ -?[\d.]+ Tm (?:<[0-9A-F]*> Tj|\[[^\]]*\] TJ)")]
    private static partial Regex ContentRegex();
}

/// <summary>Font shorthands written to make reading them cost something: long lists, deep brackets, many words.</summary>
[Collection(HardeningTestGroup.Name)]
public class CssFontShorthandHardeningTests
{
    [Fact]
    public void A_shorthand_written_to_cost_something_is_read_quickly()
    {
        var families = new StringBuilder("12px ");
        for (var i = 0; i < 100_000; i++)
            families.Append(CultureInfo.InvariantCulture, $"Family{i}, ");

        families.Append("Lato");
        var nested = "calc(" + new string('(', 20_000) + "1px" + new string(')', 20_000) + ") Lato";
        var words = string.Concat(Enumerable.Repeat("normal ", 100_000)) + "12px Lato";

        var watch = Stopwatch.StartNew();
        var runs = CssFontShorthandTests.Runs(Print(CssFontShorthandTests.Html(
            $".a {{ font: {families} }} .b {{ font: {nested} }} .c {{ font: {words} }} " +
            ":root { --f: var(--g) var(--g) var(--g) var(--g); --g: var(--h) var(--h) var(--h) var(--h); --h: 12px Lato } .d { font: var(--f) }",
            "<p class=\"a\">L01 families</p><p class=\"b\">L02 nested</p><p class=\"c\">L03 words</p><p class=\"d\">L04 var</p>")));
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(9, CssFontShorthandTests.Line(runs, "L01").Size);
        Assert.Equal(12, CssFontShorthandTests.Line(runs, "L03").Size);
        Assert.Equal(12, CssFontShorthandTests.Line(runs, "L04").Size);
    }
}
