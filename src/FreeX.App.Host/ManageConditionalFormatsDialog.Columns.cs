using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed partial class ManageConditionalFormatsDialog
{
    private GridView CreateRulesGridView()
    {
        var gridView = new GridView();

        gridView.Columns.Add(new GridViewColumn
        {
            Header = "#",
            Width  = 30,
            DisplayMemberBinding = new Binding("Priority")
        });
        gridView.Columns.Add(CreateRuleDescriptionColumn());
        gridView.Columns.Add(CreateFormatPreviewColumn());
        gridView.Columns.Add(CreateAppliesToColumn());
        gridView.Columns.Add(CreateStopIfTrueColumn());

        return gridView;
    }

    private static GridViewColumn CreateRuleDescriptionColumn()
    {
        var descTemplate = new DataTemplate();
        var descFactory  = new FrameworkElementFactory(typeof(TextBlock));
        descFactory.SetBinding(TextBlock.TextProperty, new Binding(".") { Converter = new RuleDescriptionConverter() });
        descFactory.SetValue(TextBlock.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        descTemplate.VisualTree = descFactory;

        return new GridViewColumn
        {
            Header = UiText.Get("ManageConditionalFormats_RuleTypeColumn"),
            Width = 200,
            CellTemplate = descTemplate
        };
    }

    private static GridViewColumn CreateFormatPreviewColumn()
    {
        var fmtTemplate = new DataTemplate();
        var previewBorderFactory = new FrameworkElementFactory(typeof(Border));
        previewBorderFactory.SetValue(Border.WidthProperty, 82.0);
        previewBorderFactory.SetValue(Border.HeightProperty, 20.0);
        previewBorderFactory.SetValue(Border.MarginProperty, new Thickness(0, 2, 0, 2));
        previewBorderFactory.SetValue(Border.BorderBrushProperty, Brushes.DarkGray);
        previewBorderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(0.5));
        previewBorderFactory.SetBinding(Border.BackgroundProperty, new Binding(".") { Converter = new PreviewBrushConverter() });

        var previewTextFactory = new FrameworkElementFactory(typeof(TextBlock));
        previewTextFactory.SetValue(TextBlock.TextProperty, UiText.Get(ManageConditionalFormatsPlanner.FormatPreviewSampleKey));
        previewTextFactory.SetValue(TextBlock.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        previewTextFactory.SetValue(TextBlock.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        previewTextFactory.SetValue(TextBlock.FontSizeProperty, 10.0);
        previewTextFactory.SetBinding(TextBlock.ForegroundProperty, new Binding(".") { Converter = new PreviewForegroundBrushConverter() });
        previewTextFactory.SetBinding(TextBlock.FontWeightProperty, new Binding(".") { Converter = new PreviewFontWeightConverter() });
        previewTextFactory.SetBinding(TextBlock.FontStyleProperty, new Binding(".") { Converter = new PreviewFontStyleConverter() });
        previewTextFactory.SetBinding(TextBlock.TextDecorationsProperty, new Binding(".") { Converter = new PreviewTextDecorationsConverter() });
        previewBorderFactory.AppendChild(previewTextFactory);

        fmtTemplate.VisualTree = previewBorderFactory;
        return new GridViewColumn
        {
            Header = UiText.Get("ManageConditionalFormats_FormatColumn"),
            Width = 95,
            CellTemplate = fmtTemplate
        };
    }

    private GridViewColumn CreateAppliesToColumn()
    {
        var appliesToTemplate = new DataTemplate();
        var appliesToPanelFactory = new FrameworkElementFactory(typeof(DockPanel));
        appliesToPanelFactory.SetValue(DockPanel.LastChildFillProperty, true);

        var rangePickerFactory = new FrameworkElementFactory(typeof(Button));
        rangePickerFactory.SetValue(ContentControl.ContentProperty, "...");
        rangePickerFactory.SetValue(FrameworkElement.WidthProperty, 24.0);
        rangePickerFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
        rangePickerFactory.SetValue(FrameworkElement.ToolTipProperty, UiText.Get("ManageConditionalFormats_CollapseDialogAndSelectAppliesToRange"));
        rangePickerFactory.SetValue(AutomationProperties.NameProperty, UiText.Get("ManageConditionalFormats_SelectAppliesToRange"));
        rangePickerFactory.SetValue(AutomationProperties.HelpTextProperty, UiText.Get("ManageConditionalFormats_SelectAppliesToRangeHelpText"));
        rangePickerFactory.SetValue(DockPanel.DockProperty, Dock.Right);
        rangePickerFactory.SetBinding(UIElement.IsEnabledProperty, new Binding("IsSelected")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListViewItem), 1)
        });
        rangePickerFactory.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(RangePickerButton_Click));

        var appliesToFactory = new FrameworkElementFactory(typeof(TextBox));
        appliesToFactory.SetValue(Control.PaddingProperty, new Thickness(2, 0, 2, 0));
        appliesToFactory.SetValue(Control.VerticalContentAlignmentProperty, System.Windows.VerticalAlignment.Center);
        appliesToFactory.SetBinding(UIElement.IsEnabledProperty, new Binding("IsSelected")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListViewItem), 1)
        });
        appliesToFactory.SetBinding(TextBox.TextProperty, new Binding(".")
        {
            Converter = new AppliesToRangeConverter(),
            Mode = BindingMode.OneWay
        });
        appliesToFactory.AddHandler(UIElement.GotFocusEvent, new RoutedEventHandler(AppliesToTextBox_GotFocus));
        appliesToFactory.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler(AppliesToTextBox_LostFocus));

        appliesToPanelFactory.AppendChild(rangePickerFactory);
        appliesToPanelFactory.AppendChild(appliesToFactory);
        appliesToTemplate.VisualTree = appliesToPanelFactory;

        return new GridViewColumn
        {
            Header = UiText.Get("ManageConditionalFormats_AppliesToColumn"),
            Width = 170,
            CellTemplate = appliesToTemplate
        };
    }

    // Stashes the text shown when the box gains focus, so LostFocus (below) can tell "the user
    // actually retyped this reference" apart from "focus merely passed through the cell"
    // (R49-commands-cf-manage-3-2).
    internal static void AppliesToTextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox textBox)
            textBox.Tag = textBox.Text;
    }

    // Commit the complete union only after every area has parsed successfully.
    internal void AppliesToTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { DataContext: ConditionalFormat rule } textBox
            || textBox.Tag as string == textBox.Text)
            return;

        if (!ManageConditionalFormatsPlanner.TryParseAppliesToRanges(
                textBox.Text, _sheet.Id, _sheet.Name, out var ranges))
        {
            textBox.SetCurrentValue(TextBox.TextProperty, ManageConditionalFormatsPlanner.FormatAppliesToRanges(rule));
            return;
        }

        if (rule.AllRanges.SequenceEqual(ranges))
            return;

        rule.AppliesTo = ranges[0];
        rule.AdditionalRanges = ranges.Count == 1 ? null : ranges.Skip(1).ToArray();
        MarkPendingChange();
    }

    // r162 remediation. Both direct-bound editors in this ListView -- this checkbox and the
    // Applies To text box -- write straight into the ConditionalFormat through their bindings,
    // without passing through any of the dialog's own edit commands. Those commands are where
    // MarkPendingChange lives, so a visit whose ONLY edit came through a binding left
    // _hasPendingChanges false, and the r162 fix that made OK skip a no-op commit then discarded
    // the edit entirely. A binding that mutates the model is an edit and must mark the dialog dirty.
    private GridViewColumn CreateStopIfTrueColumn()
    {
        var stopIfTrueTemplate = new DataTemplate();
        var stopIfTrueFactory  = new FrameworkElementFactory(typeof(CheckBox));
        stopIfTrueFactory.SetValue(CheckBox.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        stopIfTrueFactory.SetValue(CheckBox.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        stopIfTrueFactory.SetBinding(
            ToggleButton.IsCheckedProperty,
            new Binding(nameof(ConditionalFormat.StopIfTrue))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
        stopIfTrueFactory.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(StopIfTrueCheckBox_Toggled));
        stopIfTrueFactory.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(StopIfTrueCheckBox_Toggled));
        stopIfTrueTemplate.VisualTree = stopIfTrueFactory;

        return new GridViewColumn
        {
            Header = UiText.Get("ManageConditionalFormats_StopIfTrueColumn"),
            Width = 85,
            CellTemplate = stopIfTrueTemplate
        };
    }

    // The binding has already written the new value into rule.StopIfTrue by the time this runs
    // (handlers attached after a binding fire after it commits), so there is nothing to apply here
    // -- only the dirty flag to raise.
    private void StopIfTrueCheckBox_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: ConditionalFormat })
            MarkPendingChange();
    }
}
