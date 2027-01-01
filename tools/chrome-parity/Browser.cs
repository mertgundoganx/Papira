using System.Diagnostics;

namespace ChromeParity;

/// <summary>Finds Chrome and has it print a file, as a person would from the command line.</summary>
internal static class Browser
{
    public static string? Find()
    {
        string[] candidates =
        [
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Chromium.app/Contents/MacOS/Chromium",
            "/usr/bin/google-chrome",
            "/usr/bin/google-chrome-stable",
            "/usr/bin/chromium",
            "/usr/bin/chromium-browser",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
        ];
        return Array.Find(candidates, File.Exists);
    }

    public static string Version(string chrome) =>
        // On Windows --version opens a window instead of answering; the file itself says.
        OperatingSystem.IsWindows()
            ? "Chrome " + FileVersionInfo.GetVersionInfo(chrome).ProductVersion
            : Run(chrome, ["--version"]).Trim();

    public static void Print(string chrome, string html, string pdf)
    {
        File.Delete(pdf);

        // A profile of its own, so that no extension, setting or open window takes part.
        string profile = Directory.CreateTempSubdirectory("chrome-parity-").FullName;
        try
        {
            Run(chrome,
            [
                "--headless",
                "--disable-gpu",
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-extensions",
                "--user-data-dir=" + profile,
                "--no-pdf-header-footer",
                "--print-to-pdf=" + pdf,
                new Uri(html).AbsoluteUri,
            ]);
        }
        finally
        {
            try
            {
                Directory.Delete(profile, recursive: true);
            }
            catch (IOException)
            {
                // Chrome can take a moment to let go of its files; the system clears its temporary folder.
            }
        }

        if (!File.Exists(pdf))
            throw new InvalidOperationException($"Chrome wrote no PDF for {html}.");
    }

    private static string Run(string file, string[] arguments)
    {
        var start = new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{file} did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{Path.GetFileName(file)} did not finish within a minute.");
        }

        return process.ExitCode == 0
            ? output.Result
            : throw new InvalidOperationException($"{Path.GetFileName(file)} ended with code {process.ExitCode}: {error.Result}");
    }
}
