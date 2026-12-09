using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

internal sealed class ReadAloudWindow : FreeWDialogWindow
{
    private readonly ReadAloudSession _session;
    private readonly Func<CancellationToken, Task<IReadOnlyList<MacSpeechVoice>>> _loadVoices;
    private readonly CancellationTokenSource _voiceLoadCancellation = new();
    private readonly Button _previous, _play, _next, _stop;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Width = 120, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _voice = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
    private readonly Slider _rate = new() { Minimum = -10, Maximum = 10, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly TextBlock _rateValue = new() { Width = 60, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _volumeValue = new() { Width = 60, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _settings = new() { Spacing = 6, IsVisible = false };
    private readonly DispatcherTimer _settingsTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool _closed, _loadingChoices;

    private sealed record Choice(string? Identifier, string Label)
    {
        public override string ToString() => Label;
    }

    public ReadAloudWindow(ReadAloudSession session, Func<CancellationToken, Task<IReadOnlyList<MacSpeechVoice>>> loadVoices)
    {
        _session = session; _loadVoices = loadVoices;
        Title = UiText.Get("ReadAloud_Title"); Width = 380; CanResize = false;
        SizeToContent = SizeToContent.Height; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _previous = Transport("Previous", "⏮", () => _session.MovePrevious());
        _play = Transport("PlayPause", "▶", TogglePlayback);
        _next = Transport("Next", "⏭", () => _session.MoveNext());
        _stop = Transport("Stop", "■", _session.Stop);
        var settings = Transport("Settings", "⚙", () => _settings.IsVisible = !_settings.IsVisible);
        AutomationProperties.SetName(settings, UiText.Get("ReadAloud_VoiceSettings"));
        ToolTip.SetTip(settings, UiText.Get("ReadAloud_VoiceSettings"));
        AutomationProperties.SetAutomationId(_status, "ReadAloudStatus");
        AutomationProperties.SetAutomationId(_voice, "ReadAloudVoice");
        AutomationProperties.SetName(_voice, UiText.Get("ReadAloud_VoiceSelection"));
        AutomationProperties.SetAutomationId(_rate, "ReadAloudRate");
        AutomationProperties.SetName(_rate, UiText.Get("ReadAloud_ReadingSpeed"));
        AutomationProperties.SetAutomationId(_volume, "ReadAloudVolume");
        AutomationProperties.SetName(_volume, UiText.Get("ReadAloud_Volume"));
        _rate.Value = _session.Settings.Rate; _volume.Value = _session.Settings.Volume;
        _voice.ItemsSource = new[] { new Choice(null, UiText.Get("ReadAloud_DefaultVoice")) };
        _voice.SelectedIndex = 0;
        _settings.Children.Add(new TextBlock { Text = UiText.Get("ReadAloud_VoiceSelection") });
        _settings.Children.Add(_voice);
        _settings.Children.Add(new TextBlock { Text = UiText.Get("ReadAloud_ReadingSpeed") });
        _settings.Children.Add(SliderRow(_rate, _rateValue));
        _settings.Children.Add(new TextBlock { Text = UiText.Get("ReadAloud_Volume") });
        _settings.Children.Add(SliderRow(_volume, _volumeValue));
        Content = new StackPanel
        {
            Margin = new Thickness(12), Spacing = 10,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
                    Children = { _previous, _play, _next, _stop, settings, _status } },
                _settings,
            },
        };
        _settingsTimer.Tick += (_, _) =>
        {
            _settingsTimer.Stop();
            if (!_closed)
                _session.ApplySettingsAndContinue(SelectedSettings());
        };
        _voice.SelectionChanged += (_, _) => ScheduleSettings();
        _rate.ValueChanged += (_, _) => ScheduleSettings();
        _volume.ValueChanged += (_, _) => ScheduleSettings();
        _session.StateChanged += RefreshControls;
        _session.SegmentStarted += OnSegmentStarted;
        Opened += async (_, _) =>
        {
            try { await LoadVoicesAsync(); }
            catch (Exception) { if (!_closed) ShowError(UiText.Get("ReadAloud_VoicesUnavailable")); }
        };
        Closed += (_, _) =>
        {
            var pendingSettings = _settingsTimer.IsEnabled;
            _closed = true; _settingsTimer.Stop();
            _voiceLoadCancellation.Cancel(); _voiceLoadCancellation.Dispose();
            _session.StateChanged -= RefreshControls;
            _session.SegmentStarted -= OnSegmentStarted;
            _session.Stop();
            // Keep the user's last slider choice, but never restart speech after closing.
            if (pendingSettings) _session.ApplySettings(SelectedSettings());
        };
        UpdateSettingLabels(); RefreshControls();
    }

    public void ShowError(string reason) { if (!_closed) _status.Text = reason; }

    private async Task LoadVoicesAsync()
    {
        try
        {
            var voices = await _loadVoices(_voiceLoadCancellation.Token);
            if (_closed) return;
            var choices = new List<Choice> { new(null, UiText.Get("ReadAloud_DefaultVoice")) };
            foreach (var voice in voices.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
                         .ThenBy(v => v.Language).ThenBy(v => v.Quality))
            {
                var quality = voice.Quality >= 3 ? UiText.Get("ReadAloud_Premium")
                    : voice.Quality == 2 ? UiText.Get("ReadAloud_Enhanced") : null;
                choices.Add(new(voice.Identifier, $"{voice.Name} ({voice.Language})" + (quality is null ? "" : $" — {quality}")));
            }
            if (_session.Settings.VoiceName is { } current && choices.All(c => c.Identifier != current))
                choices.Add(new(current, UiText.Get("ReadAloud_UnavailableVoice")));
            _loadingChoices = true;
            _voice.ItemsSource = choices;
            _voice.SelectedItem = choices.FirstOrDefault(c => c.Identifier == _session.Settings.VoiceName) ?? choices[0];
            _voice.IsEnabled = voices.Count > 0;
        }
        catch (Exception) { if (!_closed) ShowError(UiText.Get("ReadAloud_VoicesUnavailable")); }
        finally { _loadingChoices = false; }
    }

    private void ScheduleSettings()
    {
        if (_closed || _loadingChoices) return;
        UpdateSettingLabels();
        _settingsTimer.Stop(); _settingsTimer.Start();
    }

    private ReadAloudSettings SelectedSettings() => new(
        _voice.IsEnabled ? (_voice.SelectedItem as Choice)?.Identifier : _session.Settings.VoiceName,
        (int)Math.Round(_rate.Value), (int)Math.Round(_volume.Value));

    private void UpdateSettingLabels()
    {
        var rate = (int)Math.Round(_rate.Value);
        _rateValue.Text = rate == 0 ? UiText.Get("ReadAloud_Normal") : rate.ToString("+0;-0;0");
        _volumeValue.Text = $"{Math.Round(_volume.Value):0}%";
    }

    internal void TogglePlayback()
    {
        var state = _session.CommandAvailability;
        if (state.CanStart) _session.Start();
        else if (state.CanPause) _session.Pause();
        else if (state.CanResume) _session.Resume();
    }

    private void OnSegmentStarted(ReadAloudSegment _) => RefreshControls();
    private void RefreshControls()
    {
        if (_closed) return;
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(RefreshControls); return; }
        var state = _session.CommandAvailability;
        _previous.IsEnabled = state.CanMovePrevious; _next.IsEnabled = state.CanMoveNext;
        _stop.IsEnabled = state.CanStop; _play.IsEnabled = state.CanStart || state.CanPause || state.CanResume;
        _play.Content = state.State == ReadAloudState.Playing ? "Ⅱ" : "▶";
        var action = state.CanResume ? "Resume" : state.CanPause ? "Pause" : "Play";
        AutomationProperties.SetName(_play, UiText.Get("ReadAloud_" + action));
        ToolTip.SetTip(_play, UiText.Get("ReadAloud_" + action));
        _status.Text = UiText.Get("ReadAloud_State_" + state.State);
    }

    private Button Transport(string id, string glyph, Action action)
    {
        // Compact transport controls must override the dialog theme's minimum button width.
        var button = new Button { Content = glyph, Width = 38, MinWidth = 0, Height = 34, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetAutomationId(button, "ReadAloud" + id);
        if (id is not ("PlayPause" or "Settings"))
        {
            AutomationProperties.SetName(button, UiText.Get("ReadAloud_" + id));
            ToolTip.SetTip(button, UiText.Get("ReadAloud_" + id));
        }
        button.Click += (_, _) => { action(); RefreshControls(); };
        return button;
    }

    private static Grid SliderRow(Slider slider, TextBlock value)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,60") };
        value.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(value, 1); row.Children.Add(slider); row.Children.Add(value); return row;
    }
}
