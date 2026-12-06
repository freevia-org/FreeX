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
    public const int ShrFmla = 0x01AB;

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
    public const int ExternSheet = 0x016A;
    public const int BookProtection = 0x0216;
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
    public const int Drawing = 0x0226;
    public const int LegacyDrawing = 0x0227;
    public const int LegacyDrawingHf = 0x0228;
    public const int BkHim = 0x0232;
    public const int BeginCsViews = 0x008B;
    public const int EndCsViews = 0x008C;
    public const int BeginCsView = 0x008D;
    public const int EndCsView = 0x008E;
    public const int CsProp = 0x028B;
    public const int CsPageSetup = 0x028C;
    public const int CsProtection = 0x029D;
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
