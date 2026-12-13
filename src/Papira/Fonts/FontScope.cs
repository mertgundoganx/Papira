using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Papira.Fonts;

/// <summary>
/// Fonts that only part of the work can see: the fonts of one document (<see cref="Document.WithFont(byte[])"/>),
/// or of one piece of markup (<see cref="HtmlOptions.Font(string, byte[])"/> and the <c>@font-face</c> rules of
/// its style sheets). Text looks a family up in its scopes first — the markup's, then the document's — and
/// only then among the fonts registered with <see cref="FontManager"/>, so two documents written at the same
/// time may each call a different font "Brand" without either seeing the other's.
/// </summary>
/// <remarks>
/// A scope may sit inside another, as the fonts of one piece of markup sit inside those its options name;
/// a family is looked up from the innermost scope outwards. Within a scope a face is chosen by the rules
/// <see cref="FontManager"/> uses. All members are thread-safe.
/// </remarks>
internal sealed class FontScope(FontScope? parent = null)
{
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<(string Family, int Weight, bool Italic), ResolvedFont?> _cache = new();

    // Replaced as a whole on every change, as FontManager's registry is, so a lookup never sees one half made.
    private Dictionary<string, FontSource[]> _families = new(StringComparer.OrdinalIgnoreCase);
    private int _version;

    /// <summary>The scope a family is looked up in when this one does not have it.</summary>
    public FontScope? Parent { get; } = parent;

    /// <summary>True when neither this scope nor any it sits inside holds a font.</summary>
    public bool IsEmpty
    {
        get
        {
            for (var scope = this; scope != null; scope = scope.Parent)
            {
                if (Volatile.Read(ref scope._families).Count > 0)
                    return false;
            }

            return true;
        }
    }

    /// <summary>The families of this scope and of those it sits inside, innermost first.</summary>
    public IEnumerable<string> Families
    {
        get
        {
            for (var scope = this; scope != null; scope = scope.Parent)
            {
                foreach (var family in Volatile.Read(ref scope._families).Keys)
                    yield return family;
            }
        }
    }

    /// <summary>
    /// Adds every face of a font, each under the family its file names, or under <paramref name="family"/>
    /// when one is given. Returns how many faces were added.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public int Add(byte[] data, string? family = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (family != null && string.IsNullOrWhiteSpace(family))
            throw new ArgumentException("Family name must not be empty.", nameof(family));

        var faces = FontCache.Load(data);
        Store(faces.Select(face => face.Info with { Family = family ?? face.Info.Family }).Zip(faces));
        return faces.Count;
    }

    /// <summary>
    /// Adds a font under a family, a weight and a slant of the caller's choosing, whatever its file says —
    /// which is what an <c>@font-face</c> rule does. Of a collection only the first face is taken.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public void Add(string family, FontWeight weight, bool italic, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentNullException.ThrowIfNull(data);

        var face = FontCache.Load(data)[0];
        Store([(face.Info with { Family = family, Weight = (int)weight, Italic = italic }, face)]);
    }

    /// <summary>
    /// Adds a face already read — one of a font file, or one the system has — under a family, a weight and a
    /// slant of the caller's choosing, which is what an <c>@font-face</c> rule does with what it names.
    /// </summary>
    public void Add(string family, FontWeight weight, bool italic, TrueTypeFont face)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentNullException.ThrowIfNull(face);
        Store([(face.Info with { Family = family, Weight = (int)weight, Italic = italic }, face)]);
    }

    /// <summary>
    /// Adds a font as <see cref="Add(string, FontWeight, bool, byte[])"/> does, and leaves it out where it is
    /// not a font Papira can read: a style sheet that names a broken font is laid out without it, as a
    /// browser lays it out. Returns whether the font was added.
    /// </summary>
    public bool TryAdd(string family, FontWeight weight, bool italic, byte[] data)
    {
        if (string.IsNullOrWhiteSpace(family) || data == null)
            return false;

        try
        {
            Add(family, weight, italic, data);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException)
        {
            return false;
        }
    }

    private void Store(IEnumerable<(FontFaceInfo Info, TrueTypeFont Face)> faces)
    {
        lock (_lock)
        {
            var next = new Dictionary<string, FontSource[]>(_families, StringComparer.OrdinalIgnoreCase);
            foreach (var (info, face) in faces)
            {
                var existing = next.TryGetValue(info.Family, out var list) ? list : [];

                // A face added later takes the place of one of the same weight and slant, as registering does.
                next[info.Family] = existing
                    .Where(source => source.Info.Weight != info.Weight || source.Info.Italic != info.Italic)
                    .Append(new FontSource(info, () => face))
                    .ToArray();
            }

            Volatile.Write(ref _families, next);
            Interlocked.Increment(ref _version);
            _cache.Clear();
        }
    }

    /// <summary>
    /// The face of a family closest to the weight and slant asked for, from the innermost scope that has the
    /// family at all: a family a scope holds hides one of the same name further out, whatever its faces.
    /// </summary>
    public bool TryResolve(string family, FontWeight weight, bool italic, out ResolvedFont resolved)
    {
        for (var scope = this; scope != null; scope = scope.Parent)
        {
            if (scope.TryResolveOwn(family, (int)weight, italic, out resolved))
                return true;
        }

        resolved = default;
        return false;
    }

    private bool TryResolveOwn(string family, int weight, bool italic, out ResolvedFont resolved)
    {
        // The version is read before the families: a font added in between then makes the result count as
        // out of date, rather than one worked out from the families before it being kept as current.
        var version = Volatile.Read(ref _version);
        var families = Volatile.Read(ref _families);
        if (families.Count == 0 || !families.TryGetValue(family, out var candidates))
        {
            resolved = default;
            return false;
        }

        var key = (family, weight, italic);
        if (!_cache.TryGetValue(key, out var cached))
        {
            cached = FontManager.TryPick(candidates, weight, italic, out var picked) ? picked : null;

            // A result worked out while a font was being added may already be out of date, and one stored
            // just as a font was added may have missed the clearing of the cache that came with it.
            if (Volatile.Read(ref _version) == version)
            {
                _cache[key] = cached;
                if (Volatile.Read(ref _version) != version)
                    _cache.TryRemove(key, out _);
            }
        }

        resolved = cached ?? default;
        return cached != null;
    }
}

/// <summary>
/// The fonts already read, by their content. The same font is often handed over again and again — the
/// brand font of a tenant goes with every document written for it — and reading it means unpacking a web
/// font and parsing its tables; with this each distinct file is read once. It also makes the same file the
/// same font, so a document that is given it twice embeds it once.
/// </summary>
internal static class FontCache
{
    // A few dozen fonts cover the tenants of a busy process; the bytes bound what the cache alone keeps
    // alive, since the fonts in use are held by their scopes and the registry in any case. A font is
    // counted at the size it unpacks to, which is what it holds: a web font of a few hundred bytes may
    // unpack to tens of megabytes.
    private const int MaxEntries = 64;
    private const long MaxBytes = 256L << 20;

    /// <summary>
    /// The largest font kept once it has been read. A font larger still is read again each time it is
    /// handed over: the largest real fonts, whole CJK families, stay below it, and a few fonts made to be
    /// large cannot push every other font out of the cache.
    /// </summary>
    private const long MaxEntryBytes = MaxBytes / 8;

    /// <summary>
    /// How many files that are not fonts Papira can read are remembered, so that one handed over again
    /// and again — a style sheet may name the same broken file thousands of times — is unpacked only once.
    /// </summary>
    private const int MaxFailures = 256;

    private static readonly object Lock = new();
    private static readonly Dictionary<Key, Entry> Entries = [];
    private static readonly LinkedList<Key> Order = new();
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, bool NotSupported, string Message)>> Failures = [];
    private static readonly LinkedList<(Key Key, bool NotSupported, string Message)> FailureOrder = new();
    private static long _bytes;

    /// <summary>
    /// The faces of a font file: a .ttf, .otf, .ttc, .woff or .woff2. The data is not kept: what is kept is
    /// a copy, or the OpenType file a web font unpacks to.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public static IReadOnlyList<TrueTypeFont> Load(ReadOnlySpan<byte> data)
    {
        var key = new Key(SHA256.HashData(data), data.Length);
        Entry entry;
        lock (Lock)
        {
            if (Failures.TryGetValue(key, out var failure))
            {
                FailureOrder.Remove(failure);
                FailureOrder.AddLast(failure);
                throw failure.Value.NotSupported
                    ? new NotSupportedException(failure.Value.Message)
                    : new InvalidDataException(failure.Value.Message);
            }

            if (Entries.TryGetValue(key, out entry!))
            {
                Order.Remove(entry.Node);
                Order.AddLast(entry.Node);
            }
            else
            {
                var copy = data.ToArray();
                entry = new Entry(new LinkedListNode<Key>(key), new Lazy<IReadOnlyList<TrueTypeFont>>(() => Parse(copy)), data.Length);
                Entries[key] = entry;
                Order.AddLast(entry.Node);
                _bytes += entry.Size;
                Trim();
            }
        }

        IReadOnlyList<TrueTypeFont> faces;
        try
        {
            faces = entry.Faces.Value;
        }
        catch (Exception exception)
        {
            // A file that cannot be read is not kept: it would only stand in the way of fonts that can. What
            // was wrong with it is remembered instead.
            lock (Lock)
            {
                if (Entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                    Remove(key, entry);

                if (exception is InvalidDataException or NotSupportedException)
                    Remember(key, exception);
            }

            throw;
        }

        lock (Lock)
        {
            // Once read, the font is counted at the size it unpacked to.
            if (!entry.Unpacked && Entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
            {
                var size = Math.Max(data.Length, faces[0].Data.Length);
                _bytes += size - entry.Size;
                entry.Size = size;
                entry.Unpacked = true;
                if (size > MaxEntryBytes)
                    Remove(key, entry);
                else
                    Trim();
            }
        }

        return faces;
    }

    private static IReadOnlyList<TrueTypeFont> Parse(byte[] data)
    {
        var faces = TrueTypeFont.LoadAll(data);
        if (faces.Count == 0)
            throw new NotSupportedException("The font file contains no faces with outlines Papira can draw.");

        return faces;
    }

    private static void Remember(Key key, Exception exception)
    {
        if (Failures.ContainsKey(key))
            return;

        var node = FailureOrder.AddLast((key, exception is NotSupportedException, exception.Message));
        Failures[key] = node;
        if (FailureOrder.Count > MaxFailures)
        {
            Failures.Remove(FailureOrder.First!.Value.Key);
            FailureOrder.RemoveFirst();
        }
    }

    private static void Trim()
    {
        while (Order.Count > 1 && (Order.Count > MaxEntries || _bytes > MaxBytes))
        {
            var oldest = Order.First!.Value;
            Remove(oldest, Entries[oldest]);
        }
    }

    private static void Remove(Key key, Entry entry)
    {
        Entries.Remove(key);
        Order.Remove(entry.Node);
        _bytes -= entry.Size;
    }

    private sealed class Entry(LinkedListNode<Key> node, Lazy<IReadOnlyList<TrueTypeFont>> faces, long size)
    {
        public LinkedListNode<Key> Node { get; } = node;

        public Lazy<IReadOnlyList<TrueTypeFont>> Faces { get; } = faces;

        /// <summary>The bytes the entry is counted at: those handed over until it is read, then those it unpacked to.</summary>
        public long Size { get; set; } = size;

        public bool Unpacked { get; set; }
    }

    /// <summary>A file is known by a cryptographic hash of its bytes, which two different files never share.</summary>
    private readonly struct Key(byte[] hash, int length) : IEquatable<Key>
    {
        private readonly byte[] _hash = hash;
        private readonly int _length = length;

        public bool Equals(Key other) => _length == other._length && _hash.AsSpan().SequenceEqual(other._hash);

        public override bool Equals(object? obj) => obj is Key other && Equals(other);

        public override int GetHashCode() => BitConverter.ToInt32(_hash, 0);
    }
}
