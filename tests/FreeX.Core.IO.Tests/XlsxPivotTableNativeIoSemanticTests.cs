using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxPivotTableNativeIoSemanticTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Load_NativePageFieldItemIndex_MapsSelectedItemFromCacheSharedItems()
    {
        using var package = CreatePivotWorkbookPackage(PivotCacheSourceType.WorksheetRange);
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var pageField = document.Root!
                .Element(WorkbookNs + "pageFields")!
                .Element(WorkbookNs + "pageField")!;
            pageField.Attribute("name")?.Remove();
            pageField.SetAttributeValue("item", "1");
        });

        var workbook = new XlsxFileAdapter().Load(package);

        var pageField = workbook.GetSheetAt(0).PivotTables.Should().ContainSingle().Subject
            .PageFields.Should().ContainSingle().Subject;
        pageField.SourceFieldIndex.Should().Be(0);
        pageField.SelectedItem.Should().Be("West");
    }

    [Fact]
    public void Save_SelectedPageFieldItem_WritesNativePageFieldItemIndex()
    {
        var workbook = CreatePivotWorkbook(PivotCacheSourceType.WorksheetRange);
        var pageField = workbook.GetSheetAt(0).PivotTables.Single().PageFields.Single();
        workbook.GetSheetAt(0).PivotTables.Single().PageFields[0] = pageField with { SelectedItem = "West" };

        using var package = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var pivotTable = XlsxPackageTestHelper.ReadPackageXml(package, "xl/pivotTables/pivotTable1.xml");

        var nativePageField = pivotTable.Root!
            .Element(WorkbookNs + "pageFields")!
            .Element(WorkbookNs + "pageField")!;
        nativePageField.Attribute("item")!.Value.Should().Be("1");
        nativePageField.Attribute("name").Should().BeNull();
    }

    [Fact]
    public void Save_TablePivotCacheSource_WritesTrueWorksheetSourceNameWithoutRange()
    {
        var workbook = CreatePivotWorkbook(PivotCacheSourceType.Table);

        using var package = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var cacheDefinition = XlsxPackageTestHelper.ReadPackageXml(package, "xl/pivotCache/pivotCacheDefinition1.xml");

        var worksheetSource = cacheDefinition.Root!
            .Element(WorkbookNs + "cacheSource")!
            .Element(WorkbookNs + "worksheetSource")!;
        worksheetSource.Attribute("name")!.Value.Should().Be("SalesTable");
        worksheetSource.Attribute("ref").Should().BeNull();
        worksheetSource.Attribute("sheet").Should().BeNull();

        package.Position = 0;
        var loadedCache = new XlsxFileAdapter().Load(package).PivotCaches.Should().ContainSingle().Subject;
        loadedCache.SourceType.Should().Be(PivotCacheSourceType.Table);
        loadedCache.SourceTableName.Should().Be("SalesTable");
        loadedCache.SourceReference.Should().BeNull();
    }

    [Fact]
    public void Load_WorksheetRangeCacheSource_ResolvesPivotSourceRangeToCacheSheet()
    {
        var workbook = new Workbook("PivotNativeSourceSheet");
        var sourceSheet = workbook.AddSheet("SalesData");
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 1, 1), new TextValue("Region"));
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 1, 2), new TextValue("Amount"));
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 2, 1), new TextValue("North"));
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 2, 2), new NumberValue(10));
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 3, 1), new TextValue("South"));
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 3, 2), new NumberValue(20));
        var pivotSheet = workbook.AddSheet("Pivot");

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sourceSheet.Name,
            SourceReference = "A1:B3",
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 2,
        };
        cache.Fields.Add(new PivotCacheFieldModel("Region", SharedItems: ["North", "South"]));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(
                new CellAddress(sourceSheet.Id, 1, 1),
                new CellAddress(sourceSheet.Id, 3, 2)),
            TargetRange = new GridRange(
                new CellAddress(pivotSheet.Id, 2, 1),
                new CellAddress(pivotSheet.Id, 5, 2)),
            PackagePart = "xl/pivotTables/pivotTable1.xml",
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        pivotSheet.PivotTables.Add(pivot);

        using var package = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var loaded = new XlsxFileAdapter().Load(package);

        var loadedSourceSheet = loaded.GetSheet("SalesData");
        loadedSourceSheet.Should().NotBeNull();
        var loadedPivotSheet = loaded.GetSheet("Pivot");
        loadedPivotSheet.Should().NotBeNull();
        var loadedPivot = loadedPivotSheet!.PivotTables.Should().ContainSingle().Subject;
        loadedPivot.SourceRange.Should().Be(new GridRange(
            new CellAddress(loadedSourceSheet!.Id, 1, 1),
            new CellAddress(loadedSourceSheet.Id, 3, 2)));
    }

    [Fact]
    public void Load_CacheLevelDateFieldGroup_MapsGroupingToPivotField()
    {
        using var package = CreatePivotWorkbookPackage(PivotCacheSourceType.WorksheetRange);
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            document.Root!.Element(WorkbookNs + "pageFields")?.Remove();
            document.Root.Add(new XElement(
                WorkbookNs + "rowFields",
                new XAttribute("count", "1"),
                new XElement(WorkbookNs + "field", new XAttribute("x", "0"))));
        });
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotCache/pivotCacheDefinition1.xml", document =>
        {
            var cacheField = document.Root!
                .Element(WorkbookNs + "cacheFields")!
                .Elements(WorkbookNs + "cacheField")
                .First();
            cacheField.SetAttributeValue("name", "OrderDate");

            var sharedItems = cacheField.Element(WorkbookNs + "sharedItems")!;
            sharedItems.RemoveNodes();
            sharedItems.SetAttributeValue("containsString", null);
            sharedItems.SetAttributeValue("containsDate", "1");
            sharedItems.SetAttributeValue("minDate", "2025-01-01T00:00:00");
            sharedItems.SetAttributeValue("maxDate", "2025-03-31T00:00:00");
            sharedItems.Add(
                new XElement(WorkbookNs + "d", new XAttribute("v", "2025-01-15T00:00:00")),
                new XElement(WorkbookNs + "d", new XAttribute("v", "2025-02-15T00:00:00")));

            cacheField.Add(new XElement(
                WorkbookNs + "fieldGroup",
                new XAttribute("base", "0"),
                new XElement(
                    WorkbookNs + "rangePr",
                    new XAttribute("autoStart", "0"),
                    new XAttribute("autoEnd", "0"),
                    new XAttribute("groupBy", "months"),
                    new XAttribute("startDate", "2025-01-01T00:00:00"),
                    new XAttribute("endDate", "2025-03-31T00:00:00"),
                    new XAttribute("groupInterval", "1"))));
        });

        var workbook = new XlsxFileAdapter().Load(package);

        var rowField = workbook.GetSheetAt(0).PivotTables.Should().ContainSingle().Subject.RowFields
            .Should().ContainSingle().Subject;
        rowField.SourceFieldIndex.Should().Be(0);
        rowField.Grouping.Should().Be(PivotFieldGrouping.Month);
        rowField.GroupInterval.Should().Be(1);
    }

    [Fact]
    public void LoadSave_PivotFieldItemExpansionFlags_RoundTripIndependently()
    {
        using var package = CreatePivotWorkbookPackage(PivotCacheSourceType.WorksheetRange);
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var pivotField = document.Root!
                .Element(WorkbookNs + "pivotFields")!
                .Elements(WorkbookNs + "pivotField")
                .First();
            var items = pivotField.Element(WorkbookNs + "items")!;
            items.RemoveNodes();
            items.SetAttributeValue("count", "4");
            items.Add(
                new XElement(WorkbookNs + "item", new XAttribute("x", "0"), new XAttribute("d", "0"), new XAttribute("sd", "1")),
                new XElement(WorkbookNs + "item", new XAttribute("x", "1"), new XAttribute("d", "1"), new XAttribute("sd", "0")),
                new XElement(WorkbookNs + "item", new XAttribute("x", "2")),
                new XElement(WorkbookNs + "item", new XAttribute("t", "default")));
        });

        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(package);
        var pivot = loaded.GetSheetAt(0).PivotTables.Single();
        var field = pivot.PageFields.Single();
        field.ItemStates.Should().BeEquivalentTo(
            new PivotFieldItemState[]
            {
                new(0, false, true),
                new(1, true, false)
            },
            options => options.WithStrictOrdering());

        // Change just the second item's two independent flags, retaining the explicit absence on item 2.
        pivot.PageFields[0] = field with
        {
            ItemStates =
            [
                new PivotFieldItemState(0, false, true),
                new PivotFieldItemState(1, false, true),
                new PivotFieldItemState(2)
            ]
        };
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);

        var itemsAfterSave = ReadPivotItems(saved, 0);
        itemsAfterSave[0].Attribute("d")!.Value.Should().Be("0");
        itemsAfterSave[0].Attribute("sd")!.Value.Should().Be("1");
        itemsAfterSave[1].Attribute("d")!.Value.Should().Be("0");
        itemsAfterSave[1].Attribute("sd")!.Value.Should().Be("1");
        itemsAfterSave[2].Attribute("d").Should().BeNull();
        itemsAfterSave[2].Attribute("sd").Should().BeNull();

        saved.Position = 0;
        var reloaded = adapter.Load(saved).GetSheetAt(0).PivotTables.Single().PageFields.Single();
        reloaded.ItemStates.Should().BeEquivalentTo(
            new PivotFieldItemState[]
            {
                new(0, false, true),
                new(1, false, true)
            },
            options => options.WithStrictOrdering());
    }

    [Fact]
    public void Save_NewPivotFieldItemExpansionFlags_WritesNativeItemAttributes()
    {
        var workbook = CreatePivotWorkbook(PivotCacheSourceType.WorksheetRange);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.PageFields[0] = pivot.PageFields[0] with
        {
            ItemStates =
            [
                new PivotFieldItemState(0, Expanded: false, HideDetails: true),
                new PivotFieldItemState(1, Expanded: true, HideDetails: false)
            ]
        };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var items = ReadPivotItems(saved, 0);
        items[0].Attribute("d")!.Value.Should().Be("0");
        items[0].Attribute("sd")!.Value.Should().Be("1");
        items[1].Attribute("d")!.Value.Should().Be("1");
        items[1].Attribute("sd")!.Value.Should().Be("0");
    }

    [Fact]
    public void Save_ColumnFieldExpansionState_RoundTripsNativeItemAttributes()
    {
        var workbook = CreatePivotWorkbook(PivotCacheSourceType.WorksheetRange);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.PageFields.Clear();
        pivot.ColumnFields.Add(new PivotFieldModel(
            0,
            ItemStates:
            [
                new PivotFieldItemState(0, Expanded: false, HideDetails: true),
                new PivotFieldItemState(1, Expanded: true, HideDetails: false)
            ]));

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var items = ReadPivotItems(saved, 0);
        items[0].Attribute("d")!.Value.Should().Be("0");
        items[0].Attribute("sd")!.Value.Should().Be("1");
        items[1].Attribute("d")!.Value.Should().Be("1");
        items[1].Attribute("sd")!.Value.Should().Be("0");

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0).PivotTables.Single();
        reloaded.ColumnFields.Should().ContainSingle();
        reloaded.ColumnFields[0].ItemStates.Should().BeEquivalentTo(
            new PivotFieldItemState[]
            {
                new(0, Expanded: false, HideDetails: true),
                new(1, Expanded: true, HideDetails: false)
            },
            options => options.WithStrictOrdering());
    }

    [Fact]
    public void Save_UnchangedPivotItemFlags_PreservesSourceXmlBytes()
    {
        using var package = CreatePivotWorkbookPackage(PivotCacheSourceType.WorksheetRange);
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var items = document.Root!
                .Element(WorkbookNs + "pivotFields")!
                .Elements(WorkbookNs + "pivotField")
                .First()
                .Element(WorkbookNs + "items")!;
            items.RemoveNodes();
            items.SetAttributeValue("count", "4");
            items.Add(
                new XElement(WorkbookNs + "item", new XAttribute("x", "0"), new XAttribute("d", "true"), new XAttribute("sd", "false")),
                new XElement(WorkbookNs + "item", new XAttribute("x", "1")),
                new XElement(WorkbookNs + "item", new XAttribute("x", "2")),
                new XElement(WorkbookNs + "item", new XAttribute("t", "default")));
        });
        var sourcePartBytes = ReadPivotEntryBytes(package);
        package.Position = 0;

        var adapter = new XlsxFileAdapter();
        var loaded = adapter.Load(package);
        var sheet = loaded.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 20, 20), new NumberValue(1));
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);

        ReadPivotEntryBytes(saved).Should().Equal(sourcePartBytes,
            "an unrelated worksheet edit must not rewrite preserved item-flag markup when the model value is unchanged");
    }

    private static List<XElement> ReadPivotItems(MemoryStream package, int fieldIndex)
    {
        var document = XlsxPackageTestHelper.ReadPackageXml(package, "xl/pivotTables/pivotTable1.xml");
        return document.Root!
            .Element(WorkbookNs + "pivotFields")!
            .Elements(WorkbookNs + "pivotField")
            .ElementAt(fieldIndex)
            .Element(WorkbookNs + "items")!
            .Elements(WorkbookNs + "item")
            .Where(item => XlsxXmlAttributeReader.ReadIntAttribute(item, "x") is not null)
            .ToList();
    }

    private static byte[] ReadPivotEntryBytes(MemoryStream package)
    {
        package.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(package, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
        using var entry = archive.GetEntry("xl/pivotTables/pivotTable1.xml")!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static MemoryStream CreatePivotWorkbookPackage(PivotCacheSourceType sourceType) =>
        XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook(sourceType));

    private static Workbook CreatePivotWorkbook(PivotCacheSourceType sourceType)
    {
        var workbook = new Workbook("PivotNativeIoSemantics");
        var sheet = workbook.AddSheet("PivotData");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("East"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("West"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = sourceType,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:B3",
            SourceTableName = sourceType == PivotCacheSourceType.Table ? "SalesTable" : null,
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 2,
            CreatedVersion = 8,
            MinRefreshableVersion = 4,
        };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region",
            SharedItemCount: 3,
            ContainsString: true,
            SharedItems: ["East", "West", "North"],
            SharedItemKinds: ['s', 's', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", 4, ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 3, 2)),
            TargetRange = new GridRange(
                new CellAddress(sheet.Id, 5, 1),
                new CellAddress(sheet.Id, 8, 2)),
            PackagePart = "xl/pivotTables/pivotTable1.xml",
        };
        pivot.PageFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum", 4));
        sheet.PivotTables.Add(pivot);

        return workbook;
    }
}
