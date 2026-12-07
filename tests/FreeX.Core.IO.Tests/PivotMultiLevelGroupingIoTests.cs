using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel stores multi-level date grouping and manual "Group Selection" as extra cache fields
/// (databaseField="0", fieldGroup base/par, rangePr or discretePr, groupItems). These pin the read side
/// (Excel-shaped XML) and the FreeX write side (Excel-shaped XML, records without the extra fields).
/// </summary>
public sealed class PivotMultiLevelGroupingIoTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal const string CachePart = "xl/pivotCache/pivotCacheDefinition1.xml";
    internal const string RecordsPart = "xl/pivotCache/pivotCacheRecords1.xml";
    internal const string TablePart = "xl/pivotTables/pivotTable1.xml";

    [Fact]
    public void Load_ExcelYearsFieldOverMonthGroupedDate_ReadsGroupingFieldNotCalculatedField()
    {
        using var package = CreateExcelShapedPackage();

        var workbook = new XlsxFileAdapter().Load(package);

        var cache = workbook.PivotCaches.Single();
        cache.Fields.Should().HaveCount(3);
        cache.Fields[0].Grouping.Should().Be(PivotFieldGrouping.Month);
        cache.Fields[0].GroupParentFieldIndex.Should().Be(2);
        cache.Fields[2].IsGroupingField.Should().BeTrue();
        cache.Fields[2].Grouping.Should().Be(PivotFieldGrouping.Year);
        cache.Fields[2].GroupBaseFieldIndex.Should().Be(0);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.CalculatedFields.Should().BeEmpty("a grouping field is not a calculated field");
        pivot.RowFields.Select(field => (field.SourceFieldIndex, field.Grouping)).Should().Equal(
            (2, PivotFieldGrouping.Year),
            (0, PivotFieldGrouping.Month));
    }

    [Fact]
    public void Save_MultiLevelGrouping_WritesExcelShape_AndRoundTrips()
    {
        var workbook = CreateWorkbook(withGrouping: true);

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var cacheXml = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart);
        var fields = cacheXml.Root!.Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ToList();
        fields.Select(field => field.Attribute("name")!.Value).Should().Equal("Order Date", "Amount", "Years");

        var dateGroup = fields[0].Element(Ns + "fieldGroup")!;
        dateGroup.Attribute("par")!.Value.Should().Be("2");
        dateGroup.Attribute("base")!.Value.Should().Be("0");
        dateGroup.Element(Ns + "rangePr")!.Attribute("groupBy")!.Value.Should().Be("months");
        dateGroup.Element(Ns + "rangePr")!.Attribute("startDate")!.Value.Should().Be("2025-11-10T00:00:00");
        GroupItemValues(dateGroup).Should().HaveCount(14).And.StartWith(["<11/10/2025", "Jan"]).And.EndWith(["Dec", ">4/29/2026"]);

        fields[2].Attribute("databaseField")!.Value.Should().Be("0");
        var yearGroup = fields[2].Element(Ns + "fieldGroup")!;
        yearGroup.Attribute("base")!.Value.Should().Be("0");
        yearGroup.Attribute("par").Should().BeNull();
        yearGroup.Element(Ns + "rangePr")!.Attribute("groupBy")!.Value.Should().Be("years");
        GroupItemValues(yearGroup).Should().Equal("<11/10/2025", "2025", "2026", ">4/29/2026");

        // Records carry only the two source columns.
        var records = XlsxPackageTestHelper.ReadPackageXml(saved, RecordsPart).Root!.Elements(Ns + "r").ToList();
        records.Should().NotBeEmpty();
        records.Should().OnlyContain(record => record.Elements().Count() == 2);

        saved.Position = 0;
        var loaded = new XlsxFileAdapter().Load(saved);
        var cache = loaded.PivotCaches.Single();
        cache.Fields[2].Should().Match<PivotCacheFieldModel>(field =>
            field.IsGroupingField && field.Grouping == PivotFieldGrouping.Year && field.GroupBaseFieldIndex == 0);
        cache.Fields[0].GroupParentFieldIndex.Should().Be(2);
        var pivot = loaded.GetSheetAt(0).PivotTables.Single();
        pivot.CalculatedFields.Should().BeEmpty();
        pivot.RowFields.Select(field => (field.SourceFieldIndex, field.Grouping)).Should().Equal(
            (2, PivotFieldGrouping.Year),
            (0, PivotFieldGrouping.Month));
    }

    [Fact]
    public void Save_ManualGroup_WritesDiscretePr_AndRoundTrips()
    {
        var workbook = CreateRegionWorkbook();

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var fields = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart).Root!
            .Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ToList();
        fields[0].Element(Ns + "fieldGroup")!.Attribute("par")!.Value.Should().Be("2");
        var group = fields[2].Element(Ns + "fieldGroup")!;
        group.Attribute("base")!.Value.Should().Be("0");
        group.Element(Ns + "rangePr").Should().BeNull();
        group.Element(Ns + "discretePr")!.Elements(Ns + "x").Select(x => x.Attribute("v")!.Value).Should().Equal("0", "0", "1");
        GroupItemValues(group).Should().Equal("Group1", "North");

        saved.Position = 0;
        var loaded = new XlsxFileAdapter().Load(saved).PivotCaches.Single().Fields[2];
        loaded.Grouping.Should().Be(PivotFieldGrouping.Discrete);
        loaded.GroupBaseFieldIndex.Should().Be(0);
        loaded.DiscreteGroupMap.Should().Equal(0, 0, 1);
        loaded.GroupItems.Should().Equal("Group1", "North");
    }

    [Fact]
    public void Save_ManualGroup_ItemAddedAfterGrouping_BecomesItsOwnGroup()
    {
        var workbook = CreateRegionWorkbook();
        var cache = workbook.PivotCaches.Single();
        cache.Fields[0] = cache.Fields[0] with { SharedItems = ["East", "West", "North", "South"], SharedItemKinds = ['s', 's', 's', 's'], SharedItemCount = 4 };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var group = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart).Root!
            .Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ElementAt(2).Element(Ns + "fieldGroup")!;
        group.Element(Ns + "discretePr")!.Elements(Ns + "x").Select(x => x.Attribute("v")!.Value).Should().Equal("0", "0", "1", "2");
        GroupItemValues(group).Should().Equal("Group1", "North", "South");
    }

    [Fact]
    public void GroupItems_ExcelLabelsForEveryLevel()
    {
        var start = new DateTime(2024, 1, 5);
        var end = new DateTime(2024, 3, 1);
        XlsxPivotGroupItemsBuilder.DateGroupItems(PivotFieldGrouping.Quarter, start, end).Should().Equal("<1/5/2024", "Qtr1", "Qtr2", "Qtr3", "Qtr4", ">3/1/2024");
        XlsxPivotGroupItemsBuilder.DateGroupItems(PivotFieldGrouping.Day, start, end).Should().HaveCount(368).And.Contain("29-Feb");
        XlsxPivotGroupItemsBuilder.DateGroupItems(PivotFieldGrouping.Hour, start, end).Skip(1).Take(13).Should().Equal(
            "12 AM", "1 AM", "2 AM", "3 AM", "4 AM", "5 AM", "6 AM", "7 AM", "8 AM", "9 AM", "10 AM", "11 AM", "12 PM");
        XlsxPivotGroupItemsBuilder.DateGroupItems(PivotFieldGrouping.Minute, start, end).Should().HaveCount(62).And.Contain(":59");
        XlsxPivotGroupItemsBuilder.NumberGroupItems(0, 25, 10).Should().Equal("<0", "0-9", "10-19", "20-29", ">25");
    }

    private static IEnumerable<string> GroupItemValues(XElement fieldGroup) =>
        fieldGroup.Element(Ns + "groupItems")!.Elements().Select(item => item.Attribute("v")!.Value);

    internal static XElement GroupItems(params string[] values) =>
        new(Ns + "groupItems",
            new XAttribute("count", values.Length.ToString()),
            values.Select(value => new XElement(Ns + "s", new XAttribute("v", value))));

    /// <summary>A FreeX-saved date pivot patched into Excel's shape for Years over Months.</summary>
    internal static MemoryStream CreateExcelShapedPackage()
    {
        var package = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(withGrouping: false));
        XlsxPackageTestHelper.PatchPackageXml(package, CachePart, document =>
        {
            var cacheFields = document.Root!.Element(Ns + "cacheFields")!;
            var date = cacheFields.Elements(Ns + "cacheField").First();
            date.Elements(Ns + "fieldGroup").Remove();
            date.Add(new XElement(Ns + "fieldGroup",
                new XAttribute("par", "2"),
                new XAttribute("base", "0"),
                new XElement(Ns + "rangePr", new XAttribute("groupBy", "months"),
                    new XAttribute("startDate", "2025-11-10T00:00:00"), new XAttribute("endDate", "2026-04-29T00:00:00")),
                GroupItems("<11/10/2025", "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", ">4/29/2026")));
            cacheFields.Add(new XElement(Ns + "cacheField",
                new XAttribute("name", "Years"),
                new XAttribute("numFmtId", "0"),
                new XAttribute("databaseField", "0"),
                new XElement(Ns + "fieldGroup",
                    new XAttribute("base", "0"),
                    new XElement(Ns + "rangePr", new XAttribute("groupBy", "years"),
                        new XAttribute("startDate", "2025-11-10T00:00:00"), new XAttribute("endDate", "2026-04-29T00:00:00")),
                    GroupItems("<11/10/2025", "2025", "2026", ">4/29/2026"))));
            cacheFields.SetAttributeValue("count", "3");
        });
        XlsxPackageTestHelper.PatchPackageXml(package, TablePart, document =>
        {
            var pivotFields = document.Root!.Element(Ns + "pivotFields")!;
            pivotFields.Add(new XElement(Ns + "pivotField", new XAttribute("axis", "axisRow"), new XAttribute("showAll", "0")));
            pivotFields.SetAttributeValue("count", pivotFields.Elements().Count().ToString());
            var rowFields = document.Root.Element(Ns + "rowFields")!;
            rowFields.RemoveNodes();
            rowFields.Add(new XElement(Ns + "field", new XAttribute("x", "2")), new XElement(Ns + "field", new XAttribute("x", "0")));
            rowFields.SetAttributeValue("count", "2");
        });

        package.Position = 0;
        return package;
    }

    internal static Workbook CreateWorkbook(bool withGrouping)
    {
        var workbook = new Workbook("MultiLevelGrouping");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Order Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        var dates = new[] { new DateTime(2025, 11, 10), new DateTime(2026, 1, 5), new DateTime(2026, 4, 29) };
        for (var index = 0; index < dates.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), DateTimeValue.FromDateTime(dates[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue(10 * (index + 1)));
        }

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:B4",
            PackagePart = CachePart,
            RecordCount = 3,
        };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Order Date",
            ContainsDate: true,
            MinDate: "2025-11-10T00:00:00",
            MaxDate: "2026-04-29T00:00:00",
            Grouping: withGrouping ? PivotFieldGrouping.Month : PivotFieldGrouping.None,
            GroupParentFieldIndex: withGrouping ? 2 : null));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        if (withGrouping)
            cache.Fields.Add(new PivotCacheFieldModel("Years", IsDatabaseField: false, Grouping: PivotFieldGrouping.Year, GroupBaseFieldIndex: 0));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 1, 5), new CellAddress(sheet.Id, 8, 7)),
            PackagePart = TablePart,
        };
        if (withGrouping)
            pivot.RowFields.Add(new PivotFieldModel(2, Grouping: PivotFieldGrouping.Year));
        pivot.RowFields.Add(new PivotFieldModel(0, Grouping: withGrouping ? PivotFieldGrouping.Month : PivotFieldGrouping.None));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        return workbook;
    }

    internal static Workbook CreateRegionWorkbook()
    {
        var workbook = new Workbook("ManualGroup");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        var regions = new[] { "East", "West", "North" };
        for (var index = 0; index < regions.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), new TextValue(regions[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue(index + 1));
        }

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:B4",
            PackagePart = CachePart,
            RecordCount = 3,
        };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region",
            SharedItemCount: 3,
            ContainsString: true,
            SharedItems: regions,
            SharedItemKinds: ['s', 's', 's'],
            GroupParentFieldIndex: 2));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region2",
            IsDatabaseField: false,
            Grouping: PivotFieldGrouping.Discrete,
            GroupItems: ["Group1", "North"],
            GroupBaseFieldIndex: 0,
            DiscreteGroupMap: [0, 0, 1]));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 1, 5), new CellAddress(sheet.Id, 8, 7)),
            PackagePart = TablePart,
        };
        pivot.RowFields.Add(new PivotFieldModel(2, Grouping: PivotFieldGrouping.Discrete));
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        return workbook;
    }
}
