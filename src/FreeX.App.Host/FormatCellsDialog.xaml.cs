using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FreeX.App.Services;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Host;

public partial class FormatCellsDialog : Window
{
    private const double CompactDialogWidth = 550;
    private const double CompactDialogHeight = 510;
    private const double BorderDialogWidth = 620;
    private const double BorderDialogHeight = 540;
    private static FormatCellsDialogTab _lastSelectedTab = FormatCellsDialogTab.Number;

    public StyleDiff? ResultDiff { get; private set; }
    public FormatCellsDialogBorderSelection ResultBorderSelection { get; private set; } = FormatCellsDialogBorderSelection.None;
    public bool? ResultMergeCells { get; private set; }

    private readonly CellStyle _current;
    private readonly WorkbookTheme _theme;
    private readonly bool _initialMergeCells;
    private readonly string? _numberPreviewText;
    private bool _syncingNumberControls;
    private bool _syncingRotationControls;
    private bool _orientationDialDragging;
    private bool _borderPresetClearRequested;
    private bool _fontColorSetFromPalette;
    private WorkbookThemeColorReference? _fontThemeColor;
    private ContextMenu? _fontColorPalettePopup;
    private CellBorder? _borderPresetOutline;
    private CellBorder? _borderPresetInside;

    /// <param name="theme">
    /// freex-theme-border-color-F1 (dialog sibling of the render/export sites): resolves
    /// <paramref name="current"/>'s theme-backed borders (<see cref="CellBorder.ThemeColor"/>) so the
    /// Border tab shows the color the grid is actually painting. Reading <see cref="CellBorder.Color"/>
    /// raw showed the RGB baked in at load time, which disagrees with the grid after a theme swap.
    /// Required (not defaulted) so a new call site cannot silently skip it; callers opening the dialog
    /// on a synthetic border-free style pass <see cref="WorkbookTheme.Office"/>.
    /// </param>
    public FormatCellsDialog(
        CellStyle current,
        WorkbookTheme theme,
        FormatCellsDialogTab initialTab = FormatCellsDialogTab.Number,
        bool mergeCells = false,
        string? numberPreviewText = null)
    {
        _current = current.Clone();
        _theme = theme;
        _initialMergeCells = mergeCells;
        _numberPreviewText = numberPreviewText;
        var effectiveInitialTab = initialTab == FormatCellsDialogTab.Number ? _lastSelectedTab : initialTab;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Populate(_current);
            Tabs.SelectedIndex = (int)effectiveInitialTab;
            UpdateDialogSizeForSelectedTab();
            FocusInitialKeyboardTarget();
        };
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Tabs))
            return;

        if (Tabs.SelectedIndex >= 0 && Tabs.SelectedIndex < Enum.GetValues<FormatCellsDialogTab>().Length)
            _lastSelectedTab = (FormatCellsDialogTab)Tabs.SelectedIndex;
        UpdateDialogSizeForSelectedTab();
    }

    private void UpdateDialogSizeForSelectedTab()
    {
        var borderTabSelected = Tabs.SelectedIndex == (int)FormatCellsDialogTab.Border;
        Width = borderTabSelected ? BorderDialogWidth : CompactDialogWidth;
        Height = borderTabSelected ? BorderDialogHeight : CompactDialogHeight;
    }

    private void FocusInitialKeyboardTarget()
    {
        Control target = Tabs.SelectedIndex switch
        {
            (int)FormatCellsDialogTab.Alignment => DlgHAlignBox,
            (int)FormatCellsDialogTab.Font => DlgFontNameBox,
            (int)FormatCellsDialogTab.Fill => DlgFillColorBox,
            (int)FormatCellsDialogTab.Border => DlgBorderLineStyleList,
            (int)FormatCellsDialogTab.Protection => DlgLockedCheck,
            _ => NumberCategoryList
        };

        target.Focus();
        Keyboard.Focus(target);
    }

    private void Populate(CellStyle s)
    {
        PopulateFillPalettes();
        BuildFontColorPalette();
        NumberCategoryList.ItemsSource = FormatCellsNumberFormatPlanner.Categories;
        NumberSymbolCombo.ItemsSource = FormatCellsNumberFormatPlanner.Symbols;
        NumberSymbolCombo.SelectedIndex = 0;
        NumberNegativeNumbersList.ItemsSource = FormatCellsNumberFormatPlanner.NegativeOptions;
        NumberNegativeNumbersList.SelectedIndex = 0;
        NumberDecimalPlacesBox.Text = DecimalPlacesForFormat(s.NumberFormat).ToString();
        var option = FindNumberFormatOption(s.NumberFormat);
        if (option is not null)
        {
            NumberCategoryList.SelectedItem = option.Category;
            SelectNumberFormatOption(option);
        }
        else
        {
            NumberCategoryList.SelectedItem = "Custom";
            NumberFormatCombo.Text = s.NumberFormat;
        }
        UpdateNumberControlAvailability();
        UpdateNumberPreview();

        DlgFontNameList.ItemsSource = FontNamesWithFallback(s.FontName);
        DlgFontNameList.SelectedItem = s.FontName;
        DlgFontNameBox.Text = s.FontName;
        DlgFontSizeList.ItemsSource = new[] { "8", "9", "10", "11", "12", "14", "16", "18", "20", "24", "28", "36" };
        DlgFontSizeBox.Text         = s.FontSize.ToString("0.#");
        DlgFontSizeList.SelectedItem = DlgFontSizeBox.Text;
        DlgFontStyleList.ItemsSource = new[]
        {
            FormatCellsDialogPlanner.FontStyleLabel(false, false, FontLabels()),
            FormatCellsDialogPlanner.FontStyleLabel(false, true, FontLabels()),
            FormatCellsDialogPlanner.FontStyleLabel(true, false, FontLabels()),
            FormatCellsDialogPlanner.FontStyleLabel(true, true, FontLabels())
        };
        DlgFontStyleList.SelectedItem = FontStyleLabel(s.Bold, s.Italic);
        DlgUnderlineStyleBox.ItemsSource = new[]
        {
            FontLabels().UnderlineNone,
            FontLabels().UnderlineSingle,
            FontLabels().UnderlineDouble,
            FontLabels().UnderlineSingleAccounting,
            FontLabels().UnderlineDoubleAccounting
        };
        DlgDoubleUnderlineCheck.IsChecked = s.DoubleUnderline;
        DlgUnderlineStyleBox.SelectedItem = s.DoubleUnderline
            ? UiText.Get("FormatCells_UnderlineDouble")
            : s.Underline
                ? FontLabels().UnderlineSingle
                : FontLabels().UnderlineNone;
        DlgStrikeCheck.IsChecked    = s.Strikethrough;
        DlgSuperscriptCheck.IsChecked = s.Superscript;
        DlgSubscriptCheck.IsChecked = s.Subscript;
        // Theme-backed font/fill colours resolve against the live theme for the same reason the Border
        // tab does: the box must show the colour the grid is actually painting, not the RGB baked in at
        // load time. Safe to show the resolved value because FormatCellsDialogPlanner re-emits the
        // original theme link when the box comes back unchanged, so OK no longer unlinks the cell.
        DlgFontColorBox.Text        = ColorInputParser.FormatRgbColor(s.ResolveFontColor(_theme));

        DlgFillColorBox.Text = s.ResolveFillColor(_theme) is { } resolvedFill
            ? ColorInputParser.FormatRgbColor(resolvedFill)
            : "";
        DlgFillPatternColorBox.Text = s.ResolveFillPatternColor(_theme) is { } resolvedPatternFill
            ? ColorInputParser.FormatRgbColor(resolvedPatternFill)
            : "";
        DlgFillPatternStyleBox.ItemsSource = FillPatternDisplayChoices().Select(option => option.Label).ToArray();
        DlgFillPatternStyleBox.SelectedItem = FillPatternLabel(s.FillPatternStyle);
        DlgClearFillCheck.IsChecked = false;

        DlgHAlignBox.ItemsSource  = Enum.GetNames(typeof(CellHAlign));
        DlgHAlignBox.SelectedItem = s.HorizontalAlignment.ToString();
        DlgVAlignBox.ItemsSource  = Enum.GetNames(typeof(CellVAlign));
        DlgVAlignBox.SelectedItem = s.VerticalAlignment.ToString();
        DlgWrapTextCheck.IsChecked = s.WrapText;
        DlgShrinkToFitCheck.IsChecked = s.ShrinkToFit;
        DlgMergeCellsCheck.IsChecked = _initialMergeCells;
        DlgIndentLevelBox.Text = s.IndentLevel.ToString();
        DlgTextRotationBox.Text = s.TextRotation.ToString();
        DlgTextRotationSlider.Value = s.TextRotation == 255 ? 0 : s.TextRotation;
        UpdateOrientationDial(s.TextRotation == 255 ? 0 : s.TextRotation);
        DlgReadingOrderBox.ItemsSource = Enum.GetNames(typeof(CellReadingOrder));
        DlgReadingOrderBox.SelectedItem = s.ReadingOrder.ToString();

        PopulateBorder(DlgBorderTopStyleBox, DlgBorderTopColorBox, s.BorderTop, _theme);
        PopulateBorder(DlgBorderRightStyleBox, DlgBorderRightColorBox, s.BorderRight, _theme);
        PopulateBorder(DlgBorderBottomStyleBox, DlgBorderBottomColorBox, s.BorderBottom, _theme);
        PopulateBorder(DlgBorderLeftStyleBox, DlgBorderLeftColorBox, s.BorderLeft, _theme);
        DlgBorderLineStyleBox.ItemsSource = FormatCellsBorderPalettePlanner.StyleChoices;
        DlgBorderLineStyleList.ItemsSource = FormatCellsBorderPalettePlanner.StyleChoices;
        DlgBorderLineStyleBox.SelectedItem = s.BorderBottom.Style == BorderStyle.None
            ? FormatCellsBorderPalettePlanner.ChoiceFor(BorderStyle.Thin)
            : FormatCellsBorderPalettePlanner.ChoiceFor(s.BorderBottom.Style);
        DlgBorderLineStyleList.SelectedItem = DlgBorderLineStyleBox.SelectedItem;
        DlgBorderLineColorBox.Text = ColorInputParser.FormatRgbColor(s.BorderBottom.ResolveColor(_theme));
        PopulateBorderColorPalette();

        DlgLockedCheck.IsChecked = s.Locked;
        DlgHiddenCheck.IsChecked = s.Hidden;

        UpdateFontPreview();
        UpdateFillPreview();
        UpdateBorderPreview();
    }

    private void NumberFormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncDecimalPlacesFromSelectedNumberFormat();
        UpdateNumberPreview();
    }

    private void NumberCategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NumberCategoryList.SelectedItem is not string category)
            return;

        var labels = FormatCellsNumberFormatPlanner.LabelsForCategory(category);

        NumberFormatCombo.ItemsSource = labels;
        NumberFormatCombo.SelectedIndex = labels.Count > 0 ? 0 : -1;
        SyncDecimalPlacesFromSelectedNumberFormat();
        UpdateNumberControlAvailability();
        UpdateNumberPreview();
    }

    private void NumberFormatControl_Changed(object sender, RoutedEventArgs e)
    {
        if (NumberPreview is null)
            return;

        UpdateNumberPreview();
    }

    private void DlgTextRotationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingRotationControls || DlgTextRotationBox is null)
            return;

        _syncingRotationControls = true;
        DlgTextRotationBox.Text = ((int)Math.Round(e.NewValue)).ToString();
        _syncingRotationControls = false;
        UpdateOrientationDial((int)Math.Round(e.NewValue));
    }

    private void DlgTextRotationBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingRotationControls || DlgTextRotationSlider is null
            || !int.TryParse(DlgTextRotationBox.Text, out var rotation)
            || rotation is < -90 or > 90)
            return;

        _syncingRotationControls = true;
        DlgTextRotationSlider.Value = rotation;
        _syncingRotationControls = false;
        UpdateOrientationDial(rotation);
    }

    private void DlgOrientationDial_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _orientationDialDragging = true;
        DlgOrientationDial.CaptureMouse();
        SetRotationFromDial(e.GetPosition(DlgOrientationDial));
        e.Handled = true;
    }

    private void DlgOrientationDial_MouseMove(object sender, MouseEventArgs e)
    {
        if (_orientationDialDragging && e.LeftButton == MouseButtonState.Pressed)
            SetRotationFromDial(e.GetPosition(DlgOrientationDial));
        else if (e.LeftButton != MouseButtonState.Pressed)
            _orientationDialDragging = false;
    }

    private void DlgOrientationDial_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _orientationDialDragging = false;
        DlgOrientationDial.ReleaseMouseCapture();
    }

    private void SetRotationFromDial(Point point)
    {
        var dx = point.X - 36;
        var dy = 36 - point.Y;
        if (Math.Abs(dx) + Math.Abs(dy) < 3)
            return;
        var degrees = (int)Math.Round(Math.Atan2(dy, dx) * 180 / Math.PI);
        DlgTextRotationSlider.Value = Math.Clamp(degrees, -90, 90);
    }

    private void UpdateOrientationDial(int degrees)
    {
        if (DlgOrientationNeedle is null || DlgOrientationSample is null)
            return;
        var radians = degrees * Math.PI / 180;
        DlgOrientationNeedle.X2 = 36 + 25 * Math.Cos(radians);
        DlgOrientationNeedle.Y2 = 36 - 25 * Math.Sin(radians);
        Canvas.SetLeft(DlgOrientationHandle, DlgOrientationNeedle.X2 - 4);
        Canvas.SetTop(DlgOrientationHandle, DlgOrientationNeedle.Y2 - 4);
        DlgOrientationSample.RenderTransform = new RotateTransform(-degrees);
    }

    private void FontStyleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DlgFontStyleList.SelectedItem is not string style)
            return;

        UpdateFontPreview();
    }

    private void FontNameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DlgFontNameList.SelectedItem is string fontName
            && !string.Equals(DlgFontNameBox.Text, fontName, StringComparison.CurrentCulture))
        {
            DlgFontNameBox.Text = fontName;
        }
    }

    private void FontSizeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DlgFontSizeList.SelectedItem is string fontSize
            && !string.Equals(DlgFontSizeBox.Text, fontSize, StringComparison.CurrentCulture))
        {
            DlgFontSizeBox.Text = fontSize;
        }
    }

    private void UnderlineStyleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DlgUnderlineStyleBox.SelectedItem is not string underline)
            return;

        DlgDoubleUnderlineCheck.IsChecked = IsDoubleUnderlineSelected(underline);
        UpdateFontPreview();
    }

    private void FontPreviewInput_Changed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, DlgFontColorBox) && !_fontColorSetFromPalette)
            _fontThemeColor = null;

        if (DlgFontSamplePreview is null)
            return;

        UpdateFontPreview();
    }

    private void FillPreviewInput_Changed(object sender, RoutedEventArgs e)
    {
        if (DlgFillSamplePreview is null)
            return;

        UpdateFillPreview();
    }

    private void BorderPreviewInput_Changed(object sender, RoutedEventArgs e)
    {
        if (DlgBorderPreviewArea is null)
            return;

        UpdateBorderPreview();
    }

    public static int? TryParseSupportedTextRotation(string text)
        => FormatCellsDialogPlanner.TryParseSupportedTextRotation(text);

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (!FormatCellsDialogPlanner.TryCreateResult(
                _current,
                CreatePlannerInput(),
                _theme,
                out var result,
                out var validation))
        {
            ShowPlannerValidation(validation!);
            return;
        }

        ResultDiff = result!.Diff;
        ResultBorderSelection = new FormatCellsDialogBorderSelection(
            result.BorderSelection.Clear,
            result.BorderSelection.Outline,
            result.BorderSelection.Inside);
        ResultMergeCells = result.MergeCells;

        DialogResult = true;
    }

    private FormatCellsDialogInput CreatePlannerInput() =>
        new(
            Number: new FormatCellsDialogNumberInput(
                NumberCategoryList.SelectedItem as string,
                NumberFormatCombo.Text,
                NumberFormatCombo.SelectedIndex,
                NumberDecimalPlacesBox.Text,
                NumberSymbolCombo.SelectedItem as string ?? NumberSymbolCombo.Text,
                NumberNegativeNumbersList.SelectedIndex),
            Font: new FormatCellsDialogFontInput(
                FontLabels(),
                DlgFontNameBox.Text,
                DlgFontNameList.SelectedItem as string,
                DlgFontSizeBox.Text,
                DlgFontStyleList.SelectedItem as string,
                DlgUnderlineStyleBox.SelectedItem as string,
                DlgDoubleUnderlineCheck.IsChecked,
                DlgStrikeCheck.IsChecked,
                DlgSuperscriptCheck.IsChecked,
                DlgSubscriptCheck.IsChecked,
                DlgFontColorBox.Text,
                _fontThemeColor),
            Fill: new FormatCellsDialogFillInput(
                DlgFillColorBox.Text,
                DlgFillPatternColorBox.Text,
                SelectedFillPatternStyle(),
                DlgClearFillCheck.IsChecked == true),
            Alignment: new FormatCellsDialogAlignmentInput(
                DlgHAlignBox.SelectedItem as string,
                DlgVAlignBox.SelectedItem as string,
                DlgWrapTextCheck.IsChecked,
                DlgShrinkToFitCheck.IsChecked,
                DlgIndentLevelBox.Text,
                DlgTextRotationBox.Text,
                _initialMergeCells,
                DlgMergeCellsCheck.IsChecked,
                DlgReadingOrderBox.SelectedItem as string),
            Border: new FormatCellsDialogBorderInput(
                DlgBorderLineColorBox.Text,
                new FormatCellsDialogBorderSideInput(SelectedBorderStyle(DlgBorderTopStyleBox.SelectedItem).ToString(), DlgBorderTopColorBox.Text),
                new FormatCellsDialogBorderSideInput(SelectedBorderStyle(DlgBorderRightStyleBox.SelectedItem).ToString(), DlgBorderRightColorBox.Text),
                new FormatCellsDialogBorderSideInput(SelectedBorderStyle(DlgBorderBottomStyleBox.SelectedItem).ToString(), DlgBorderBottomColorBox.Text),
                new FormatCellsDialogBorderSideInput(SelectedBorderStyle(DlgBorderLeftStyleBox.SelectedItem).ToString(), DlgBorderLeftColorBox.Text),
                _borderPresetClearRequested,
                _borderPresetOutline,
                _borderPresetInside),
            Protection: new FormatCellsDialogProtectionInput(
                DlgLockedCheck.IsChecked,
                DlgHiddenCheck.IsChecked));

    private void ShowPlannerValidation(FormatCellsDialogValidation validation)
    {
        Tabs.SelectedIndex = validation.Tab switch
        {
            FormatCellsDialogPlannerTab.Alignment => (int)FormatCellsDialogTab.Alignment,
            FormatCellsDialogPlannerTab.Font => (int)FormatCellsDialogTab.Font,
            FormatCellsDialogPlannerTab.Fill => (int)FormatCellsDialogTab.Fill,
            FormatCellsDialogPlannerTab.Border => (int)FormatCellsDialogTab.Border,
            FormatCellsDialogPlannerTab.Protection => (int)FormatCellsDialogTab.Protection,
            _ => (int)FormatCellsDialogTab.Number
        };

        var message = UiText.Get(validation.MessageResourceKey);
        switch (validation.Target)
        {
            case FormatCellsDialogValidationTarget.NumberFormat:
                ShowInvalidInputWarning(message, NumberFormatCombo);
                break;
            case FormatCellsDialogValidationTarget.FontSize:
                ShowInvalidInputWarning(message, DlgFontSizeBox);
                break;
            case FormatCellsDialogValidationTarget.FontColor:
                ShowInvalidInputWarning(message, DlgFontColorBox);
                break;
            case FormatCellsDialogValidationTarget.FillColor:
                ShowInvalidInputWarning(message, DlgFillColorBox);
                break;
            case FormatCellsDialogValidationTarget.FillPatternColor:
                ShowInvalidInputWarning(message, DlgFillPatternColorBox);
                break;
            case FormatCellsDialogValidationTarget.IndentLevel:
                ShowInvalidInputWarning(message, DlgIndentLevelBox);
                break;
            case FormatCellsDialogValidationTarget.TextRotation:
                ShowInvalidInputWarning(message, DlgTextRotationBox);
                break;
            case FormatCellsDialogValidationTarget.BorderLineColor:
                ShowInvalidInputWarning(message, DlgBorderLineColorBox);
                break;
            case FormatCellsDialogValidationTarget.BorderTopColor:
                ShowInvalidInputWarning(message, DlgBorderTopColorBox);
                break;
            case FormatCellsDialogValidationTarget.BorderRightColor:
                ShowInvalidInputWarning(message, DlgBorderRightColorBox);
                break;
            case FormatCellsDialogValidationTarget.BorderBottomColor:
                ShowInvalidInputWarning(message, DlgBorderBottomColorBox);
                break;
            case FormatCellsDialogValidationTarget.BorderLeftColor:
                ShowInvalidInputWarning(message, DlgBorderLeftColorBox);
                break;
            default:
                ShowInvalidInputWarning(message, NumberDecimalPlacesBox);
                break;
        }
    }

    private bool ShowInvalidInputWarning(string message, TextBox target)
    {
        DialogFocus.ShowWarningAndFocus(this, message, Title, target);
        return true;
    }

    private bool ShowInvalidInputWarning(string message, ComboBox target)
    {
        DialogFocus.ShowWarningAndFocus(this, message, Title, target);
        return true;
    }
}

public enum FormatCellsDialogTab
{
    Number,
    Alignment,
    Font,
    Border,
    Fill,
    Protection
}
