using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using Xunit.Abstractions;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Component contract controls, not reproduction of an installed Linux font lookup.
public sealed class SystemFontCollectionStyleKeyTests(ITestOutputHelper output)
{
    private const string RegularSha = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private const string ItalicSha = "0b019225e58d702bfedcbd35c21696769f8ee115cb6343f84c2f240312450d1c";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("returned-oblique", false)]
    [InlineData("returned-oblique", true)]
    [InlineData("real-italic", false)]
    [InlineData("real-italic", true)]
    [InlineData("regular-only", true)]
    public Task AvailableInclinedProgramDoesNotDependOnRegularCacheWarmth(string mode, bool warmRegular) =>
        Session.Dispatch(() =>
        {
            using var fixture = new Fixture(mode);
            if (warmRegular)
            {
                var regular = fixture.Lookup(FontStyle.Normal);
                regular.Style.Should().Be(FontStyle.Normal);
                regular.FontSimulations.Should().Be(FontSimulations.None);
                Hash(regular.PlatformTypeface).Should().Be(RegularSha);
            }
            var selected = fixture.Lookup(FontStyle.Italic);
            output.WriteLine("FONT_STYLE_KEY_SELECTION " + JsonSerializer.Serialize(new
            {
                mode, warmRegular,
                selectedStyle = selected.Style.ToString(),
                backendStyle = selected.PlatformTypeface.Style.ToString(),
                simulations = selected.FontSimulations.ToString(),
                backendSimulations = selected.PlatformTypeface.FontSimulations.ToString(),
                selectedSourceSha256 = Hash(selected.PlatformTypeface),
                namedRequests = fixture.Backend.NamedRequests,
                synthesisRequests = fixture.Backend.SynthesisRequests,
            }));
            // Every platform lookup used unchanged fixture bytes. The Oblique label is a
            // deliberate dependency return-key control; parsed font evidence is never forged.
            string[] expectedRequests = warmRegular ? ["Normal", "Italic"] : ["Italic"];
            fixture.Backend.NamedRequests.Select(request => request.RequestedStyle)
                .Should().Equal(expectedRequests);
            fixture.Backend.NamedRequests.Last().ReturnedStyle.Should().Be(mode switch
            { "returned-oblique" => "Oblique", "real-italic" => "Italic", _ => "Normal" });
            fixture.Backend.NamedRequests.Last().SourceSha256.Should().Be(mode == "regular-only" ? RegularSha : ItalicSha);
            if (mode == "regular-only")
            {
                selected.FontSimulations.Should().Be(FontSimulations.Oblique,
                    "a genuinely regular-only cached family still supports collection synthesis");
                selected.Style.Should().Be(FontStyle.Italic);
                Hash(selected.PlatformTypeface).Should().Be(RegularSha);
                selected.PlatformTypeface.FontSimulations.Should().Be(FontSimulations.Oblique);
                fixture.Backend.SynthesisRequests.Should().Equal(RegularSha + ":Oblique");
            }
            else
            {
                selected.FontSimulations.Should().Be(FontSimulations.None,
                    "an available real inclined program must not be replaced by cached synthetic regular");
                selected.PlatformTypeface.FontSimulations.Should().Be(FontSimulations.None);
                selected.Style.Should().Be(FontStyle.Italic, "the unchanged source font's parsed style is Italic");
                Hash(selected.PlatformTypeface).Should().Be(ItalicSha);
                fixture.Backend.SynthesisRequests.Should().BeEmpty();
            }
            fixture.Lookup(FontStyle.Italic).Should().BeSameAs(selected, "the accepted face is reused on an identical lookup");
        }, CancellationToken.None);

    private static string Hash(IPlatformTypeface face)
    {
        if (!face.TryGetStream(out var stream)) throw new InvalidDataException("Fixture font has no source stream.");
        using (stream) return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly IDisposable _scope;
        public ControlledFontManager Backend { get; }
        public FontManager Manager { get; } = null!;

        public Fixture(string mode)
        {
            var inner = AvaloniaLocator.Current.GetRequiredService<IFontManagerImpl>();
            Backend = new ControlledFontManager(inner, mode, Asset("Regular"), Asset("Italic"));
            // Independently parse both real source programs before changing any platform return key.
            Backend.AssertPhysicalSource("Regular", FontStyle.Normal, RegularSha);
            Backend.AssertPhysicalSource("Italic", FontStyle.Italic, ItalicSha);
            _scope = AvaloniaLocator.EnterScope();
            try
            {
                AvaloniaLocator.CurrentMutable.Bind<IFontManagerImpl>().ToConstant(Backend);
                AvaloniaLocator.CurrentMutable.Bind<FontManagerOptions>().ToConstant(new FontManagerOptions { DefaultFamilyName = "Carlito" });
                Manager = new FontManager(Backend);
                AvaloniaLocator.CurrentMutable.Bind<FontManager>().ToConstant(Manager);
            }
            catch { Dispose(); throw; }
        }

        public GlyphTypeface Lookup(FontStyle style)
        {
            if (!Manager.TryGetGlyphTypeface(new Typeface("Carlito", style, FontWeight.Normal, FontStretch.Normal), out var face))
                throw new InvalidOperationException("The real FontManager/SystemFontCollection refused the controlled source.");
            return face;
        }

        public void Dispose()
        {
            try { (Manager as IDisposable)?.Dispose(); }
            finally
            {
                // Also reap fresh platform results that the collection discarded after choosing cache.
                try { Backend.DisposeCreatedFaces(); }
                finally { _scope.Dispose(); }
            }
        }

        private static byte[] Asset(string face)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://FreeW/Assets/Fonts/Carlito/Carlito-{face}.ttf"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }

    private sealed record NamedRequest(string Family, string RequestedStyle, string ReturnedStyle, string SourceSha256);

    // Public platform dependency seam; no private cache mutation, reflection or alternate collection.
    // Deliberately not IDisposable: FontManager teardown must not dispose the borrowed real backend.
    private sealed class ControlledFontManager(IFontManagerImpl inner, string mode, byte[] regular, byte[] italic) : IFontManagerImpl
    {
        private readonly List<ForwardingTypeface> _created = [];
        public List<NamedRequest> NamedRequests { get; } = [];
        public List<string> SynthesisRequests { get; } = [];
        public string GetDefaultFontFamilyName() => "Carlito";
        public string[] GetInstalledFontFamilyNames(bool checkForUpdates = false) => ["Carlito"];

        public bool TryCreateGlyphTypeface(string familyName, FontStyle style, FontWeight weight,
            FontStretch stretch, [NotNullWhen(true)] out IPlatformTypeface? platformTypeface)
        {
            platformTypeface = null;
            if (familyName != "Carlito" || weight != FontWeight.Normal || stretch != FontStretch.Normal)
                throw new InvalidOperationException("Unexpected named selection outside the controlled family.");
            var bytes = style == FontStyle.Normal || mode == "regular-only" ? regular : italic;
            using var stream = new MemoryStream(bytes, false);
            if (!inner.TryCreateGlyphTypeface(stream, FontSimulations.None, out var face)) return false;
            var forcedStyle = style == FontStyle.Italic && mode == "returned-oblique" ? FontStyle.Oblique : (FontStyle?)null;
            var result = new ForwardingTypeface(face, forcedStyle);
            _created.Add(result);
            NamedRequests.Add(new(familyName, style.ToString(), result.Style.ToString(), Hash(result)));
            platformTypeface = result;
            return true;
        }

        public bool TryCreateGlyphTypeface(Stream stream, FontSimulations fontSimulations,
            [NotNullWhen(true)] out IPlatformTypeface? platformTypeface)
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            SynthesisRequests.Add(Convert.ToHexStringLower(SHA256.HashData(copy.ToArray())) + ":" + fontSimulations);
            copy.Position = 0;
            platformTypeface = null;
            if (!inner.TryCreateGlyphTypeface(copy, fontSimulations, out var face)) return false;
            var result = new ForwardingTypeface(face, null);
            _created.Add(result);
            platformTypeface = result;
            return true;
        }

        public void AssertPhysicalSource(string faceName, FontStyle expectedStyle, string expectedHash)
        {
            var bytes = faceName == "Regular" ? regular : italic;
            Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(expectedHash);
            using var stream = new MemoryStream(bytes, false);
            if (!inner.TryCreateGlyphTypeface(stream, FontSimulations.None, out var face))
                throw new InvalidOperationException("The real backend cannot load the unmodified fixture.");
            GlyphTypeface? parsed = null;
            try
            {
                parsed = new GlyphTypeface(face);
                face.Style.Should().Be(expectedStyle);
                parsed.Style.Should().Be(expectedStyle);
                face.FontSimulations.Should().Be(FontSimulations.None);
                parsed.FontSimulations.Should().Be(FontSimulations.None);
                Hash(face).Should().Be(expectedHash);
            }
            finally
            {
                if (parsed is not null) parsed.Dispose();
                else face.Dispose();
            }
        }

        public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight,
            FontStretch fontStretch, string? familyName, CultureInfo? culture,
            [NotNullWhen(true)] out IPlatformTypeface? platformTypeface) =>
            throw new InvalidOperationException("Character fallback is outside this exact-family selection control.");
        public bool TryGetFamilyTypefaces(string familyName, [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces) =>
            throw new InvalidOperationException("Family enumeration is outside this exact lookup control.");
        public void DisposeCreatedFaces()
        {
            foreach (var face in _created) face.Dispose();
            _created.Clear();
        }
    }

    // Pinned Avalonia's GlyphTypefaceTests/OS2TableTests use IPlatformTypeface dependency doubles.
    // Its NotClientImplementable annotation warns of API versioning; this is test-only and pinned.
    // Only the platform-advertised key changes; source tables, bytes, parsed style and simulations do not.
    private sealed class ForwardingTypeface(IPlatformTypeface inner, FontStyle? returnedStyle) : IPlatformTypeface
    {
        private IPlatformTypeface? _inner = inner;
        private IPlatformTypeface Inner => _inner ?? throw new ObjectDisposedException(nameof(ForwardingTypeface));
        public string FamilyName => Inner.FamilyName;
        public FontWeight Weight => Inner.Weight;
        public FontStyle Style => returnedStyle ?? Inner.Style;
        public FontStretch Stretch => Inner.Stretch;
        public FontSimulations FontSimulations => Inner.FontSimulations;
        public bool TryGetTable(OpenTypeTag tag, out ReadOnlyMemory<byte> table) => Inner.TryGetTable(tag, out table);
        public bool TryGetStream([NotNullWhen(true)] out Stream? stream) => Inner.TryGetStream(out stream);
        public void Dispose() => Interlocked.Exchange(ref _inner, null)?.Dispose();
    }
}
