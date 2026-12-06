using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ReadAloudOwnedWindowActivationTests
{
    private const string Selected = "chosen words stay inside this captured selection only";
    private const string Body = "Before " + Selected + " outside after. Repeat this gentle phrase to show a moving word cue.";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task OwnedToolbarActivationPreservesFiniteScopeAndProgressWithoutEditingOrRestarting(
        bool paused, bool delayedVoices) => Session.Dispatch<bool>(async () =>
    {
        var application = global::Avalonia.Application.Current!;
        var theme = new FluentTheme();
        application.Styles.Add(theme);
        MainWindow? window = null;
        ReadAloudWindow? controls = null;
        try
        {
            var engine = new ProgressEngine();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true, createReadAloudEngine: _ => engine)
                { Width = 1200, Height = 900 };
            window.Show();
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear();
            var paragraph = new Paragraph(Body);
            document.Blocks.Add(paragraph);
            window.Editor.LoadDocument(document);
            Pump(window);
            window.Activate();
            window.Editor.Focus().Should().BeTrue();
            window.Editor.FindNext(Selected).Should().BeTrue();
            window.Editor.SelectedText.Should().Be(Selected).And.HaveLength(53);
            Body.Should().HaveLength(128);
            var before = window.Editor.AutomationSnapshot();
            var selection = window.Editor.CaptureClipboardSelectionStamp();
            var runs = paragraph.Runs.ToArray();
            var session = (ReadAloudSession)typeof(MainWindow)
                .GetMethod("EnsureReadAloudSession", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null)!;
            var pendingVoices = new TaskCompletionSource<IReadOnlyList<MacSpeechVoice>>();
            var voiceRequests = 0;
            // Use the existing voice-loader seam to keep this a normal, deterministic window test.
            // The real MainWindow session/capture is retained; no native helper or replacement session.
            controls = new ReadAloudWindow(session, _ =>
            {
                voiceRequests++;
                return delayedVoices ? pendingVoices.Task
                    : Task.FromResult<IReadOnlyList<MacSpeechVoice>>([new("voice-a", "Voice A", "en-US")]);
            });
            controls.Show(window);
            Pump(window, controls);
            window.OwnedWindows.Should().Contain(controls);
            controls.Owner.Should().BeSameAs(window);
            var play = Find<Button>(controls, "PlayPause");
            Invoke(play);
            session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
            engine.Spoken.Should().Equal(Selected);
            var scope = (ReadAloudScope)typeof(MainWindow)
                .GetField("_readAloudAdmittedScope", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(window)!;
            scope.Segments.Should().ContainSingle().Which.Should().Be(new ReadAloudSegment(0, Selected));
            var delivered = new List<ReadAloudProgress>();
            session.SegmentProgress += delivered.Add;
            engine.Progress(new SpeechProgressRange(0, 6));
            window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
            if (paused) Invoke(play);
            var expectedState = paused ? ReadAloudState.Paused : ReadAloudState.Playing;
            session.CommandAvailability.State.Should().Be(expectedState);
            var stopsBeforeActivation = engine.Stops;

            for (var cycle = 0; cycle < 3; cycle++)
            {
                // Exercise both real top levels while the owned toolbar remains visible. This is
                // application activation coverage, not macOS native window cycling or AX liveness.
                window.Activate();
                window.Editor.Focus().Should().BeTrue();
                CheckProgressAndHeartbeat(window, controls, window.Editor, engine, paused, cycle);
                controls.Activate();
                play.Focus().Should().BeTrue();
                CheckProgressAndHeartbeat(window, controls, play, engine, paused, cycle);
                session.CommandAvailability.State.Should().Be(expectedState);
                scope.IsCurrent.Should().BeTrue();
                window.Editor.MatchesClipboardSelectionStamp(selection).Should().BeTrue();
                window.Editor.AutomationSnapshot().Should().BeEquivalentTo(before);
                window.Editor.SelectedText.Should().Be(Selected);
                paragraph.PlainText.Should().Be(Body);
                paragraph.Runs.Should().Equal(runs);
                window.Editor.CanUndo.Should().BeFalse();
                window.Editor.CanRedo.Should().BeFalse();
                engine.Spoken.Should().Equal(Selected);
                engine.Stops.Should().Be(stopsBeforeActivation);
            }

            if (delayedVoices)
            {
                Find<ComboBox>(controls, "Voice").IsEnabled.Should().BeFalse();
                pendingVoices.SetResult([new("voice-a", "Voice A", "en-US")]);
                Pump(window, controls);
            }
            // Cross the real 180 ms settings debounce as well: loading voice choices must not
            // cause a delayed restart that an immediate assertion would miss.
            await Task.Delay(250);
            Pump(window, controls);
            Find<ComboBox>(controls, "Voice").IsEnabled.Should().BeTrue();
            voiceRequests.Should().Be(1);
            engine.Spoken.Should().Equal([Selected], "voice discovery and activation must not restart speech");
            engine.Stops.Should().Be(stopsBeforeActivation);
            if (paused)
            {
                delivered.Should().HaveCount(1, "paused progress is not delivered");
                Invoke(play);
                engine.Progress(new SpeechProgressRange(7, 5));
            }
            delivered.Should().NotBeEmpty().And.OnlyContain(progress =>
                ReferenceEquals(progress.Scope, scope) && progress.SegmentIndex == 0
                && progress.Segment == scope.Segments[0]);
            engine.Complete();
            Pump(window, controls);
            session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
            window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
            engine.Spoken.Should().Equal([Selected], "natural completion must not read the unselected suffix");
            window.Editor.MatchesClipboardSelectionStamp(selection).Should().BeTrue();
            window.Editor.AutomationSnapshot().Should().BeEquivalentTo(before);
            controls.Close();
            Pump(window);
            window.OwnedWindows.Should().NotContain(controls);
            session.IsActive.Should().BeFalse();
            return true;
        }
        finally
        {
            if (controls?.IsVisible == true) controls.Close();
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Close();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!closed && watch.Elapsed < TimeSpan.FromSeconds(5))
                { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                closed.Should().BeTrue();
            }
            application.Styles.Remove(theme).Should().BeTrue();
        }
    }, CancellationToken.None);

    private static void CheckProgressAndHeartbeat(MainWindow window, ReadAloudWindow controls,
        global::Avalonia.Input.IInputElement focused, ProgressEngine engine, bool paused, int cycle)
    {
        Pump(window, controls);
        // The pinned headless backend raises the target's Activated callback but does not
        // deactivate other windows. Require actual target activation without pretending this
        // simulates native exclusive activation or a macOS window-cycle event.
        (focused is DocumentView ? window.IsActive : controls.IsActive).Should().BeTrue();
        focused.Should().BeSameAs(window.FocusManager!.GetFocusedElement());
        var rectangles = window.Editor.ReadAloudHighlightRectangles.ToArray();
        var heartbeat = false;
        Dispatcher.UIThread.Post(() => heartbeat = true, DispatcherPriority.Background);
        engine.Progress(new SpeechProgressRange(cycle % 2 == 0 ? 7 : 0, cycle % 2 == 0 ? 5 : 6));
        Pump(window, controls);
        heartbeat.Should().BeTrue("the activation/progress sequence must yield back to the UI queue");
        window.FocusManager.GetFocusedElement().Should().BeSameAs(focused);
        window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        if (paused) window.Editor.ReadAloudHighlightRectangles.Should().Equal(rectangles);
    }

    private static T Find<T>(ReadAloudWindow controls, string suffix) where T : Control =>
        controls.GetVisualDescendants().OfType<T>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ReadAloud" + suffix);

    private static void Invoke(Button button)
    {
        button.IsEnabled.Should().BeTrue();
        var provider = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>();
        provider.Should().NotBeNull();
        provider!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Pump(MainWindow window, ReadAloudWindow? controls = null)
    { window.UpdateLayout(); controls?.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }

    private sealed class ProgressEngine : ISpeechProgressEngine
    {
        public List<string> Spoken { get; } = [];
        public int Stops { get; private set; }
        private Action<SpeechProgressRange>? _progress;
        private Action? _completed;
        public void SpeakAsync(string text, Action onCompleted) => throw new InvalidOperationException("Progress capability must be used.");
        public void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted)
        { Spoken.Add(text); _progress = onProgress; _completed = onCompleted; }
        public void Progress(SpeechProgressRange range) => _progress?.Invoke(range);
        public void Complete() { var callback = _completed; _completed = null; callback?.Invoke(); }
        public void Stop() { Stops++; _progress = null; _completed = null; }
        public void Pause() { }
        public void Resume() { }
    }

    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print submission in activation controls.");
    }
}
