using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.App.Presentation.Editing;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

// Excel's Paste Options button: "(Ctrl)" at the bottom-right of a pasted range, whose menu redoes
// the paste another way (values, formulas, transpose, ...). Mirrors WPF's MainWindow.PasteOptions.
public partial class MainWindow
{
    private sealed record PasteSourceSnapshot(
        WorkbookSession Session, long UndoVersion, string? Text, string? Marker, string? Html);

    private PasteSourceSnapshot? _lastPasteSource;

    private void RememberPasteSource(WorkbookSession session, WorkbookClipboardReadObservation text, string? html) =>
        _lastPasteSource = new(session, session.UndoStackVersion, text.Text, text.Marker, html);

    private sealed record PasteReplacementContext(
        WorkbookSession Session, GridRange Range, CellAddress ActiveCell, long UndoVersion, SheetId[] SheetIds,
        IPlatformClipboard Clipboard);

    // Keep every read used by a replacement on the same captured clipboard contents.
    private sealed class PasteReplacementClipboard : IPlatformClipboard
    {
        private readonly List<(PlatformClipboardReadRequest Request, PlatformClipboardReadResult<PlatformClipboardContent> Result)> _reads = [];

        public async Task CaptureAsync(IPlatformClipboard source, PlatformClipboardReadRequest request)
        {
            _reads.Add((request, await source.ReadAsync(request)));
        }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        {
            foreach (var (saved, result) in _reads)
                if (saved.IncludeText == request.IncludeText && saved.IncludeImage == request.IncludeImage &&
                    saved.IncludeFiles == request.IncludeFiles && saved.CustomFormats.SequenceEqual(request.CustomFormats))
                    return ValueTask.FromResult(result);
            return ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Unavailable());
        }

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Unavailable());
    }

    private bool CanContinuePasteReplacement(PasteReplacementContext? context) =>
        context is null || ReferenceEquals(_session, context.Session) &&
        _session.UndoStackVersion == context.UndoVersion &&
        _session.SelectedRange == context.Range && _session.ActiveCell == context.ActiveCell &&
        _session.GetCurrentGroupedEditSheetIds().SequenceEqual(context.SheetIds);

    private bool CanContinueClipboardPaste(WorkbookSession session, PasteReplacementContext? replacement = null) =>
        !_isOpening && !_isSaving && ReferenceEquals(_session, session) && CanContinuePasteReplacement(replacement);

    private readonly PasteOptionsTracker _pasteOptionsTracker = new();
    private bool _pasteOptionsKeysHooked;
    private bool _pasteOptionsCtrlAlone;

    private Button? _pasteOptionsButton;
    private Button? _quickAnalysisSelectionButton;
    private const double EstimatedPasteOptionsWidth = 66;

    // The projected sheet can extend past the visible host by a partial row or
    // column. Options must stay inside the host's clipped viewport.
    internal static Size GetVisibleOptionsSize(Size projected, Size host) => new(
        host.Width > 0 ? Math.Min(projected.Width, host.Width) : projected.Width,
        host.Height > 0 ? Math.Min(projected.Height, host.Height) : projected.Height);

    private Size GetVisibleOptionsSize(Canvas overlay) =>
        GetVisibleOptionsSize(new Size(overlay.Width, overlay.Height), _sheetGridHost.Bounds.Size);

    internal static Point PlaceOptionsBeside(Point desired, Size button, Size visible, Rect? occupied)
    {
        var maxX = Math.Max(0, visible.Width - button.Width);
        var maxY = Math.Max(0, visible.Height - button.Height);
        var point = new Point(Math.Clamp(desired.X, 0, maxX), Math.Clamp(desired.Y, 0, maxY));
        if (occupied is not { } other)
            return point;

        static bool Overlaps(Point p, Size size, Rect rect) =>
            p.X < rect.Right && p.X + size.Width > rect.Left &&
            p.Y < rect.Bottom && p.Y + size.Height > rect.Top;
        if (!Overlaps(point, button, other))
            return point;

        const double gap = 2;
        var right = new Point(other.Right + gap, point.Y);
        if (right.X <= maxX) return right;
        var left = new Point(other.Left - button.Width - gap, point.Y);
        if (left.X >= 0) return left;
        var below = new Point(point.X, other.Bottom + gap);
        if (below.Y <= maxY) return below;
        var above = new Point(point.X, other.Top - button.Height - gap);
        return above.Y >= 0 ? above : point;
    }

    private Rect? GetOccupiedOptionsBounds()
    {
        var button = _pasteOptionsButton ?? _autofillOptionsButton;
        if (button is null)
            return null;
        var x = Canvas.GetLeft(button);
        var y = Canvas.GetTop(button);
        if (!double.IsFinite(x) || !double.IsFinite(y))
            return null;
        var width = button.Bounds.Width > 0 ? button.Bounds.Width :
            ReferenceEquals(button, _pasteOptionsButton) ? EstimatedPasteOptionsWidth : AutofillOptionsPlanner.ButtonWidth;
        var height = button.Bounds.Height > 0 ? button.Bounds.Height :
            ReferenceEquals(button, _pasteOptionsButton) ? PasteOptionsPlanner.ButtonHeight : AutofillOptionsPlanner.ButtonHeight;
        return new Rect(x, y, width, height);
    }

    private void TrackOptionsViewport(Canvas overlay, Button button, Action reclamp)
    {
        void OnBoundsChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == BoundsProperty)
                reclamp();
        }

        overlay.PropertyChanged += OnBoundsChanged;
        button.PropertyChanged += OnBoundsChanged;
        overlay.AttachedToVisualTree += (_, _) => _sheetGridHost.PropertyChanged += OnBoundsChanged;
        overlay.DetachedFromVisualTree += (_, _) => _sheetGridHost.PropertyChanged -= OnBoundsChanged;
        reclamp();
    }

    // Options belong beside the trailing displayed occurrence of the last cell.
    // Split panes can show that cell twice, and the grid applies minimum sizes before zoom.
    internal static bool TryGetOptionsCellBounds(
        IReadOnlyList<RowMetric> rows, IReadOnlyList<ColMetric> columns, CellAddress address,
        double rowHeaderWidth, double columnHeaderHeight,
        out double left, out double top, out double width, out double height)
    {
        var row = rows.LastOrDefault(metric => metric.Row == address.Row);
        var column = columns.LastOrDefault(metric => metric.Col == address.Col);
        if (row is null || column is null)
        {
            left = top = width = height = 0;
            return false;
        }

        left = rowHeaderWidth + column.LeftOffset;
        top = columnHeaderHeight + row.TopOffset;
        width = column.Width;
        height = row.Height;
        return true;
    }

    private bool TryGetOptionsCellBounds(
        ViewportModel viewport, CellAddress address, bool showHeadings, double zoomFactor,
        out double left, out double top, out double width, out double height)
    {
        var display = CreateQuickAnalysisDisplayViewport(viewport, zoomFactor);
        return TryGetOptionsCellBounds(display.RowMetrics, display.ColMetrics, address,
            showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0,
            showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0,
            out left, out top, out width, out height);
    }

    private void AddPasteOptionsOverlay(Canvas overlay, ViewportModel viewport, bool showHeadings, double zoomFactor)
    {
        _pasteOptionsButton = null;
        if (_pasteOptionsTracker.Update(_session, _session.SelectedRange) is not { } range ||
            !_session.CanReplaceLastPaste ||
            range.Start.Sheet != _session.ActiveSheet.Id ||
            !TryGetOptionsCellBounds(viewport, range.End, showHeadings, zoomFactor, out var left, out var top, out var width, out var height))
        {
            return;
        }

        var button = CreatePasteOptionsButton(range);
        var desiredLeft = left + width + 1;
        var desiredTop = top + height + 1;
        Canvas.SetLeft(button, desiredLeft);
        Canvas.SetTop(button, desiredTop);
        overlay.Children.Add(button);
        _pasteOptionsButton = button;

        // WPF keeps the button inside the grid overlay (RefreshPasteOptionsButton clamps against the
        // overlay's actual size); the overlay and the button have no size until they are laid out,
        // so re-clamp once either reports one.
        void Reclamp()
        {
            var visible = GetVisibleOptionsSize(overlay);
            var (clampedLeft, clampedTop) = ClampPasteOptionsButtonPosition(
                desiredLeft,
                desiredTop,
                button.Bounds.Width > 0 ? button.Bounds.Width : EstimatedPasteOptionsWidth,
                visible.Width,
                visible.Height);
            Canvas.SetLeft(button, clampedLeft);
            Canvas.SetTop(button, clampedTop);
        }

        TrackOptionsViewport(overlay, button, Reclamp);
        if (!_pasteOptionsKeysHooked)
        {
            _pasteOptionsKeysHooked = true;
            AddHandler(KeyDownEvent, PasteOptions_KeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(KeyUpEvent, PasteOptions_KeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        }
    }

    private void AddQuickAnalysisSelectionOverlay(Canvas overlay, ViewportModel viewport, bool showHeadings, double zoomFactor)
    {
        _quickAnalysisSelectionButton = null;
        if (!_optionsRuntimeSession.LiveOptions.ShowQuickAnalysisOptionsOnSelection ||
            QuickAnalysisSelectionAffordancePlanner.Plan(_session.ActiveSheet, _session.SelectedRange) is not { } range ||
            viewport.RowMetrics.Count == 0 || viewport.ColMetrics.Count == 0)
        {
            return;
        }

        const double buttonSize = 24;
        var anchor = QuickAnalysisMenuPlacementPlanner.BuildAnchor(
            range,
            CreateQuickAnalysisDisplayViewport(viewport, zoomFactor),
            showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0,
            showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0);
        var desiredLeft = anchor.X;
        var desiredTop = anchor.Y;
        var button = new Button
        {
            Width = buttonSize,
            Height = buttonSize,
            MinWidth = buttonSize,
            MinHeight = buttonSize,
            Padding = new Thickness(0),
            Background = Brushes.White,
            BorderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xC6, 0xC6, 0xC6)),
            BorderThickness = new Thickness(1),
            Focusable = false,
            // Draw the lightning symbol directly. Segoe UI Symbol is absent on macOS and
            // emoji fallback can render the glyph in color or at a different baseline.
            Content = new global::Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 9,0 L 2,9 L 7,9 L 6,16 L 14,6 L 9,6 L 11,0 Z"),
                Fill = Brushes.Black,
                Width = 14,
                Height = 16,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
            },
        };
        ToolTip.SetTip(button, UiText.Get("TableLoc_QaDialogTitle"));
        AutomationProperties.SetAutomationId(button, "QuickAnalysisSelectionButton");
        AutomationProperties.SetName(button, UiText.Get("TableLoc_QaDialogTitle"));
        button.Click += (_, _) => RunGuarded(ShowQuickAnalysisDialogAsync);
        Canvas.SetLeft(button, desiredLeft);
        Canvas.SetTop(button, desiredTop);
        overlay.Children.Add(button);
        _quickAnalysisSelectionButton = button;

        void Reclamp()
        {
            var visible = GetVisibleOptionsSize(overlay);
            var position = PlaceOptionsBeside(new Point(desiredLeft, desiredTop),
                new Size(buttonSize, buttonSize), visible, GetOccupiedOptionsBounds());
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
        }

        TrackOptionsViewport(overlay, button, Reclamp);
        var adjacent = _pasteOptionsButton ?? _autofillOptionsButton;
        if (adjacent is not null)
            adjacent.PropertyChanged += (_, e) =>
            {
                if (e.Property == BoundsProperty)
                    Reclamp();
            };
    }

    private void RefreshQuickAnalysisSelectionVisibilityForSharedOptions()
    {
        if (!_optionsRuntimeSession.LiveOptions.ShowQuickAnalysisOptionsOnSelection)
        {
            if (_quickAnalysisSelectionButton is { } button)
                button.IsVisible = false;
            return;
        }

        if (_quickAnalysisSelectionButton is { } existingButton)
        {
            existingButton.IsVisible = true;
            return;
        }

        if (QuickAnalysisSelectionAffordancePlanner.Plan(_session.ActiveSheet, _session.SelectedRange) is not null)
            RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
    }

    /// <summary>
    /// WPF's RefreshPasteOptionsButton clamp: the button sits just past the pasted range's corner but
    /// never leaves the overlay. A zero overlay size (not laid out yet) leaves that axis unclamped.
    /// </summary>
    internal static (double Left, double Top) ClampPasteOptionsButtonPosition(
        double desiredLeft,
        double desiredTop,
        double buttonWidth,
        double overlayWidth,
        double overlayHeight)
    {
        var left = overlayWidth > 0
            ? Math.Min(desiredLeft, Math.Max(0, overlayWidth - buttonWidth))
            : desiredLeft;
        var top = overlayHeight > 0
            ? Math.Min(desiredTop, Math.Max(0, overlayHeight - PasteOptionsPlanner.ButtonHeight))
            : desiredTop;
        return (Math.Max(0, left), Math.Max(0, top));
    }

    // Excel opens the Paste Options menu when Ctrl is pressed and released on its own, and Esc
    // dismisses the button.
    private void PasteOptions_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_pasteOptionsButton is null)
            return;

        if (e.Key == Key.Escape)
        {
            _pasteOptionsTracker.Dismiss();
            _pasteOptionsButton.IsVisible = false;
            return;
        }

        _pasteOptionsCtrlAlone = e.Key is Key.LeftCtrl or Key.RightCtrl;
    }

    private void PasteOptions_KeyUp(object? sender, KeyEventArgs e)
    {
        if (_pasteOptionsCtrlAlone && e.Key is Key.LeftCtrl or Key.RightCtrl &&
            _pasteOptionsButton is { IsVisible: true, Flyout: { } flyout } button)
        {
            flyout.ShowAt(button);
        }

        _pasteOptionsCtrlAlone = false;
    }

    private Button CreatePasteOptionsButton(GridRange range)
    {
        var menu = new MenuFlyout();
        foreach (var item in PasteOptionsPlanner.Items)
        {
            if (item.IsGroupHeading)
            {
                if (menu.Items.Count > 0)
                    menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Header = item.Header, IsEnabled = false, FontWeight = FontWeight.Bold });
                continue;
            }

            var commandId = item.RibbonCommandId!;
            var menuItem = new MenuItem
            {
                Header = item.Header,
                IsEnabled = _ribbonCommandRegistry?.TryGet(new RibbonCommandId(commandId), out _) == true,
            };
            menuItem.Click += (_, _) => ApplyPasteOption(commandId, range);
            menu.Items.Add(menuItem);
        }

        var button = new Button
        {
            Height = PasteOptionsPlanner.ButtonHeight,
            MinHeight = 0,
            Padding = new Thickness(2, 0, 3, 0),
            Background = Brushes.White,
            BorderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xC6, 0xC6, 0xC6)),
            BorderThickness = new Thickness(1),
            Focusable = false,
            Content = new StackPanel
            {
                Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                Children =
                {
                    AvaloniaRibbonIcons.Build(RibbonCommandIconKind.Paste, 14),
                    new TextBlock { Text = PasteOptionsPlanner.ButtonText, FontSize = 11, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center },
                    new TextBlock { Text = "▾", FontSize = 9, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center },
                },
            },
            Flyout = menu,
        };
        ToolTip.SetTip(button, PasteOptionsPlanner.ButtonToolTip);
        AutomationProperties.SetAutomationId(button, PasteOptionsPlanner.ButtonAutomationId);
        AutomationProperties.SetName(button, PasteOptionsPlanner.ButtonToolTip);
        return button;
    }

    /// <summary>Replaces the paste the button belongs to with the chosen kind of paste.</summary>
    internal void ApplyPasteOption(string ribbonCommandId, GridRange pastedRange) =>
        RunGuarded(() => ApplyPasteOptionAsync(ribbonCommandId, pastedRange));

    internal async Task ApplyPasteOptionAsync(string ribbonCommandId, GridRange pastedRange)
    {
        if (_session.LastPasteRange != pastedRange)
            return;
        if (_ribbonCommandRegistry?.TryGet(new RibbonCommandId(ribbonCommandId), out _) != true)
            return;

        // Await the same paste handlers used by the ribbon so a failed clipboard read can restore
        // the original paste. The ribbon bindings themselves launch these handlers without a Task.
        Func<PasteReplacementContext, Task>? paste = ribbonCommandId switch
        {
            "Paste" => context => PasteClipboardTextCoreAsync(context),
            "Paste Formulas" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.Formulas, default, "Formulas", false, context),
            "Keep Source Column Widths" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.All, default, "Keep Source Column Widths", true, context),
            "Transpose Paste" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.All, new PasteSpecialOptions(Transpose: true), "Transpose", false, context),
            "Paste Values" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.Values, default, "Values", false, context),
            "Values & Source Formatting" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.All, new PasteSpecialOptions(ContentKind: PasteSpecialContentKind.ValuesAndSourceFormatting), "Values & Source Formatting", false, context),
            "Paste Formatting" => context => PasteSpecialClipboardTextCoreAsync(PasteCellsMode.Formats, default, "Formatting", false, context),
            "Paste Link" => context => PasteLinkFromClipboardCoreAsync("Paste Link", context),
            "Picture" => context => PastePictureFromClipboardCoreAsync("Picture", false, context),
            "Linked Picture" => context => PastePictureFromClipboardCoreAsync("Linked Picture", true, context),
            _ => null,
        };
        if (paste is null)
            return;

        var session = _session;
        var beforeRange = session.SelectedRange;
        var beforeCell = session.ActiveCell;
        var beforeVersion = session.UndoStackVersion;
        var beforeSheets = session.GetCurrentGroupedEditSheetIds().ToArray();
        var clipboard = new PasteReplacementClipboard();
        if (_drawingClipboardWrite is { } pendingCopy)
            await pendingCopy;
        await clipboard.CaptureAsync(_platformClipboard, WorkbookClipboardSession.PasteReadRequest);
        await clipboard.CaptureAsync(_platformClipboard, new PlatformClipboardReadRequest(
            CustomFormats: [HtmlClipboardFormat, HtmlWindowsClipboardFormat]));
        if (ribbonCommandId is "Paste Link" or "Picture" or "Linked Picture")
            await clipboard.CaptureAsync(_platformClipboard, PlatformClipboardReadRequest.Text);
        var observation = WorkbookClipboardSession.Observe(await clipboard.ReadAsync(WorkbookClipboardSession.PasteReadRequest));
        if (ribbonCommandId == "Paste" && session.ShouldPreferExternalClipboardImage(observation.Text))
            await clipboard.CaptureAsync(_platformClipboard, PlatformClipboardReadRequest.Image);
        var htmlRead = await clipboard.ReadAsync(new PlatformClipboardReadRequest(
            CustomFormats: [HtmlClipboardFormat, HtmlWindowsClipboardFormat]));
        var html = htmlRead.Status == PlatformClipboardReadStatus.Success
            ? htmlRead.Value?.GetText(HtmlClipboardFormat.Name) ?? htmlRead.Value?.GetText(HtmlWindowsClipboardFormat.Name)
            : null;

        if (!ReferenceEquals(_session, session) || session.UndoStackVersion != beforeVersion ||
            session.SelectedRange != beforeRange || session.ActiveCell != beforeCell ||
            !session.GetCurrentGroupedEditSheetIds().SequenceEqual(beforeSheets) ||
            session.LastPasteRange != pastedRange || _isOpening || _isSaving)
            return;

        if (_lastPasteSource is { } source && ReferenceEquals(source.Session, session) &&
            source.UndoVersion == beforeVersion &&
            (!observation.Available || observation.ReadFailed || source.Text != observation.Text ||
             source.Marker != observation.Marker || source.Html != html))
        {
            ShowEditIssue(UiText.Get("MainLoc_PasteSpecialFailed"));
            return;
        }

        _pasteOptionsTracker.Dismiss();
        var undo = session.UndoLastPasteForOptions();
        if (!undo.Success)
        {
            RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
            ShowEditIssue(undo.ErrorMessage ?? UiText.Get("MainLoc_PasteSpecialFailed"));
            return;
        }

        session.SelectRange(pastedRange);
        var undoVersion = session.UndoStackVersion;
        var context = new PasteReplacementContext(session, session.SelectedRange, session.ActiveCell, undoVersion,
            session.GetCurrentGroupedEditSheetIds().ToArray(), clipboard);
        RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
        try
        {
            await paste(context);
        }
        finally
        {
            // A failed paste leaves the undo stack at this version. Restore only if no other
            // workbook edit occurred while the clipboard operation was pending.
            if (ReferenceEquals(_session, session) && session.UndoStackVersion == undoVersion && session.CanRedo)
            {
                var restored = session.RedoLastEdit();
                if (restored.Success)
                    RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
            }
        }
    }
}
