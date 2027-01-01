namespace FreeX.Core.IO.Xlsb;

/// <summary>BIFF12 record type numbers ([MS-XLSB] 2.3). "Begin" records pair with the next number as "End".</summary>
internal static class XlsbRecordType
{
    // Cells
    public const int RowHdr = 0x0000;
    public const int CellBlank = 0x0001;
    public const int CellRk = 0x0002;
    public const int CellError = 0x0003;
    public const int CellBool = 0x0004;
    public const int CellReal = 0x0005;
    public const int CellSt = 0x0006;
    public const int CellIsst = 0x0007;
    public const int FmlaString = 0x0008;
    public const int FmlaNum = 0x0009;
    public const int FmlaBool = 0x000A;
    public const int FmlaError = 0x000B;
    public const int CellRString = 0x003E;
    public const int ArrFmla = 0x01AA;
    public const int CellMeta = 0x0031;
    public const int ValueMeta = 0x0032;
    public const int ShrFmla = 0x01AB;
    public const int Table = 0x01AC; // BrtTable: a what-if data table, before its first result cell

    // Shared strings
    public const int SstItem = 0x0013;
    public const int BeginSst = 0x009F;
    public const int EndSst = 0x00A0;

    // Styles
    public const int Font = 0x002B;
    public const int Fmt = 0x002C;
    public const int Fill = 0x002D;
    public const int Border = 0x002E;
    public const int Xf = 0x002F;
    public const int Style = 0x0030;
    public const int BeginStyleSheet = 0x0116;
    public const int EndStyleSheet = 0x0117;
    public const int BeginColorPalette = 0x01D9;
    public const int EndColorPalette = 0x01DA;
    public const int IndexedColor = 0x01DB;
    public const int BeginDxfs = 0x01F9;
    public const int EndDxfs = 0x01FA;
    public const int Dxf = 0x01FB;
    public const int BeginTableStyles = 0x01FC;
    public const int EndTableStyles = 0x01FD;
    public const int BeginTableStyle = 0x01FE;
    public const int EndTableStyle = 0x01FF;
    public const int TableStyleElement = 0x0200;
    public const int BeginIndexedColors = 0x0235;
    public const int EndIndexedColors = 0x0236;
    public const int BeginMruColors = 0x0239;
    public const int EndMruColors = 0x023A;
    public const int MruColor = 0x023C;
    public const int BeginFills = 0x025B;
    public const int EndFills = 0x025C;
    public const int BeginFonts = 0x0263;
    public const int EndFonts = 0x0264;
    public const int BeginBorders = 0x0265;
    public const int EndBorders = 0x0266;
    public const int BeginFmts = 0x0267;
    public const int EndFmts = 0x0268;
    public const int BeginCellXfs = 0x0269;
    public const int EndCellXfs = 0x026A;
    public const int BeginStyles = 0x026B;
    public const int EndStyles = 0x026C;
    public const int BeginCellStyleXfs = 0x0272;
    public const int EndCellStyleXfs = 0x0273;

    // Workbook
    public const int Name = 0x0027;
    public const int FileVersion = 0x0080;
    public const int BeginBook = 0x0083;
    public const int EndBook = 0x0084;
    public const int BeginBookViews = 0x0087;
    public const int EndBookViews = 0x0088;
    public const int BeginBundleShs = 0x008F;
    public const int EndBundleShs = 0x0090;
    public const int WbProp = 0x0099;
    public const int BundleSh = 0x009C;
    public const int CalcProp = 0x009D;
    public const int BookView = 0x009E;
    public const int BeginSupBooks = 0x0161;
    public const int EndSupBooks = 0x0162;
    public const int SupSelf = 0x0165;
    public const int SupBookSrc = 0x0163;
    public const int ExternSheet = 0x016A;
    public const int BookProtection = 0x0216;
    public const int BookProtectionIso = 0x02A5;
    public const int FileSharing = 0x0224;

    // Worksheet
    public const int BeginSheet = 0x0081;
    public const int EndSheet = 0x0082;
    public const int BeginSheetData = 0x0091;
    public const int EndSheetData = 0x0092;
    public const int WsProp = 0x0093;
    public const int WsDim = 0x0094;
    public const int BeginWsViews = 0x0085;
    public const int EndWsViews = 0x0086;
    public const int BeginWsView = 0x0089;
    public const int EndWsView = 0x008A;
    public const int Pane = 0x0097;
    public const int Sel = 0x0098;
    public const int ColInfo = 0x003C;
    public const int BeginMergeCells = 0x00B1;
    public const int EndMergeCells = 0x00B2;
    public const int MergeCell = 0x00B0;
    public const int BeginColInfos = 0x0186;
    public const int EndColInfos = 0x0187;
    public const int BeginRwBrk = 0x0188;
    public const int EndRwBrk = 0x0189;
    public const int BeginColBrk = 0x018A;
    public const int EndColBrk = 0x018B;
    public const int Brk = 0x018C;
    public const int Margins = 0x01DC;
    public const int PrintOptions = 0x01DD;
    public const int PageSetup = 0x01DE;
    public const int BeginHeaderFooter = 0x01DF;
    public const int EndHeaderFooter = 0x01E0;
    public const int WsFmtInfo = 0x01E5;
    public const int HLink = 0x01EE;
    public const int SheetProtection = 0x0217;
    public const int SheetProtectionIso = 0x02A6;
    public const int RangeProtection = 0x0218;
    public const int RangeProtectionIso = 0x02A8;
    public const int Drawing = 0x0226;
    public const int LegacyDrawing = 0x0227;
    public const int LegacyDrawingHf = 0x0228;
    public const int BkHim = 0x0232;
    public const int BeginCsViews = 0x008B;
    public const int EndCsViews = 0x008C;
    public const int BeginCsView = 0x008D;
    public const int EndCsView = 0x008E;
    public const int CsProp = 0x028B;

    // PivotCache definition and records ([MS-XLSB] 2.1.7.38/39); numbers as Excel writes them.
    public const int PCDIMissing = 0x0014;
    public const int PCDINumber = 0x0015;
    public const int PCDIBoolean = 0x0016;
    public const int PCDIError = 0x0017;
    public const int PCDIString = 0x0018;
    public const int PCDIDatetime = 0x0019;
    public const int PCDIAMissing = 0x001B;
    public const int PCDIANumber = 0x001C;
    public const int PCDIABoolean = 0x001D;
    public const int PCDIAError = 0x001E;
    public const int PCDIAString = 0x001F;
    public const int PCDIADatetime = 0x0020;
    public const int PCRRecord = 0x0021;
    public const int PCRRecordDt = 0x0022;
    public const int BeginPivotCacheDef = 0x00B3;
    public const int EndPivotCacheDef = 0x00B4;
    public const int BeginPCDFields = 0x00B5;
    public const int EndPCDFields = 0x00B6;
    public const int BeginPCDField = 0x00B7;
    public const int EndPCDField = 0x00B8;
    public const int BeginPCDSource = 0x00B9;
    public const int EndPCDSource = 0x00BA;
    public const int BeginPCDSheetSource = 0x00BB;
    public const int EndPCDSheetSource = 0x00BC;
    public const int BeginPCDFAtbl = 0x00BD;
    public const int EndPCDFAtbl = 0x00BE;
    public const int BeginPCDIRun = 0x00BF;
    public const int BeginPivotCacheRecords = 0x00C1;
    public const int EndPivotCacheRecords = 0x00C2;
    public const int BeginPCDFieldGroup = 0x00DB;
    public const int BeginPivotCacheIds = 0x0180;
    public const int EndPivotCacheIds = 0x0181;
    public const int BeginPivotCacheId = 0x0182;
    public const int EndPivotCacheId = 0x0183;

    // PivotTable part ([MS-XLSB] 2.1.7.40).
    public const int BeginSXView = 0x0118;
    public const int EndSXVI = 0x0119;
    public const int BeginSXVI = 0x011A;
    public const int BeginSXVIs = 0x011B;
    public const int EndSXVIs = 0x011C;
    public const int BeginSXVD = 0x011D;
    public const int EndSXVD = 0x011E;
    public const int BeginSXVDs = 0x011F;
    public const int EndSXVDs = 0x0120;
    public const int BeginSXPI = 0x0121;
    public const int EndSXPI = 0x0122;
    public const int BeginSXPIs = 0x0123;
    public const int EndSXPIs = 0x0124;
    public const int BeginSXDI = 0x0125;
    public const int EndSXDI = 0x0126;
    public const int BeginSXDIs = 0x0127;
    public const int EndSXDIs = 0x0128;
    public const int BeginSXLI = 0x0129;
    public const int EndSXLI = 0x012A;
    public const int BeginSXLIRws = 0x012B;
    public const int EndSXLIRws = 0x012C;
    public const int BeginSXLICols = 0x012D;
    public const int EndSXLICols = 0x012E;
    public const int BeginISXVDRws = 0x0135;
    public const int EndISXVDRws = 0x0136;
    public const int BeginISXVDCols = 0x0137;
    public const int EndISXVDCols = 0x0138;
    public const int EndSXLocation = 0x0139;
    public const int BeginSXLocation = 0x013A;
    public const int EndSXView = 0x013B;
    public const int BeginISXVIs = 0x0184;
    public const int BeginAutoSortScope = 0x01CB;
    public const int FrtBegin = 0x0023;
    public const int FrtEnd = 0x0024;
    public const int SXDI14 = 0x0414;
    public const int SXVD14 = 0x0425;
    public const int BeginPtFilters = 0x0257;
    public const int EndPtFilters = 0x0258;
    public const int BeginPtFilter = 0x0259;
    public const int EndPtFilter = 0x025A;
    public const int EndISXVIs = 0x0185;
    public const int CsPageSetup = 0x028C;
    public const int CsProtection = 0x029D;
    public const int CsProtectionIso = 0x02A7;
    public const int BeginListParts = 0x0294;

    // Table part ([MS-XLSB] 2.1.7.51); numbers as Excel writes them
    public const int BeginList = 0x0157;
    public const int EndList = 0x0158;
    public const int BeginListCols = 0x0159;
    public const int EndListCols = 0x015A;
    public const int BeginListCol = 0x015B;
    public const int EndListCol = 0x015C;
    public const int ListCCFmla = 0x015F;
    public const int ListTrFmla = 0x0160;
    public const int TableStyleClient = 0x0201;
    public const int ListPart = 0x0295;
    public const int EndListParts = 0x0296;

    // Autofilter
    public const int BeginAFilter = 0x00A1;
    public const int EndAFilter = 0x00A2;
    public const int BeginFilterColumn = 0x00A3;
    public const int EndFilterColumn = 0x00A4;
    public const int BeginFilters = 0x00A5;
    public const int EndFilters = 0x00A6;
    public const int Filter = 0x00A7;
    public const int BeginCustomFilters = 0x00AC;
    public const int EndCustomFilters = 0x00AD;
    public const int CustomFilter = 0x00AE;

    // Conditional formatting and data validation
    public const int BeginConditionalFormatting = 0x01CD;
    public const int EndConditionalFormatting = 0x01CE;
    public const int BeginCFRule = 0x01CF;
    public const int EndCFRule = 0x01D0;
    public const int BeginIconSet = 0x01D1;
    public const int EndIconSet = 0x01D2;
    public const int BeginDatabar = 0x01D3;
    public const int EndDatabar = 0x01D4;
    public const int BeginColorScale = 0x01D5;
    public const int EndColorScale = 0x01D6;
    public const int CFVO = 0x01D7;
    public const int Color = 0x0234;
    public const int BeginDVals = 0x023D;
    public const int EndDVals = 0x023E;
    public const int DVal = 0x0040;

    // Comments
    public const int BeginComments = 0x0274;
    public const int EndComments = 0x0275;
    public const int BeginCommentAuthors = 0x0276;
    public const int EndCommentAuthors = 0x0277;
    public const int CommentAuthor = 0x0278;
    public const int BeginCommentList = 0x0279;
    public const int EndCommentList = 0x027A;
    public const int BeginComment = 0x027B;
    public const int EndComment = 0x027C;
    public const int CommentText = 0x027D;
}
