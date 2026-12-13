using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// Documents that read from right to left, laid out as Chrome prints them. Every number was read off a
/// page Chrome printed from the same markup on A4 paper, set in the Arabic subset the tests carry, with
/// the root marked <c>dir="rtl"</c>: x is where a run of text or a filled box begins, in points from the
/// left of the page.
/// </summary>
public class RightToLeftLayoutTests
{
    private const float PageHeight = 841.89f;

    private static PdfInspector Rtl(string css, string body) => Print(
        "<!DOCTYPE html><html dir=\"rtl\"><head><style>@page{size:A4}body{font-family:Ar;font-size:16px}" + css +
        "</style></head><body>" + body + "</body></html>",
        options => options.Font("Ar", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "NotoSansArabic-subset.ttf"))));

    private static float X(PdfInspector pdf, string text) => Place(pdf, 0, text).X;

    /// <summary>A filled box, its top measured down from the top of the page as Chrome's numbers are.</summary>
    private static (float X, float Top, float Width) Filled(PdfInspector pdf, string colour)
    {
        var (x, y, width, height) = Box(pdf, 0, colour);
        return (x, PageHeight - y - height, width);
    }

    // ---- flex ----

    [Fact]
    public void A_flex_row_starts_at_the_right_and_runs_to_the_left()
    {
        var pdf = Rtl(".f{display:flex;gap:10px}", "<div class=\"f\"><div>FlexA</div><div>FlexB</div></div>");

        Assert.Equal(531.66f, X(pdf, "FlexA"), 0.1f);
        Assert.Equal(494.16f, X(pdf, "FlexB"), 0.1f);
    }

    [Fact]
    public void Flex_end_packs_a_right_to_left_row_against_the_left()
    {
        var pdf = Rtl("", "<div style=\"display:flex;justify-content:flex-end\"><div>EndA</div></div>");

        Assert.Equal(33.53f, X(pdf, "EndA"), 0.1f);
    }

    [Fact]
    public void A_left_auto_margin_in_a_right_to_left_row_takes_the_free_room_on_the_left_of_its_item()
    {
        var pdf = Rtl("", "<div style=\"display:flex\"><div style=\"margin-left:auto\">AutoA</div><div>AutoB</div></div>");

        Assert.Equal(527.18f, X(pdf, "AutoA"), 0.1f);
        Assert.Equal(33.53f, X(pdf, "AutoB"), 0.1f);
    }

    [Fact]
    public void Flex_start_across_a_right_to_left_column_is_the_right()
    {
        var pdf = Rtl("", "<div style=\"display:flex;flex-direction:column;align-items:flex-start\"><div>ColA</div></div>");

        Assert.Equal(535.91f, X(pdf, "ColA"), 0.1f);
    }

    [Fact]
    public void Start_in_a_reversed_right_to_left_row_is_still_the_right()
    {
        var pdf = Rtl("", "<div style=\"display:flex;flex-direction:row-reverse;justify-content:start\"><div>RevStart</div></div>");

        Assert.Equal(514.49f, X(pdf, "RevStart"), 0.1f);
    }

    // ---- grid ----

    [Fact]
    public void The_first_grid_column_is_the_rightmost()
    {
        var pdf = Rtl(".g{display:grid;grid-template-columns:100px 100px 100px}",
            "<div class=\"g\"><div>GridA</div><div>GridB</div></div>" +
            "<div class=\"g\"><div style=\"grid-column:3\">Third</div><div style=\"grid-column:1/span 2\">Spans</div></div>" +
            "<div class=\"g\" style=\"grid-template-areas:'a b c'\"><div style=\"grid-area:c\">AreaC</div></div>");

        Assert.Equal(529.69f, X(pdf, "GridA"), 0.1f);
        Assert.Equal(454.56f, X(pdf, "GridB"), 0.1f);
        Assert.Equal(382.24f, X(pdf, "Third"), 0.1f);
        Assert.Equal(527.66f, X(pdf, "Spans"), 0.1f);
        Assert.Equal(378.06f, X(pdf, "AreaC"), 0.1f);
    }

    [Fact]
    public void Justify_content_end_packs_right_to_left_grid_tracks_against_the_left()
    {
        var pdf = Rtl("", "<div style=\"display:grid;grid-template-columns:100px 100px 100px;justify-content:end\"><div>PackedA</div></div>");

        Assert.Equal(210.55f, X(pdf, "PackedA"), 0.1f);
    }

    // ---- tables ----

    [Fact]
    public void The_first_table_column_is_the_rightmost_and_spans_follow_it()
    {
        var pdf = Rtl("table{border-collapse:collapse}td{border:1px solid #000;padding:2px 6px}",
            "<table><tr><td colspan=\"2\">Both</td><td rowspan=\"2\">Tall</td></tr>" +
            "<tr><td>CellA</td><td style=\"border-left:3px solid rgb(255,0,0)\">CellB</td></tr></table>");

        Assert.Equal(529.46f, X(pdf, "Both"), 0.1f);
        Assert.Equal(460.07f, X(pdf, "Tall"), 0.1f);
        Assert.Equal(528.06f, X(pdf, "CellA"), 0.1f);
        Assert.Equal(489.96f, X(pdf, "CellB"), 0.1f);

        // The left border of the second cell is the one between it and the tall cell, on its left.
        Assert.Equal(483.5f, Filled(pdf, "1 0 0").X, 0.5f);
    }

    // ---- lists ----

    [Fact]
    public void A_list_is_indented_from_the_right_and_its_marker_hangs_on_the_right()
    {
        var pdf = Rtl("", "<ul><li>ListItem</li></ul><ol><li>First</li></ol>" +
            "<ul style=\"padding-inline-start:20px\"><li>Twenty</li></ul><dl><dd>Defined</dd></dl>");

        Assert.Equal(485.67f, X(pdf, "ListItem"), 0.15f);
        Assert.Equal(507.16f, X(pdf, "First"), 0.1f);
        Assert.Equal(506.03f, X(pdf, "Twenty"), 0.1f);
        Assert.Equal(487.21f, X(pdf, "Defined"), 0.1f);

        // The number's run begins right of the item's text, inside the 40px of padding on the right.
        Assert.Equal(531.53f, X(pdf, "."), 0.1f);
    }

    // ---- aligning text ----

    [Fact]
    public void Text_aligned_to_start_end_and_left_follows_the_direction_of_its_paragraph()
    {
        var pdf = Rtl("p{margin:0;width:300px}",
            "<p>Start</p><p style=\"text-align:end\">End</p><p style=\"text-align:left\">Left</p>" +
            "<p style=\"text-indent:30px\">Indented</p>" +
            "<div dir=\"ltr\" style=\"text-align:start\"><p dir=\"rtl\">Inherited</p></div><p dir=\"auto\">Auto</p>");

        Assert.Equal(534.59f, X(pdf, "Start"), 0.1f);
        Assert.Equal(336.53f, X(pdf, "End"), 0.1f);
        Assert.Equal(336.53f, X(pdf, "Left"), 0.1f);
        Assert.Equal(487.49f, X(pdf, "Indented"), 0.1f);

        // Start is inherited as a keyword and taken against the paragraph's own direction.
        Assert.Equal(206.32f, X(pdf, "Inherited"), 0.1f);

        // dir=auto reads the first strong letter, a Latin one.
        Assert.Equal(336.53f, X(pdf, "Auto"), 0.1f);
    }

    [Fact]
    public void The_last_line_of_justified_right_to_left_text_sits_at_the_right()
    {
        var pdf = Rtl("p{margin:0;width:300px}",
            "<p style=\"text-align:justify\">Justified text that runs over two lines because it is long enough Last</p>");

        Assert.Equal(336.53f, X(pdf, "Justified"), 0.1f);
        Assert.Equal(391.17f, X(pdf, "because"), 0.1f);
    }

    // ---- bidirectional text ----

    [Fact]
    public void A_left_to_right_span_in_right_to_left_text_is_isolated_from_its_neighbours()
    {
        var pdf = Rtl("p{margin:0}", "<p>abc <span dir=\"ltr\">INV-1, 2</span> def</p>");

        // Without the isolate the "1, 2" would take the paragraph's direction and break the run apart.
        Assert.Equal(472.82f, X(pdf, "abc"), 0.1f);
        Assert.Equal(495.81f, X(pdf, "INV-1, 2"), 0.1f);
        Assert.True(X(pdf, "def") > X(pdf, "INV-1, 2"));
    }

    [Fact]
    public void A_bdo_overrides_the_order_of_its_letters()
    {
        var pdf = Rtl("p{margin:0}", "<p dir=\"ltr\">abc <bdo dir=\"rtl\">XYZ</bdo> def</p>");

        Assert.Equal(33.53f, X(pdf, "abc"), 0.1f);
        Assert.True(X(pdf, "ZYX") > X(pdf, "abc"));
        Assert.DoesNotContain("XYZ", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_bidi_override_paragraph_draws_its_letters_from_the_right()
    {
        var pdf = Rtl("p{margin:0}", "<p style=\"direction:rtl;unicode-bidi:bidi-override\">Over</p>");

        // Chrome kerns the reversed pairs a little differently, which moves the run about half a point.
        Assert.Equal(534.81f, X(pdf, "revO"), 0.75f);
    }

    [Fact]
    public void A_plaintext_paragraph_takes_its_direction_from_its_first_strong_letter()
    {
        var pdf = Rtl("p{margin:0}", "<p style=\"unicode-bidi:plaintext\">Plain words</p>");

        Assert.Equal(33.53f, X(pdf, "Plain words"), 0.1f);
    }

    [Fact]
    public void An_isolated_span_keeps_its_full_stop_on_its_own_side()
    {
        var isolated = Rtl("p{margin:0}", "<p>بحر <span dir=\"ltr\">ab.</span></p>");
        var bdi = Rtl("p{margin:0}", "<p>بحر <bdi>ab.</bdi></p>");
        var plain = Rtl("p{margin:0}", "<p>بحر <span>ab.</span></p>");

        // Isolated, "ab." reads left to right as one piece; left alone, the full stop is neutral and
        // takes the paragraph's direction, so it goes to the far left.
        Assert.Equal(525.45f, X(isolated, "ab."), 0.1f);
        Assert.Equal(525.45f, X(bdi, "ab."), 0.1f);
        Assert.Equal(525.43f, X(plain, "."), 0.1f);
        Assert.Equal(528.66f, X(plain, "ab"), 0.1f);
    }

    [Fact]
    public void An_embedding_reorders_its_text_where_a_bare_direction_does_not()
    {
        var embedded = Rtl("p{margin:0}", "<p style=\"direction:ltr\">xyz <span style=\"direction:rtl;unicode-bidi:embed\">ab.</span></p>");
        var bare = Rtl("p{margin:0}", "<p style=\"direction:ltr\">xyz <span style=\"direction:rtl\">ab.</span></p>");

        Assert.Equal(54.76f, X(embedded, "."), 0.1f);
        Assert.Equal(57.98f, X(embedded, "ab"), 0.1f);
        Assert.Equal(54.76f, X(bare, "ab."), 0.1f);
    }

    [Fact]
    public void The_marks_that_isolate_text_are_neither_drawn_nor_read_back()
    {
        var pdf = Rtl("p{margin:0}", "<p>abc <span dir=\"ltr\">INV</span> <bdi>x</bdi> &#x2067;q&#x2069; &#x200F;def</p>");

        var text = pdf.ExtractText();
        foreach (var mark in "\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069")
            Assert.DoesNotContain(mark, text);
    }

    // ---- boxes in a right-to-left parent ----

    [Fact]
    public void A_narrow_block_sits_at_the_right_until_its_right_margin_is_auto()
    {
        var pdf = Rtl("", "<div style=\"width:100px;background:rgb(255,0,0)\">Narrow</div>" +
            "<div style=\"width:100px;margin-right:auto;background:rgb(0,255,0)\">Pushed</div>");

        Assert.Equal(486.53f, Filled(pdf, "1 0 0").X, 0.1f);
        Assert.Equal(519.55f, X(pdf, "Narrow"), 0.1f);
        Assert.Equal(33.53f, Filled(pdf, "0 1 0").X, 0.1f);
        Assert.Equal(66.54f, X(pdf, "Pushed"), 0.1f);
    }

    [Fact]
    public void A_table_as_wide_as_its_content_sits_at_the_right()
    {
        var pdf = Rtl("", "<table style=\"border:1px solid\"><tr><td>AutoTable</td></tr></table>");

        Assert.Equal(502.16f, X(pdf, "AutoTable"), 0.1f);
    }

    [Fact]
    public void A_left_auto_margin_pushes_a_narrow_block_right_in_left_to_right_text()
    {
        var pdf = Rtl("", "<div dir=\"ltr\"><div style=\"width:100px;margin-left:auto\">LtrRight</div></div>");

        Assert.Equal(486.53f, X(pdf, "LtrRight"), 0.1f);
    }

    // ---- logical properties ----

    [Fact]
    public void Inline_start_and_end_are_the_right_and_left_of_right_to_left_text()
    {
        var pdf = Rtl("", "<div style=\"margin-inline-start:50px\">MarginStart</div>" +
            "<div style=\"padding-inline-end:50px;text-align:end\">PaddingEnd</div>" +
            "<div style=\"inline-size:100px;margin-inline-end:auto;background:rgb(0,0,255)\">Sized</div>" +
            "<div style=\"border-inline-start:6px solid rgb(255,0,0);padding-inline-start:4px\">Bordered</div>" +
            "<div dir=\"ltr\" style=\"margin-inline-start:50px\">LtrStart</div>");

        Assert.Equal(456.74f, X(pdf, "MarginStart"), 0.1f);
        Assert.Equal(71.03f, X(pdf, "PaddingEnd"), 0.1f);
        Assert.Equal(532.05f, X(pdf, "Sized"), 0.1f);
        Assert.Equal(486.53f, Filled(pdf, "0 0 1").X, 0.1f);
        Assert.Equal(501.23f, X(pdf, "Bordered"), 0.1f);
        Assert.Equal(71.03f, X(pdf, "LtrStart"), 0.1f);
    }

    [Fact]
    public void Of_a_logical_and_a_physical_margin_the_one_written_later_wins()
    {
        var pdf = Rtl("", "<div style=\"margin-inline-start:50px;margin-right:0\">Later</div>" +
            "<div style=\"margin-right:0;margin-inline-start:50px\">Earlier</div>");
        var plain = Rtl("", "<div>Later</div><div>Earlier</div>");

        Assert.Equal(X(plain, "Later"), X(pdf, "Later"), 0.1f);
        Assert.Equal(X(plain, "Earlier") - 37.5f, X(pdf, "Earlier"), 0.1f);
    }

    [Fact]
    public void Logical_values_that_do_not_parse_are_left_out()
    {
        var pdf = Rtl("", "<div style=\"margin-inline:;padding-inline-start:calc(;inset-inline:auto auto auto;border-inline-start:6px solid rgb(255,0,0) junk junk;direction:sideways;unicode-bidi:sometimes\">Broken</div>");
        var plain = Rtl("", "<div>Broken</div>");

        Assert.Equal(X(plain, "Broken"), X(pdf, "Broken"), 0.1f);
    }

    // ---- positioned, columns, floats ----

    [Fact]
    public void An_absolute_box_starts_at_the_right_and_drops_its_left_when_over_constrained()
    {
        var pdf = Rtl("", "<div style=\"position:relative;height:60px\">" +
            "<div style=\"position:absolute;top:0\">Static</div>" +
            "<div style=\"position:absolute;top:20px;left:10px;right:10px;width:100px\">Over</div>" +
            "<div style=\"position:absolute;top:40px;inset-inline-start:20px\">Inset</div></div>");

        Assert.Equal(530.68f, X(pdf, "Static"), 0.1f);
        Assert.Equal(526.83f, X(pdf, "Over"), 0.1f);
        Assert.Equal(518.19f, X(pdf, "Inset"), 0.1f);
    }

    [Fact]
    public void Columns_fill_from_the_right()
    {
        var pdf = Rtl("", "<div style=\"columns:3;column-gap:20px\">One<br>Two<br>Three</div>");

        Assert.Equal(537.96f, X(pdf, "One"), 0.1f);
        Assert.Equal(538.39f, X(pdf, "Two"), 0.1f);
        Assert.Equal(348.19f, X(pdf, "Three"), 0.1f);
    }

    [Fact]
    public void Text_beside_a_left_float_still_starts_at_the_right()
    {
        var pdf = Rtl("", "<p><span style=\"float:left;width:100px;height:30px\">Floated</span>Beside</p>");

        Assert.Equal(66.73f, X(pdf, "Floated"), 0.1f);
        Assert.Equal(523.96f, X(pdf, "Beside"), 0.1f);
    }

    [Fact]
    public void A_right_to_left_page_area_is_snapped_from_its_right_edge()
    {
        var pdf = Rtl("@page{margin:15mm}body{margin:0}", "<div>Edge</div>");

        Assert.Equal(524.32f, X(pdf, "Edge"), 0.1f);
    }
}
