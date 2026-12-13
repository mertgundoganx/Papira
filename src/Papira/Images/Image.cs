using System.IO.Compression;
using Papira.Images;

namespace Papira;

/// <summary>
/// A JPEG, PNG or WebP image. Create once and reuse: the PDF-ready encoding is computed lazily a single
/// time and shared by every document that uses this instance (thread-safe).
/// </summary>
public sealed class Image
{
    /// <summary>The most <see cref="MaxDecodedPixels"/> may be: what keeps every buffer of a decoder below 2 GB.</summary>
    internal const long PixelLimit = 1L << 27;

    private static long _maxDecodedPixels = 64_000_000;

    private readonly Lazy<EncodedImage> _encoded;

    /// <summary>
    /// The largest picture, in pixels, that Papira decodes: a PNG with transparency or interlacing, or a
    /// WebP. Decoding takes some five to nine bytes a pixel while it lasts, so a picture whose header
    /// states more is turned away with <see cref="InvalidDataException"/> as it is created, before any of
    /// it is decoded — in markup it is left out. JPEG pictures, and PNG pictures without transparency or
    /// interlacing, are embedded as they are and are not held to this.
    /// <para>
    /// Default: 64 000 000 (8000 × 8000), some 350 to 600 MB at the peak of decoding the largest picture.
    /// Lower it for a service that draws pictures it did not make; raise it, up to 134 217 728, for large
    /// pictures you trust. It applies to the whole process, and to pictures created after it is set.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive or more than 134 217 728.</exception>
    public static long MaxDecodedPixels
    {
        get => Interlocked.Read(ref _maxDecodedPixels);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, PixelLimit);
            Interlocked.Exchange(ref _maxDecodedPixels, value);
        }
    }

    /// <summary>
    /// About how many bytes decoding the picture holds at its peak; nothing for one embedded as it is.
    /// Pictures decoded side by side are held to a budget by it.
    /// </summary>
    internal long DecodeCost { get; }

    private Image(int width, int height, EncodedImage encoded)
    {
        (Width, Height) = (width, height);
        _encoded = new Lazy<EncodedImage>(() => encoded);
    }

    private Image(byte[] data)
    {
        try
        {
            if (JpegDecoder.IsJpeg(data))
            {
                var info = JpegDecoder.ReadInfo(data);
                (Width, Height) = (info.Width, info.Height);
                _encoded = new Lazy<EncodedImage>(() => Guard(() => JpegDecoder.Encode(data, info)));
            }
            else if (PngDecoder.IsPng(data))
            {
                var png = PngDecoder.ReadInfo(data);
                (Width, Height) = (png.Width, png.Height);
                DecodeCost = PngDecoder.NeedsDecoding(png) ? (long)png.Width * png.Height * (png.Channels * Math.Max(1, png.BitDepth / 8) + png.Channels + 1) : 0;
                _encoded = new Lazy<EncodedImage>(() => Guard(() => PngDecoder.Encode(png, CompressionLevel.Optimal)));
            }
            else if (WebpDecoder.IsWebp(data))
            {
                var webp = WebpDecoder.ReadInfo(data);
                (Width, Height) = (webp.Width, webp.Height);
                DecodeCost = (long)webp.Width * webp.Height * 6;
                _encoded = new Lazy<EncodedImage>(() => Guard(() => WebpDecoder.Encode(webp, CompressionLevel.Optimal)));
            }
            else
            {
                throw new NotSupportedException("Unsupported image format. Papira supports JPEG, PNG and WebP.");
            }
        }
        catch (Exception e) when (IsDamage(e))
        {
            throw Damaged(e);
        }
    }

    /// <summary>
    /// Runs a decoder so that a slip it did not foresee in damaged data, such as an index out of range,
    /// still surfaces as <see cref="InvalidDataException"/> like every other malformed picture.
    /// </summary>
    private static EncodedImage Guard(Func<EncodedImage> decode)
    {
        try
        {
            return decode();
        }
        catch (Exception e) when (IsDamage(e))
        {
            throw Damaged(e);
        }
    }

    private static bool IsDamage(Exception e) =>
        e is IndexOutOfRangeException or ArgumentException or OverflowException;

    private static InvalidDataException Damaged(Exception inner) => new("The image data is damaged.", inner);

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    internal float AspectRatio => (float)Height / Width;

    internal EncodedImage Encoded => _encoded.Value;

    /// <summary>
    /// A picture made of one grey value a pixel, for the shades Papira draws itself — the soft edge of
    /// a shadow, say. The samples run from the top left, a row at a time.
    /// </summary>
    internal static Image FromGrey(byte[] samples, int width, int height) => new(width, height, new EncodedImage
    {
        Width = width,
        Height = height,
        Data = Pdf.PdfWriter.Deflate(samples, CompressionLevel.Optimal),
        Filter = "FlateDecode",
        BitsPerComponent = 8,
        ColorSpace = buffer => buffer.Ascii("/DeviceGray"),
    });

    /// <summary>Creates an image from JPEG, PNG or WebP data. The data is copied.</summary>
    /// <exception cref="NotSupportedException">The format or a variant of it is not supported.</exception>
    /// <exception cref="InvalidDataException">The data is malformed.</exception>
    public static Image FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Image(data.AsSpan().ToArray());
    }

    public static Image FromFile(string path) => new(File.ReadAllBytes(path));

    public static Image FromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new Image(copy.ToArray());
    }
}
