using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>Persistence and load-time behavior for Excel's Filter by Icon AutoFilter criteria.</summary>
public sealed class IconAutoFilterXlsxRoundTripTests
{
    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static Workbook CreateWorkbookWithIconRule()
    {
        var workbook = new Workbook("IconFilterRoundTrip");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        for (uint row = 2; row <= 5; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row - 2));

        var autoFilter = new WorksheetAutoFilterModel("A1:A5", null);
        autoFilter.FilterColumns.Add(CreateWorksheetIconColumn("3TrafficLights1", 1));
        sheet.AutoFilter = autoFilter;

        var iconRule = new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 5, 1)),
            RuleType = CfRuleType.IconSet,
            Priority = 1,
            IconSetStyle = "3TrafficLights1"
        };
        iconRule.IconSetThresholds.AddRange(
        [
            new CfThresholdModel(CfThresholdType.Number, "1"),
            new CfThresholdModel(CfThresholdType.Number, "2")
        ]);
        sheet.ConditionalFormats.Add(iconRule);
        return workbook;
    }

    private static Workbook CreateWorkbookWithIconFilteredTable()
    {
        var workbook = new Workbook("TableIconFilterMaterialization");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        for (uint row = 2; row <= 5; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row - 2));

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Scores",
            DisplayName = "Scores",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
            HasAutoFilter = true
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Score"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            IconFilter = new WorksheetAutoFilterIconFilterModel("3TrafficLights1", 1)
        });
        sheet.StructuredTables.Add(table);

        var iconRule = new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 5, 1)),
            RuleType = CfRuleType.IconSet,
            Priority = 1,
            IconSetStyle = "3TrafficLights1"
        };
        iconRule.IconSetThresholds.AddRange(
        [
            new CfThresholdModel(CfThresholdType.Number, "1"),
            new CfThresholdModel(CfThresholdType.Number, "2")
        ]);
        sheet.ConditionalFormats.Add(iconRule);
        return workbook;
    }

    private static WorksheetAutoFilterColumnModel CreateWorksheetIconColumn(string iconSet, int? iconId) =>
        new(
            ColumnId: 0,
            Values: [],
            IncludeBlank: false,
            CustomFilters: [],
            CustomFiltersAnd: false,
            CustomFiltersAndRaw: null,
            NativeCustomFiltersAttributes: null,
            Top10: null,
            DynamicFilter: null,
            ColorFilter: null,
            IconFilter: new WorksheetAutoFilterIconFilterModel(iconSet, iconId),
            NativeFilterXmls: []);

    private static Workbook SaveAndLoad(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        return adapter.Load(stream);
    }

    private static byte[] SaveToBytes(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static XDocument LoadXml(ZipArchive archive, string entryName)
    {
        using var stream = archive.GetEntry(entryName)!.Open();
        return XDocument.Load(stream);
    }

    [Fact]
    public void WorksheetIconFilter_NoIconsWithoutIconId_RoundTripsAsNoIconsCriterion()
    {
        var workbook = new Workbook("NoIconsFilter");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A2", null);
        sheet.AutoFilter.FilterColumns.Add(CreateWorksheetIconColumn("NoIcons", null));

        var bytes = SaveToBytes(workbook);
        var reloaded = SaveAndLoad(workbook);

        var icon = reloaded.Sheets[0].AutoFilter!.FilterColumns.Should().ContainSingle().Subject.IconFilter;
        icon.Should().NotBeNull();
        icon!.IconSet.Should().Be("NoIcons");
        icon.IconId.Should().BeNull();
        icon.IconIdRaw.Should().BeNull();

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var ns = XNamespace.Get(MainNs);
        var savedIcon = LoadXml(archive, "xl/worksheets/sheet1.xml")
            .Descendants(ns + "iconFilter").Should().ContainSingle().Subject;
        savedIcon.Attribute("iconSet")!.Value.Should().Be("3Arrows", "OOXML uses a valid icon set and omits iconId to represent no icon");
        savedIcon.Attribute("iconId").Should().BeNull();
    }

    [Fact]
    public void StructuredTableIconFilter_RoundTripsIconSetAndIconId()
    {
        var workbook = new Workbook("TableIconFilter");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        for (uint row = 2; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Scores",
            DisplayName = "Scores",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 1)),
            HasAutoFilter = true
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Score"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            IconFilter = new WorksheetAutoFilterIconFilterModel("3Arrows", 2)
        });
        sheet.StructuredTables.Add(table);

        var bytes = SaveToBytes(workbook);
        var reloaded = SaveAndLoad(workbook);

        var icon = reloaded.Sheets[0].StructuredTables.Should().ContainSingle().Subject
            .FilterColumns.Should().ContainSingle().Subject.IconFilter;
        icon.Should().NotBeNull();
        icon!.IconSet.Should().Be("3Arrows");
        icon.IconId.Should().Be(2);
        icon.IconIdRaw.Should().Be("2");

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var ns = XNamespace.Get(MainNs);
        var savedIcon = archive.Entries
            .Where(entry => entry.FullName.StartsWith("xl/tables/", StringComparison.Ordinal))
            .SelectMany(entry => LoadXml(archive, entry.FullName).Descendants(ns + "iconFilter"))
            .Should().ContainSingle().Subject;
        savedIcon.Attribute("iconSet")!.Value.Should().Be("3Arrows");
        savedIcon.Attribute("iconId")!.Value.Should().Be("2");
    }

    [Fact]
    public void WorksheetIconFilter_WithoutPersistedVisibility_MaterializesFromConditionalIconRule()
    {
        var reloaded = SaveAndLoad(CreateWorkbookWithIconRule());
        var sheet = reloaded.Sheets[0];

        Enumerable.Range(2, 4)
            .Select(row => new ViewportService().GetEffectiveConditionalIcon(
                reloaded,
                new CellAddress(sheet.Id, (uint)row, 1))?.IconIndex)
            .Should().Equal(0, 1, 2, 2);

        // The icon rule maps values 0, 1, 2, 3 to buckets 0, 1, 2, 2; the filter keeps bucket 1.
        sheet.FilterHiddenRows.Should().BeEquivalentTo([2u, 4u, 5u]);
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
    }

    [Fact]
    public void WorksheetIconFilter_PersistedVisibilityRemainsAuthoritative()
    {
        var workbook = CreateWorkbookWithIconRule();
        // Persist one hidden data row whose icon does not match. The visible row with value 2
        // intentionally fails the icon criterion; saved visibility must still keep it visible.
        workbook.Sheets[0].HiddenRows.Add(2);

        var sheet = SaveAndLoad(workbook).Sheets[0];

        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        sheet.FilterHiddenRows.Should().Contain(2u);
        sheet.IsRowEffectivelyHidden(4).Should().BeFalse();
        sheet.FilterHiddenRows.Should().NotContain(4u);
    }

    [Fact]
    public void StructuredTableIconFilter_WithoutPersistedVisibility_MaterializesFromConditionalIconRule()
    {
        var sheet = SaveAndLoad(CreateWorkbookWithIconFilteredTable()).Sheets[0];

        sheet.FilterHiddenRows.Should().BeEquivalentTo([2u, 4u, 5u]);
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
    }

    [Fact]
    public void StructuredTableIconFilter_PersistedVisibilityRemainsAuthoritative()
    {
        var workbook = CreateWorkbookWithIconFilteredTable();
        workbook.Sheets[0].HiddenRows.Add(2);

        var sheet = SaveAndLoad(workbook).Sheets[0];

        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        sheet.FilterHiddenRows.Should().Contain(2u);
        sheet.IsRowEffectivelyHidden(4).Should().BeFalse();
        sheet.FilterHiddenRows.Should().NotContain(4u);
    }
}
