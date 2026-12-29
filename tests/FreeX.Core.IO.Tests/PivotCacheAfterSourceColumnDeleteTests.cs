using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using static FreeX.Core.IO.Tests.XlsxPackageTestFixtures;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// When a column of a pivot table's source range is deleted, Excel shrinks the cache's source range but
/// keeps every cache field, its records and the pivot table as they were until the next refresh, and
/// saves the file that way. The save took a cache with more fields than source columns for a corrupt
/// one and rebuilt the pivot table empty. A cache that holds a value for every field in every record,
/// with pivot tables that name only its fields, is now kept.
/// </summary>
public sealed class PivotCacheAfterSourceColumnDeleteTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void ACacheExcelSavedAfterASourceColumnDelete_IsKept_WithItsPivotTable()
    {
        using var package = CreatePivotPackage(columnFieldIndex: 1);

        XlsxExcelCompatibilityNormalizer.NormalizeSourcePackageSave(package);

        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var cache = LoadPackageXml(archive, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        cache.Element(WorkbookNs + "cacheFields")!.Elements(WorkbookNs + "cacheField").Select(field => field.Attribute("name")!.Value)
            .Should().Equal("Region", "Product", "Sales");
        cache.Descendants(WorkbookNs + "worksheetSource").Single().Attribute("ref")!.Value.Should().Be("A1:B3");
        LoadPackageXml(archive, "xl/pivotCache/pivotCacheRecords1.xml").Root!.Elements(WorkbookNs + "r").Should().HaveCount(2);

        var pivot = LoadPackageXml(archive, "xl/pivotTables/pivotTable1.xml").Root!;
        pivot.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").Should().HaveCount(3);
        pivot.Element(WorkbookNs + "colFields")!.Element(WorkbookNs + "field")!.Attribute("x")!.Value.Should().Be("1");
        pivot.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!.Attribute("fld")!.Value.Should().Be("2");
        pivot.Element(WorkbookNs + "location")!.Attribute("ref")!.Value.Should().Be("E2:H5");
    }

    [Fact]
    public void ACacheWhosePivotTableNamesAFieldItLacks_IsStillRebuilt()
    {
        using var package = CreatePivotPackage(columnFieldIndex: -1);

        XlsxExcelCompatibilityNormalizer.NormalizeSourcePackageSave(package);

        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        // Named as the source columns' headers read, not after the cache's first two fields: the
        // deleted Product was the second of them.
        LoadPackageXml(archive, "xl/pivotCache/pivotCacheDefinition1.xml").Root!
            .Element(WorkbookNs + "cacheFields")!.Elements(WorkbookNs + "cacheField").Select(field => field.Attribute("name")!.Value)
            .Should().Equal("Region", "Sales");
        LoadPackageXml(archive, "xl/pivotTables/pivotTable1.xml").Root!
            .Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").Should().HaveCount(2);
    }

    [Theory]
    [InlineData("<x v=\"2\" />", "<item x=\"1\" />")]
    [InlineData("<x v=\"1\" />", "<item x=\"5\" />")]
    public void ACacheWhoseRecordsOrItemsPointPastAFieldsValues_IsRebuilt(string secondRecordProduct, string productItem)
    {
        using var package = CreatePivotPackage(columnFieldIndex: 1, secondRecordProduct, productItem);

        XlsxExcelCompatibilityNormalizer.NormalizeSourcePackageSave(package);

        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        LoadPackageXml(archive, "xl/pivotCache/pivotCacheDefinition1.xml").Root!
            .Element(WorkbookNs + "cacheFields")!.Elements(WorkbookNs + "cacheField").Select(field => field.Attribute("name")!.Value)
            .Should().Equal("Region", "Sales");
    }

    // As Excel saves it after deleting column B (Product) of A1:C3: the source range is A1:B3, and the
    // cache, its records and the pivot table still have Region, Product and Sales.
    private static MemoryStream CreatePivotPackage(int columnFieldIndex, string secondRecordProduct = "<x v=\"1\" />", string productItem = "<item x=\"1\" />") =>
        CreatePackage(
            ("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="xml" ContentType="application/xml" />
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml" />
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml" />
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml" />
                  <Override PartName="/xl/pivotCache/pivotCacheDefinition1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml" />
                  <Override PartName="/xl/pivotCache/pivotCacheRecords1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml" />
                  <Override PartName="/xl/pivotTables/pivotTable1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml" />
                </Types>
                """),
            ("xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Src" sheetId="1" r:id="rId1" /></sheets>
                  <pivotCaches><pivotCache cacheId="4" r:id="rIdPivotCache" /></pivotCaches>
                </workbook>
                """),
            ("xl/_rels/workbook.xml.rels", RelationshipsXml(
                Relationship("rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", "worksheets/sheet1.xml"),
                Relationship("rIdPivotCache", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition", "pivotCache/pivotCacheDefinition1.xml"))),
            ("xl/worksheets/sheet1.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Region</t></is></c><c r="B1" t="inlineStr"><is><t>Sales</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>East</t></is></c><c r="B2"><v>100</v></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>West</t></is></c><c r="B3"><v>117</v></c></row>
                  </sheetData>
                </worksheet>
                """),
            ("xl/worksheets/_rels/sheet1.xml.rels", RelationshipsXml(
                Relationship("rIdPivot", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotTable", "../pivotTables/pivotTable1.xml"))),
            ("xl/pivotCache/pivotCacheDefinition1.xml", """
                <pivotCacheDefinition xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                                      r:id="rId1" refreshedVersion="8" minRefreshableVersion="3" recordCount="2">
                  <cacheSource type="worksheet"><worksheetSource ref="A1:B3" sheet="Src" /></cacheSource>
                  <cacheFields count="3">
                    <cacheField name="Region" numFmtId="0"><sharedItems count="2"><s v="East" /><s v="West" /></sharedItems></cacheField>
                    <cacheField name="Product" numFmtId="0"><sharedItems count="2"><s v="Pen" /><s v="Ink" /></sharedItems></cacheField>
                    <cacheField name="Sales" numFmtId="0"><sharedItems containsSemiMixedTypes="0" containsString="0" containsNumber="1" containsInteger="1" minValue="100" maxValue="117" /></cacheField>
                  </cacheFields>
                </pivotCacheDefinition>
                """),
            ("xl/pivotCache/_rels/pivotCacheDefinition1.xml.rels", RelationshipsXml(
                Relationship("rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords", "pivotCacheRecords1.xml"))),
            ("xl/pivotCache/pivotCacheRecords1.xml", $$"""
                <pivotCacheRecords xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="2">
                  <r><x v="0" /><x v="0" /><n v="100" /></r>
                  <r><x v="1" />{{secondRecordProduct}}<n v="117" /></r>
                </pivotCacheRecords>
                """),
            ("xl/pivotTables/pivotTable1.xml", $$"""
                <pivotTableDefinition xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                                      name="PT1" cacheId="4" dataCaption="Values" updatedVersion="8" minRefreshableVersion="3" createdVersion="8">
                  <location ref="E2:H5" firstHeaderRow="1" firstDataRow="2" firstDataCol="1" />
                  <pivotFields count="3">
                    <pivotField axis="axisRow" showAll="0"><items count="3"><item x="0" /><item x="1" /><item t="default" /></items></pivotField>
                    <pivotField axis="axisCol" showAll="0"><items count="3">{{productItem}}<item x="0" /><item t="default" /></items></pivotField>
                    <pivotField dataField="1" showAll="0" />
                  </pivotFields>
                  <rowFields count="1"><field x="0" /></rowFields>
                  <rowItems count="3"><i><x /></i><i><x v="1" /></i><i t="grand"><x /></i></rowItems>
                  <colFields count="1"><field x="{{columnFieldIndex}}" /></colFields>
                  <colItems count="3"><i><x /></i><i><x v="1" /></i><i t="grand"><x /></i></colItems>
                  <dataFields count="1"><dataField name="Total Sales" fld="2" baseField="0" baseItem="0" /></dataFields>
                </pivotTableDefinition>
                """),
            ("xl/pivotTables/_rels/pivotTable1.xml.rels", RelationshipsXml(
                Relationship("rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition", "../pivotCache/pivotCacheDefinition1.xml"))));
}
