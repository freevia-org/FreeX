using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

[Collection("Mac speech process environment")]
public sealed class ReadAloudWindowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task TransportAndSettingsRemainInsideTheWindowWithDialogButtonSizing() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show();
        try
        {
            // The shipping dialog theme uses full-size buttons; compact controls must still fit.
            view.Styles.Add(new Style(selector => selector.OfType<Button>())
            {
                Setters = { new Setter(Button.MinWidthProperty, 80d) },
            });
            view.UpdateLayout();
            foreach (var id in new[] { "Previous", "PlayPause", "Next", "Stop", "Settings" })
            {
                var button = Find<Button>(view, id);
                var origin = button.TranslatePoint(default, view)!.Value;
                origin.X.Should().BeGreaterThanOrEqualTo(0);
                (origin.X + button.Bounds.Width).Should().BeLessThanOrEqualTo(view.ClientSize.Width);
            }
            var status = Find<TextBlock>(view, "Status");
            (status.TranslatePoint(default, view)!.Value.X + status.Bounds.Width)
                .Should().BeLessThanOrEqualTo(view.ClientSize.Width);
        }
        finally { view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task TransportButtonsFollowPauseAndAutomaticParagraphAdvance() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show();
        try
        {
            Find<Button>(view, "Stop").IsEnabled.Should().BeFalse();
            Click(view, "PlayPause");
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
            Find<Button>(view, "Previous").IsEnabled.Should().BeTrue();
            Click(view, "Previous");
            fixture.Engines.Single().Spoken.Should().Equal("First", "First");
            Find<Button>(view, "Next").IsEnabled.Should().BeTrue();
            fixture.Engines.Single().Complete();
            fixture.Engines.Single().Spoken.Should().Equal("First", "First", "Second");
            Find<Button>(view, "Previous").IsEnabled.Should().BeTrue();
            Find<Button>(view, "Next").IsEnabled.Should().BeFalse();
            Click(view, "PlayPause");
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Paused);
            Click(view, "PlayPause");
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
            Click(view, "Stop");
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
            fixture.Engines.Single().Actions.Should().ContainInOrder("pause", "resume", "stop");
        }
        finally { view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task VoiceSpeedAndVolumeContinueAtTheCurrentParagraph() => Session.Dispatch<bool>(async () =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show();
        try
        {
            Click(view, "PlayPause"); Click(view, "Next"); Click(view, "Settings");
            Find<ComboBox>(view, "Voice").IsEnabled.Should().BeTrue();
            Find<ComboBox>(view, "Voice").SelectedIndex = 1;
            Find<Slider>(view, "Rate").Value = 4;
            Find<Slider>(view, "Volume").Value = 0;
            await Task.Delay(350);
            fixture.Session.Settings.Should().Be(new ReadAloudSettings("voice-a", 4, 0));
            fixture.SettingsSeen.Last().Should().Be(fixture.Session.Settings);
            fixture.Engines.Should().HaveCount(2, "one debounced update replaces the active engine");
            fixture.Engines[0].Disposed.Should().BeTrue();
            fixture.Engines[1].Spoken.Should().Equal("Second");
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Playing);
            fixture.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("First", "Second");
            return true;
        }
        finally { view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task SettingsOnTheStoppedToolbarDoNotStartSpeech() => Session.Dispatch<bool>(async () =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show();
        try
        {
            Click(view, "Settings");
            Find<Slider>(view, "Rate").Value = -3;
            await Task.Delay(350);
            fixture.Session.Settings.Rate.Should().Be(-3);
            fixture.Engines.Should().BeEmpty();
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
            return true;
        }
        finally { view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task ClosingStopsSpeechAndKeepsSettingsWithoutRestarting() => Session.Dispatch<bool>(async () =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show();
        try
        {
            Click(view, "PlayPause"); Click(view, "Settings");
            Find<Slider>(view, "Rate").Value = 5;
            view.Close();
            await Task.Delay(350);
            fixture.Session.CommandAvailability.State.Should().Be(ReadAloudState.Stopped);
            fixture.Session.Settings.Rate.Should().Be(5);
            fixture.Engines.Should().ContainSingle();
            fixture.Engines[0].Actions.Should().Contain("stop");
            return true;
        }
        finally { if (view.IsVisible) view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task FailedVoiceDiscoveryLeavesAUsableStoppedToolbar() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture();
        var view = fixture.Show(_ => Task.FromException<IReadOnlyList<MacSpeechVoice>>(new IOException("Unavailable")));
        try
        {
            Find<ComboBox>(view, "Voice").IsEnabled.Should().BeFalse();
            Find<TextBlock>(view, "Status").Text.Should().Be(
                global::FreeW.App.Localization.LocalizedUiText.Get("ReadAloud_VoicesUnavailable"));
            Find<Button>(view, "PlayPause").IsEnabled.Should().BeTrue();
            fixture.Engines.Should().BeEmpty();
        }
        finally { view.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task ClosingCancelsPendingVoiceDiscovery() => Session.Dispatch<bool>(async () =>
    {
        using var fixture = new Fixture();
        CancellationToken observed = default;
        var result = new TaskCompletionSource<IReadOnlyList<MacSpeechVoice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = fixture.Show(token =>
        {
            observed = token;
            token.Register(() => result.TrySetCanceled(token));
            return result.Task;
        });
        try
        {
            observed.CanBeCanceled.Should().BeTrue();
            view.Close();
            observed.IsCancellationRequested.Should().BeTrue();
            await Task.Yield();
            fixture.Engines.Should().BeEmpty();
            return true;
        }
        finally { if (view.IsVisible) view.Close(); }
    }, CancellationToken.None);

    private static T Find<T>(Window view, string id) where T : Control => view.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == "ReadAloud" + id);
    private static void Click(Window view, string id)
    {
        var button = Find<Button>(view, id);
        button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; } = TextDocument.CreateEmpty();
        public ReadAloudSession Session { get; }
        public List<Engine> Engines { get; } = [];
        public List<ReadAloudSettings> SettingsSeen { get; } = [];
        public Fixture()
        {
            Document.Blocks.Clear(); Document.Blocks.Add(new Paragraph("First")); Document.Blocks.Add(new Paragraph("Second"));
            Session = new ReadAloudSession(new ReadAloudSessionPorts(() => Document, () => 0, settings =>
            {
                SettingsSeen.Add(settings); var engine = new Engine(); Engines.Add(engine); return engine;
            }));
        }
        public ReadAloudWindow Show(Func<CancellationToken, Task<IReadOnlyList<MacSpeechVoice>>>? voices = null)
        {
            var view = new ReadAloudWindow(Session, voices ?? (_ => Task.FromResult<IReadOnlyList<MacSpeechVoice>>(
                [new("voice-a", "Voice A", "en-US"), new("voice-b", "Voice B", "fr-FR", 2)])));
            view.Show(); view.Measure(new Size(380, 600)); view.Arrange(new Rect(0, 0, 380, 600)); return view;
        }
        public void Dispose() => Session.Dispose();
    }
    private sealed class Engine : ISpeechEngine, IDisposable
    {
        private Action? _completed;
        public List<string> Spoken { get; } = [];
        public List<string> Actions { get; } = [];
        public bool Disposed { get; private set; }
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); _completed = onCompleted; }
        public void Pause() => Actions.Add("pause");
        public void Resume() => Actions.Add("resume");
        public void Stop() { Actions.Add("stop"); _completed = null; }
        public void Complete() { var completed = _completed; _completed = null; completed?.Invoke(); }
        public void Dispose() => Disposed = true;
    }
}
