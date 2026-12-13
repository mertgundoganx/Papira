using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// <see cref="Image.MaxDecodedPixels"/>: how large a picture Papira decodes. It is set for the whole process,
/// so these tests run on their own with the other hardening tests, and put it back when they are done.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public sealed class ImagePixelLimitTests : IDisposable
{
    private readonly long _original = Image.MaxDecodedPixels;

    public void Dispose() => Image.MaxDecodedPixels = _original;

    private static byte[] Asset(string name) => File.ReadAllBytes(TestDocuments.Asset(name));

    [Fact]
    public void The_default_is_sixty_four_million_pixels()
    {
        Assert.Equal(64_000_000, _original);
    }

    [Theory]
    [InlineData("circle-rgba.png")]   // transparency, which becomes a mask of its own
    [InlineData("circle-alpha.webp")]
    [InlineData("photo.webp")]
    public void A_picture_that_has_to_be_decoded_is_held_to_the_limit(string name)
    {
        Image.MaxDecodedPixels = 256 * 120;

        var exception = Assert.Throws<InvalidDataException>(() => Image.FromBytes(Asset(name)));
        Assert.Contains("MaxDecodedPixels", exception.Message);
    }

    [Theory]
    [InlineData("gradient-rgb.png")]
    [InlineData("photo.jpg")]
    public void A_picture_embedded_as_it_is_is_not(string name)
    {
        Image.MaxDecodedPixels = 100;

        var image = Image.FromBytes(Asset(name));
        Assert.Equal(320 * 120, image.Width * image.Height);
        Assert.Contains("/Subtype/Image", Inspect(Generate(c => c.Image(image))).Raw);
    }

    [Fact]
    public void A_picture_at_the_limit_is_decoded()
    {
        Image.MaxDecodedPixels = 256 * 256;

        var image = Image.FromBytes(Asset("circle-rgba.png"));
        Assert.Contains("/SMask", Inspect(Generate(c => c.Image(image))).Raw);
    }

    [Fact]
    public void A_picture_in_markup_over_the_limit_is_left_out()
    {
        Image.MaxDecodedPixels = 1000;
        var data = Convert.ToBase64String(Asset("circle-rgba.png"));

        var pdf = Inspect(Generate(c => c.Html($"<p>Logo:</p><img src=\"data:image/png;base64,{data}\">")));
        Assert.DoesNotContain("/Subtype/Image", pdf.Raw);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData((1L << 27) + 1)]
    public void A_limit_of_nothing_or_beyond_what_a_decoder_can_hold_is_refused(long value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Image.MaxDecodedPixels = value);
        Assert.Equal(_original, Image.MaxDecodedPixels);
    }
}
