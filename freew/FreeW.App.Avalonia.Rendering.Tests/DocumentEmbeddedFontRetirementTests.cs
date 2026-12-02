using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class DocumentEmbeddedFontRetirementTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CleanupLimit = TimeSpan.FromSeconds(30);

    [Fact]
    public Task ManagerTeardown_ReentrantRemovalRetiresEachShaperOnce() => Run(() =>
    {
        using var fixture = new RetirementFixture();
        fixture.Shapers[0].OnDispose = () => fixture.Manager.RemoveFontCollection(fixture.Scope.CollectionKey);
        using var teardown = new Worker(() => ((IDisposable)fixture.Manager).Dispose(), "font-reentrant-teardown");
        bool completed;
        bool joined;
        try { completed = teardown.Finished.Wait(WaitLimit); }
        finally { joined = teardown.Join(CleanupLimit); }

        joined.Should().BeTrue("the owned worker must be reaped even when disposal fails");
        completed.Should().BeTrue("removing the same collection during retirement must not deadlock");
        teardown.Error.Should().BeNull("manager teardown and removal can dispose the same product collection");
        fixture.Shapers.Should().HaveCount(2);
        fixture.Shapers.Should().OnlyContain(shaper => shaper.DisposeCalls == 1,
            "each real shaper must have exactly one retirement owner, including during reentry");
        fixture.Collection.Count.Should().Be(0);
        fixture.Collection.Should().BeEmpty();
    });

    [Fact]
    public Task ManagerTeardown_OverlappingRemovalDetachesLookupBeforeNativeRetirementCompletes() => Run(() =>
    {
        using var fixture = new RetirementFixture();
        using var retirementEntered = new ManualResetEventSlim();
        using var allowRetirement = new ManualResetEventSlim();
        fixture.Shapers[0].OnDispose = () =>
        {
            retirementEntered.Set();
            if (!allowRetirement.Wait(CleanupLimit))
                throw new TimeoutException("The test did not release its native-retirement barrier.");
        };

        using var teardown = new Worker(() => ((IDisposable)fixture.Manager).Dispose(), "font-overlap-teardown");
        Worker? removal = null;
        Worker? lookup = null;
        var entered = false;
        var removalCompleted = false;
        var lookupCompleted = false;
        var found = true;
        GlyphTypeface? lookedUp = null;
        bool teardownJoined;
        var removalJoined = true;
        var lookupJoined = true;
        try
        {
            entered = retirementEntered.Wait(WaitLimit);
            if (entered)
            {
                removal = new Worker(() => fixture.Manager.RemoveFontCollection(fixture.Scope.CollectionKey),
                    "font-overlap-removal");
                // Probe the actual collection, not a manager cache that may legitimately retain an escaped face.
                lookup = new Worker(() => found = fixture.Collection.TryGetGlyphTypeface("Carlito",
                    FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, out lookedUp), "font-detached-lookup");
                removalCompleted = removal.Finished.Wait(WaitLimit);
                lookupCompleted = lookup.Finished.Wait(WaitLimit);
            }
        }
        finally
        {
            allowRetirement.Set();
            // Attempt every join before asserting, including when another worker threw or a wait expired.
            teardownJoined = teardown.Join(CleanupLimit);
            if (removal is not null) removalJoined = removal.Join(CleanupLimit);
            if (lookup is not null) lookupJoined = lookup.Join(CleanupLimit);
        }

        try
        {
            teardownJoined.Should().BeTrue();
            removalJoined.Should().BeTrue();
            lookupJoined.Should().BeTrue();
            entered.Should().BeTrue("real collection disposal must reach the controlled shaper retirement");
            removalCompleted.Should().BeTrue("another disposal must not wait for a native shaper callback");
            lookupCompleted.Should().BeTrue("detached lookup must not wait for a native shaper callback");
            teardown.Error.Should().BeNull();
            removal!.Error.Should().BeNull();
            lookup!.Error.Should().BeNull();
            found.Should().BeFalse();
            lookedUp.Should().BeNull();
            fixture.Shapers.Should().OnlyContain(shaper => shaper.DisposeCalls == 1);
            fixture.Collection.Count.Should().Be(0);
            fixture.Collection.Should().BeEmpty();
        }
        finally
        {
            removal?.Dispose();
            lookup?.Dispose();
        }
    });

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);

    private sealed class RetirementFixture : IDisposable
    {
        private readonly IDisposable _locatorScope;
        private readonly CountingShaper _shaper;

        public RetirementFixture()
        {
            var platform = AvaloniaLocator.Current.GetRequiredService<IFontManagerImpl>();
            _shaper = new CountingShaper(AvaloniaLocator.Current.GetRequiredService<ITextShaperImpl>());
            _locatorScope = AvaloniaLocator.EnterScope();
            try
            {
                // This real manager owns only this product collection. It borrows the application's backend.
                Manager = new FontManager(new BorrowedFontManager(platform));
                AvaloniaLocator.CurrentMutable.Bind<FontManager>().ToConstant(Manager);
                AvaloniaLocator.CurrentMutable.Bind<ITextShaperImpl>().ToConstant(_shaper);
                Scope = new DocumentEmbeddedFontScope(DocumentEmbeddedFontTests.Document().EmbeddedFonts);
                // Read-only access is necessary: both the registration and its collection type are private.
                // All construction, lookup, retirement, and removal still execute normal production methods.
                var field = typeof(DocumentEmbeddedFontScope)
                    .GetField("_registration", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("The retirement fixture cannot find the scope registration.");
                var registration = field.GetValue(Scope)
                    ?? throw new InvalidOperationException("The retirement fixture found an empty scope registration.");
                var property = registration.GetType().GetProperty("Collection",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("The retirement fixture cannot find the registered collection.");
                Collection = property.GetValue(registration) as IFontCollection
                    ?? throw new InvalidOperationException("The retirement fixture did not recover an IFontCollection.");
                foreach (var weight in new[] { FontWeight.Normal, FontWeight.Bold })
                    Collection.TryGetGlyphTypeface("Carlito", FontStyle.Normal, weight, FontStretch.Normal, out _)
                        .Should().BeTrue("both actual embedded faces must reach ForFormatting and cache a shaper");
                Shapers.Should().HaveCount(2);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public FontManager Manager { get; } = null!;
        public DocumentEmbeddedFontScope Scope { get; } = null!;
        public IFontCollection Collection { get; } = null!;
        public IReadOnlyList<CountingTypeface> Shapers => _shaper.Typefaces;

        public void Dispose()
        {
            try { Scope?.Dispose(); }
            finally
            {
                try { (Manager as IDisposable)?.Dispose(); }
                finally { _locatorScope.Dispose(); }
            }
        }
    }

    // Framework interfaces are used only as local test decorators, never as product extension points.
    // No ShapeText call is made with these wrapped faces; existing real-Skia tests cover escaped rendering.
    private sealed class CountingShaper(ITextShaperImpl inner) : ITextShaperImpl
    {
        public List<CountingTypeface> Typefaces { get; } = [];
        public ShapedBuffer ShapeText(ReadOnlyMemory<char> text, TextShaperOptions options) => inner.ShapeText(text, options);
        public ITextShaperTypeface CreateTypeface(GlyphTypeface glyphTypeface)
        {
            var face = new CountingTypeface(inner.CreateTypeface(glyphTypeface));
            Typefaces.Add(face);
            return face;
        }
    }

    private sealed class CountingTypeface(ITextShaperTypeface inner) : ITextShaperTypeface
    {
        private ITextShaperTypeface? _inner = inner;
        private int _disposeCalls;
        public Action? OnDispose { get; set; }
        public int DisposeCalls => Volatile.Read(ref _disposeCalls);
        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCalls);
            var owned = Interlocked.Exchange(ref _inner, null);
            if (owned is null) return;
            // A failing baseline can reenter this wrapper. Record every invocation but release native state once.
            try { OnDispose?.Invoke(); }
            finally { owned.Dispose(); }
        }
    }

    private sealed class BorrowedFontManager(IFontManagerImpl inner) : IFontManagerImpl
    {
        // Deliberately not IDisposable: disposing the dedicated manager must not tear down the shared backend.
        public string GetDefaultFontFamilyName() => inner.GetDefaultFontFamilyName();
        public string[] GetInstalledFontFamilyNames(bool checkForUpdates = false) => inner.GetInstalledFontFamilyNames(checkForUpdates);
        public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight,
            FontStretch fontStretch, string? familyName, CultureInfo? culture,
            [NotNullWhen(true)] out IPlatformTypeface? platformTypeface) =>
            inner.TryMatchCharacter(codepoint, fontStyle, fontWeight, fontStretch, familyName, culture, out platformTypeface);
        public bool TryCreateGlyphTypeface(string familyName, FontStyle style, FontWeight weight,
            FontStretch stretch, [NotNullWhen(true)] out IPlatformTypeface? platformTypeface) =>
            inner.TryCreateGlyphTypeface(familyName, style, weight, stretch, out platformTypeface);
        public bool TryCreateGlyphTypeface(Stream stream, FontSimulations fontSimulations,
            [NotNullWhen(true)] out IPlatformTypeface? platformTypeface) =>
            inner.TryCreateGlyphTypeface(stream, fontSimulations, out platformTypeface);
        public bool TryGetFamilyTypefaces(string familyName, [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces) =>
            inner.TryGetFamilyTypefaces(familyName, out familyTypefaces);
    }

    private sealed class Worker : IDisposable
    {
        private readonly Thread _thread;
        public Worker(Action action, string name)
        {
            _thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception error) { Error = error; }
                finally { Finished.Set(); }
            }) { Name = name };
            _thread.Start();
        }

        public ManualResetEventSlim Finished { get; } = new();
        public Exception? Error { get; private set; }
        public bool Join(TimeSpan timeout) => _thread.Join(timeout);
        public void Dispose()
        {
            // If cleanup itself times out, retain the signal until the owned worker's finally can use it.
            // The test fails its join assertion; the external no-dump hang guard remains the final bound.
            if (!_thread.IsAlive) Finished.Dispose();
        }
    }
}
