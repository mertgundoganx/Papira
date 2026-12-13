using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Where the address in a <c>url()</c> of a style sheet leads: from the sheet it is written in, as CSS
/// says, not from the document. The folders these tests build were printed by Chrome from the same files:
/// it drew the picture behind the boxes asserted to have one here, and behind no other.
/// </summary>
public sealed class CssAddressTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-address-");

    public CssAddressTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "img"));
        File.WriteAllBytes(Path.Combine(_folder.FullName, "img", "bg.png"), RemoteFetchIsolationTests.Png());
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private void Write(string name, string text)
    {
        var path = Path.Combine(_folder.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>How many pictures the markup drew, laid out with the folder as its base.</summary>
    private int Pictures(string html) =>
        Inspect(Generate(c => c.Html(html, o => o.BaseDirectory(_folder.FullName)))).Raw.Split("/Subtype/Image").Length - 1;

    [Fact]
    public void A_picture_a_linked_sheet_names_is_found_beside_the_sheet()
    {
        Write("css/site.css", ".hero { background-image: url(../img/bg.png); height: 75px; width: 150px }");

        Assert.Equal(1, Pictures("""<link rel="stylesheet" href="css/site.css"><div class="hero">A</div>"""));
    }

    [Fact]
    public void A_picture_a_linked_sheet_names_is_not_found_beside_the_markup()
    {
        // From css/site.css, "img/bg.png" is css/img/bg.png, which is not there.
        Write("css/site.css", ".hero { background-image: url(\"img/bg.png\"); height: 75px; width: 150px }");

        Assert.Equal(0, Pictures("""<link rel="stylesheet" href="css/site.css"><div class="hero">B</div>"""));
    }

    [Fact]
    public void A_picture_an_imported_sheet_names_is_found_beside_the_imported_sheet()
    {
        Write("css/site.css", "@import \"parts/boxes.css\";");
        Write("css/parts/boxes.css", ".a { background: url('../../img/bg.png') no-repeat; height: 37.5px; width: 75px }");

        Assert.Equal(1, Pictures("""<link rel="stylesheet" href="css/site.css"><div class="a">A</div>"""));
    }

    [Fact]
    public void A_picture_a_sheet_in_the_markup_or_given_as_data_names_is_found_beside_the_markup()
    {
        var data = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(".b { background-image: url(img/bg.png); height: 37.5px }"));

        Assert.Equal(1, Pictures($"""<link rel="stylesheet" href="data:text/css;base64,{data}"><div class="b">B</div>"""));
        Assert.Equal(1, Pictures("""<style>.c { background-image: url(img/bg.png); height: 37.5px }</style><div class="c">C</div>"""));
    }

    [Fact]
    public void A_picture_a_sheet_names_is_still_only_read_inside_the_folder_of_the_markup()
    {
        // From css/site.css, three levels up is outside the folder.
        Write("css/site.css", ".hero { background-image: url(../../../img/bg.png); height: 75px }");

        Assert.Equal(0, Pictures("""<link rel="stylesheet" href="css/site.css"><div class="hero">A</div>"""));
    }
}
