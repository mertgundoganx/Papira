using System.Globalization;

namespace Papira.Svg;

/// <summary>
/// The colour functions of CSS Color 4 — <c>rgb()</c>, <c>hsl()</c>, <c>hwb()</c>, <c>lab()</c>, <c>lch()</c>,
/// <c>oklab()</c>, <c>oklch()</c> and <c>color()</c> — in the comma syntax of old and the space syntax with a
/// slash before the alpha. A PDF page is drawn in sRGB, so every colour is brought there, and a colour outside
/// what sRGB can show is clipped to the nearest it can, channel by channel, as Chrome prints it.
/// </summary>
internal static class CssColorFunctions
{
    /// <summary>
    /// The colour a function names and how much of it shows; false for one CSS would not accept, which is
    /// then ignored as a browser ignores it. <paramref name="text"/> is in lower case.
    /// </summary>
    public static bool TryParse(string text, out Color color, out float alpha)
    {
        color = default;
        alpha = 1;
        var open = text.IndexOf('(');
        if (open <= 0 || text.Length < open + 2 || text[^1] != ')')
            return false;

        var name = text[..open].Trim();
        if (!TrySplit(text[(open + 1)..^1], out var channels, out var alphaToken, out var legacy))
            return false;

        if (alphaToken != null)
        {
            if (Read(alphaToken, out var value, out var unit) is not { } kind || unit is not ("" or "%"))
                return false;

            alpha = (float)Math.Clamp(kind == Token.None ? 0 : unit == "%" ? value / 100 : value, 0, 1);
            if (legacy && kind == Token.None)
                return false;
        }

        double r, g, b;
        switch (name)
        {
            case "rgb" or "rgba":
                if (!TryRgb(channels, legacy, out r, out g, out b))
                    return false;

                break;
            case "hsl" or "hsla":
                if (!TryHsl(channels, legacy, out r, out g, out b))
                    return false;

                break;
            case "hwb" when !legacy:
                if (!TryHwb(channels, out r, out g, out b))
                    return false;

                break;
            case "lab" or "lch" or "oklab" or "oklch" when !legacy:
                if (!TryLab(name, channels, out r, out g, out b))
                    return false;

                break;
            case "color" when !legacy:
                if (!TryColorSpace(channels, out r, out g, out b))
                    return false;

                break;
            default:
                return false;
        }

        color = new Color(Byte(r), Byte(g), Byte(b));
        return true;
    }

    // ---- reading ----

    private enum Token : byte { Number, None }

    /// <summary>
    /// The channels and the alpha of a function: three or four values parted by commas, or by spaces with a
    /// slash before the alpha. A function given in commas is in the legacy syntax, which takes no <c>none</c>.
    /// </summary>
    private static bool TrySplit(string body, out List<string> channels, out string? alpha, out bool legacy)
    {
        channels = [];
        alpha = null;
        legacy = body.Contains(',', StringComparison.Ordinal);
        if (legacy)
        {
            if (body.Contains('/', StringComparison.Ordinal))
                return false;

            foreach (var part in body.Split(','))
            {
                var token = part.Trim();
                if (token.Length == 0 || token.AsSpan().ContainsAny(' ', '\t', '\n'))
                    return false;

                channels.Add(token);
            }

            if (channels.Count == 4)
            {
                alpha = channels[3];
                channels.RemoveAt(3);
            }

            return channels.Count == 3;
        }

        var slash = body.IndexOf('/', StringComparison.Ordinal);
        if (slash >= 0)
        {
            var after = body[(slash + 1)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (after.Length != 1 || body.IndexOf('/', slash + 1) >= 0)
                return false;

            alpha = after[0];
            body = body[..slash];
        }

        channels.AddRange(body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return channels.Count is 3 or 4;
    }

    /// <summary>A number with its unit — empty, <c>%</c> or an angle's — or <c>none</c>; null where it is neither.</summary>
    private static Token? Read(string token, out double value, out string unit)
    {
        value = 0;
        unit = "";
        if (token == "none")
            return Token.None;

        var end = 0;
        if (end < token.Length && token[end] is '+' or '-')
            end++;

        var digits = 0;
        while (end < token.Length && char.IsAsciiDigit(token[end]))
        {
            end++;
            digits++;
        }

        if (end < token.Length && token[end] == '.')
        {
            end++;
            while (end < token.Length && char.IsAsciiDigit(token[end]))
            {
                end++;
                digits++;
            }
        }

        if (digits == 0)
            return null;

        if (end + 1 < token.Length && token[end] == 'e' && (char.IsAsciiDigit(token[end + 1]) ||
            (token[end + 1] is '+' or '-' && end + 2 < token.Length && char.IsAsciiDigit(token[end + 2]))))
        {
            end += 2;
            while (end < token.Length && char.IsAsciiDigit(token[end]))
                end++;
        }

        if (!double.TryParse(token.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value))
            return null;

        unit = token[end..];
        return unit is "" or "%" or "deg" or "rad" or "grad" or "turn" ? Token.Number : null;
    }

    /// <summary>
    /// A channel: a number, or a percentage of <paramref name="hundred"/>; <c>none</c> is zero. Legacy
    /// syntax takes no <c>none</c>, and in it <paramref name="percent"/> says whether a percentage is wanted.
    /// </summary>
    private static bool TryChannel(string token, double hundred, out double value, bool? percent = null)
    {
        value = 0;
        if (Read(token, out var number, out var unit) is not { } kind)
            return false;

        if (kind == Token.None)
            return percent == null;

        if (unit is not ("" or "%") || (percent == true && unit != "%") || (percent == false && unit == "%"))
            return false;

        value = unit == "%" ? number / 100 * hundred : number;
        return true;
    }

    /// <summary>A hue in degrees: a number, or an angle in <c>deg</c>, <c>rad</c>, <c>grad</c> or <c>turn</c>.</summary>
    private static bool TryHue(string token, bool legacy, out double degrees)
    {
        degrees = 0;
        if (Read(token, out var number, out var unit) is not { } kind)
            return false;

        if (kind == Token.None)
            return !legacy;

        degrees = unit switch
        {
            "" or "deg" => number,
            "rad" => number * 180 / Math.PI,
            "grad" => number * 0.9,
            "turn" => number * 360,
            _ => double.NaN,
        };

        if (double.IsNaN(degrees))
            return false;

        degrees %= 360;
        if (degrees < 0)
            degrees += 360;

        return true;
    }

    // ---- the functions ----

    private static bool TryRgb(List<string> channels, bool legacy, out double r, out double g, out double b)
    {
        r = g = b = 0;
        if (channels.Count != 3)
            return false;

        // The legacy syntax gives all three as numbers or all three as percentages; the newer mixes them.
        bool? percent = legacy ? channels[0].EndsWith('%') : null;
        if (!TryChannel(channels[0], 255, out r, percent) || !TryChannel(channels[1], 255, out g, percent) ||
            !TryChannel(channels[2], 255, out b, percent))
        {
            return false;
        }

        (r, g, b) = (Math.Clamp(r, 0, 255) / 255, Math.Clamp(g, 0, 255) / 255, Math.Clamp(b, 0, 255) / 255);
        return true;
    }

    private static bool TryHsl(List<string> channels, bool legacy, out double r, out double g, out double b)
    {
        r = g = b = 0;
        if (channels.Count != 3 || !TryHue(channels[0], legacy, out var hue) ||
            !TryChannel(channels[1], 100, out var saturation, legacy ? true : null) ||
            !TryChannel(channels[2], 100, out var lightness, legacy ? true : null))
        {
            return false;
        }

        (r, g, b) = FromHsl(hue, Math.Clamp(saturation / 100, 0, 1), Math.Clamp(lightness / 100, 0, 1));
        return true;
    }

    private static bool TryHwb(List<string> channels, out double r, out double g, out double b)
    {
        r = g = b = 0;
        if (channels.Count != 3 || !TryHue(channels[0], legacy: false, out var hue) ||
            !TryChannel(channels[1], 100, out var white) || !TryChannel(channels[2], 100, out var black))
        {
            return false;
        }

        white = Math.Clamp(white / 100, 0, 1);
        black = Math.Clamp(black / 100, 0, 1);
        if (white + black >= 1)
        {
            var gray = white / (white + black);
            (r, g, b) = (gray, gray, gray);
            return true;
        }

        var (pr, pg, pb) = FromHsl(hue, 1, 0.5);
        var scale = 1 - white - black;
        (r, g, b) = (pr * scale + white, pg * scale + white, pb * scale + white);
        return true;
    }

    /// <summary>
    /// <c>lab()</c> and <c>lch()</c>, which are CIE Lab under the D50 white, and <c>oklab()</c> and
    /// <c>oklch()</c>; a percentage of lightness, of a and b and of chroma is a share of the reference range.
    /// </summary>
    private static bool TryLab(string name, List<string> channels, out double r, out double g, out double b)
    {
        r = g = b = 0;
        var ok = name.StartsWith("ok", StringComparison.Ordinal);
        var polar = name.EndsWith("ch", StringComparison.Ordinal);
        if (channels.Count != 3 || !TryChannel(channels[0], ok ? 1 : 100, out var lightness))
            return false;

        double first, second;
        if (polar)
        {
            if (!TryChannel(channels[1], ok ? 0.4 : 150, out var chroma) || !TryHue(channels[2], legacy: false, out var hue))
                return false;

            chroma = Math.Max(0, chroma);
            first = chroma * Math.Cos(hue * Math.PI / 180);
            second = chroma * Math.Sin(hue * Math.PI / 180);
        }
        else if (!TryChannel(channels[1], ok ? 0.4 : 125, out first) || !TryChannel(channels[2], ok ? 0.4 : 125, out second))
        {
            return false;
        }

        if (ok)
        {
            (r, g, b) = Encode(FromOklab(Math.Clamp(lightness, 0, 1), first, second));
            return true;
        }

        var xyz = FromLab(Math.Clamp(lightness, 0, 100), first, second);
        (r, g, b) = Encode(FromXyz65(D50ToD65(xyz)));
        return true;
    }

    /// <summary><c>color()</c>: a named colour space and its three channels, each a number from 0 to 1 or a percentage.</summary>
    private static bool TryColorSpace(List<string> channels, out double r, out double g, out double b)
    {
        r = g = b = 0;
        if (channels.Count != 4 || !TryChannel(channels[1], 1, out var c1) || !TryChannel(channels[2], 1, out var c2) ||
            !TryChannel(channels[3], 1, out var c3))
        {
            return false;
        }

        (double, double, double) linear;
        switch (channels[0])
        {
            case "srgb":
                (r, g, b) = (c1, c2, c3);
                return true;
            case "srgb-linear":
                linear = (c1, c2, c3);
                break;
            case "display-p3":
                linear = FromXyz65(Multiply(DisplayP3ToXyz, (SrgbDecode(c1), SrgbDecode(c2), SrgbDecode(c3))));
                break;
            case "a98-rgb":
                linear = FromXyz65(Multiply(A98ToXyz, (A98Decode(c1), A98Decode(c2), A98Decode(c3))));
                break;
            case "prophoto-rgb":
                linear = FromXyz65(D50ToD65(Multiply(ProPhotoToXyz, (ProPhotoDecode(c1), ProPhotoDecode(c2), ProPhotoDecode(c3)))));
                break;
            case "rec2020":
                linear = FromXyz65(Multiply(Rec2020ToXyz, (Rec2020Decode(c1), Rec2020Decode(c2), Rec2020Decode(c3))));
                break;
            case "xyz" or "xyz-d65":
                linear = FromXyz65((c1, c2, c3));
                break;
            case "xyz-d50":
                linear = FromXyz65(D50ToD65((c1, c2, c3)));
                break;
            default:
                return false;
        }

        (r, g, b) = Encode(linear);
        return true;
    }

    // ---- conversions, with the matrices CSS Color 4 gives ----

    private static (double R, double G, double B) FromHsl(double hue, double saturation, double lightness)
    {
        double Channel(double n)
        {
            var k = (n + hue / 30) % 12;
            var a = saturation * Math.Min(lightness, 1 - lightness);
            return lightness - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1));
        }

        return (Channel(0), Channel(8), Channel(4));
    }

    /// <summary>CIE Lab to XYZ, both under the D50 white.</summary>
    private static (double X, double Y, double Z) FromLab(double lightness, double a, double b)
    {
        const double Kappa = 24389.0 / 27;
        const double Epsilon = 216.0 / 24389;
        var f1 = (lightness + 16) / 116;
        var f0 = a / 500 + f1;
        var f2 = f1 - b / 200;
        var x = f0 * f0 * f0 > Epsilon ? f0 * f0 * f0 : (116 * f0 - 16) / Kappa;
        var y = lightness > Kappa * Epsilon ? f1 * f1 * f1 : lightness / Kappa;
        var z = f2 * f2 * f2 > Epsilon ? f2 * f2 * f2 : (116 * f2 - 16) / Kappa;
        return (x * 0.3457 / 0.3585, y, z * (1.0 - 0.3457 - 0.3585) / 0.3585);
    }

    /// <summary>OKLab to linear sRGB, by way of the cone responses it is built on.</summary>
    private static (double R, double G, double B) FromOklab(double lightness, double a, double b)
    {
        var l = lightness + 0.3963377773761749 * a + 0.2158037573099136 * b;
        var m = lightness - 0.1055613458156586 * a - 0.0638541728258133 * b;
        var s = lightness - 0.0894841775298119 * a - 1.2914855480194092 * b;
        (l, m, s) = (l * l * l, m * m * m, s * s * s);
        return (
            4.0767416360759583 * l - 3.3077115392580629 * m + 0.2309699031821043 * s,
            -1.2684379732850315 * l + 2.6097573492876882 * m - 0.3413193760026570 * s,
            -0.0041960761386756 * l - 0.7034186179359363 * m + 1.7076146940746117 * s);
    }

    private static readonly double[] BradfordD50ToD65 =
    [
        0.955473421488075, -0.02309845494876471, 0.06325924320057072,
        -0.0283697093338637, 1.0099953980813041, 0.021041441191917323,
        0.012314014864481998, -0.020507649298898964, 1.330365926242124,
    ];

    private static readonly double[] XyzToLinearSrgb =
    [
        3.2409699419045226, -1.537383177570094, -0.4986107602930034,
        -0.9692436362808796, 1.8759675015077202, 0.04155505740717559,
        0.05563007969699366, -0.20397695888897652, 1.0569715142428786,
    ];

    private static readonly double[] DisplayP3ToXyz =
    [
        0.4865709486482162, 0.26566769316909306, 0.1982172852343625,
        0.2289745640697488, 0.6917385218365064, 0.079286914093745,
        0.0, 0.04511338185890264, 1.043944368900976,
    ];

    private static readonly double[] A98ToXyz =
    [
        0.5766690429101305, 0.1855582379065463, 0.1882286462349947,
        0.29734497525053605, 0.6273635662554661, 0.07529145849399788,
        0.02703136138641234, 0.07068885253582723, 0.9913375368376388,
    ];

    private static readonly double[] ProPhotoToXyz =
    [
        0.7977604896723027, 0.13518583717574031, 0.0313493495815248,
        0.2880711282292934, 0.7118432178101014, 0.00008565396060525902,
        0.0, 0.0, 0.8251046025104601,
    ];

    private static readonly double[] Rec2020ToXyz =
    [
        0.6369580483012914, 0.14461690358620832, 0.1688809751641721,
        0.2627002120112671, 0.6779980715188708, 0.05930171646986196,
        0.0, 0.028072693049087428, 1.060985057710791,
    ];

    private static (double, double, double) Multiply(double[] m, (double A, double B, double C) v) => (
        m[0] * v.A + m[1] * v.B + m[2] * v.C,
        m[3] * v.A + m[4] * v.B + m[5] * v.C,
        m[6] * v.A + m[7] * v.B + m[8] * v.C);

    private static (double, double, double) D50ToD65((double X, double Y, double Z) xyz) => Multiply(BradfordD50ToD65, xyz);

    private static (double, double, double) FromXyz65((double X, double Y, double Z) xyz) => Multiply(XyzToLinearSrgb, xyz);

    private static double SrgbDecode(double value)
    {
        var magnitude = Math.Abs(value);
        return magnitude <= 0.04045 ? value / 12.92 : Math.CopySign(Math.Pow((magnitude + 0.055) / 1.055, 2.4), value);
    }

    private static double A98Decode(double value) => Math.CopySign(Math.Pow(Math.Abs(value), 563.0 / 256), value);

    private static double ProPhotoDecode(double value)
    {
        var magnitude = Math.Abs(value);
        return magnitude <= 16.0 / 512 ? value / 16 : Math.CopySign(Math.Pow(magnitude, 1.8), value);
    }

    private static double Rec2020Decode(double value)
    {
        const double Alpha = 1.09929682680944;
        const double Beta = 0.018053968510807;
        var magnitude = Math.Abs(value);
        return magnitude < Beta * 4.5 ? value / 4.5 : Math.CopySign(Math.Pow((magnitude + Alpha - 1) / Alpha, 1 / 0.45), value);
    }

    /// <summary>Linear sRGB written with the sRGB curve, as the values a colour of the page is given in.</summary>
    private static (double, double, double) Encode((double R, double G, double B) linear) =>
        (SrgbEncode(linear.R), SrgbEncode(linear.G), SrgbEncode(linear.B));

    private static double SrgbEncode(double value)
    {
        var magnitude = Math.Abs(value);
        return magnitude <= 0.0031308 ? value * 12.92 : Math.CopySign(1.055 * Math.Pow(magnitude, 1 / 2.4) - 0.055, value);
    }

    /// <summary>A channel from 0 to 1 as a byte; what lies outside sRGB is clipped to its edge.</summary>
    private static byte Byte(double value) =>
        double.IsFinite(value) ? (byte)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero) : (byte)0;
}
