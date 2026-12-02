using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Free.Shared.Pdf;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>
/// An in-memory font collection for one document snapshot. Nothing is installed, written to disk,
/// renamed, or added to the system font collection. Only an exact embedded family/style is selected.
/// </summary>
internal sealed class DocumentEmbeddedFontScope : IDisposable
{
    private static readonly ConditionalWeakTable<FontFamily, FamilyRegistrationLease> FamilyLeases = new();
    private readonly EmbeddedFont[] _sources;
    private readonly Registration _registration;
    private readonly List<string> _diagnostics = [];
    private int _disposed;

    internal DocumentEmbeddedFontScope(IReadOnlyList<EmbeddedFont> sources)
    {
        _sources = sources.Select(font => new EmbeddedFont(font.Family,
            font.Regular?.ToArray(), font.Bold?.ToArray(), font.Italic?.ToArray(), font.BoldItalic?.ToArray())).ToArray();
        var manager = FontManager.Current;
        var collection = new DocumentFontCollection(new Uri("fonts:freew-document-" + Guid.NewGuid().ToString("N")));
        foreach (var font in _sources)
        {
            foreach (var face in Enum.GetValues<PdfFontFace>())
            {
                var bytes = Bytes(font, face);
                if (bytes is not { Length: > 0 }) continue;
                GlyphTypeface? glyph = null;
                try
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    // This loader is never globally registered. Its public stream API supplies
                    // Avalonia's actual platform face without depending on internal locator APIs.
                    var loader = new FontLoader();
                    if (!loader.TryAddGlyphTypeface(stream, out glyph) || glyph is null)
                        throw new InvalidDataException("The font stream is not a supported font.");
                    if ((!SameFamily(glyph.FamilyName, font.Family) && !SameFamily(glyph.TypographicFamilyName, font.Family))
                        || glyph.Style != Style(face) || glyph.Weight != Weight(face)
                        || glyph.Stretch != FontStretch.Normal || glyph.FontSimulations != FontSimulations.None)
                        throw new InvalidDataException("The font metadata does not match the declared family/style.");
                    if (!collection.Add(font.Family.Trim(), face, glyph, bytes))
                        throw new InvalidDataException("The document has duplicate embedded family/style entries.");
                    // This glyph can escape into lazy formatting, shaping, and retained render data.
                    // Collection removal must therefore NOT dispose it (see DocumentFontCollection).
                    glyph = null;
                }
                catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException)
                {
                    Diagnostic($"Embedded font '{font.Family}' ({face}) was not used: {error.Message}");
                }
                finally
                {
                    glyph?.Dispose();
                }
            }
        }
        _registration = new Registration(manager, collection);
    }

    ~DocumentEmbeddedFontScope() => Release();

    internal IReadOnlyList<string> Diagnostics => _diagnostics.ToArray();
    internal Uri CollectionKey => _registration.Key;
    internal bool ContainsFamily(string? family) => _sources.Any(font => SameFamily(font.Family, family));

    private DocumentEmbeddedFontScope(DocumentEmbeddedFontScope source)
    {
        _sources = source._sources;
        _registration = source._registration;
        _diagnostics = source._diagnostics;
        _registration.AddReference();
        GC.KeepAlive(source);
    }

    internal DocumentEmbeddedFontScope Share() => new(this);

    internal bool Matches(IReadOnlyList<EmbeddedFont> fonts) => fonts.Count == _sources.Length
        && fonts.Zip(_sources).All(pair => pair.First.Family == pair.Second.Family
            && Enum.GetValues<PdfFontFace>().All(face => EqualBytes(Bytes(pair.First, face), Bytes(pair.Second, face))));

    internal FontFamily? Resolve(string? family, PdfFontFace face)
    {
        if (string.IsNullOrWhiteSpace(family)) return null;
        if (!_registration.Collection.HasFace(family.Trim(), face))
        {
            if (ContainsFamily(family))
                Diagnostic($"Embedded font '{family.Trim()}' has no usable {face} face; using the existing platform fallback.");
            return null;
        }
        // A fresh object (or a weakly cached one) is essential. The collection's own enumeration
        // objects must never be keys in FamilyLeases, or FontManager would keep its registration alive.
        var result = _registration.Family(family.Trim());
        GC.KeepAlive(this);
        return result;
    }

    internal string? PdfFamily(string? authored, GlyphTypeface selected)
    {
        var entry = _registration.Collection.Find(selected);
        return entry?.PdfSource;
    }

    internal Stream? Open(string? family, PdfFontFace face)
    {
        if (_registration.Collection.OpenPdfSource(family, face) is { } source) return source;
        var prefix = _registration.Key + "#";
        if (family is null || !family.StartsWith(prefix, StringComparison.Ordinal)) return null;
        return _registration.Collection.Open(family[prefix.Length..], face);
    }

    internal IDisposable Retain()
    {
        var result = _registration.Retain();
        GC.KeepAlive(this);
        return result;
    }
    internal void Diagnostic(string message)
    {
        if (!_diagnostics.Contains(message, StringComparer.Ordinal)) _diagnostics.Add(message);
    }

    public void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _registration?.Release();
    }

    internal static PdfFontFace Face(bool bold, bool italic) => (bold, italic) switch
    {
        (true, true) => PdfFontFace.BoldItalic,
        (true, false) => PdfFontFace.Bold,
        (false, true) => PdfFontFace.Italic,
        _ => PdfFontFace.Regular,
    };

    private static FontStyle Style(PdfFontFace face) => face is PdfFontFace.Italic or PdfFontFace.BoldItalic
        ? FontStyle.Italic : FontStyle.Normal;
    private static FontWeight Weight(PdfFontFace face) => face is PdfFontFace.Bold or PdfFontFace.BoldItalic
        ? FontWeight.Bold : FontWeight.Normal;
    private static bool SameFamily(string? first, string? second) =>
        string.Equals(first?.Trim(), second?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static bool EqualBytes(byte[]? first, byte[]? second) => first is null ? second is null
        : second is not null && first.AsSpan().SequenceEqual(second);
    private static byte[]? Bytes(EmbeddedFont font, PdfFontFace face) => face switch
    {
        PdfFontFace.Bold => font.Bold,
        PdfFontFace.Italic => font.Italic,
        PdfFontFace.BoldItalic => font.BoldItalic,
        _ => font.Regular,
    };

    private sealed class Registration
    {
        private readonly FontManager _manager;
        private readonly Dictionary<string, WeakReference<FontFamily>> _families = new(StringComparer.OrdinalIgnoreCase);
        private int _references = 1;
        internal Registration(FontManager manager, DocumentFontCollection collection)
        {
            _manager = manager;
            Collection = collection;
            manager.AddFontCollection(collection);
        }
        internal DocumentFontCollection Collection { get; }
        internal Uri Key => Collection.Key;
        internal FontFamily Family(string family)
        {
            if (_families.TryGetValue(family, out var weak) && weak.TryGetTarget(out var found)) return found;
            var result = new FontFamily(Key + "#" + family);
            FamilyLeases.Add(result, new FamilyRegistrationLease(this));
            _families[family] = new WeakReference<FontFamily>(result);
            return result;
        }
        internal IDisposable Retain()
        {
            AddReference();
            return new RegistrationLease(this);
        }
        internal void AddReference() => Interlocked.Increment(ref _references);
        internal void Release()
        {
            if (Interlocked.Decrement(ref _references) == 0) _manager.RemoveFontCollection(Key);
        }
    }

    private sealed class RegistrationLease(Registration registration) : IDisposable
    {
        private Registration? _registration = registration;
        public void Dispose() => Interlocked.Exchange(ref _registration, null)?.Release();
    }

    // Lazy FormattedText/TextLayout can retain a family after document replacement. Its identity
    // keeps lookup registration alive until the lazy consumer is unreachable, without a timer or
    // any strong FontManager -> scope/view/document reference. Native fonts have a separate lifetime.
    private sealed class FamilyRegistrationLease
    {
        private readonly IDisposable _lease;
        internal FamilyRegistrationLease(Registration registration) => _lease = registration.Retain();
        ~FamilyRegistrationLease() => _lease.Dispose();
    }

    private sealed record Entry(string Family, PdfFontFace Face, GlyphTypeface Glyph, byte[] Bytes)
    {
        // The layout lookup URI is deliberately view-specific; exported draw-op identity instead
        // follows the exact font bytes, so caller-supplied XPS overlays survive an unchanged reload.
        internal string PdfSource { get; } = "fonts:freew-embedded-face-"
            + Convert.ToHexStringLower(SHA256.HashData(Bytes)) + "-" + Face + "#" + Family.Trim().ToUpperInvariant();
        private readonly object _shaperLock = new();
        private ITextShaperTypeface? _shaper;
        private bool _retired;

        internal GlyphTypeface? ForFormatting()
        {
            lock (_shaperLock)
            {
                if (_retired) return null;
                // GlyphTypeface's own lazy setter is not atomic. Capture the single owned shaper
                // before publishing this face, so concurrent first lookups cannot lose an HB owner.
                _shaper ??= Glyph.TextShaperTypeface;
                return Glyph;
            }
        }

        internal void RetireShaping()
        {
            lock (_shaperLock)
            {
                _retired = true;
                // HarfBuzz's table callback holds a strong GCHandle back to this glyph. Finalizing
                // Skia alone cannot break that native/managed cycle. No lazy creation on retirement.
                _shaper?.Dispose();
                _shaper = null;
            }
        }
    }

    private sealed class FontLoader : FontCollectionBase
    {
        public override Uri Key { get; } = new("fonts:freew-stream-loader-" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Unregistering relinquishes LOOKUP ownership only. FontCollectionBase.Dispose eagerly disposes
    /// every typeface, which is unsafe for already-recorded render data. Pinned Avalonia.Skia's
    /// GlyphRunImpl retains SkiaTypeface, which retains the owning SKTypeface; SkiaSharp finalizes
    /// that native handle after the last managed consumer dies. Its global handle registry is weak.
    /// Thus both DrawingGroup and compositor replay remain valid after this collection is removed.
    /// Never change this to eager GlyphTypeface.Dispose for an escaped face.
    /// </summary>
    private sealed class DocumentFontCollection(Uri key) : IFontCollection
    {
        // Add is construction-only, before Registration publishes this collection. Every published
        // state and its arrays stay immutable, so lookup/enumeration can retain a stable snapshot.
        private sealed record CollectionState(Entry[] Entries, FontFamily[] Families);
        private static readonly CollectionState Empty = new([], []);
        private CollectionState _state = Empty;

        public Uri Key => key;
        public int Count => Volatile.Read(ref _state).Families.Length;
        public FontFamily this[int index] => Volatile.Read(ref _state).Families[index];
        internal bool Add(string family, PdfFontFace face, GlyphTypeface glyph, byte[] bytes)
        {
            var state = Volatile.Read(ref _state);
            if (state.Entries.Any(entry => SameFamily(entry.Family, family) && entry.Face == face)) return false;
            Entry[] entries = [.. state.Entries, new Entry(family, face, glyph, bytes)];
            var families = entries.Select(item => item.Family).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new FontFamily(Key + "#" + name)).ToArray();
            Volatile.Write(ref _state, new CollectionState(entries, families));
            return true;
        }
        internal bool HasFace(string family, PdfFontFace face) => Find(family, face) is not null;
        private Entry? Find(string family, PdfFontFace face) => Volatile.Read(ref _state).Entries.FirstOrDefault(entry =>
            SameFamily(entry.Family, family) && entry.Face == face);
        internal Entry? Find(GlyphTypeface glyph) => Volatile.Read(ref _state).Entries.FirstOrDefault(entry => ReferenceEquals(entry.Glyph, glyph));
        internal Stream? Open(string family, PdfFontFace face) => Find(family, face) is { } entry
            ? new MemoryStream(entry.Bytes, writable: false) : null;
        internal Stream? OpenPdfSource(string? source, PdfFontFace face) =>
            Volatile.Read(ref _state).Entries.FirstOrDefault(entry => entry.Face == face && entry.PdfSource == source) is { } found
                ? new MemoryStream(found.Bytes, writable: false) : null;
        public bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight,
            FontStretch stretch, [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            var state = Volatile.Read(ref _state);
            glyphTypeface = stretch == FontStretch.Normal ? state.Entries.FirstOrDefault(entry =>
                SameFamily(entry.Family, familyName) && Style(entry.Face) == style && Weight(entry.Face) == weight)?.ForFormatting() : null;
            return glyphTypeface is not null;
        }
        public bool TryGetNearestMatch(string familyName, FontStyle style, FontWeight weight,
            FontStretch stretch, [NotNullWhen(true)] out GlyphTypeface? glyphTypeface) =>
            TryGetGlyphTypeface(familyName, style, weight, stretch, out glyphTypeface);
        public bool TryCreateSyntheticGlyphTypeface(GlyphTypeface glyphTypeface, FontStyle style,
            FontWeight weight, FontStretch stretch, [NotNullWhen(true)] out GlyphTypeface? syntheticGlyphTypeface)
        { syntheticGlyphTypeface = null; return false; }
        public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight,
            FontStretch fontStretch, string? familyName, CultureInfo? culture, out Typeface typeface)
        { typeface = default; return false; }
        public bool TryGetFamilyTypefaces(string familyName, [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces)
        { familyTypefaces = null; return false; }
        public IEnumerator<FontFamily> GetEnumerator() =>
            ((IEnumerable<FontFamily>)Volatile.Read(ref _state).Families).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Dispose()
        {
            // Detach lookup roots before native callbacks. Concurrent/reentrant disposal receives
            // Empty; only the winner retires each entry, without mutating readers' old snapshots.
            var state = Interlocked.Exchange(ref _state, Empty);
            foreach (var entry in state.Entries) entry.RetireShaping();
        }
    }
}
