using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The pictures of markup are read and decoded side by side before it is laid out. Which one finishes
/// first must not show in the file, and a picture that cannot be read is still left out.
/// </summary>
public sealed class HtmlPicturePreloadTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-preload-");

    public void Dispose() => _folder.Delete(recursive: true);

    private static int PictureCount(PdfInspector pdf) =>
        pdf.PageContents().Sum(content => Regex.Count(content, @" cm /\w+ Do Q"));

    /// <summary>Twenty-four pictures of every kind, each under a name of its own.</summary>
    private string Pictures()
    {
        string[] assets = ["circle-rgba.png", "circle-alpha.webp", "photo.webp", "photo.jpg", "gradient-rgb.png", "checker-palette.png", "logo.svg"];
        var html = new StringBuilder();
        for (var i = 0; i < 24; i++)
        {
            var asset = assets[i % assets.Length];
            var name = $"picture{i:00}{Path.GetExtension(asset)}";
            File.Copy(Asset(asset), Path.Combine(_folder.FullName, name), overwrite: true);
            html.Append(CultureInfo.InvariantCulture, $"<p>{i}</p><img src=\"{name}\" width=\"40\" height=\"40\">");
        }

        return html.ToString();
    }

    private byte[] Generate(string html) =>
        Document.Create(d => d.Page(p => p.Content().Html(html, o => o.BaseDirectory(_folder.FullName))))
            .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
            .GeneratePdf();

    [Fact]
    public void Every_picture_that_can_be_read_is_drawn_and_the_rest_are_left_out()
    {
        File.WriteAllBytes(Path.Combine(_folder.FullName, "damaged.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        var pictures = Pictures();

        var good = Inspect(Generate(pictures));
        var withBroken = Inspect(Generate(pictures + "<img src=\"damaged.png\"><img src=\"missing.png\">"));

        // The twenty-one that are not drawings; a drawing is drawn as the paths it is made of.
        Assert.Equal(21, PictureCount(good));
        Assert.Equal(21, PictureCount(withBroken));
    }

    [Fact]
    public void A_picture_shown_twice_is_read_and_embedded_once()
    {
        var pictures = Pictures();

        var once = Inspect(Generate(pictures));
        var twice = Inspect(Generate(pictures + "<img src=\"picture00.png\">"));

        Assert.Equal(PictureCount(once) + 1, PictureCount(twice));
        Assert.Equal(Regex.Count(once.Raw, "/Subtype/Image"), Regex.Count(twice.Raw, "/Subtype/Image"));
    }

    [Fact]
    public void The_file_comes_out_the_same_every_time()
    {
        var html = Pictures();
        var first = Generate(html);

        for (var i = 0; i < 5; i++)
            Assert.Equal(first, Generate(html));
    }

    [Fact]
    public async Task The_gate_lets_a_picture_larger_than_the_budget_through_alone()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var gate = new HtmlOptions.DecodeGate(100);

        var held = gate.Enter(1000);
        Assert.Equal(100, held);

        // Nothing else gets in until the large one is done.
        var second = Task.Run(() => gate.Enter(1), cancellation);
        Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(100, cancellation)));

        gate.Exit(held);
        Assert.Equal(1, await second.WaitAsync(TimeSpan.FromSeconds(10), cancellation));
    }

    [Fact]
    public void Small_pictures_share_the_budget()
    {
        var gate = new HtmlOptions.DecodeGate(100);

        Assert.Equal(40, gate.Enter(40));
        Assert.Equal(60, gate.Enter(60));
        Assert.Equal(0, gate.Enter(0));
    }
}
