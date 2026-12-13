using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// A link inside the folder the markup may read from that leads out of it. The links are real ones made
/// on the disk; where the system does not let the tests make them (Windows without the right to), the
/// tests are skipped.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public sealed class HtmlLinkContainmentTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-links-");
    private readonly string _base;
    private readonly string _outside;

    public HtmlLinkContainmentTests()
    {
        var picture = File.ReadAllBytes(Asset("circle-rgba.png"));
        _base = _folder.CreateSubdirectory("templates").FullName;
        _outside = _folder.CreateSubdirectory("private").FullName;
        File.WriteAllBytes(Path.Combine(_base, "logo.png"), picture);
        File.WriteAllBytes(Path.Combine(_outside, "secret.png"), picture);
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private static int PictureCount(string html, string folder) =>
        Inspect(Generate(c => c.Html(html, o => o.BaseDirectory(folder))))
            .PageContents().Sum(content => Regex.Count(content, @" cm /\w+ Do Q"));

    private static void Link(string path, string target, bool directory = false)
    {
        try
        {
            if (directory)
                Directory.CreateSymbolicLink(path, target);
            else
                File.CreateSymbolicLink(path, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Assert.Skip($"The system does not let the tests make a link: {exception.Message}");
        }
    }

    [Fact]
    public void A_link_to_a_file_outside_the_folder_is_not_read()
    {
        Link(Path.Combine(_base, "logo-link.png"), Path.Combine(_outside, "secret.png"));

        Assert.Equal(0, PictureCount("<img src=\"logo-link.png\">", _base));
    }

    [Fact]
    public void A_relative_link_that_climbs_out_of_the_folder_is_not_read()
    {
        Link(Path.Combine(_base, "logo-link.png"), Path.Combine("..", "private", "secret.png"));

        Assert.Equal(0, PictureCount("<img src=\"logo-link.png\">", _base));
    }

    [Fact]
    public void A_folder_linked_from_outside_is_not_read_through()
    {
        Link(Path.Combine(_base, "shared"), _outside, directory: true);

        Assert.Equal(0, PictureCount("<img src=\"shared/secret.png\">", _base));
    }

    [Fact]
    public void A_link_to_a_link_that_leads_out_is_followed_to_its_end()
    {
        Link(Path.Combine(_base, "inner.png"), Path.Combine(_outside, "secret.png"));
        Link(Path.Combine(_base, "outer.png"), "inner.png");

        Assert.Equal(0, PictureCount("<img src=\"outer.png\">", _base));
    }

    [Fact]
    public void Links_that_go_round_in_a_circle_are_given_up_on()
    {
        Link(Path.Combine(_base, "a.png"), "b.png");
        Link(Path.Combine(_base, "b.png"), "a.png");

        Assert.Equal(0, PictureCount("<img src=\"a.png\">", _base));
    }

    [Fact]
    public void A_link_that_stays_inside_the_folder_is_read()
    {
        Directory.CreateDirectory(Path.Combine(_base, "images"));
        Link(Path.Combine(_base, "images", "logo.png"), Path.Combine("..", "logo.png"));

        Assert.Equal(1, PictureCount("<img src=\"images/logo.png\">", _base));
    }

    [Fact]
    public void A_folder_that_is_itself_reached_through_a_link_is_read_from()
    {
        var linked = Path.Combine(_folder.FullName, "current");
        Link(linked, _base, directory: true);

        Assert.Equal(1, PictureCount("<img src=\"logo.png\">", linked));
        Assert.Equal(0, PictureCount("<img src=\"../private/secret.png\">", linked));
    }
}
