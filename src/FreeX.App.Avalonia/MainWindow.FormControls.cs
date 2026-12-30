using System;
using System.Globalization;
using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Drawing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // Parity with the WPF GridView.FormControls renderer: draw static chrome for legacy Excel form
    // controls (checkbox/option/spinner/scrollbar/groupbox/label) on the Avalonia drawing overlay.
    // Positioning reuses the same anchor->displayed-bounds path slicers/timelines use.
    private void AddFormControlOverlays(Canvas overlay, ViewportModel viewport)
    {
        var sheet = _session.ActiveSheet;
        if (sheet.FormControls is not { Count: > 0 })
            return;

        // Mirror WPF's per-viewport-refresh sync (MainWindow.Viewport.cs): re-derive each control's
        // IsChecked/Value/SelectedIndex from its linked cell's current value (so a direct cell edit
        // or formula recalc is reflected even without clicking the control), and populate DropDown/
        // ListBox SelectedText from ListFillRange so the caption actually renders on Avalonia too.
        FormControlInteractionService.SyncControlsFromLinkedCells(sheet, _session.Workbook);
        FormControlListResolver.PopulateSelectedText(sheet, _session.Workbook);

        var showHeadings = _session.IsShowingHeadings;
        var zoomFactor = GetActiveZoomFactor();

        foreach (var control in sheet.FormControls)
        {
            if (!FormControlRenderPlanner.IsRenderable(control.Kind))
                continue;
            if (!FormControlRenderPlanner.TryCreateAnchorRange(control, out var anchor) || anchor is null)
                continue;

            foreach (var (bounds, clip) in ResolveDrawingPaneBounds(sheet, viewport, anchor, showHeadings,
                         zoomFactor, wholeCells: control.AnchorOffsets is null, minimumWidth: 1, minimumHeight: 1, showFormulas: _session.IsShowingFormulas))
            {
                var items = CreateFormControlListItems(control, sheet);
                var visual = new FormControlVisual(control, zoomFactor, OnFormControlClicked, items)
                {
                    Width = Math.Max(1, bounds.Width),
                    Height = Math.Max(1, bounds.Height),
                };
                ClipDrawingToWorksheet(visual, viewport, showHeadings, zoomFactor, bounds);
                Canvas.SetLeft(visual, bounds.Left);
                Canvas.SetTop(visual, bounds.Top);
                GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor).Children.Add(visual);
            }
        }
    }

    private IList? CreateFormControlListItems(FormControlModel control, Sheet sheet)
    {
        if (control.Kind is not (FormControlKind.DropDown or FormControlKind.ListBox))
            return null;
        var count = FormControlListResolver.EstimateItemCount(control, sheet, _session.Workbook);
        return new FormControlListItems(count,
            index => FormControlListResolver.ResolveItemText(control, sheet, _session.Workbook, index) ?? string.Empty);
    }

    internal static bool TryResolveFormControlBounds(
        Sheet sheet,
        ViewportModel viewport,
        FormControlModel control,
        bool showHeadings,
        double zoomFactor,
        out (double Left, double Top, double Width, double Height) bounds)
    {
        bounds = default;
        return FormControlRenderPlanner.TryCreateAnchorRange(control, out var anchor) && anchor is not null &&
            TryResolveDrawingAnchorBounds(sheet, viewport, anchor, showHeadings, zoomFactor,
                wholeCells: control.AnchorOffsets is null, minimumWidth: 1, minimumHeight: 1, out bounds);
    }

    /// <summary>
    /// Called by <see cref="FormControlVisual"/> when the user clicks a form control.
    /// Routes to <see cref="FormControlInteractionService"/> and executes the resulting command
    /// through the session (undoable, triggers recalc), then refreshes the shell.
    /// </summary>
    private void OnFormControlClicked(FormControlModel control, FormControlInteractionPlan interaction)
    {
        var sheet = _session.ActiveSheet;
        var sheetId = sheet.Id;
        var workbook = _session.Workbook;

        var command = control.Kind is (FormControlKind.ScrollBar or FormControlKind.Spinner) && interaction.TargetValue is { } value
            ? FormControlInteractionService.CreateSetValueCommand(control, value, sheetId, workbook)
            : control.Kind == FormControlKind.DropDown && interaction.ListItemIndex > 0
            ? FormControlInteractionService.CreateSelectListItemCommand(control, interaction.ListItemIndex, sheetId, workbook)
            : FormControlInteractionService.CreateCommand(
                new FormControlInteractionRequest(control, interaction.Gesture, interaction.ListItemIndex),
                sheet.FormControls, sheetId, workbook);

        if (command is null)
        {
            // In-model state already mutated — just refresh rendering.
            RefreshShell(string.Empty);
            return;
        }

        var result = _session.ExecuteReviewCommand(command);
        if (!result.Success)
        {
            RefreshShell(result.ErrorMessage ?? UiText.Get("FormControls_InteractionFailed"));
            return;
        }

        if (result.RecalcReport is not null)
            RefreshShell(string.Empty);
        else
            RefreshShell(string.Empty);
    }

}

/// <summary>Marks an interactive worksheet control that handles its own vertical wheel input.</summary>
internal interface IWorksheetWheelScrollOwner
{
    bool OwnsWorksheetWheel { get; }
}

/// <summary>Draws one legacy form control's static chrome, mirroring the WPF renderer's appearance.</summary>
internal sealed class FormControlVisual : Control, IWorksheetWheelScrollOwner
{
    private static readonly IBrush GlyphBrush = Brushes.Black;
    private static readonly IBrush BoxFill = Brushes.White;
    private static readonly IBrush ChromeFill = new ImmutableSolidColorBrush(Color.FromRgb(240, 240, 240));
    private static readonly IBrush ShadowBrush = new ImmutableSolidColorBrush(Color.FromRgb(128, 128, 128));
    private static readonly IBrush HighlightBrush = Brushes.White;
    private static readonly IBrush DarkShadowBrush = new ImmutableSolidColorBrush(Color.FromRgb(105, 105, 105));

    private readonly FormControlModel _control;
    private readonly double _zoom;
    private readonly Action<FormControlModel, FormControlInteractionPlan>? _clickCallback;
    private readonly IList? _listItems;
    private int _listFirstIndex;
    private readonly PointerWheelNotchAccumulator _listWheelAccumulator = new();
    public bool OwnsWorksheetWheel =>
        IsHitTestVisible && _control.Kind == FormControlKind.ListBox && _listItems is { Count: > 0 };
    private bool _listInitialized;
    private Flyout? _openListPicker;
    private double? _scrollDragOffset;
    private int? _scrollPreviewValue;
    internal FormControlModel Model => _control;

    protected override AutomationPeer OnCreateAutomationPeer() => _control.Kind switch
    {
        FormControlKind.CheckBox when _clickCallback is not null => new CheckBoxPeer(this),
        FormControlKind.DropDown when _clickCallback is not null => new PickerPeer(this),
        FormControlKind.OptionButton when _clickCallback is not null => new RadioPeer(this),
        FormControlKind.ListBox when _clickCallback is not null => new ListPeer(this),
        FormControlKind.Spinner or FormControlKind.ScrollBar
            when _clickCallback is not null => new RangePeer(this),
        _ => new FormControlPeer(this)
    };

    private void InvokeAutomation()
    {
        if (!IsEffectivelyEnabled || !IsEffectivelyVisible || _clickCallback is null)
            return;
        if (_control.Kind is FormControlKind.DropDown or FormControlKind.ListBox && _listItems is { Count: > 0 })
            ShowListPicker();
        else if (_control.Kind is FormControlKind.CheckBox or FormControlKind.OptionButton)
            _clickCallback(_control, new(FormControlGesture.Body, 0));
        InvalidateVisual();
    }

    private class FormControlPeer(FormControlVisual owner) : ControlAutomationPeer(owner)
    {
        protected FormControlVisual Visual => (FormControlVisual)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => Visual._control.Kind switch
        {
            FormControlKind.CheckBox => AutomationControlType.CheckBox,
            FormControlKind.OptionButton => AutomationControlType.RadioButton,
            FormControlKind.DropDown => AutomationControlType.ComboBox,
            FormControlKind.ListBox => AutomationControlType.List,
            FormControlKind.Spinner => AutomationControlType.Spinner,
            FormControlKind.ScrollBar => AutomationControlType.ScrollBar,
            FormControlKind.Button => AutomationControlType.Button,
            _ => AutomationControlType.Text
        };
        protected override string GetNameCore() => string.IsNullOrWhiteSpace(Visual._control.Caption)
            ? Visual._control.Name ?? Visual._control.Kind.ToString() : Visual._control.Caption;
    }

    private sealed class CheckBoxPeer(FormControlVisual owner) : FormControlPeer(owner), IToggleProvider
    {
        public ToggleState ToggleState => Visual._control.IsChecked ? ToggleState.On : ToggleState.Off;
        public void Toggle() => Visual.InvokeAutomation();
    }

    private sealed class RadioPeer(FormControlVisual owner) : FormControlPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => Visual._control.IsChecked;
        public ISelectionProvider? SelectionContainer => null;
        public void Select() => Visual.InvokeAutomation();
        public void AddToSelection() => Select();
        public void RemoveFromSelection() => throw new InvalidOperationException("Select another option in the group.");
    }

    private sealed class ListPeer(FormControlVisual owner) : FormControlPeer(owner), ISelectionProvider
    {
        private readonly Dictionary<int, ListItemPeer> _items = [];
        public bool CanSelectMultiple => false;
        public bool IsSelectionRequired => false;
        private ListItemPeer Item(int index)
        {
            if (!_items.TryGetValue(index, out var item))
            {
                if (_items.Count >= 512)
                    _items.Clear();
                _items[index] = item = new ListItemPeer(Visual, this, index);
            }
            return item;
        }

        public IReadOnlyList<AutomationPeer> GetSelection() =>
            Visual._control.SelectedIndex is > 0 and var selected && selected <= (Visual._listItems?.Count ?? 0)
                ? [Item(selected - 1)] : [];

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore()
        {
            var count = Visual._listItems?.Count ?? 0;
            var first = Visual._listInitialized ? Visual._listFirstIndex :
                Math.Clamp((Visual._control.SelectedIndex ?? 1) - Visual.VisibleListRows, 0,
                    Math.Max(0, count - Visual.VisibleListRows));
            var displayedRows = Math.Max(1, (int)Math.Ceiling(Math.Max(0, Visual.Bounds.Height - 1) /
                (FormControlRenderPlanner.ListItemRowHeight * Visual._zoom)));
            return Enumerable.Range(first, Math.Min(displayedRows, Math.Max(0, count - first)))
                .Select(index => (AutomationPeer)Item(index)).ToArray();
        }

        internal void RefreshItems() => InvalidateChildren();
    }

    private sealed class ListItemPeer(FormControlVisual visual, ListPeer parent, int index)
        : AutomationPeer, ISelectionItemProvider
    {
        public bool IsSelected => visual._control.SelectedIndex == index + 1;
        public ISelectionProvider? SelectionContainer => parent;
        public void Select()
        {
            if (!visual.IsEffectivelyEnabled || !visual.IsEffectivelyVisible ||
                visual._listItems is not { } items || index >= items.Count)
                return;
            visual.EnsureListItemVisible(index + 1);
            visual._clickCallback?.Invoke(visual._control, new(FormControlGesture.Body, index + 1));
            visual.InvalidateVisual();
            parent.RefreshItems();
        }
        public void AddToSelection() => Select();
        public void RemoveFromSelection() => throw new InvalidOperationException("Select another list item.");
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => [];
        protected override string GetClassNameCore() => "ListBoxItem";
        protected override string GetLocalizedControlTypeCore() => "list item";
        protected override string GetNameCore() => visual._listItems is { } items && index < items.Count
            ? items[index]?.ToString() ?? string.Empty : string.Empty;
        protected override string GetAutomationIdCore() => $"FormControlItem_{index + 1}";
        protected override AutomationPeer GetParentCore() => parent;
        protected override bool TrySetParent(AutomationPeer? value) => value is null || ReferenceEquals(value, parent);
        protected override Rect GetBoundingRectangleCore()
        {
            var height = FormControlRenderPlanner.ListItemRowHeight * visual._zoom;
            var first = visual._listInitialized ? visual._listFirstIndex :
                Math.Clamp((visual._control.SelectedIndex ?? 1) - visual.VisibleListRows, 0,
                    Math.Max(0, (visual._listItems?.Count ?? 0) - visual.VisibleListRows));
            var row = new Rect(1, 1 + (index - first) * height, Math.Max(0, visual.Bounds.Width - 2), height);
            if (index < first || row.Top >= visual.Bounds.Height - 1 ||
                TopLevel.GetTopLevel(visual) is not { } root || visual.TransformToVisual(root) is not { } transform)
                return default;
            return row.Intersect(new Rect(visual.Bounds.Size)).TransformToAABB(transform);
        }
        protected override bool IsOffscreenCore() => !visual.IsEffectivelyVisible || GetBoundingRectangleCore().Size == default;
        protected override bool IsEnabledCore() => visual.IsEffectivelyEnabled;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override bool IsKeyboardFocusableCore() => true;
        protected override bool HasKeyboardFocusCore() => visual.IsFocused && IsSelected;
        protected override void SetFocusCore() { visual.EnsureListItemVisible(index + 1); visual.Focus(); }
        protected override void BringIntoViewCore() { visual.EnsureListItemVisible(index + 1); visual.InvalidateVisual(); }
        protected override string GetAcceleratorKeyCore() => string.Empty;
        protected override string GetAccessKeyCore() => string.Empty;
        protected override AutomationPeer? GetLabeledByCore() => null;
        protected override bool ShowContextMenuCore() => false;
    }

    private sealed class PickerPeer(FormControlVisual owner) : FormControlPeer(owner), IExpandCollapseProvider, IValueProvider
    {
        public bool ShowsMenu => false;
        public ExpandCollapseState ExpandCollapseState => Visual._openListPicker?.IsOpen == true
            ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() => Visual.InvokeAutomation();
        public void Collapse() => Visual._openListPicker?.Hide();
        public bool IsReadOnly => true;
        public string Value => Visual._control.SelectedText ?? string.Empty;
        public void SetValue(string? value) => throw new InvalidOperationException("Select an item from the list.");
    }

    private sealed class RangePeer(FormControlVisual owner) : FormControlPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => !Visual.IsEffectivelyEnabled;
        public double Minimum => Visual._control.Min ?? 0;
        public double Maximum => Math.Max(Minimum, Visual._control.Max ?? 30000);
        public double SmallChange => Math.Max(1, Visual._control.Increment ?? 1);
        public double LargeChange => Math.Max(1, Visual._control.PageChange ?? 10);
        public double Value => Math.Clamp(Visual._control.Value ?? Minimum, Minimum, Maximum);
        public void SetValue(double value)
        {
            if (IsReadOnly || !double.IsFinite(value) || value < Minimum || value > Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            Visual._clickCallback?.Invoke(Visual._control,
                new(FormControlGesture.Body, 0, (int)Math.Round(value)));
            Visual.InvalidateVisual();
        }
    }

    internal void RestoreListViewport(FormControlVisual previous)
    {
        if (_control.Kind != FormControlKind.ListBox || !previous._listInitialized)
            return;
        _listFirstIndex = previous._listFirstIndex;
        _listInitialized = true;
        InvalidateVisual();
    }

    private void RefreshListAutomation()
    {
        if (ControlAutomationPeer.FromElement(this) is ListPeer peer)
            peer.RefreshItems();
    }

    private void EnsureListItemVisible(int oneBasedIndex)
    {
        if (_listItems is null || oneBasedIndex < 1 || oneBasedIndex > _listItems.Count)
            return;
        var visible = VisibleListRows;
        var maximumFirst = Math.Max(0, _listItems.Count - visible);
        if (!_listInitialized)
        {
            _listFirstIndex = Math.Clamp((_control.SelectedIndex ?? 1) - visible, 0, maximumFirst);
            _listInitialized = true;
        }
        _listFirstIndex = Math.Clamp(_listFirstIndex, 0, maximumFirst);
        var index = oneBasedIndex - 1;
        if (index < _listFirstIndex)
            _listFirstIndex = index;
        else if (index >= _listFirstIndex + visible)
            _listFirstIndex = index - visible + 1;
        RefreshListAutomation();
    }

    private int VisibleListRows =>
        Math.Max(1, (int)Math.Floor(Bounds.Height / (FormControlRenderPlanner.ListItemRowHeight * _zoom)));

    public FormControlVisual(
        FormControlModel control,
        double zoom,
        Action<FormControlModel, FormControlInteractionPlan>? clickCallback = null,
        IList? listItems = null)
    {
        _control = control;
        _zoom = zoom <= 0 ? 1 : zoom;
        _clickCallback = clickCallback;
        _listItems = listItems;

        // Enable hit-testing for interactive controls; GroupBox and Label have no interaction.
        var isInteractive = FormControlRenderPlanner.IsInteractive(control.Kind) && clickCallback is not null;
        IsHitTestVisible = isInteractive;

        if (isInteractive)
        {
            Focusable = control.Kind != FormControlKind.Button;
            AutomationProperties.SetName(this, string.IsNullOrWhiteSpace(control.Caption) ? control.Name : control.Caption);
            GotFocus += (_, _) => InvalidateVisual();
            LostFocus += (_, _) => InvalidateVisual();
            KeyDown += OnControlKeyDown;
            AddHandler(PointerPressedEvent, OnPointerPressed, handledEventsToo: false);
            if (control.Kind == FormControlKind.ScrollBar)
            {
                PointerMoved += OnScrollBarMoved;
                PointerReleased += OnScrollBarReleased;
                PointerCaptureLost += (_, _) => CancelScrollBarDrag();
            }
            if (control.Kind == FormControlKind.ListBox)
                AddHandler(PointerWheelChangedEvent, OnListWheelChanged, handledEventsToo: false);
            Cursor = new Cursor(StandardCursorType.Hand);
        }
    }

    private IPen BoxBorderPen => new Pen(ShadowBrush, 1);
    private IPen GlyphPen => new Pen(GlyphBrush, 1.6 * _zoom);

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);
        switch (_control.Kind)
        {
            case FormControlKind.CheckBox: DrawCheckBox(context, rect); break;
            case FormControlKind.OptionButton: DrawOptionButton(context, rect); break;
            case FormControlKind.Spinner: DrawSpinner(context, rect); break;
            case FormControlKind.ScrollBar: DrawScrollBar(context, rect); break;
            case FormControlKind.GroupBox: DrawGroupBox(context, rect); break;
            case FormControlKind.Label: DrawCaption(context, rect, rect.Left + 2); break;
            case FormControlKind.DropDown: DrawDropDown(context, rect); break;
            case FormControlKind.ListBox: DrawListBox(context, rect); break;
            case FormControlKind.Button: DrawButton(context, rect); break;
        }
        if (IsFocused && rect.Width > 3 && rect.Height > 3)
            context.DrawRectangle(null, new Pen(Brushes.DodgerBlue, 1), rect.Deflate(1));
    }

    // ── Pointer interaction ──────────────────────────────────────────────────

    private void OnControlKeyDown(object? sender, KeyEventArgs e)
    {
        if (_clickCallback is null || e.KeyModifiers != KeyModifiers.None)
            return;

        if (_control.Kind == FormControlKind.DropDown && e.Key is Key.Space or Key.Enter or Key.F4 &&
            _listItems is { Count: > 0 })
        {
            e.Handled = true;
            ShowListPicker();
            return;
        }

        if (_control.Kind == FormControlKind.ScrollBar &&
            e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            var min = _control.Min ?? 0;
            var max = Math.Max(min, _control.Max ?? 30000);
            var current = _control.Value ?? min;
            var page = Math.Max(1, _control.PageChange ?? 10);
            var target = e.Key switch
            {
                Key.Home => min,
                Key.End => max,
                Key.PageUp => (int)Math.Clamp((long)current - page, min, max),
                _ => (int)Math.Clamp((long)current + page, min, max)
            };
            e.Handled = true;
            _clickCallback(_control, new(FormControlGesture.Body, 0, target));
            InvalidateVisual();
            return;
        }

        if (_control.Kind == FormControlKind.ListBox && _listItems is { Count: > 0 } &&
            e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            var current = _control.SelectedIndex ?? 0;
            var target = e.Key switch
            {
                Key.Home => 1,
                Key.End => _listItems.Count,
                _ => (int)Math.Clamp((long)current + (e.Key switch
                {
                    Key.Up => -1,
                    Key.Down => 1,
                    Key.PageUp => -VisibleListRows,
                    _ => VisibleListRows
                }), 1, _listItems.Count)
            };
            e.Handled = true;
            EnsureListItemVisible(target);
            _clickCallback(_control, new(FormControlGesture.Body, target));
            InvalidateVisual();
            return;
        }

        FormControlInteractionPlan? interaction = _control.Kind switch
        {
            FormControlKind.CheckBox or FormControlKind.OptionButton when e.Key is Key.Space or Key.Enter =>
                new(FormControlGesture.Body, 0),
            FormControlKind.Spinner when e.Key == Key.Up => new(FormControlGesture.StepUp, 0),
            FormControlKind.Spinner when e.Key == Key.Down => new(FormControlGesture.StepDown, 0),
            FormControlKind.ScrollBar when e.Key is Key.Up or Key.Left => new(FormControlGesture.StepUp, 0),
            FormControlKind.ScrollBar when e.Key is Key.Down or Key.Right => new(FormControlGesture.StepDown, 0),
            _ => null
        };
        if (interaction is not { } plan)
            return;
        e.Handled = true;
        if (_control.Kind == FormControlKind.ListBox)
            EnsureListItemVisible(plan.ListItemIndex);
        _clickCallback(_control, plan);
        InvalidateVisual();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_clickCallback is null)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        Focus();
        if (_control.Kind == FormControlKind.DropDown && _listItems is { Count: > 0 })
        {
            ShowListPicker();
            e.Handled = true;
            return;
        }

        var point = e.GetPosition(this);
        var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);

        if (_control.Kind == FormControlKind.ScrollBar)
        {
            var layout = FormControlRenderPlanner.GetScrollBarLayout(ToLayoutRect(rect), _control);
            var position = layout.Position(new LayoutPoint(point.X, point.Y));
            var buttons = FormControlRenderPlanner.GetScrollBarButtonLayout(ToLayoutRect(rect));
            var axisStart = layout.Horizontal ? rect.Left : rect.Top;
            var axisEnd = layout.Horizontal ? rect.Right : rect.Bottom;
            var firstEnd = layout.Horizontal ? buttons.FirstButton.Right : buttons.FirstButton.Bottom;
            var secondStart = layout.Horizontal ? buttons.SecondButton.Left : buttons.SecondButton.Top;
            if (position >= firstEnd && position <= secondStart && position >= axisStart && position <= axisEnd)
            {
                e.Handled = true;
                if (position >= layout.ThumbStart && position <= layout.ThumbStart + layout.ThumbLength)
                {
                    _scrollDragOffset = position - layout.ThumbStart;
                    _scrollPreviewValue = _control.Value ?? layout.Minimum;
                    e.Pointer.Capture(this);
                }
                else
                {
                    var current = _control.Value ?? layout.Minimum;
                    var page = Math.Max(1, _control.PageChange ?? 10);
                    var target = (int)Math.Clamp((long)current + (position < layout.ThumbStart ? -page : page),
                        layout.Minimum, layout.Maximum);
                    _clickCallback(_control, new(FormControlGesture.Body, 0, target));
                }
                InvalidateVisual();
                return;
            }
        }

        var interaction = FormControlRenderPlanner.PlanInteraction(
            _control,
            ToLayoutRect(rect),
            new LayoutPoint(point.X, point.Y),
            _control.Kind == FormControlKind.Spinner ? GetSpinnerButtonLayout(rect).FirstButton.Width : 0,
            _zoom,
            _listFirstIndex);
        if (_control.Kind == FormControlKind.ListBox &&
            (_listItems is null || interaction.ListItemIndex < 1 || interaction.ListItemIndex > _listItems.Count))
        {
            e.Handled = true;
            return;
        }
        _clickCallback(_control, interaction);
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnScrollBarMoved(object? sender, PointerEventArgs e)
    {
        if (_scrollDragOffset is not { } offset) return;
        var layout = FormControlRenderPlanner.GetScrollBarLayout(
            new LayoutRect(0, 0, Bounds.Width, Bounds.Height), _control, _scrollPreviewValue);
        var point = e.GetPosition(this);
        _scrollPreviewValue = layout.ValueAt(layout.Position(new LayoutPoint(point.X, point.Y)) - offset);
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnScrollBarReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_scrollDragOffset is not { } offset) return;
        var layout = FormControlRenderPlanner.GetScrollBarLayout(
            new LayoutRect(0, 0, Bounds.Width, Bounds.Height), _control, _scrollPreviewValue);
        var point = e.GetPosition(this);
        var target = layout.ValueAt(layout.Position(new LayoutPoint(point.X, point.Y)) - offset);
        CancelScrollBarDrag();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (target != (_control.Value ?? layout.Minimum))
            _clickCallback?.Invoke(_control, new(FormControlGesture.Body, 0, target));
    }

    private void CancelScrollBarDrag()
    {
        if (_scrollDragOffset is null) return;
        _scrollDragOffset = null;
        _scrollPreviewValue = null;
        InvalidateVisual();
    }

    private void OnListWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_listItems is null || !double.IsFinite(e.Delta.Y) || e.Delta.Y == 0)
            return;
        // Consume even at the boundary or while a trackpad notch is accumulating.
        e.Handled = true;
        var notches = MainWindow.ResolveChildWheelNotches(e.Delta.Y, _listWheelAccumulator);
        var visible = Math.Max(1, (int)Math.Floor(Bounds.Height / (FormControlRenderPlanner.ListItemRowHeight * _zoom)));
        var next = (int)Math.Clamp((long)_listFirstIndex - notches, 0, Math.Max(0, _listItems.Count - visible));
        if (next == _listFirstIndex)
            return;
        _listFirstIndex = next;
        RefreshListAutomation();
        InvalidateVisual();
    }

    private void ShowListPicker()
    {
        if (_openListPicker?.IsOpen == true || _listItems is not { Count: > 0 })
            return;
        var picker = CreateListPicker();
        _openListPicker = picker;
        picker.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openListPicker, picker))
                _openListPicker = null;
        };
        picker.ShowAt(this);
    }

    internal Flyout CreateListPicker()
    {
        var list = new ListBox
        {
            ItemsSource = _listItems,
            SelectedIndex = _control.SelectedIndex is > 0 and var selected ? selected - 1 : -1,
            MaxHeight = 280,
            MinWidth = Math.Max(100, Bounds.Width)
        };
        var flyout = new Flyout { Content = list };
        var finished = false;
        void Accept(int index)
        {
            if (finished || index < 0 || index >= (_listItems?.Count ?? 0) || _clickCallback is null)
                return;
            finished = true;
            flyout.Hide();
            Focus();
            _clickCallback(_control, new FormControlInteractionPlan(FormControlGesture.Body, index + 1));
            InvalidateVisual();
        }

        // Selection changes while navigating the list are provisional. A click on an
        // already-selected item must also be accepted.
        list.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || e.Source is not Visual source)
                return;
            var item = source as ListBoxItem ?? source.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
            if (item is not null)
                Accept(list.IndexFromContainer(item));
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Accept(list.SelectedIndex);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                finished = true;
                flyout.Hide();
                Focus();
            }
        }, RoutingStrategies.Tunnel);
        flyout.Opened += (_, _) => list.Focus();
        return flyout;
    }

    // ── Drawing helpers ──────────────────────────────────────────────────────

    private void DrawCheckBox(DrawingContext context, Rect rect)
    {
        var box = ToAvaloniaRect(FormControlRenderPlanner.GetGlyphRect(ToLayoutRect(rect), 13 * _zoom));
        context.DrawRectangle(BoxFill, BoxBorderPen, box);
        context.DrawLine(new Pen(ShadowBrush, 1), box.TopLeft, box.TopRight);
        context.DrawLine(new Pen(ShadowBrush, 1), box.TopLeft, box.BottomLeft);
        if (_control.IsChecked)
        {
            var p1 = new Point(box.Left + box.Width * 0.20, box.Top + box.Height * 0.52);
            var p2 = new Point(box.Left + box.Width * 0.42, box.Top + box.Height * 0.74);
            var p3 = new Point(box.Left + box.Width * 0.80, box.Top + box.Height * 0.24);
            context.DrawLine(GlyphPen, p1, p2);
            context.DrawLine(GlyphPen, p2, p3);
        }

        DrawCaption(context, rect, box.Right + 4);
    }

    private void DrawOptionButton(DrawingContext context, Rect rect)
    {
        var box = ToAvaloniaRect(FormControlRenderPlanner.GetGlyphRect(ToLayoutRect(rect), 13 * _zoom));
        var center = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
        var radius = box.Width / 2;
        context.DrawEllipse(BoxFill, BoxBorderPen, center, radius, radius);
        if (_control.IsChecked)
        {
            var dot = Math.Max(1.5, radius - 3.5);
            context.DrawEllipse(GlyphBrush, null, center, dot, dot);
        }

        DrawCaption(context, rect, box.Right + 4);
    }

    private FormControlButtonPairLayout GetSpinnerButtonLayout(Rect rect)
        => FormControlRenderPlanner.GetSpinnerButtonLayout(ToLayoutRect(rect), 17 * _zoom);

    private void DrawSpinner(DrawingContext context, Rect rect)
    {
        // Include the control's full bounds in hit testing, as on the worksheet renderer.
        context.DrawRectangle(Brushes.Transparent, null, rect);
        var layout = GetSpinnerButtonLayout(rect);
        var up = ToAvaloniaRect(layout.FirstButton);
        var down = ToAvaloniaRect(layout.SecondButton);
        DrawRaisedButton(context, up);
        DrawRaisedButton(context, down);
        DrawTriangle(context, up, layout.FirstDirection);
        DrawTriangle(context, down, layout.SecondDirection);
    }

    private void DrawScrollBar(DrawingContext context, Rect rect)
    {
        context.DrawRectangle(ChromeFill, BoxBorderPen, rect);
        var layout = FormControlRenderPlanner.GetScrollBarButtonLayout(ToLayoutRect(rect));
        var firstButton = ToAvaloniaRect(layout.FirstButton);
        var secondButton = ToAvaloniaRect(layout.SecondButton);
        DrawRaisedButton(context, firstButton);
        DrawRaisedButton(context, secondButton);
        DrawTriangle(context, firstButton, layout.FirstDirection);
        DrawTriangle(context, secondButton, layout.SecondDirection);
        var thumb = FormControlRenderPlanner.GetScrollBarLayout(ToLayoutRect(rect), _control, _scrollPreviewValue).Thumb;
        if (thumb.Width > 0 && thumb.Height > 0)
            DrawRaisedButton(context, ToAvaloniaRect(thumb));
    }

    private void DrawDropDown(DrawingContext context, Rect rect)
    {
        context.DrawRectangle(BoxFill, BoxBorderPen, rect);
        var buttonLayout = FormControlRenderPlanner.GetDropDownButtonRect(ToLayoutRect(rect));
        var button = ToAvaloniaRect(buttonLayout);
        DrawRaisedButton(context, button);
        DrawTriangle(context, button, FormControlTriangleDirection.Down);

        var text = FormControlRenderPlanner.GetSelectedText(_control);
        if (!string.IsNullOrEmpty(text))
        {
            var textLayout = FormControlRenderPlanner.GetDropDownTextRect(
                ToLayoutRect(rect), buttonLayout);
            var textRect = ToAvaloniaRect(textLayout);
            DrawText(context, textRect, textRect.Left + 3, text);
        }
    }

    private void DrawListBox(DrawingContext context, Rect rect)
    {
        context.DrawRectangle(BoxFill, BoxBorderPen, rect);
        var rowHeight = FormControlRenderPlanner.ListItemRowHeight * _zoom;
        if (_listItems is not null && rowHeight > 0)
        {
            DrawListBoxItems(context, rect, rowHeight);
        }

        var rowPen = new Pen(new SolidColorBrush(Color.FromRgb(224, 224, 224)), 1);
        foreach (var y in FormControlRenderPlanner.GetListRowSeparatorYCoordinates(ToLayoutRect(rect), _zoom))
            context.DrawLine(rowPen, new Point(rect.Left + 1, y), new Point(rect.Right - 1, y));
    }

    private void DrawListBoxItems(DrawingContext context, Rect rect, double rowHeight)
    {
        if (_listItems is null)
            return;

        var visible = Math.Max(1, (int)Math.Floor(rect.Height / rowHeight));
        if (!_listInitialized)
        {
            _listFirstIndex = Math.Clamp((_control.SelectedIndex ?? 1) - visible, 0, Math.Max(0, _listItems.Count - visible));
            _listInitialized = true;
        }
        _listFirstIndex = Math.Clamp(_listFirstIndex, 0, Math.Max(0, _listItems.Count - visible));
        using var clip = context.PushClip(rect.Deflate(1));
        for (var index = _listFirstIndex; index < _listItems.Count && (index - _listFirstIndex) * rowHeight < rect.Height - 1; index++)
        {
            var row = new Rect(rect.Left + 1, rect.Top + 1 + (index - _listFirstIndex) * rowHeight, Math.Max(0, rect.Width - 2), rowHeight);
            if (_control.SelectedIndex == index + 1)
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(204, 232, 255)), null, row);
            DrawText(context, row, row.Left + 2, _listItems[index]?.ToString());
        }
    }

    private void DrawButton(DrawingContext context, Rect rect)
    {
        DrawRaisedButton(context, rect);
        var caption = FormControlRenderPlanner.GetCaption(_control);
        if (!string.IsNullOrEmpty(caption))
            DrawCaption(context, rect, rect.Left + Math.Max(0, (rect.Width - MeasureTextWidth(caption)) / 2));
    }

    private double MeasureTextWidth(string text)
    {
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            11 * _zoom,
            GlyphBrush);
        return formatted.Width;
    }

    private void DrawGroupBox(DrawingContext context, Rect rect)
    {
        var layout = FormControlRenderPlanner.GetGroupBoxLayout(ToLayoutRect(rect), 14 * _zoom);
        context.DrawRectangle(null, BoxBorderPen, ToAvaloniaRect(layout.Frame));
        DrawCaption(context, ToAvaloniaRect(layout.Caption), rect.Left + 8);
    }

    private void DrawRaisedButton(DrawingContext context, Rect rect)
    {
        context.DrawRectangle(ChromeFill, null, rect);
        context.DrawLine(new Pen(HighlightBrush, 1), rect.TopLeft, rect.TopRight);
        context.DrawLine(new Pen(HighlightBrush, 1), rect.TopLeft, rect.BottomLeft);
        context.DrawLine(new Pen(DarkShadowBrush, 1), rect.BottomLeft, rect.BottomRight);
        context.DrawLine(new Pen(DarkShadowBrush, 1), rect.TopRight, rect.BottomRight);
    }

    private void DrawTriangle(DrawingContext context, Rect rect, FormControlTriangleDirection direction)
    {
        var layout = FormControlRenderPlanner.GetTriangleLayout(ToLayoutRect(rect), direction);
        var first = new Point(layout.First.X, layout.First.Y);
        var second = new Point(layout.Second.X, layout.Second.Y);
        var third = new Point(layout.Third.X, layout.Third.Y);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(first, isFilled: true);
            ctx.LineTo(second);
            ctx.LineTo(third);
            ctx.EndFigure(isClosed: true);
        }

        context.DrawGeometry(GlyphBrush, null, geometry);
    }

    private void DrawCaption(DrawingContext context, Rect rect, double textLeft)
    {
        DrawText(context, rect, textLeft, FormControlRenderPlanner.GetCaption(_control));
    }

    private void DrawText(DrawingContext context, Rect rect, double textLeft, string? caption)
    {
        if (string.IsNullOrWhiteSpace(caption))
            return;

        var textWidth = Math.Max(1, rect.Right - textLeft - 2);
        var formatted = new FormattedText(
            caption,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            11 * _zoom,
            GlyphBrush)
        {
            MaxTextWidth = textWidth,
            Trimming = TextTrimming.CharacterEllipsis,
        };

        var textTop = rect.Top + Math.Max(0, (rect.Height - formatted.Height) / 2);
        using (context.PushClip(new Rect(textLeft, rect.Top, textWidth, rect.Height)))
            context.DrawText(formatted, new Point(textLeft, textTop));
    }

    private static LayoutRect ToLayoutRect(Rect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static Rect ToAvaloniaRect(LayoutRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
}

/// <summary>Read-only, lazily resolved items for the native list picker and list-box renderer.</summary>
internal sealed class FormControlListItems(int count, Func<int, string> resolve) : IList
{
    public int Count => count;
    public object? this[int index]
    {
        get => index >= 0 && index < count ? resolve(index + 1) : throw new ArgumentOutOfRangeException(nameof(index));
        set => throw new NotSupportedException();
    }
    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < count; i++)
            yield return this[i];
    }
    public int IndexOf(object? value)
    {
        for (var i = 0; i < count; i++)
            if (Equals(this[i], value)) return i;
        return -1;
    }
    public bool Contains(object? value) => IndexOf(value) >= 0;
    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < count; i++)
            array.SetValue(this[i], index + i);
    }
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}
