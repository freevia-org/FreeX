using System.Windows.Controls;
using FreeX.App.Host;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class OptionsDialogSourceTests
{
    [Fact]
    public void OptionsDialog_ExposesPersistedViewOptions()
    {
        var xaml = XamlLocalizationTestHelper.ReadLocalizedXaml("OptionsDialog.xaml");
        var sourceXaml = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        xaml.Should().NotContain("<ListBoxItem Content=\"View\"/>");
        xaml.Should().NotContain("x:Name=\"PanelView\"");
        xaml.Should().Contain("x:Name=\"OptShowFormulaBar\"");
        xaml.Should().Contain("x:Name=\"OptFormulaBarExpanded\"");
        xaml.Should().Contain("x:Name=\"PanelAdvanced\"");
        sourceXaml.Should().Contain("Text=\"{local:Loc Key=Options_DisplayOptionsForThisWorkbook}\"");
        source.Should().Contain("OptShowFormulaBar.IsChecked = _opts.ShowFormulaBar");
        source.Should().Contain("OptFormulaBarExpanded.IsChecked = _opts.FormulaBarExpanded");
        source.Should().Contain("OptShowFormulaBar.IsChecked == true,");
        source.Should().Contain("formulaBarExpanded: OptShowFormulaBar.IsChecked == true && OptFormulaBarExpanded.IsChecked == true");
        source.Should().Contain("var saveResult = _dialogSession.Commit(");
    }

    [Fact]
    public void OptionsDialog_FormulaAutocompleteToggleIsEnabledAndPersistsTheFormulaSetting()
    {
        var xaml = XamlLocalizationTestHelper.ReadLocalizedXaml("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");
        var checkboxStart = xaml.IndexOf("x:Name=\"OptFormulasAutocomplete\"", StringComparison.Ordinal);
        checkboxStart.Should().BeGreaterThanOrEqualTo(0);
        var checkboxEnd = xaml.IndexOf("/>", checkboxStart, StringComparison.Ordinal);
        checkboxEnd.Should().BeGreaterThan(checkboxStart);
        var checkboxXaml = xaml[checkboxStart..checkboxEnd];

        checkboxXaml.Should().Contain("Content=\"Formula AutoComplete\"");
        checkboxXaml.Should().NotContain("IsEnabled=\"False\"");
        source.Should().Contain("OptFormulasAutocomplete.IsChecked = _opts.EnableFormulaAutoComplete");
        source.Should().Contain("formulaAutoComplete: OptFormulasAutocomplete.IsChecked == true");
    }

    [Fact]
    public void OptionsDialog_FormulaAutocompleteToggleReflectsPersistedValueAndRemainsEnabled()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new OptionsDialog(new AppOptions { EnableFormulaAutoComplete = false });
            dialog.Show();
            try
            {
                var checkbox = GetControl<CheckBox>(dialog, "OptFormulasAutocomplete");
                checkbox.IsEnabled.Should().BeTrue();
                checkbox.IsChecked.Should().BeFalse();
                checkbox.IsChecked = true;
                checkbox.IsChecked.Should().BeTrue();
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void OptionsDialog_ShowFormulaBarToggleControlsExpandedState()
    {
        var xaml = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        xaml.Should().Contain("Checked=\"ShowFormulaBar_Changed\"");
        xaml.Should().Contain("Unchecked=\"ShowFormulaBar_Changed\"");
        source.Should().Contain("UpdateFormulaBarExpandedState();");
        source.Should().Contain("private void ShowFormulaBar_Changed(object sender, RoutedEventArgs e)");
        source.Should().Contain("private void UpdateFormulaBarExpandedState()");
        source.Should().Contain("OptFormulaBarExpanded.IsEnabled = OptShowFormulaBar.IsChecked == true;");
        source.Should().Contain("formulaBarExpanded: OptShowFormulaBar.IsChecked == true && OptFormulaBarExpanded.IsChecked == true");
    }

    [Fact]
    public void OptionsDialog_RuntimeFormulaBarToggleControlsExpandedState()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new OptionsDialog(new AppOptions
            {
                ShowFormulaBar = false,
                FormulaBarExpanded = true
            });

            dialog.Show();
            try
            {
                GetControl<ListBox>(dialog, "TabList").SelectedIndex = 7;
                dialog.UpdateLayout();
                var showFormulaBar = GetControl<CheckBox>(dialog, "OptShowFormulaBar");
                var expandedFormulaBar = GetControl<CheckBox>(dialog, "OptFormulaBarExpanded");

                showFormulaBar.IsVisible.Should().BeTrue();
                expandedFormulaBar.IsVisible.Should().BeTrue();
                expandedFormulaBar.IsChecked.Should().BeTrue();
                expandedFormulaBar.IsEnabled.Should().BeFalse();

                showFormulaBar.IsChecked = true;

                expandedFormulaBar.IsEnabled.Should().BeTrue();

                showFormulaBar.IsChecked = false;

                expandedFormulaBar.IsEnabled.Should().BeFalse();
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void OptionsDialog_AppliesWorksheetViewOptionsThroughUndoableCommand()
    {
        var backstageSource = DialogSourceTestSupport.ReadHostSources("MainWindow.Backstage.cs");
        var dialogSource = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        backstageSource.Should().Contain("ApplyOptionsWorksheetViewSettings(dlg.WorksheetDisplayChangesResult)");
        backstageSource.Should().Contain("GetEffectiveViewState(currentSheet)");
        backstageSource.Should().Contain("worksheetDisplayAtOpen = new WorksheetDisplayOptions(");
        backstageSource.Should().Contain("new SetWorksheetViewOptionsCommand(");
        backstageSource.Should().NotContain("_options.ShowGridlines");
        backstageSource.Should().NotContain("_options.ShowHeadings");
        dialogSource.Should().Contain("OptShowGridlines.IsChecked = _worksheetDisplayAtOpen.ShowGridlines");
        dialogSource.Should().Contain("OptShowHeadings.IsChecked = _worksheetDisplayAtOpen.ShowHeadings");
    }

    [Fact]
    public void OptionsDialog_SeedsWorksheetDisplayChecksFromTheActiveWorksheet()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new OptionsDialog(
                new AppOptions { ShowGridlines = true, ShowHeadings = true },
                worksheetDisplayAtOpen: new WorksheetDisplayOptions(ShowGridlines: false, ShowHeadings: false));
            dialog.Show();
            try
            {
                GetControl<ListBox>(dialog, "TabList").SelectedIndex = 7;
                dialog.UpdateLayout();

                GetControl<CheckBox>(dialog, "OptShowGridlines").IsChecked.Should().BeFalse();
                GetControl<CheckBox>(dialog, "OptShowHeadings").IsChecked.Should().BeFalse();
            }
            finally
            {
                dialog.Close();
            }
        });
    }
}
