using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class IndependentListMarkerTests
{
    [Fact]
    public void InterleavedImportedOutlinesKeepSeparateFormatsAndCounters()
    {
        var first = new ImportedMultiLevelList([ListNumberFormat.UpperRoman, ListNumberFormat.Decimal], ["%1.", "%1.%2."]);
        var second = new ImportedMultiLevelList([ListNumberFormat.LowerLetter, ListNumberFormat.Decimal], ["%1)", "%1.%2)"]);
        var planner = new DocumentListMarkerSequencePlanner();
        string? Next(ImportedMultiLevelList list, int level) => planner.Advance(ParagraphFormatting.Default with
        {
            ListKind = ListKind.MultiLevel, ListLevel = level, ImportedMultiLevelList = list
        }).MarkerText;

        Assert.Equal("I.", Next(first, 0));
        Assert.Equal("a)", Next(second, 0));
        Assert.Equal("I.1.", Next(first, 1));
        Assert.Equal("a.1)", Next(second, 1));
        Assert.Equal("II.", Next(first, 0));
        Assert.Equal("a.2)", Next(second, 1));
        planner.Reset();
        Assert.Equal("a)", Next(second, 0));
    }
}
