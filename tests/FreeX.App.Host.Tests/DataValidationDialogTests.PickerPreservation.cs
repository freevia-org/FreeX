using System.Windows.Controls;
using FreeX.App.Host;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class DataValidationDialogTests
{
    [Theory]
    [InlineData("Formula1Box", "SourcePickerButton_Click")]
    [InlineData("Formula2Box", "SourcePicker2Button_Click")]
    public void RangePicker_PreservesEditedCriteriaInsteadOfReplacingWithWorksheetSelection(string box, string handler)
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new DataValidationDialog { SelectionSource = "=$A$1" };
            dialog.Show();
            try
            {
                GetControl<TextBox>(dialog, box).Text = "=$B$2:$B$9";
                InvokePrivate(dialog, handler);
                GetControl<TextBox>(dialog, box).Text.Should().Be("=$B$2:$B$9");
                dialog.RangeSelectionRequest!.CurrentText.Should().Be("=$B$2:$B$9");
            }
            finally { dialog.Close(); }
        });
    }
}
