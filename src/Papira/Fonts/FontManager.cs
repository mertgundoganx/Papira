using System.Collections.Concurrent;
using Papira.Fonts;

namespace Papira;

/// <summary>
/// Process-wide registry of fonts available to documents. Papira ships with the Lato family (SIL OFL) as default font,
/// and with a font of symbols Lato lacks (<see cref="SymbolFontFamily"/>), so documents render identically on every
/// machine, including minimal Docker images without fonts. All members are thread-safe.
/// </summary>
public static class FontManager
{
    /// <summary>Family used when a text style does not specify one.</summary>
    public const string DefaultFontFamily = "Lato";

    /// <summary>
    /// The bundled family of symbols — stars, check marks, arrows, shapes, boxes, mathematical signs and the
    /// like, from the Noto fonts (SIL OFL) — that characters no other font of a text has are taken from. It
    /// is tried last of all, after the text's own fallbacks and every font given to the document or
    /// registered, so any of those that has a character draws it instead.
    /// </summary>
    public const string SymbolFontFamily = "Papira Symbols";

    private const string SymbolFontResource = "Papira.Symbols.PapiraSymbols.woff2";

    private static readonly object RegistrationLock = new();
    private static readonly object SystemScanLock = new();
    private static readonly ConcurrentDictionary<(string Family, int Weight, bool Italic), ResolvedFont> ResolveCache = new();
    private static readonly ConcurrentDictionary<(string Family, int Weight, bool Italic), ResolvedFont?> ExactCache = new();

    // Replaced as a whole on every change; readers never see a collection being modified.
    private static Dictionary<string, FontSource[]> _registered = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, FontSource[]>? _system;
    private static int _version;
    private static volatile bool _useSystemFonts = true;
    private static string[] _fallbackFamilies = [];

    static FontManager()
    {
        var assembly = typeof(FontManager).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("Papira.Fonts.", StringComparison.Ordinal))
                continue;

            using var stream = assembly.GetManifestResourceStream(name)!;
            RegisterCore(ReadAll(stream), null);
        }

        // Most documents never need a symbol Lato lacks, so the symbol font is unpacked only the first
        // time one does.
        var symbols = new FontFaceInfo(SymbolFontFamily, (int)FontWeight.Normal, false, true);
        _registered[SymbolFontFamily] = [new FontSource(symbols, () =>
        {
            using var stream = assembly.GetManifestResourceStream(SymbolFontResource)!;
            return TrueTypeFont.Load(ReadAll(stream));
        })];
    }

    /// <summary>
    /// When a requested family is not registered, look it up among the fonts installed on the machine.
    /// Defaults to <c>true</c>.
    /// </summary>
    public static bool UseSystemFonts
    {
        get => _useSystemFonts;
        set
        {
            _useSystemFonts = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Families used, in order, for characters missing from a text's own font and its fallbacks
    /// (for example <c>["Noto Sans Arabic", "Noto Sans SC"]</c>). Registered fonts are tried after these.
    /// Families must be registered or installed on the machine.
    /// </summary>
    public static IReadOnlyList<string> FallbackFontFamilies
    {
        get => Volatile.Read(ref _fallbackFamilies);
        set => Volatile.Write(ref _fallbackFamilies, value?.ToArray() ?? []);
    }

    /// <summary>Registers every face of a font file: .ttf, .otf, .ttc, .woff or .woff2.</summary>
    /// <exception cref="InvalidDataException">The file is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public static void RegisterFont(string path) => RegisterCore(File.ReadAllBytes(path), null);

    /// <summary>Registers every face of a font (.ttf, .otf, .ttc, .woff or .woff2) read from <paramref name="stream"/>.</summary>
    public static void RegisterFont(Stream stream) => RegisterCore(ReadAll(stream), null);

    /// <summary>Registers every face of a font (.ttf, .otf, .ttc, .woff or .woff2). The data is copied.</summary>
    public static void RegisterFont(byte[] data) => RegisterCore(NotNull(data), null);

    /// <summary>Registers a font file under a custom family name, regardless of the name stored in the file.</summary>
    public static void RegisterFontWithCustomName(string familyName, string path) =>
        RegisterCore(File.ReadAllBytes(path), familyName);

    /// <summary>Registers a font under a custom family name, regardless of the name stored in the file.</summary>
    public static void RegisterFontWithCustomName(string familyName, Stream stream) =>
        RegisterCore(ReadAll(stream), familyName);

    /// <summary>Registers a font under a custom family name. The data is copied.</summary>
    public static void RegisterFontWithCustomName(string familyName, byte[] data) =>
        RegisterCore(NotNull(data), familyName);

    /// <summary>
    /// Registers all .ttf, .otf, .ttc, .woff and .woff2 fonts in a directory (recursively). Files that are not valid
    /// or supported fonts are skipped. Returns the number of faces registered.
    /// </summary>
    public static int RegisterFontsFromDirectory(string directory)
    {
        var count = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        var files = Directory.EnumerateFiles(directory, "*", options).Where(file =>
            Path.GetExtension(file).ToUpperInvariant() is ".TTF" or ".OTF" or ".TTC" or ".WOFF" or ".WOFF2");

        foreach (var file in files)
        {
            try
            {
                count += RegisterCore(File.ReadAllBytes(file), null);
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // Skip broken, unsupported or unreadable files.
            }
        }

        return count;
    }

    /// <summary>Names of explicitly registered families (including the built-in ones).</summary>
    public static IReadOnlyCollection<string> RegisteredFamilies => Volatile.Read(ref _registered).Keys.ToArray();

    private static int RegisterCore(byte[] data, string? customFamily)
    {
        if (customFamily != null && string.IsNullOrWhiteSpace(customFamily))
            throw new ArgumentException("Family name must not be empty.", nameof(customFamily));

        // Read through the cache, so that a file registered here and handed to a document as well is the
        // same font in both, and embedded once.
        var faces = FontCache.Load(data);

        lock (RegistrationLock)
        {
            var next = new Dictionary<string, FontSource[]>(_registered, StringComparer.OrdinalIgnoreCase);
            foreach (var face in faces)
            {
                var family = customFamily ?? face.Info.Family;
                var info = face.Info with { Family = family };
                var existing = next.TryGetValue(family, out var list) ? list : [];

                next[family] = existing
                    .Where(source => source.Info.Weight != info.Weight || source.Info.Italic != info.Italic)
                    .Append(new FontSource(info, () => face))
                    .ToArray();
            }

            Volatile.Write(ref _registered, next);
        }

        Invalidate();
        return faces.Count;
    }

    private static void Invalidate()
    {
        Interlocked.Increment(ref _version);
        ResolveCache.Clear();
        ExactCache.Clear();
    }

    /// <summary>
    /// The face a style is drawn with. The fonts of the markup the text belongs to come first, then those of
    /// the document, and only then the registered and installed ones, which substitute the default font for
    /// a family none of them has. Where the style names families to stand in for its own, they are looked
    /// for in turn before that.
    /// </summary>
    internal static ResolvedFont Resolve(TextStyle style)
    {
        var weight = style.Weight ?? FontWeight.Normal;
        var italic = style.IsItalic ?? false;
        if (style is { Family: { } family, Substitutes: { } substitutes })
        {
            if (TryResolveFamily(style, family, weight, italic, out var found))
                return found;

            foreach (var substitute in substitutes)
            {
                if (TryResolveFamily(style, substitute, weight, italic, out found))
                    return found;
            }
        }

        return TryResolveScoped(style, style.Family ?? DefaultFontFamily, weight, italic, out var scoped)
            ? scoped
            : Resolve(style.Family, weight, italic);
    }

    /// <summary>
    /// Resolves a family that must exist for the text of <paramref name="style"/>: in the fonts of its
    /// markup or document, or registered or installed. Never substitutes the default font.
    /// </summary>
    internal static bool TryResolveFamily(TextStyle style, string family, FontWeight weight, bool italic, out ResolvedFont resolved) =>
        TryResolveScoped(style, family, weight, italic, out resolved) || TryResolveFamily(family, weight, italic, out resolved);

    private static bool TryResolveScoped(TextStyle style, string family, FontWeight weight, bool italic, out ResolvedFont resolved)
    {
        resolved = default;
        return (style.MarkupFonts?.TryResolve(family, weight, italic, out resolved) ?? false) ||
               (style.DocumentFonts?.TryResolve(family, weight, italic, out resolved) ?? false);
    }

    /// <summary>
    /// Fallback families for a style, in priority order: the families that stand in for its own, the style's
    /// own fallbacks, the global fallbacks, the families of its markup and of its document, then every other registered family, and the bundled
    /// symbols last. The style's primary family is excluded.
    /// </summary>
    internal static IEnumerable<string> FallbackCandidates(TextStyle style)
    {
        var primary = style.Family ?? DefaultFontFamily;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primary };
        var ordered = (style.Substitutes ?? [])
            .Concat(style.FallbackFamilies ?? [])
            .Concat(FallbackFontFamilies)
            .Concat(style.MarkupFonts?.Families ?? [])
            .Concat(style.DocumentFonts?.Families ?? [])
            .Concat(Volatile.Read(ref _registered).Keys.Where(family => !IsSymbolFamily(family)))
            .Append(SymbolFontFamily);

        foreach (var family in ordered)
        {
            if (seen.Add(family))
                yield return family;
        }
    }

    // Registered before any font of the application is, the bundled symbols would otherwise come before
    // them all; they are only for what no font that was chosen can draw.
    private static bool IsSymbolFamily(string family) =>
        string.Equals(family, SymbolFontFamily, StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves a family that must exist (registered or installed); unlike <see cref="Resolve(string, FontWeight, bool)"/>, never substitutes the default font.</summary>
    internal static bool TryResolveFamily(string family, FontWeight weight, bool italic, out ResolvedFont resolved)
    {
        var key = (family, (int)weight, italic);
        if (!ExactCache.TryGetValue(key, out var cached))
        {
            var version = Volatile.Read(ref _version);
            cached = ResolveExact(family, (int)weight, italic);
            if (Volatile.Read(ref _version) == version)
            {
                ExactCache[key] = cached;
                if (Volatile.Read(ref _version) != version)
                    ExactCache.TryRemove(key, out _);
            }
        }

        resolved = cached ?? default;
        return cached != null;
    }

    private static ResolvedFont? ResolveExact(string family, int weight, bool italic)
    {
        Volatile.Read(ref _registered).TryGetValue(family, out var candidates);
        if (candidates == null && UseSystemFonts)
            GetSystemFonts().TryGetValue(family, out candidates);

        return candidates != null && TryPick(candidates, weight, italic, out var resolved) ? resolved : null;
    }

    internal static ResolvedFont Resolve(string? family, FontWeight weight, bool italic)
    {
        var key = (family ?? DefaultFontFamily, (int)weight, italic);
        if (ResolveCache.TryGetValue(key, out var cached))
            return cached;

        var version = Volatile.Read(ref _version);
        var resolved = ResolveCore(key.Item1, key.Item2, italic);

        // Don't cache a result computed while fonts were being registered.
        if (Volatile.Read(ref _version) == version)
        {
            ResolveCache[key] = resolved;

            // Registration may have cleared the cache between the check and the store.
            if (Volatile.Read(ref _version) != version)
                ResolveCache.TryRemove(key, out _);
        }

        return resolved;
    }

    private static ResolvedFont ResolveCore(string family, int weight, bool italic)
    {
        var registered = Volatile.Read(ref _registered);
        registered.TryGetValue(family, out var candidates);

        if (candidates == null && UseSystemFonts)
            GetSystemFonts().TryGetValue(family, out candidates);

        if (candidates != null && TryPick(candidates, weight, italic, out var resolved))
            return resolved;

        if (!TryPick(registered[DefaultFontFamily], weight, italic, out resolved))
            throw new InvalidOperationException("The built-in default font could not be loaded.");

        return resolved;
    }

    /// <summary>Picks the closest face; faces that fail to load (e.g. corrupt files) are skipped.</summary>
    internal static bool TryPick(FontSource[] candidates, int weight, bool italic, out ResolvedFont resolved)
    {
        var ordered = candidates
            .Where(c => c.Info.HasOutlines)
            .OrderBy(c => c.Info.Italic == italic ? 0 : 1)
            .ThenBy(c => Math.Abs(c.Info.Weight - weight))
            .ThenBy(c => weight > 400 ? -c.Info.Weight : c.Info.Weight);

        foreach (var candidate in ordered)
        {
            if (!candidate.TryGetFont(out var font))
                continue;

            var fakeBold = weight >= 600 && candidate.Info.Weight < 550;
            var fakeItalic = italic && !candidate.Info.Italic;
            resolved = new ResolvedFont(font, fakeBold, fakeItalic);
            return true;
        }

        resolved = default;
        return false;
    }

    private static Dictionary<string, FontSource[]> GetSystemFonts()
    {
        var system = Volatile.Read(ref _system);
        if (system != null)
            return system;

        // A separate lock: scanning takes a while and must not block registration or lookups of registered fonts.
        lock (SystemScanLock)
        {
            system = _system;
            if (system != null)
                return system;

            var result = new Dictionary<string, List<FontSource>>(StringComparer.OrdinalIgnoreCase);
            var files = SystemFontDirectories()
                .Where(Directory.Exists)
                .SelectMany(EnumerateFontFiles)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Parallel.ForEach(files, file =>
            {
                List<FontFaceInfo> infos;
                try
                {
                    using var handle = File.OpenHandle(file);
                    var length = RandomAccess.GetLength(handle);
                    infos = TrueTypeFont.ReadFaceInfos((offset, count) =>
                    {
                        count = (int)Math.Clamp(length - offset, 0, count);
                        var buffer = new byte[count];
                        var read = RandomAccess.Read(handle, buffer, offset);
                        return read == count ? buffer : buffer[..read];
                    });
                }
                catch (Exception)
                {
                    return; // unreadable or malformed font file
                }

                for (var faceIndex = 0; faceIndex < infos.Count; faceIndex++)
                {
                    var info = infos[faceIndex];
                    if (!info.HasOutlines)
                        continue;

                    var index = faceIndex;
                    var source = new FontSource(info, () => TrueTypeFont.Load(File.ReadAllBytes(file), index));
                    lock (result)
                    {
                        if (!result.TryGetValue(info.Family, out var list))
                            result[info.Family] = list = [];
                        list.Add(source);
                    }
                }
            });

            system = result.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            Volatile.Write(ref _system, system);
            return system;
        }
    }

    private static IEnumerable<string> SystemFontDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows())
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/System/Library/Fonts";
            yield return "/Library/Fonts";
            yield return Path.Combine(home, "Library", "Fonts");
        }
        else
        {
            yield return "/usr/share/fonts";
            yield return "/usr/local/share/fonts";
            yield return Path.Combine(home, ".fonts");
            yield return Path.Combine(home, ".local", "share", "fonts");
        }
    }

    private static IEnumerable<string> EnumerateFontFiles(string directory)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        return Directory.EnumerateFiles(directory, "*.tt?", options)
            .Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase));
    }

    // The cache keeps a copy of what it reads, so the caller's array is never held on to.
    private static byte[] NotNull(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data;
    }

    private static byte[] ReadAll(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}

internal sealed class FontSource(FontFaceInfo info, Func<TrueTypeFont> loader)
{
    private readonly Lazy<TrueTypeFont?> _font = new(() =>
    {
        try
        {
            return loader();
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public FontFaceInfo Info { get; } = info;

    public bool TryGetFont(out TrueTypeFont font)
    {
        font = _font.Value!;
        return font != null;
    }
}

internal readonly record struct ResolvedFont(TrueTypeFont Font, bool FakeBold, bool FakeItalic);
