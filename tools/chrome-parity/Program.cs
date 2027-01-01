using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using ChromeParity;
using Papira;

string project = ProjectFolder();
string templates = Path.Combine(project, "templates");
string output = Path.Combine(project, "output");
string? chrome = Environment.GetEnvironmentVariable("CHROME_PATH");
string? results = null;
int worst = 0;

if (args.Length % 2 != 0)
    return Usage();

for (int i = 0; i < args.Length; i++)
{
    string Value() => args[++i];
    switch (args[i])
    {
        case "--chrome": chrome = Value(); break;
        case "--templates": templates = Path.GetFullPath(Value()); break;
        case "--output": output = Path.GetFullPath(Value()); break;
        case "--results": results = Path.GetFullPath(Value()); break;
        case "--worst" when int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out worst): i++; break;
        default:
            return Usage();
    }
}

chrome ??= Browser.Find();
if (chrome is null || !File.Exists(chrome))
{
    Console.Error.WriteLine("Chrome was not found. Pass --chrome <path to the executable> or set CHROME_PATH.");
    return 2;
}

if (!Directory.Exists(templates) || Directory.GetFiles(templates, "*.html").Length == 0)
{
    Console.Error.WriteLine($"There are no .html files in {templates}.");
    return 2;
}

Directory.CreateDirectory(output);
string fonts = FontFaces(Path.Combine(project, "..", "..", "src", "Papira", "Resources", "Fonts"));
string version = Browser.Version(chrome);

var table = new StringBuilder();
table.AppendLine("| Template | Pages, Chrome | Pages, Papira | Words, Chrome | Words, Papira | Matched | On another page | Across: median | 95th | max | Down: median | 95th | max |");
table.AppendLine("| --- | --: | --: | --: | --: | --: | --: | --: | --: | --: | --: | --: | --: |");

var details = new StringBuilder();
var total = new List<Pair>();
int chromeWords = 0, papiraWords = 0, samePages = 0, count = 0;

foreach (string template in Directory.GetFiles(templates, "*.html").Order(StringComparer.Ordinal))
{
    string name = Path.GetFileNameWithoutExtension(template);
    string html = File.ReadAllText(template);
    if (!html.Contains("<!-- fonts -->", StringComparison.Ordinal))
        Console.Error.WriteLine($"{name}: no <!-- fonts --> comment, so Lato is not embedded and the comparison depends on the machine.");

    // Both read this one file, with the same font files inside it.
    string page = Path.Combine(output, name + ".html");
    string chromePdf = Path.Combine(output, name + ".chrome.pdf");
    string papiraPdf = Path.Combine(output, name + ".papira.pdf");
    File.WriteAllText(page, html.Replace("<!-- fonts -->", fonts, StringComparison.Ordinal));

    Browser.Print(chrome, page, chromePdf);
    Document.FromHtmlFile(page).GeneratePdf(papiraPdf);

    PdfText expected = PdfText.Read(chromePdf);
    PdfText actual = PdfText.Read(papiraPdf);
    if (expected.OtherFonts.Count > 0 || actual.OtherFonts.Count > 0)
        details.AppendLine(CultureInfo.InvariantCulture, $"- `{name}`: fonts other than Lato were used. Chrome: {List(expected.OtherFonts)}; Papira: {List(actual.OtherFonts)}.");

    Comparison comparison = Comparison.Of(expected.Words, actual.Words);
    Pair[] same = [.. comparison.Pairs.Where(pair => pair.SamePage)];
    int moved = comparison.Pairs.Count - same.Length;

    table.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {expected.Pages.Count} | {actual.Pages.Count} | {expected.Words.Count} | {actual.Words.Count} | {comparison.Pairs.Count} | {moved} | {Distances(same)} |");

    for (int i = 0; i < Math.Min(expected.Pages.Count, actual.Pages.Count); i++)
    {
        var (w, h) = expected.Pages[i];
        var (w2, h2) = actual.Pages[i];
        if (Math.Abs(w - w2) > 0.01 || Math.Abs(h - h2) > 0.01)
        {
            details.AppendLine(FormattableString.Invariant($"- `{name}`: page {i + 1} is {w:0.##} x {h:0.##} pt in Chrome and {w2:0.##} x {h2:0.##} pt in Papira."));
            break;
        }
    }

    if (comparison.OnlyExpected.Count > 0)
        details.AppendLine(CultureInfo.InvariantCulture, $"- `{name}`: only in Chrome: {Sample(comparison.OnlyExpected)}.");
    if (comparison.OnlyActual.Count > 0)
        details.AppendLine(CultureInfo.InvariantCulture, $"- `{name}`: only in Papira: {Sample(comparison.OnlyActual)}.");

    if (worst > 0)
    {
        Console.Error.WriteLine($"{name}, furthest apart (page, word, across, down; positive is right of or below Chrome):");
        foreach (Pair pair in same.OrderByDescending(pair => Math.Max(Math.Abs(pair.Across), Math.Abs(pair.Down))).Take(worst))
            Console.Error.WriteLine(FormattableString.Invariant($"  {pair.Expected.Page,3}  {pair.Expected.Text,-24} {pair.Across,8:0.00} {pair.Down,8:0.00}   Chrome at {pair.Expected.X:0.0}, {pair.Expected.Y:0.0}"));
    }

    count++;
    chromeWords += expected.Words.Count;
    papiraWords += actual.Words.Count;
    samePages += expected.Pages.Count == actual.Pages.Count ? 1 : 0;
    total.AddRange(comparison.Pairs);
}

Pair[] placed = [.. total.Where(pair => pair.SamePage)];
table.AppendLine(CultureInfo.InvariantCulture, $"| **All** | | | {chromeWords} | {papiraWords} | {total.Count} | {total.Count - placed.Length} | {Distances(placed)} |");

var report = new StringBuilder();
report.AppendLine(CultureInfo.InvariantCulture, $"- Date: {DateTime.UtcNow:yyyy-MM-dd}");
report.AppendLine(CultureInfo.InvariantCulture, $"- Papira: {typeof(Document).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}");
report.AppendLine(CultureInfo.InvariantCulture, $"- Browser: {version}");
report.AppendLine(CultureInfo.InvariantCulture, $"- System: {RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, {RuntimeInformation.FrameworkDescription}");
report.AppendLine();
report.AppendLine("Distances are in points (1/72 inch).");
report.AppendLine();
report.Append(table);
report.AppendLine();
report.AppendLine(CultureInfo.InvariantCulture, $"Same number of pages in {samePages} of {count} templates.");
if (details.Length > 0)
{
    report.AppendLine();
    report.AppendLine("Other differences:");
    report.AppendLine();
    report.Append(details);
}

Console.Write(report);
if (results is not null)
    File.WriteAllText(results, "# Results\n\nWritten by the tool; see [README.md](README.md) for how the numbers are made.\n\n" + report);
return 0;

static int Usage()
{
    Console.Error.WriteLine("Options: --chrome <path> --templates <folder> --output <folder> --results <file.md> --worst <count>");
    return 2;
}

static string Distances(Pair[] pairs)
{
    return $"{Three(pair => pair.Across)} | {Three(pair => pair.Down)}";

    string Three(Func<Pair, double> distance)
    {
        double[] sorted = [.. pairs.Select(pair => Math.Abs(distance(pair))).Order()];
        return sorted.Length == 0 ? "- | - | -" : $"{At(0.5)} | {At(0.95)} | {At(1)}";

        // Nearest rank: always a distance that was measured.
        string At(double share) => sorted[Math.Max(0, (int)Math.Ceiling(share * sorted.Length) - 1)].ToString("0.00", CultureInfo.InvariantCulture);
    }
}

static string List(IReadOnlyCollection<string> names) => names.Count == 0 ? "none" : string.Join(", ", names);

static string Sample(List<Word> words) =>
    string.Join(", ", words.Take(12).Select(word => $"`{word.Text}` (page {word.Page})")) + (words.Count > 12 ? $" and {words.Count - 12} more" : "");

static string FontFaces(string folder)
{
    var css = new StringBuilder("<style>\n");
    foreach (var (file, weight, style) in new[] { ("Regular", 400, "normal"), ("Bold", 700, "normal"), ("Italic", 400, "italic"), ("BoldItalic", 700, "italic") })
    {
        string data = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(folder, $"Lato-{file}.ttf")));
        css.Append(CultureInfo.InvariantCulture, $"@font-face {{ font-family: Lato; font-weight: {weight}; font-style: {style}; src: url(data:font/ttf;base64,{data}) format(\"truetype\"); }}\n");
    }

    return css.Append("</style>").ToString();
}

static string ProjectFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
