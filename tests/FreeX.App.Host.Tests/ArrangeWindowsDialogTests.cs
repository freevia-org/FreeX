using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class ArrangeWindowsDialogTests
{
    [Fact]
    public void Dialog_StartsOnTheStoredArrangement_WithExcelAccessKeys()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new ArrangeWindowsDialog(WorkbookWindowArrangement.Vertical);

            dialog.Title.Should().Be("Arrange Windows");
            dialog.SelectedArrangement.Should().Be(WorkbookWindowArrangement.Vertical);
            FindAll<ContentControl>(dialog)
                .Where(control => control is RadioButton or CheckBox)
                .Select(control => control.Content?.ToString())
                .Should().Equal("_Tiled", "H_orizontal", "_Vertical", "_Cascade", "_Windows of active workbook");
            dialog.Close();
        });
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match)
                yield return match;
            foreach (var nested in FindAll<T>(child))
                yield return nested;
        }
    }
}
