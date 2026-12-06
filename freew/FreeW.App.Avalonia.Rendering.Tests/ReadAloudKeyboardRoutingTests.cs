using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

[Collection("Mac speech process environment")]
public sealed class ReadAloudKeyboardRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [MacSpeechTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NativeChordsControlTheSameSessionFromDocumentAndFloatingControls(bool floatingFocus) => WithWindow((window, session, engine) =>
    {
        var before = window.Editor.PlainText;
        Press(window, Key.Space, RawInputModifiers.Control | RawInputModifiers.Alt);
        var controls = window.OwnedWindows.OfType<ReadAloudWindow>().Should().ContainSingle().Which;
        controls.IsVisible.Should().BeTrue();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
        engine.Spoken.Should().Equal("First");
        Window target = floatingFocus ? controls : window;
        target.Activate(); Dispatcher.UIThread.RunJobs();
        IInputElement focused;
        if (floatingFocus)
            focused = controls.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == "ReadAloudPlayPause");
        else focused = window.Editor;
        focused.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        target.IsActive.Should().BeTrue();
        target.FocusManager!.GetFocusedElement().Should().BeSameAs(focused);
        var route = new List<string>();
        target.AddHandler(InputElement.KeyDownEvent, (_, args) =>
            route.Add($"down {args.Key} {args.KeyModifiers} handled={args.Handled} source={args.Source?.GetType().Name}"),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        target.AddHandler(InputElement.KeyUpEvent, (_, args) =>
            route.Add($"up {args.Key} {args.KeyModifiers} handled={args.Handled} source={args.Source?.GetType().Name}"),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        session.StateChanged += () => route.Add($"state={session.CommandAvailability.State}");

        Press(target, Key.Space, RawInputModifiers.Alt, repeat: true);
        session.CommandAvailability.State.Should().Be(ReadAloudState.Paused,
            "routing: {0}; engine: {1}", string.Join("; ", route), string.Join(", ", engine.Actions));
        Press(target, Key.Space, RawInputModifiers.Alt);
        session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
        Press(target, Key.Down, RawInputModifiers.Alt);
        engine.Spoken.Should().Equal("First", "Second");
        Press(target, Key.Up, RawInputModifiers.Alt);
        engine.Spoken.Should().Equal("First", "Second", "First");
        window.Editor.PlainText.Should().Be(before);
        engine.Actions.Should().ContainInOrder("pause", "resume");
        controls.Close();
        session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
        engine.Actions.Should().Contain("stop");
    });

    [MacSpeechTheory]
    [InlineData(Key.Space)]
    [InlineData(Key.Up)]
    [InlineData(Key.Down)]
    public Task ClosedModeLeavesOptionChordsToTheEditor(Key key) => WithWindow((window, session, engine) =>
    {
        bool? handledInWindowTunnel = null;
        window.AddHandler(InputElement.KeyDownEvent, (_, args) => handledInWindowTunnel = args.Handled,
            RoutingStrategies.Tunnel, handledEventsToo: true);
        Press(window, key, RawInputModifiers.Alt);
        handledInWindowTunnel.Should().BeFalse();
        window.OwnedWindows.OfType<ReadAloudWindow>().Should().BeEmpty();
        session.IsActive.Should().BeFalse(); engine.Spoken.Should().BeEmpty();
    });

    [MacSpeechTheory]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Alt | RawInputModifiers.Shift)]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Meta | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.None)]
    public Task OtherModifierChordsDoNotStartReadAloud(RawInputModifiers modifiers) => WithWindow((window, session, engine) =>
    {
        Press(window, Key.Space, modifiers);
        window.OwnedWindows.OfType<ReadAloudWindow>().Should().BeEmpty();
        session.IsActive.Should().BeFalse(); engine.Spoken.Should().BeEmpty();
    });

    private static Task WithWindow(Action<MainWindow, ReadAloudSession, Engine> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current!;
        var fluent = new FluentTheme(); application.Styles.Add(fluent);
        MainWindow? window = null;
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            window.Show(); window.Activate(); Dispatcher.UIThread.RunJobs();
            var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("First")); document.Blocks.Add(new Paragraph("Second"));
            window.Editor.LoadDocument(document); window.UpdateLayout();
            var engine = new Engine();
            var session = new ReadAloudSession(new ReadAloudSessionPorts(
                () => window.Editor.Document, window.Editor.ReadAloudStartSegmentIndex, _ => engine));
            typeof(MainWindow).GetField("_readAloudSession", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, session);
            window.Editor.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
            action(window, session, engine);
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close(); Dispatcher.UIThread.RunJobs();
            }
            application.Styles.Remove(fluent).Should().BeTrue();
        }
    }, CancellationToken.None);

    private static void Press(Window window, Key key, RawInputModifiers modifiers, bool repeat = false)
    {
        var physical = key switch
        {
            Key.Space => PhysicalKey.Space,
            Key.Up => PhysicalKey.ArrowUp,
            Key.Down => PhysicalKey.ArrowDown,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        window.KeyPress(key, modifiers, physical, null);
        if (repeat) window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Engine : ISpeechEngine
    {
        public List<string> Spoken { get; } = [];
        public List<string> Actions { get; } = [];
        public void SpeakAsync(string text, Action onCompleted) => Spoken.Add(text);
        public void Pause() => Actions.Add("pause");
        public void Resume() => Actions.Add("resume");
        public void Stop() => Actions.Add("stop");
    }

    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print submission in keyboard checks.");
    }
}
