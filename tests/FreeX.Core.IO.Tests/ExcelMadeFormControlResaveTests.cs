using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A sheet with a form control, as Excel 365 saves it (a check box; drop-downs and spinners are
/// stored the same way), must still open in Excel after FreeX edits and re-saves it. Excel refused
/// the whole file, even with Open and Repair, because the copied controls block named a prefix
/// (mc:Choice Requires="x14") the rebuilt worksheet no longer declared, and because the controls
/// block landed after tableParts, out of schema order.
/// </summary>
public sealed class ExcelMadeFormControlResaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    // Parts of a workbook Excel saved with one check box (theme and document properties left out).
    private static readonly Dictionary<string, string> Parts = new()
    {
        ["[Content_Types].xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="vml" ContentType="application/vnd.openxmlformats-officedocument.vmlDrawing"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/><Override PartName="/xl/ctrlProps/ctrlProp1.xml" ContentType="application/vnd.ms-excel.controlproperties+xml"/></Types>
""",
        ["_rels/.rels"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
""",
        ["xl/workbook.xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x15 xr xr6 xr10 xr2" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision" xmlns:xr6="http://schemas.microsoft.com/office/spreadsheetml/2016/revision6" xmlns:xr10="http://schemas.microsoft.com/office/spreadsheetml/2016/revision10" xmlns:xr2="http://schemas.microsoft.com/office/spreadsheetml/2015/revision2"><fileVersion appName="xl" lastEdited="7" lowestEdited="7" rupBuild="30729"/><workbookPr defaultThemeVersion="202300"/><xr:revisionPtr revIDLastSave="0" documentId="8_{2F3CB5DD-7EEA-4004-87DB-EBF5B430BB50}" xr6:coauthVersionLast="47" xr6:coauthVersionMax="47" xr10:uidLastSave="{00000000-0000-0000-0000-000000000000}"/><bookViews><workbookView xWindow="-110" yWindow="-110" windowWidth="25820" windowHeight="15500" xr2:uid="{B0116303-3AEF-4401-9722-744CCDA8C2F8}"/></bookViews><sheets><sheet name="Controls" sheetId="1" r:id="rId1"/></sheets><calcPr calcId="191029"/><extLst><ext uri="{140A7094-0E35-4892-8432-C4D2E57EDEB5}" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main"><x15:workbookPr chartTrackingRefBase="1"/></ext><ext uri="{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}" xmlns:xcalcf="http://schemas.microsoft.com/office/spreadsheetml/2018/calcfeatures"><xcalcf:calcFeatures><xcalcf:feature name="microsoft.com:RD"/><xcalcf:feature name="microsoft.com:Single"/><xcalcf:feature name="microsoft.com:FV"/><xcalcf:feature name="microsoft.com:CNMTM"/><xcalcf:feature name="microsoft.com:LET_WF"/><xcalcf:feature name="microsoft.com:LAMBDA_WF"/><xcalcf:feature name="microsoft.com:ARRAYTEXT_WF"/></xcalcf:calcFeatures></ext><ext uri="{D14903EA-33C4-47F7-8F05-3474C54BE107}" xmlns:xlwcv="http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion"><xlwcv:version setVersion="2"/></ext></extLst></workbook>
""",
        ["xl/_rels/workbook.xml.rels"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>
""",
        ["xl/worksheets/sheet1.xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x14ac xr xr2 xr3" xmlns:x14ac="http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision" xmlns:xr2="http://schemas.microsoft.com/office/spreadsheetml/2015/revision2" xmlns:xr3="http://schemas.microsoft.com/office/spreadsheetml/2016/revision3" xr:uid="{7ABE75E3-2F9D-4F31-A71F-DBEAE2E9E795}"><dimension ref="D1"/><sheetViews><sheetView tabSelected="1" workbookViewId="0"/></sheetViews><sheetFormatPr defaultRowHeight="14.5" x14ac:dyDescent="0.35"/><sheetData><row r="1" spans="4:4" x14ac:dyDescent="0.35"><c r="D1" t="b"><v>1</v></c></row></sheetData><pageMargins left="0.7" right="0.7" top="0.75" bottom="0.75" header="0.3" footer="0.3"/><drawing r:id="rId1"/><legacyDrawing r:id="rId2"/><mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"><mc:Choice Requires="x14"><controls><mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"><mc:Choice Requires="x14"><control shapeId="1025" r:id="rId3" name="Check Box 1"><controlPr defaultSize="0" autoFill="0" autoLine="0" autoPict="0"><anchor moveWithCells="1"><from><xdr:col>0</xdr:col><xdr:colOff>127000</xdr:colOff><xdr:row>0</xdr:row><xdr:rowOff>127000</xdr:rowOff></from><to><xdr:col>2</xdr:col><xdr:colOff>177800</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>171450</xdr:rowOff></to></anchor></controlPr></control></mc:Choice></mc:AlternateContent></controls></mc:Choice></mc:AlternateContent></worksheet>
""",
        ["xl/styles.xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="x14ac x16r2 xr" xmlns:x14ac="http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac" xmlns:x16r2="http://schemas.microsoft.com/office/spreadsheetml/2015/02/main" xmlns:xr="http://schemas.microsoft.com/office/spreadsheetml/2014/revision"><fonts count="2" x14ac:knownFonts="1"><font><sz val="11"/><color theme="1"/><name val="Aptos Narrow"/><family val="2"/><scheme val="minor"/></font><font><sz val="8"/><name val="Segoe UI"/><family val="2"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles><dxfs count="0"/><tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/><extLst><ext uri="{EB79DEF2-80B8-43e5-95BD-54CBDDF9020C}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main"><x14:slicerStyles defaultSlicerStyle="SlicerStyleLight1"/></ext><ext uri="{9260A510-F301-46a8-8635-F512D64BE5F5}" xmlns:x15="http://schemas.microsoft.com/office/spreadsheetml/2010/11/main"><x15:timelineStyles defaultTimelineStyle="TimeSlicerStyleLight1"/></ext></extLst></styleSheet>
""",
        ["xl/drawings/drawing1.xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"><mc:Choice xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main" Requires="a14"><xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>0</xdr:col><xdr:colOff>127000</xdr:colOff><xdr:row>0</xdr:row><xdr:rowOff>127000</xdr:rowOff></xdr:from><xdr:to><xdr:col>2</xdr:col><xdr:colOff>177800</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>171450</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="1025" name="Check Box 1" hidden="1"><a:extLst><a:ext uri="{63B3BB69-23CF-44E3-9099-C40C66FF867C}"><a14:compatExt spid="_x0000_s1025"/></a:ext><a:ext uri="{FF2B5EF4-FFF2-40B4-BE49-F238E27FC236}"><a16:creationId xmlns:a16="http://schemas.microsoft.com/office/drawing/2014/main" id="{7BEE9334-0C1D-82E1-CECE-B4B0CC1C0E73}"/></a:ext></a:extLst></xdr:cNvPr><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr bwMode="auto"><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/><a:ln><a:noFill/></a:ln><a:effectLst/><a:extLst><a:ext uri="{909E8E84-426E-40DD-AFC4-6F175D3DCCD1}"><a14:hiddenFill><a:solidFill><a:srgbClr val="000000" mc:Ignorable="a14" a14:legacySpreadsheetColorIndex="64"/></a:solidFill></a14:hiddenFill></a:ext><a:ext uri="{91240B29-F687-4F45-9708-019B960494DF}"><a14:hiddenLine w="1"><a:solidFill><a:srgbClr val="FFFFFF" mc:Ignorable="a14" a14:legacySpreadsheetColorIndex="65"/></a:solidFill><a:miter lim="800000"/><a:headEnd/><a:tailEnd type="none" w="med" len="med"/></a14:hiddenLine></a:ext><a:ext uri="{AF507438-7753-43E0-B8FC-AC1667EBCBE1}"><a14:hiddenEffects><a:effectLst><a:outerShdw dist="35921" dir="2700000" algn="ctr" rotWithShape="0"><a:srgbClr val="808080"/></a:outerShdw></a:effectLst></a14:hiddenEffects></a:ext></a:extLst></xdr:spPr><xdr:txBody><a:bodyPr vertOverflow="clip" wrap="square" lIns="36576" tIns="32004" rIns="0" bIns="32004" anchor="ctr" upright="1"/><a:lstStyle/><a:p><a:pPr algn="l" rtl="0"><a:defRPr sz="1000"/></a:pPr><a:r><a:rPr lang="en-US" sz="800" b="0" i="0" u="none" strike="noStrike" baseline="0"><a:solidFill><a:srgbClr val="000000"/></a:solidFill><a:latin typeface="Segoe UI"/><a:cs typeface="Segoe UI"/></a:rPr><a:t>Enabled</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></mc:Choice><mc:Fallback/></mc:AlternateContent></xdr:wsDr>
""",
        ["xl/drawings/vmlDrawing1.vml"] = """
<xml xmlns:v="urn:schemas-microsoft-com:vml"

 xmlns:o="urn:schemas-microsoft-com:office:office"

 xmlns:x="urn:schemas-microsoft-com:office:excel">

 <o:shapelayout v:ext="edit">

  <o:idmap v:ext="edit" data="1"/>

 </o:shapelayout><v:shapetype id="_x0000_t201" coordsize="21600,21600" o:spt="201"

  path="m,l,21600r21600,l21600,xe">

  <v:stroke joinstyle="miter"/>

  <v:path shadowok="f" o:extrusionok="f" strokeok="f" fillok="f" o:connecttype="rect"/>

  <o:lock v:ext="edit" shapetype="t"/>

 </v:shapetype><v:shape id="_x0000_s1025" type="#_x0000_t201" style='position:absolute;

  margin-left:10pt;margin-top:10pt;width:100pt;height:18pt;z-index:1;

  mso-wrap-style:tight' filled="f" fillcolor="windowText [64]" stroked="f"

  strokecolor="window [65]" strokeweight="3e-5mm" o:insetmode="auto">

  <v:fill color2="window [65]"/>

  <v:path shadowok="t" strokeok="t" fillok="t"/>

  <o:lock v:ext="edit" rotation="t"/>

  <v:textbox style='mso-direction-alt:auto' o:singleclick="f">

   <div style='text-align:left'><font face="Segoe UI" size="160" color="auto">Enabled</font></div>

  </v:textbox>

  <x:ClientData ObjectType="Checkbox">

   <x:SizeWithCells/>

   <x:Anchor>

    0, 20, 0, 20, 2, 28, 1, 27</x:Anchor>

   <x:AutoFill>False</x:AutoFill>

   <x:AutoLine>False</x:AutoLine>

   <x:TextVAlign>Center</x:TextVAlign>

   <x:Checked>1</x:Checked>

   <x:FmlaLink>Controls!$D$1</x:FmlaLink>

   <x:NoThreeD/>

  </x:ClientData>

 </v:shape></xml>
""",
        ["xl/worksheets/_rels/sheet1.xml.rels"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/ctrlProp" Target="../ctrlProps/ctrlProp1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing" Target="../drawings/vmlDrawing1.vml"/><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>
""",
        ["xl/ctrlProps/ctrlProp1.xml"] = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>

<formControlPr xmlns="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" objectType="CheckBox" checked="Checked" fmlaLink="Controls!$D$1" lockText="1" noThreeD="1"/>
""",
    };

    internal static MemoryStream CreateExcelMadePackage()
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in Parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(xml);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static XElement SaveEditedWorksheet()
    {
        using var source = CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), Cell.FromValue(new TextValue("edited")));

        var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Root!;
    }

    [Fact]
    public void EveryPrefixTheControlsBlockRequires_IsDeclared()
    {
        var worksheet = SaveEditedWorksheet();

        var choices = worksheet.Descendants(Mc + "Choice").ToList();
        choices.Should().NotBeEmpty("the check box must still be saved");
        foreach (var choice in choices)
        {
            foreach (var prefix in choice.Attribute("Requires")!.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                // Excel rejects the package when a Requires prefix has no namespace in scope.
                choice.GetNamespaceOfPrefix(prefix).Should().NotBeNull($"Requires={prefix} needs xmlns:{prefix}");
            }
        }
    }

    [Fact]
    public void ControlsBlock_ComesBeforeTablePartsAndExtLst()
    {
        var worksheet = SaveEditedWorksheet();
        var children = worksheet.Elements().ToList();
        var controls = children.FindIndex(child =>
            child.Name == Mc + "AlternateContent" && child.Descendants(Ns + "controls").Any() ||
            child.Name == Ns + "controls");

        controls.Should().BeGreaterThan(-1);
        children.Skip(controls + 1).Select(child => child.Name.LocalName)
            .Should().OnlyContain(name => name == "webPublishItems" || name == "tableParts" || name == "extLst" || name == "AlternateContent");
        children.Take(controls).Select(child => child.Name.LocalName)
            .Should().NotContain(["webPublishItems", "tableParts", "extLst"]);
    }

    /// <summary>
    /// Checked in Excel: a clear check box is stored with no checked attribute, and Excel refuses
    /// to open a file whose check box says checked="Unchecked". FreeX wrote that for every clear
    /// box on any edit, so an Excel file with a clear check box no longer opened in Excel.
    /// </summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Checked")]
    public void ACheckBox_IsStoredAsExcelStoresIt_AfterAnEdit(bool isChecked, string? stored)
    {
        using var source = CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        var box = sheet.FormControls.Should().ContainSingle().Subject;
        box.IsChecked = isChecked;
        box.Value = isChecked ? 1 : 0;
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), Cell.FromValue(new TextValue("edited")));

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var stream = archive.GetEntry("xl/ctrlProps/ctrlProp1.xml")!.Open())
            ((string?)XDocument.Load(stream).Root!.Attribute("checked")).Should().Be(stored);

        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).FormControls.Single().IsChecked.Should().Be(isChecked);
    }
}
