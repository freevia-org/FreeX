using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// PivotTables and their caches saved to .xlsb. The fixture pair is one Excel workbook saved by Excel
/// as both .xlsx and .xlsb (LibreOffice test file pivottable_error_item_filter, author metadata
/// blanked), so encoding the .xlsx parts must give Excel's own BIFF12 records.
/// </summary>
public sealed class XlsbPivotTableRoundTripTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void PivotTablePart_EncodesLikeExcel()
    {
        var xml = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotTables/pivotTable1.xml");
        var excel = LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotTables/pivotTable1.bin");

        var written = XlsbPivotTablePart.Write(xml, "Sheet1", new XlsbWarnings());

        Dump(written).Should().Equal(Dump(excel));
    }

    [Fact]
    public void PivotCacheParts_EncodeLikeExcel()
    {
        var definition = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotCache/pivotCacheDefinition1.xml");
        var records = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotCache/pivotCacheRecords1.xml");

        Dump(XlsbPivotCachePart.WriteDefinition(definition, "rId1"))
            .Should().Equal(Dump(LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotCache/pivotCacheDefinition1.bin")));
        Dump(XlsbPivotCachePart.WriteRecords(records, definition)!)
            .Should().Equal(Dump(LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotCache/pivotCacheRecords1.bin")));
    }

    [Fact]
    public void Parts_ReadBackToTheSameXml()
    {
        var pivot = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotTables/pivotTable1.xml");
        var definition = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotCache/pivotCacheDefinition1.xml");
        var records = LoadXml(FixturePath("PivotTable.xlsx"), "xl/pivotCache/pivotCacheRecords1.xml");

        var readPivot = XlsbPivotTablePart.Read(LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotTables/pivotTable1.bin")).Root!;
        var readDefinition = XlsbPivotCachePart.ReadDefinition(LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotCache/pivotCacheDefinition1.bin"), out var relId).Root!;
        var readRecords = XlsbPivotCachePart.ReadRecords(LoadBytes(FixturePath("PivotTable.xlsb"), "xl/pivotCache/pivotCacheRecords1.bin"), readDefinition).Root!;

        relId.Should().Be("rId1");
        Canonical(readPivot).Should().Be(Canonical(pivot));
        Canonical(readDefinition).Should().Be(Canonical(definition));
        Canonical(readRecords).Should().Be(Canonical(records));
    }

    [Fact]
    public void Open_ExcelSavedPivotTable_ReadsLikeTheXlsxCopy()
    {
        var viaXlsx = new XlsxFileAdapter().Load(File.OpenRead(Fixture("PivotTable.xlsx")));
        var result = new XlsbFileAdapter().LoadWithWarnings(File.OpenRead(Fixture("PivotTable.xlsb")));

        result.Warnings.Should().BeEmpty();
        XlsbFileAdapter.HasUnreadSourceContent(result.Workbook).Should().BeFalse();
        var pivot = result.Workbook.Sheets.SelectMany(s => s.PivotTables).Should().ContainSingle().Subject;
        pivot.Name.Should().Be("PivotTable1");
        SavedPivotXml(result.Workbook).Should().Equal(SavedPivotXml(viaXlsx));
    }

    [Fact]
    public void SaveThenOpen_KeepsExcelPivotTable()
    {
        var source = new XlsxFileAdapter().Load(File.OpenRead(Fixture("PivotTable.xlsx")));
        var expected = SavedPivotXml(source);

        var reloaded = RoundTripXlsb(source, out var saveWarnings, out var loadWarnings, out var package);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        SavedPivotXml(reloaded).Should().Equal(expected);
        using var zip = new ZipArchive(new MemoryStream(package));
        var types = ReadText(zip, "[Content_Types].xml");
        types.Should().Contain("application/vnd.ms-excel.pivotTable").And.Contain("application/vnd.ms-excel.pivotCacheDefinition")
            .And.Contain("application/vnd.ms-excel.pivotCacheRecords");
        var workbookRecords = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/workbook.bin")).Select(r => r.Type).ToList();
        workbookRecords.Should().ContainInOrder(XlsbRecordType.CalcProp, XlsbRecordType.BeginPivotCacheIds, XlsbRecordType.BeginPivotCacheId);
    }

    [Fact]
    public void SaveThenOpen_KeepsPivotTableBuiltInFreeX()
    {
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(BuildWorkbook(), xlsx);
        xlsx.Position = 0;
        var expected = SavedPivotXml(new XlsxFileAdapter().Load(xlsx));

        var reloaded = RoundTripXlsb(BuildWorkbook(), out var saveWarnings, out var loadWarnings, out _);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        var pivot = reloaded.Sheets.SelectMany(s => s.PivotTables).Should().ContainSingle().Subject;
        pivot.Name.Should().Be("SalesPivot");
        pivot.RowFields.Should().ContainSingle();
        pivot.DataFields.Should().ContainSingle().Which.Name.Should().Be("Sum of Amount");
        SavedPivotXml(reloaded).Should().Equal(expected);
    }

    [Theory]
    [InlineData(PivotShowValuesAs.PercentOfGrandTotal)]
    [InlineData(PivotShowValuesAs.RunningTotalIn)]
    [InlineData(PivotShowValuesAs.Index)]
    [InlineData(PivotShowValuesAs.PercentOfParentRowTotal)]
    [InlineData(PivotShowValuesAs.PercentOfParentColumnTotal)]
    [InlineData(PivotShowValuesAs.PercentOfParentTotal)]
    [InlineData(PivotShowValuesAs.PercentOfRunningTotalIn)]
    [InlineData(PivotShowValuesAs.RankSmallest)]
    [InlineData(PivotShowValuesAs.RankLargest)]
    public void SaveThenOpen_KeepsShowValuesAs(PivotShowValuesAs showValuesAs)
    {
        var workbook = BuildWorkbook(showValuesAs);
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(BuildWorkbook(showValuesAs), xlsx);
        xlsx.Position = 0;
        var viaXlsx = new XlsxFileAdapter().Load(xlsx).Sheets.SelectMany(s => s.PivotTables).Single().DataFields.Single();

        var reloaded = RoundTripXlsb(workbook, out var saveWarnings, out var loadWarnings, out var package);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        var data = reloaded.Sheets.SelectMany(s => s.PivotTables).Single().DataFields.Single();
        viaXlsx.ShowValuesAs.Should().Be(showValuesAs);
        data.ShowValuesAs.Should().Be(showValuesAs);
        data.BaseFieldIndex.Should().Be(viaXlsx.BaseFieldIndex);
        data.BaseItem.Should().Be(viaXlsx.BaseItem);

        // Excel 2010 modes go in a BrtSXDI14 future record right after the data item, with df 0 in BrtBeginSXDI.
        using var zip = new ZipArchive(new MemoryStream(package));
        var records = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/pivotTables/pivotTable1.bin")).ToList();
        var types = records.Select(r => r.Type).ToList();
        var isExcel2010Mode = showValuesAs is PivotShowValuesAs.PercentOfParentRowTotal or PivotShowValuesAs.PercentOfParentColumnTotal
            or PivotShowValuesAs.PercentOfParentTotal or PivotShowValuesAs.PercentOfRunningTotalIn
            or PivotShowValuesAs.RankSmallest or PivotShowValuesAs.RankLargest;
        if (isExcel2010Mode)
        {
            types.Should().ContainInOrder(XlsbRecordType.BeginSXDI, XlsbRecordType.FrtBegin, XlsbRecordType.SXDI14, XlsbRecordType.FrtEnd, XlsbRecordType.EndSXDI);
            var sxdi = records.Single(r => r.Type == XlsbRecordType.BeginSXDI).Data.Span;
            BitConverter.ToInt32(sxdi[8..12]).Should().Be(0);
            var sxdi14 = records.Single(r => r.Type == XlsbRecordType.SXDI14).Data.Span;
            BitConverter.ToInt32(sxdi14[4..8]).Should().BeInRange(9, 14);
        }
        else
        {
            types.Should().NotContain(XlsbRecordType.SXDI14);
        }
    }

    [Theory]
    [InlineData(PivotShowValuesAs.PercentOf, "West")]
    [InlineData(PivotShowValuesAs.DifferenceFrom, "North")]
    [InlineData(PivotShowValuesAs.PercentDifferenceFrom, "(previous)")]
    [InlineData(PivotShowValuesAs.DifferenceFrom, "(next)")]
    public void SaveThenOpen_KeepsBaseItem(PivotShowValuesAs showValuesAs, string baseItem)
    {
        var workbook = BuildWorkbook(showValuesAs, baseItem);
        // A pivot built in FreeX has its cache items (PivotTableCommands builds them from the source).
        workbook.PivotCaches[0].Fields[0] = new PivotCacheFieldModel(
            "Region", SharedItemCount: 3, ContainsString: true, SharedItems: ["East", "West", "North"], SharedItemKinds: ['s', 's', 's']);

        var reloaded = RoundTripXlsb(workbook, out var saveWarnings, out var loadWarnings, out _);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        var data = reloaded.Sheets.SelectMany(s => s.PivotTables).Single().DataFields.Single();
        data.ShowValuesAs.Should().Be(showValuesAs);
        data.BaseFieldIndex.Should().Be(0);
        data.BaseItem.Should().Be(baseItem);
    }

    [Fact]
    public void Save_BaseItemMatchingNoItem_WarnsThatItIsLeftOut()
    {
        var workbook = BuildWorkbook(PivotShowValuesAs.PercentOf, "Nowhere");

        var reloaded = RoundTripXlsb(workbook, out var saveWarnings, out _, out _);

        saveWarnings.Should().ContainSingle().Which.Should().Contain("base item");
        reloaded.Sheets.SelectMany(s => s.PivotTables).Single().DataFields.Single().BaseItem.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveThenOpen_KeepsRepeatItemLabels(bool repeat)
    {
        var workbook = BuildWorkbook();
        workbook.Sheets.SelectMany(s => s.PivotTables).Single().RepeatItemLabels = repeat;

        var reloaded = RoundTripXlsb(workbook, out var saveWarnings, out var loadWarnings, out var package);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        reloaded.Sheets.SelectMany(s => s.PivotTables).Single().RepeatItemLabels.Should().Be(repeat);

        // Excel 2010's fillDownLabels goes in a BrtSXVD14 future record at the end of the row field's SXVD.
        using var zip = new ZipArchive(new MemoryStream(package));
        var records = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/pivotTables/pivotTable1.bin")).ToList();
        // FreeX's "off" is stated explicitly too, since FreeX reads a missing setting as on.
        var sxvd14 = records.FindIndex(r => r.Type == XlsbRecordType.SXVD14);
        sxvd14.Should().BePositive();
        records.Count(r => r.Type == XlsbRecordType.SXVD14).Should().Be(1, "only the row field is on an axis");
        records[sxvd14 - 1].Type.Should().Be(XlsbRecordType.FrtBegin);
        records[sxvd14 + 1].Type.Should().Be(XlsbRecordType.FrtEnd);
        records[sxvd14 + 2].Type.Should().Be(XlsbRecordType.EndSXVD);
        records[sxvd14].Data.ToArray().Should().Equal(0, 0, 0, 0, (byte)(repeat ? 1 : 0), 0, 0, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void Open_ExcelPivotWithNamedSourceAndOldItems_ReadsIt()
    {
        // position.xlsb from LibreOffice's test data: Excel-saved, the cache source is the table name
        // "SalesData" and the cache keeps items no longer in the data (stored as attributed items).
        var result = new XlsbFileAdapter().LoadWithWarnings(File.OpenRead(Fixture("TableAndPivot.xlsb")));

        result.Warnings.Should().NotContain(w => w.Contains("PivotTable", StringComparison.Ordinal));
        var pivot = result.Workbook.Sheets.SelectMany(s => s.PivotTables).Should().ContainSingle().Subject;
        pivot.Name.Should().Be("PivotTable1");
        var cache = result.Workbook.PivotCaches.Should().ContainSingle().Subject;
        cache.SourceTableName.Should().Be("SalesData");
        cache.Fields.Select(f => f.Name).Should().Equal("Region", "Product", "Sales", "Units");
    }

    [Fact]
    public void Save_CacheWithGroupedField_LeavesThePivotTableOutWithWarning()
    {
        var workbook = BuildWorkbook();
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, xlsx);
        var package = AddFieldGroup(xlsx.ToArray());

        using var xlsb = new MemoryStream();
        var warnings = XlsbPackageWriter.Convert(new MemoryStream(package), xlsb);

        warnings.Should().Contain(w => w.Contains("grouped fields", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(xlsb.ToArray()));
        zip.Entries.Should().NotContain(e => e.FullName.Contains("pivot", StringComparison.OrdinalIgnoreCase) && !e.FullName.Contains("_rels", StringComparison.Ordinal));
        var workbookRecords = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/workbook.bin")).Select(r => r.Type).ToList();
        workbookRecords.Should().NotContain(XlsbRecordType.BeginPivotCacheIds);
    }

    internal static Workbook BuildWorkbook() => BuildWorkbook(PivotShowValuesAs.None);

    internal static Workbook BuildWorkbook(PivotShowValuesAs showValuesAs, string? baseItem = null)
    {
        var workbook = new Workbook("PivotBook");
        var sheet = workbook.AddSheet("Data");
        string[] regions = ["East", "West", "East", "North", "West"];
        double[] amounts = [10, 20, 30.5, 40, 50];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        for (var i = 0; i < regions.Length; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 1), new TextValue(regions[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 2), new NumberValue(amounts[i]));
        }

        workbook.PivotCaches.Add(new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = "Data",
            SourceReference = "A1:B6",
        });
        workbook.PivotCaches[0].Fields.Add(new PivotCacheFieldModel("Region"));
        workbook.PivotCaches[0].Fields.Add(new PivotCacheFieldModel("Amount"));

        var pivot = new PivotTableModel
        {
            Name = "SalesPivot",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 6, 2)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 1, 4), new CellAddress(sheet.Id, 5, 5)),
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(showValuesAs == PivotShowValuesAs.None
            ? new PivotDataFieldModel(1, "Sum of Amount", "sum", 1)
            : new PivotDataFieldModel(1, "Sum of Amount", "sum", 1, null, showValuesAs, 0, baseItem));
        sheet.PivotTables.Add(pivot);
        return workbook;
    }

    private static byte[] AddFieldGroup(byte[] xlsx)
    {
        using var stream = new MemoryStream();
        stream.Write(xlsx);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.Entries.Single(e => e.FullName.StartsWith("xl/pivotCache/pivotCacheDefinition", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
            XDocument document;
            using (var read = entry.Open())
                document = XDocument.Load(read);
            document.Root!.Descendants(Main + "cacheField").First()
                .Add(new XElement(Main + "fieldGroup", new XAttribute("base", "0")));
            var name = entry.FullName;
            entry.Delete();
            using var write = zip.CreateEntry(name).Open();
            document.Save(write);
        }
        return stream.ToArray();
    }

    /// <summary>The pivot table and cache parts FreeX writes to .xlsx for the workbook, canonicalized.</summary>
    private static List<string> SavedPivotXml(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
        return zip.Entries
            .Where(e => (e.FullName.StartsWith("xl/pivotTables/", StringComparison.Ordinal) || e.FullName.StartsWith("xl/pivotCache/", StringComparison.Ordinal))
                        && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .Select(e =>
            {
                using var read = e.Open();
                return e.FullName + ": " + Canonical(XDocument.Load(read).Root!);
            })
            .ToList();
    }

    private static Workbook RoundTripXlsb(Workbook workbook, out IReadOnlyList<string> saveWarnings, out IReadOnlyList<string> loadWarnings, out byte[] package)
    {
        using var stream = new MemoryStream();
        saveWarnings = new XlsbFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        package = stream.ToArray();
        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(package));
        loadWarnings = result.Warnings;
        return result.Workbook;
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static string ReadText(ZipArchive zip, string path)
    {
        using var reader = new StreamReader(zip.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    private static byte[] ReadBytes(ZipArchive zip, string path)
    {
        using var stream = zip.GetEntry(path)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // ---------------------------------------------------------------- helpers

    private static List<string> Dump(byte[] bytes) =>
        XlsbRecordReader.ReadAll(bytes).Select(r => $"0x{r.Type:X3} {Convert.ToHexString(r.Data.Span)}").ToList();

    /// <summary>Elements and attributes in a fixed order, without extensions, namespaces or revision ids.</summary>
    internal static string Canonical(XElement element)
    {
        var attributes = element.Attributes()
            .Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.None || a.Name.LocalName == "id" && a.Name.Namespace.NamespaceName.Contains("relationships", StringComparison.Ordinal))
            .Where(a => !a.IsNamespaceDeclaration)
            .Where(a => !IsDefault(element.Name.LocalName, a.Name.LocalName, a.Value))
            .OrderBy(a => a.Name.LocalName, StringComparer.Ordinal)
            .Select(a => $"{a.Name.LocalName}={NormalizeNumber(a.Value)}");
        var children = element.Elements().Where(e => e.Name.LocalName != "extLst").Select(Canonical);
        return $"<{element.Name.LocalName} {string.Join(" ", attributes)}>{string.Join("", children)}</>";
    }

    // SpreadsheetML schema defaults: an attribute written with its default value means the same as none.
    private static readonly Dictionary<string, string> Defaults = new(StringComparer.Ordinal)
    {
        ["pivotTableDefinition"] = "applyNumberFormats=0 applyBorderFormats=0 applyFontFormats=0 applyPatternFormats=0 applyAlignmentFormats=0 " +
            "applyWidthHeightFormats=0 asteriskTotals=0 colGrandTotals=1 rowGrandTotals=1 compact=1 compactData=1 disableFieldList=0 editData=0 " +
            "enableDrill=1 enableFieldProperties=1 enableWizard=1 fieldListSortAscending=0 fieldPrintTitles=0 gridDropZones=0 itemPrintTitles=0 " +
            "mergeItem=0 multipleFieldFilters=1 outline=0 outlineData=0 pageOverThenDown=0 pageWrap=0 preserveFormatting=1 printDrill=0 " +
            "showDataTips=1 showDrill=1 showEmptyCol=0 showEmptyRow=0 showHeaders=1 showMemberPropertyTips=1 createdVersion=0 updatedVersion=0 " +
            "minRefreshableVersion=0 showItems=1 showMultipleLabel=1 showCalcMbrs=1 visualTotals=1 showDataDropDown=1 showError=0 showMissing=1 " +
            "useAutoFormatting=0 subtotalHiddenItems=0 published=0 immersive=1 customListSort=1 indent=1 dataOnRows=0",
        ["pivotField"] = "compact=1 outline=1 defaultSubtotal=1 subtotalTop=1 showAll=1 dragToRow=1 dragToCol=1 dragToPage=1 dragToData=1 " +
            "dragOff=1 topAutoShow=1 itemPageCount=10 numFmtId=0 sortType=manual showDropDowns=1 dataField=0 insertBlankRow=0 " +
            "insertPageBreak=0 autoShow=0 hideNewItems=0 measureFilter=0 includeNewItemsInFilter=0 multipleItemSelectionAllowed=0 " +
            "nonAutoSortDefault=0 serverField=0 rankBy=-1",
        ["dataField"] = "subtotal=sum showDataAs=normal baseField=-1 baseItem=1048832 numFmtId=0",
        ["pivotCacheDefinition"] = "enableRefresh=1 saveData=1 refreshOnLoad=0 invalid=0 createdVersion=0 refreshedVersion=0 " +
            "minRefreshableVersion=0 optimizeMemory=0 backgroundQuery=0 upgradeOnRefresh=0 tupleCache=0 missingItemsLimit=-1",
        ["cacheField"] = "numFmtId=0 databaseField=1 uniqueList=1 serverField=0 sqlType=0 hierarchy=0 level=0",
        ["sharedItems"] = "containsSemiMixedTypes=1 containsNonDate=1 containsString=1 containsBlank=0 containsMixedTypes=0 " +
            "containsNumber=0 containsInteger=0 containsDate=0 longText=0",
        ["item"] = "h=0 sd=1 f=0 m=0",
    };

    private static bool IsDefault(string element, string attribute, string value) =>
        Defaults.TryGetValue(element, out var defaults) &&
        defaults.Split(' ').Contains($"{attribute}={(value == "true" ? "1" : value == "false" ? "0" : value)}");

    private static string FixturePath(string name) => Fixture(name);

    private static string NormalizeNumber(string text) =>
        text.Contains('.', StringComparison.Ordinal) &&
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : text;

    private static XElement LoadXml(string package, string part)
    {
        using var zip = ZipFile.OpenRead(package);
        using var stream = zip.GetEntry(part)!.Open();
        return XDocument.Load(stream).Root!;
    }

    private static byte[] LoadBytes(string package, string part)
    {
        using var zip = ZipFile.OpenRead(package);
        using var stream = zip.GetEntry(part)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
