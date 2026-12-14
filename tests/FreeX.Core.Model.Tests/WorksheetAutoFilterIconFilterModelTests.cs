using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class WorksheetAutoFilterIconFilterModelTests
{
    [Fact]
    public void IconFilter_RemainsTypedMetadataAlongsideRawAndNativeAttributes()
    {
        var filter = new WorksheetAutoFilterIconFilterModel(
            IconSet: "3TrafficLights1",
            IconId: 2,
            IconIdRaw: "02",
            NativeAttributes: new Dictionary<string, string> { ["futureAttr"] = "preserve-me" });
        var column = new WorksheetAutoFilterColumnModel(ColumnId: 0, Values: []) { IconFilter = filter };
        var autoFilter = new WorksheetAutoFilterModel("A1:A4", null);
        autoFilter.FilterColumns.Add(column);

        var clone = WorksheetAutoFilterCloner.Clone(autoFilter)!;
        var clonedFilter = clone.FilterColumns.Should().ContainSingle().Which.IconFilter;

        clonedFilter.Should().BeEquivalentTo(filter);
        clonedFilter.Should().NotBeSameAs(filter);
        clonedFilter!.NativeAttributes.Should().NotBeSameAs(filter.NativeAttributes);
        clonedFilter.NativeAttributes!["futureAttr"].Should().Be("preserve-me");
    }

    [Fact]
    public void NoIcons_IsRepresentedAsTypedIconFilterWithoutInventingAnIconIndex()
    {
        var filter = new WorksheetAutoFilterIconFilterModel("NoIcons", null, IconIdRaw: null);

        filter.IconSet.Should().Be("NoIcons");
        filter.IconId.Should().BeNull();
        filter.IconIdRaw.Should().BeNull();
    }
}
