using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private TextBox? _textBoxInlineEditor;
    private Border? _textBoxInlineEditorChrome;
    private (Guid Id, DrawingPaneClip? Clip)? _drawingTextEditPane;
    private readonly TextBoxInlineEditSession _textBoxInlineEditSession = new();

    private bool IsTextBoxInlineEditorVisible =>
        _textBoxInlineEditor is { IsVisible: true } && _textBoxInlineEditSession.IsActive;

    private bool IsTextBoxInlineEditorActive => IsTextBoxInlineEditorVisible;

    private void BeginTextBoxInlineEdit(Guid textBoxId)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        HideDataValidationDropdown();

        if (IsTextBoxInlineEditorVisible &&
            !_textBoxInlineEditSession.IsEditing(textBoxId) &&
            !HideTextBoxInlineEditor(commit: true))
        {
            return;
        }

        var textBox = GetCurrentSheetTextBox(textBoxId);
        if (textBox is null)
            return;

        EnsureTextBoxInlineEditor();
        var startPlan = _textBoxInlineEditSession.Begin(textBox);
        _textBoxInlineEditor!.Text = startPlan.Text;
        _textBoxInlineEditor.CaretIndex = _textBoxInlineEditor.Text?.Length ?? 0;
        _textBoxInlineEditor.SelectionStart = _textBoxInlineEditor.CaretIndex;
        _textBoxInlineEditor.SelectionEnd = _textBoxInlineEditor.CaretIndex;
        _selectedDrawingObjectKind = SelectionPaneObjectKind.TextBox;
        _selectedDrawingObjectId = textBox.Id;
        _ribbonContextSource.OnDrawingObjectSelected(SelectionPaneObjectKind.TextBox);
        RefreshTableContextualTab();
        RefreshPivotContextualTab();
        RequestOptionalTextBoxInlineLayoutObservation();
        RefreshShell(UiText.Get("MainLoc_Ready"));
        FocusTextBoxInlineEditor();
    }

    private void BeginShapeInlineEdit(Guid shapeId)
    {
        if (!TryCommitPendingFormulaEdit()) return;
        var shape = _session.ActiveSheet.DrawingShapes.FirstOrDefault(item => item.Id == shapeId);
        if (shape is null || !shape.CanContainText) return;
        if (IsTextBoxInlineEditorVisible && !HideTextBoxInlineEditor(commit: true)) return;
        HideDataValidationDropdown();
        EnsureTextBoxInlineEditor();
        _textBoxInlineEditSession.BeginShape(shape);
        _textBoxInlineEditor!.Text = shape.ShapeText ?? string.Empty;
        _selectedDrawingObjectKind = SelectionPaneObjectKind.Shape;
        _selectedDrawingObjectId = shape.Id;
        _ribbonContextSource.OnDrawingObjectSelected(SelectionPaneObjectKind.Shape);
        RefreshTableContextualTab();
        RefreshPivotContextualTab();
        RefreshShell(UiText.Get("MainLoc_Ready"));
        FocusTextBoxInlineEditor();
    }

    private void EnsureTextBoxInlineEditor()
    {
        if (_textBoxInlineEditor is not null)
            return;

        _textBoxInlineEditorChrome = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromRgb(15, 109, 140)),
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false,
            IsVisible = false,
            ZIndex = 100,
        };
        AutomationProperties.SetAutomationId(_textBoxInlineEditorChrome, "TextBoxInlineEditorChrome");
        _textBoxInlineEditor = new TextBox
        {
            AcceptsReturn = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Calibri"),
            FontSize = 12,
            Foreground = Brushes.Black,
            Padding = new Thickness(0),
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
            IsVisible = false,
            ZIndex = 101,
        };
        _textBoxInlineEditor.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        _textBoxInlineEditor.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        AutomationProperties.SetAutomationId(_textBoxInlineEditor, "TextBoxInlineEditor");
        AutomationProperties.SetName(_textBoxInlineEditor, UiText.Get("TextBoxInlineEditor_AutomationName"));
        AutomationProperties.SetHelpText(_textBoxInlineEditor, UiText.Get("TextBoxInlineEditor_HelpText"));
        _textBoxInlineEditor.AddHandler(
            InputElement.KeyDownEvent,
            TextBoxInlineEditor_KeyDown,
            RoutingStrategies.Tunnel);
        _textBoxInlineEditor.TextChanged += (_, _) =>
        {
            if (_textBoxInlineEditSession.EditingTextBoxId is { } textBoxId && _textBoxInlineEditor.IsVisible)
                RecordOptionalTextBoxInlineObservation("editing", textBoxId);
        };
        _textBoxInlineEditor.LostFocus += TextBoxInlineEditor_LostFocus;
        AttachOptionalTextBoxInlineObservation();
    }

    private void AddTextBoxInlineEditorOverlay(
        Canvas overlay,
        ViewportModel viewport,
        bool showHeadings,
        double zoomFactor)
    {
        var textBox = _textBoxInlineEditSession.EditingTextBoxId is { } textBoxId ? GetCurrentSheetTextBox(textBoxId) : null;
        var shape = _textBoxInlineEditSession.EditingShapeId is { } shapeId
            ? _session.ActiveSheet.DrawingShapes.FirstOrDefault(item => item.Id == shapeId) : null;
        if (textBox is null && shape is null)
        {
            HideTextBoxInlineEditor(commit: false, refresh: false);
            return;
        }

        EnsureTextBoxInlineEditor();
        var editor = _textBoxInlineEditor!;
        var chrome = _textBoxInlineEditorChrome!;
        var id = textBox?.Id ?? shape!.Id;
        var projected = FindDrawingTextEditProjection(viewport, id);
        TextBoxFrameLayout layout = default;
        var hasLayout = projected is not null && (textBox is not null
            ? TryGetDisplayedTextBoxLayout(viewport, textBox, projected, showHeadings, zoomFactor, out layout)
            : TryGetDisplayedShapeTextLayout(viewport, shape!, projected, showHeadings, zoomFactor, out layout));
        if (!hasLayout)
        {
            HideTextBoxInlineEditor(commit: true, refresh: false);
            return;
        }

        Canvas.SetLeft(chrome, layout.Bounds.Left);
        Canvas.SetTop(chrome, layout.Bounds.Top);
        chrome.Width = layout.Bounds.Width;
        chrome.Height = layout.Bounds.Height;
        Canvas.SetLeft(editor, layout.TextBounds.Left);
        Canvas.SetTop(editor, layout.TextBounds.Top);
        editor.Width = layout.TextBounds.Width;
        editor.Height = layout.TextBounds.Height;
        var firstParagraph = shape?.ShapeTextDocument is { } document
            ? ShapeTextStyleResolver.Resolve(document, _session.Workbook.Theme).FirstOrDefault() : null;
        var shapeStyle = firstParagraph?.Inlines.FirstOrDefault()?.Style ?? firstParagraph?.DefaultStyle;
        var family = textBox?.TextFontFamily ?? shapeStyle?.FontFamily;
        var points = textBox?.TextFontSizePoints ?? shapeStyle?.FontSizePoints ?? shape?.ShapeTextFontSizePoints ?? 0;
        var color = textBox?.ResolveTextColor(_session.Workbook.Theme) ?? shapeStyle?.Color ?? shape?.ResolveShapeTextColor(_session.Workbook.Theme);
        editor.FontFamily = CreateWorksheetFontFamily(string.IsNullOrWhiteSpace(family) ? _session.Workbook.Theme.MinorFontName : family);
        editor.FontSize = (double.IsFinite(points) && points > 0 ? points * (96.0 / 72.0) : 12) * zoomFactor;
        editor.FontWeight = (textBox?.TextBold ?? shapeStyle?.Bold ?? shape?.ShapeTextBold ?? false) ? FontWeight.Bold : FontWeight.Normal;
        editor.FontStyle = (textBox?.TextItalic ?? shapeStyle?.Italic ?? shape?.ShapeTextItalic ?? false) ? FontStyle.Italic : FontStyle.Normal;
        editor.TextWrapping = shape?.ShapeTextWrap == false ? TextWrapping.NoWrap : TextWrapping.Wrap;
        editor.Foreground = color is { } resolvedColor ? Brush(resolvedColor) : Brushes.Black;
        editor.TextAlignment = (textBox?.TextHAlign ?? firstParagraph?.Alignment ?? shape?.ShapeTextHAlign) switch
        {
            DrawingShapeTextHAlign.Center => TextAlignment.Center,
            DrawingShapeTextHAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Left
        };
        editor.VerticalContentAlignment = (textBox?.TextVAnchor ?? shape?.ShapeTextVAnchor) switch
        {
            DrawingShapeTextVAnchor.Middle => global::Avalonia.Layout.VerticalAlignment.Center,
            DrawingShapeTextVAnchor.Bottom => global::Avalonia.Layout.VerticalAlignment.Bottom,
            _ => global::Avalonia.Layout.VerticalAlignment.Top
        };

        // Editing follows the rotated text frame. Flips apply to the outline only, so the
        // insertion point and text remain readable. Clear transforms when reusing the editor.
        chrome.RenderTransform = null;
        editor.RenderTransform = null;
        var rotation = textBox?.RotationDegrees ?? shape?.RotationDegrees ?? 0;
        ApplyDrawingObjectTransform(chrome, rotation, false, false);
        if (double.IsFinite(rotation) && Math.Abs(rotation % 360) > 0.0001)
        {
            editor.RenderTransformOrigin = new RelativePoint(
                layout.Bounds.Left + layout.Bounds.Width / 2 - layout.TextBounds.Left,
                layout.Bounds.Top + layout.Bounds.Height / 2 - layout.TextBounds.Top, RelativeUnit.Absolute);
            editor.RenderTransform = new RotateTransform(rotation);
        }
        chrome.IsVisible = true;
        editor.IsVisible = true;
        DetachInlineEditorControl(chrome);
        DetachInlineEditorControl(editor);
        DetachInlineEditorControl(chrome);
        DetachInlineEditorControl(editor);
        var layer = GetDrawingPaneLayer(overlay, viewport, projected?.PaneClip, showHeadings, zoomFactor);
        layer.Children.Add(chrome);
        layer.Children.Add(editor);
    }

    private static void DetachInlineEditorControl(Control control)
    {
        if (control.Parent is Panel parent)
            parent.Children.Remove(control);
    }

    private DrawingObjectBounds? FindDrawingTextEditProjection(ViewportModel viewport, Guid id)
    {
        var candidates = viewport.DrawingObjects?.Where(item => item.Id == id).ToArray();
        if (candidates is not { Length: > 0 })
            return null;

        if (_drawingTextEditPane is { } preferred && preferred.Id == id && preferred.Clip is { } clip)
        {
            var match = candidates.FirstOrDefault(item =>
                item.PaneClip is { } candidate && candidate.Left == clip.Left && candidate.Top == clip.Top);
            if (match is not null)
                return match;
        }

        return candidates.OrderByDescending(item =>
        {
            if (item.PaneClip is not { } pane)
                return item.Width * item.Height;
            var width = Math.Max(0, Math.Min(item.Left + item.Width, pane.Left + pane.Width) - Math.Max(item.Left, pane.Left));
            var height = Math.Max(0, Math.Min(item.Top + item.Height, pane.Top + pane.Height) - Math.Max(item.Top, pane.Top));
            return width * height;
        }).First();
    }

    private bool TryGetDisplayedTextBoxLayout(
        ViewportModel viewport, TextBoxModel textBox, DrawingObjectBounds projected,
        bool showHeadings, double zoomFactor, out TextBoxFrameLayout layout)
    {
        layout = default;
        if (!TryGetDisplayedDrawingObjectBounds(viewport, projected, showHeadings, zoomFactor,
                out var x, out var y, out var width, out var height))
            return false;

        layout = TextBoxFrameLayoutPlanner.CreateScaled(new Free.Shared.Drawing.LayoutRect(x, y, width, height), zoomFactor);
        return DrawingObjectViewportPlanner.ShouldDisplayObjectRect(layout.Bounds, textBox.RotationDegrees,
            CalculateDisplayedGridWidth(viewport, showHeadings, zoomFactor),
            CalculateDisplayedGridHeight(viewport, showHeadings, zoomFactor));
    }

    private bool TryGetDisplayedShapeTextLayout(ViewportModel viewport, DrawingShapeModel shape,
        DrawingObjectBounds projected, bool showHeadings, double zoomFactor, out TextBoxFrameLayout layout)
    {
        layout = default;
        if (!TryGetDisplayedDrawingObjectBounds(viewport, projected, showHeadings, zoomFactor,
                out var x, out var y, out var width, out var height))
            return false;
        var bounds = new Free.Shared.Drawing.LayoutRect(x, y, width, height);
        var insets = shape.ShapeTextInsets;
        var left = (insets?.Left / 9525d ?? 4) * zoomFactor;
        var right = (insets?.Right / 9525d ?? 4) * zoomFactor;
        var top = (insets?.Top / 9525d ?? 2) * zoomFactor;
        var bottom = (insets?.Bottom / 9525d ?? 2) * zoomFactor;
        layout = new TextBoxFrameLayout(bounds, new(bounds.Left + left, bounds.Top + top,
            Math.Max(0, bounds.Width - left - right), Math.Max(0, bounds.Height - top - bottom)));
        return DrawingObjectViewportPlanner.ShouldDisplayObjectRect(bounds, shape.RotationDegrees,
            CalculateDisplayedGridWidth(viewport, showHeadings, zoomFactor),
            CalculateDisplayedGridHeight(viewport, showHeadings, zoomFactor));
    }

    private void FocusTextBoxInlineEditor()
    {
        if (!IsTextBoxInlineEditorVisible || _textBoxInlineEditor is null)
            return;

        _textBoxInlineEditor.Focus();
        _textBoxInlineEditor.CaretIndex = _textBoxInlineEditor.Text?.Length ?? 0;
        _textBoxInlineEditor.SelectionStart = _textBoxInlineEditor.CaretIndex;
        _textBoxInlineEditor.SelectionEnd = _textBoxInlineEditor.CaretIndex;
    }

    private bool HideTextBoxInlineEditor(bool commit, bool refresh = true)
    {
        if (_textBoxInlineEditor is null || !_textBoxInlineEditSession.IsActive)
            return true;

        var textChanged = false;
        if (commit)
        {
            var plan = _textBoxInlineEditSession.CreateCommitPlan(
                _session.ActiveSheet.Id,
                _textBoxInlineEditor.Text)!;
            if (plan.TextChanged)
            {
                var result = _session.ExecuteReviewCommand(plan.Command!);
                if (!result.Success)
                {
                    ShowEditIssue(result.ErrorMessage ?? UiText.Get("TextBoxInlineEditor_EditFailed"));
                    return false;
                }

                textChanged = true;
            }
        }

        _textBoxInlineEditor.IsVisible = false;
        if (_textBoxInlineEditorChrome is not null)
            _textBoxInlineEditorChrome.IsVisible = false;
        _textBoxInlineEditSession.Complete();
        _drawingTextEditPane = null;
        if (refresh)
            RefreshShell(textChanged ? "Edit Text Box" : "Ready");
        return true;
    }

    private void TextBoxInlineEditor_KeyDown(object? sender, KeyEventArgs args)
    {
        var action = _textBoxInlineEditSession.PlanKeyDown(
            ToTextBoxInlineEditKey(args.Key),
            args.KeyModifiers != KeyModifiers.None);
        if (action == TextBoxInlineEditKeyAction.None)
            return;

        if (action == TextBoxInlineEditKeyAction.Cancel)
        {
            var cancelPlan = _textBoxInlineEditSession.CreateCancelPlan();
            _textBoxInlineEditor!.Text = cancelPlan?.OriginalText ?? string.Empty;
            HideTextBoxInlineEditor(commit: false);
            if (cancelPlan is { } canceled)
                RecordOptionalTextBoxInlineObservation("canceled", canceled.TextBoxId);
            _sheetGridHost.Focus();
            args.Handled = true;
            return;
        }

        var committedTextBoxId = _textBoxInlineEditSession.EditingTextBoxId;
        if (HideTextBoxInlineEditor(commit: true))
        {
            if (committedTextBoxId is { } textBoxId)
                RecordOptionalTextBoxInlineObservation("committed", textBoxId);
            _sheetGridHost.Focus();
        }

        args.Handled = true;
    }

    private void TextBoxInlineEditor_LostFocus(object? sender, RoutedEventArgs args)
    {
        Dispatcher.UIThread.Post(
            CommitTextBoxInlineEditorLostFocusIfNeeded,
            DispatcherPriority.Input);
    }

    private void CommitTextBoxInlineEditorLostFocusIfNeeded()
    {
        if (!_textBoxInlineEditSession.ShouldCommitLostFocus(
                IsTextBoxInlineEditorVisible,
                _textBoxInlineEditor?.IsFocused == true,
                ReferenceEquals(FocusManager?.GetFocusedElement(), _textBoxInlineEditor)))
        {
            return;
        }

        HideTextBoxInlineEditor(commit: true);
    }

    private static TextBoxInlineEditKey ToTextBoxInlineEditKey(Key key) =>
        key switch
        {
            Key.Escape => TextBoxInlineEditKey.Escape,
            Key.Enter => TextBoxInlineEditKey.Enter,
            Key.Tab => TextBoxInlineEditKey.Tab,
            _ => TextBoxInlineEditKey.Other,
        };

    private TextBoxModel? GetCurrentSheetTextBox(Guid textBoxId) =>
        TextBoxModel.FindById(_session.ActiveSheet.TextBoxes, textBoxId);

    private void HideDataValidationDropdown()
    {
        if (_activeDataValidationDropdown is { } dropdown)
        {
            dropdown.IsDropDownOpen = false;
            dropdown.IsVisible = false;
        }

        _activeDataValidationDropdown = null;
    }
}
