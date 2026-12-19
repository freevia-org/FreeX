using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class InsertFunctionDialogTests
{
    [Fact]
    public void InsertFunctionDialog_UsesWindowRecentOrderAndSearchesFullCatalog()
    {
        StaTestRunner.Run(() =>
        {
            var recent = new List<string> { "XLOOKUP", "SUM" };
            var dialog = new InsertFunctionDialog(recent);
            var list = GetPrivateControl<ListBox>(dialog, "_listBox");
            var search = GetPrivateControl<TextBox>(dialog, "_searchBox");
            recent.Clear();
            search.Text = " ";

            list.Items.Cast<FreeX.App.Presentation.Dialogs.InsertFunctionCatalogEntry>()
                .Select(entry => entry.Name).Should().Equal("XLOOKUP", "SUM");

            search.Text = "MATCH";
            list.Items.Cast<FreeX.App.Presentation.Dialogs.InsertFunctionCatalogEntry>()
                .Select(entry => entry.Name).Should().Contain("MATCH");
            dialog.Close();
        });
    }

    [Fact]
    public void InsertFunctionDialog_FunctionListDoubleClickWithoutSelectionDoesNotHandleMouseEvent()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new InsertFunctionDialog();
            var listBox = GetPrivateControl<ListBox>(dialog, "_listBox");
            listBox.SelectedItem = null;

            var doubleClick = DialogSourceTestSupport.CreateMouseDoubleClickEvent();

            listBox.RaiseEvent(doubleClick);

            doubleClick.Handled.Should().BeFalse();
            dialog.SelectedFormula.Should().BeNull();
            dialog.DialogResult.Should().BeNull();
        });
    }
}
