using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// How the spaces, tabs and line breaks of markup are kept or collapsed, and where a line of it may
/// break: white-space, word-break, soft hyphens, &lt;wbr&gt;, tab stops and an ellipsis for text cut
/// short. Each page was printed with Chrome as well, in the default font at 16 px; the lines asserted
/// here are the lines Chrome breaks the text into, and the places are the ones Chrome puts the text at.
/// </summary>
public class WhiteSpaceTests
{
    /// <summary>The left edge of the content of a test page.</summary>
    private const float Left = 40;

    private static PdfInspector Html(string html) => Inspect(Generate(c => c.Html(html)));

    /// <summary>The lines drawn on the first page, top to bottom: their baseline, where they start, and their text.</summary>
    private static List<(float Y, float X, string Text)> Lines(PdfInspector pdf) =>
        [.. pdf.TextRuns()
            .Where(run => run.Page == 0)
            .GroupBy(run => MathF.Round(run.Y, 2))
            .OrderByDescending(line => line.Key)
            .Select(line => (line.Key, line.Min(r => r.X), string.Concat(line.OrderBy(r => r.X).Select(r => r.Text))))];

    private static List<string> Texts(PdfInspector pdf) => [.. Lines(pdf).Select(line => line.Text)];

    private static float Start(PdfInspector pdf, string text)
    {
        var run = pdf.TextRuns().Find(r => r.Text.StartsWith(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn. Drawn: {string.Join(" | ", pdf.TextRuns().Select(r => r.Text))}");
        return run.X - Left;
    }

    // ---- white-space ----

    [Fact]
    public void Text_breaks_at_its_spaces_by_default()
    {
        var pdf = Html("<div style='width:200px'>W1 alpha beta gamma delta epsilon zeta eta theta iota</div>");

        Assert.Equal(["W1 alpha beta gamma delta", "epsilon zeta eta theta iota"], Texts(pdf));
    }

    [Fact]
    public void Nowrap_keeps_the_text_on_one_line_however_narrow_its_box()
    {
        var pdf = Html("<div style='width:200px;white-space:nowrap'>W2 alpha beta gamma delta epsilon zeta eta theta iota</div>");

        Assert.Equal(["W2 alpha beta gamma delta epsilon zeta eta theta iota"], Texts(pdf));
    }

    [Fact]
    public void Pre_keeps_every_space_and_line_break_and_sets_tabs_at_tab_stops()
    {
        var pdf = Html("<div style='white-space:pre'>W3 a   b\n  c\td</div>");

        var lines = Texts(pdf);
        Assert.Equal(2, lines.Count);
        Assert.Equal("W3 a   b", lines[0]);
        Assert.StartsWith("  c", lines[1], StringComparison.Ordinal);

        // A tab stop every eight spaces: 8 × 3.07 pt.
        Assert.Equal(24.59f, Start(pdf, "d"), 1);
    }

    [Fact]
    public void Pre_wrap_keeps_the_spaces_but_breaks_lines_that_are_too_long()
    {
        var pdf = Html("<div style='width:200px;white-space:pre-wrap'>W4 alpha   beta gamma delta epsilon zeta eta theta   iota\n x</div>");

        var lines = Texts(pdf);
        Assert.Equal(4, lines.Count);
        Assert.Equal("W4 alpha   beta gamma", lines[0].TrimEnd());
        Assert.Equal("delta epsilon zeta eta theta", lines[1].TrimEnd());
        Assert.Equal("iota", lines[2]);
        Assert.Equal(" x", lines[3]);
    }

    [Fact]
    public void Pre_line_collapses_the_spaces_but_keeps_the_line_breaks()
    {
        var pdf = Html("<div style='white-space:pre-line'>W5 a    b\n   c d</div>");

        Assert.Equal(["W5 a b", "c d"], Texts(pdf));
    }

    [Fact]
    public void Break_spaces_keeps_a_run_of_spaces_where_it_was_written()
    {
        var pdf = Html("<div style='width:200px;white-space:break-spaces'>W6 alpha beta gamma delta     epsilon zeta</div>");

        var lines = Texts(pdf);
        Assert.Equal(2, lines.Count);
        Assert.Equal("delta     epsilon zeta", lines[1]);
    }

    [Fact]
    public void A_line_break_at_the_end_of_a_block_adds_no_empty_line()
    {
        var pdf = Html("<div>R1 a<br>b<br></div><div>R2</div><div>R3<br><br></div><div>R4</div>");

        var lines = Lines(pdf);
        Assert.Equal(["R1 a", "b", "R2", "R3", "R4"], lines.Select(l => l.Text));
        Assert.Equal(14.25f, lines[1].Y - lines[2].Y, 2);

        // Two breaks make one empty line.
        Assert.Equal(28.5f, lines[3].Y - lines[4].Y, 2);
    }

    [Fact]
    public void A_non_breaking_space_is_kept_among_collapsed_spaces()
    {
        var pdf = Html("<div>N1 a  &nbsp; b</div>");

        // A non-breaking space is drawn with the glyph of a space, so a reader may be given either.
        Assert.Equal(["N1 a   b"], Texts(pdf).Select(line => line.Replace('\u00A0', ' ')));
    }

    // ---- where words break ----

    [Fact]
    public void Break_all_breaks_inside_words()
    {
        var pdf = Html("<div style='width:100px;word-break:break-all'>B1 alpha beta gamma delta</div>");

        Assert.Equal(["B1 alpha beta", "gamma delta"], Texts(pdf));
    }

    [Fact]
    public void A_word_too_long_for_its_line_is_broken_where_overflow_wrap_allows()
    {
        var pdf = Html("<div style='width:100px;overflow-wrap:anywhere'>B3 Supercalifragilisticexpialidocious end</div>");

        Assert.Equal(["B3", "Supercalifragil", "isticexpialidoc", "ious end"], Texts(pdf));
    }

    [Fact]
    public void A_soft_hyphen_breaks_a_word_and_shows_a_hyphen_only_where_it_breaks()
    {
        var pdf = Html("<div style='width:200px'>W8 extra&shy;ordinary&shy;ly long hyphen&shy;ation words extra&shy;ordinary</div>");

        Assert.Equal(["W8 extraordinaryly long", "hyphenation words extra-", "ordinary"], Texts(pdf));
    }

    [Fact]
    public void Hyphens_none_does_not_break_at_soft_hyphens()
    {
        var pdf = Html("<div style='width:200px;hyphens:none'>W9 extra&shy;ordinary&shy;ly long hyphen&shy;ation words extra&shy;ordinary</div>");

        Assert.Equal(["W9 extraordinaryly long", "hyphenation words", "extraordinary"], Texts(pdf));
    }

    [Fact]
    public void A_wbr_element_is_a_place_a_word_may_break()
    {
        var pdf = Html("<div style='width:200px'>X1 Supercalifragilistic<wbr>expialidocious<wbr>wordthing end</div>");

        Assert.Equal(["X1 Supercalifragilistic", "expialidociouswordthing", "end"], Texts(pdf));
    }

    [Fact]
    public void Text_cut_short_ends_in_an_ellipsis()
    {
        var pdf = Html("<div style='width:200px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis'>X2 alpha beta gamma delta epsilon zeta eta theta iota</div>");

        Assert.Equal(["X2 alpha beta gamma delt…"], Texts(pdf));
    }

    [Fact]
    public void Text_that_fits_takes_no_ellipsis()
    {
        var pdf = Html("<div style='width:200px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis'>short</div>");

        Assert.Equal(["short"], Texts(pdf));
    }

    // ---- tabs ----

    [Fact]
    public void A_tab_moves_the_text_to_the_next_tab_stop()
    {
        var pdf = Html("<pre style='font-family:Lato'>T1\ta\tbb</pre>");

        Assert.Equal(24.59f, Start(pdf, "a"), 1);
        Assert.Equal(49.16f, Start(pdf, "bb"), 1);
    }

    [Fact]
    public void Tab_size_sets_how_many_spaces_apart_the_tab_stops_are()
    {
        var pdf = Html("<pre style='font-family:Lato;tab-size:4'>T2\ta\tbb</pre>");

        Assert.Equal(24.59f, Start(pdf, "a"), 1);
        Assert.Equal(36.87f, Start(pdf, "bb"), 1);
    }

    [Fact]
    public void A_tab_size_too_large_to_be_meant_is_capped()
    {
        var pdf = Html("<pre style='tab-size:1000000000'>T3\ta</pre>");

        Assert.True(Start(pdf, "a") < 595, "the tab stops are capped to a size that fits a page");
    }
}
