using FluentAssertions;
using FreeX.App.Presentation.Dialogs;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Dialogs;

public sealed class DataValidationInlineListLimitTests
{
    [Theory]
    [InlineData(254, false)]
    [InlineData(255, false)]
    [InlineData(256, true)]
    public void DirectListCountsSeparatorsTowardExcelLimit(int length, bool exceeds)
    {
        var source = new string('a', length - 2) + ",b";

        DataValidationDialogPlanner.ExceedsInlineListSourceLimit(DvType.List, source)
            .Should().Be(exceeds);
    }

    [Fact]
    public void FormulaAndOtherValidationTypesAreNotSubjectToInlineListLimit()
    {
        var formula = "=INDIRECT(\"" + new string('A', 260) + "\")";

        DataValidationDialogPlanner.ExceedsInlineListSourceLimit(DvType.List, formula).Should().BeFalse();
        DataValidationDialogPlanner.ExceedsInlineListSourceLimit(DvType.Custom, new string('A', 260)).Should().BeFalse();
    }

    [Fact]
    public void ImportedLongListCanBeKeptButCannotBeEditedToAnotherLongList()
    {
        var imported = new string('A', 256);

        DataValidationDialogPlanner.ExceedsInlineListSourceLimit(DvType.List, imported, imported).Should().BeFalse();
        DataValidationDialogPlanner.ExceedsInlineListSourceLimit(DvType.List, imported + ",B", imported).Should().BeTrue();
    }
}
