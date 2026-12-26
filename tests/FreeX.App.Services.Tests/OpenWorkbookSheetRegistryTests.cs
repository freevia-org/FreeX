using FreeX.App.Services;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

[CollectionDefinition("Open workbook registry", DisableParallelization = true)]
public sealed class OpenWorkbookRegistryCollection;

[Collection("Open workbook registry")]
public sealed class OpenWorkbookSheetRegistryTests
{
    [Fact]
    public void DistinctDocumentsAndSiblingViews_RetireAfterLastView()
    {
        var baseline = OpenWorkbookSheetRegistry.SheetCount;
        using var first = new WorkbookSessionFactory().CreateNew(240, 320);
        using var second = new WorkbookSessionFactory().CreateNew(240, 320);
        var expected = baseline + first.Workbook.SheetCount + second.Workbook.SheetCount;
        OpenWorkbookSheetRegistry.SheetCount.Should().Be(expected);
        using var sibling = first.CreateSiblingView(240, 320);
        OpenWorkbookSheetRegistry.SheetCount.Should().Be(expected);
        first.Dispose();
        OpenWorkbookSheetRegistry.SheetCount.Should().Be(expected);
        sibling.Dispose();
        OpenWorkbookSheetRegistry.SheetCount.Should().Be(baseline + second.Workbook.SheetCount);
        second.Dispose();
        OpenWorkbookSheetRegistry.SheetCount.Should().Be(baseline);
    }
}
