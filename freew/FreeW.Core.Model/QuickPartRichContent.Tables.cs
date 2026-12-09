using System.Xml;
using System.Xml.Linq;

namespace FreeW.Core.Model;

public sealed partial class QuickPartRichContent
{
    private static QuickPartParagraphData CopyParagraph(QuickPartParagraphData p) => p with
    { Runs = Array.AsReadOnly(p.Runs.Select(r => r with { }).ToArray()), Formatting = CopyParagraphFormat(p.Formatting),
        SelectedMark = p.SelectedMark is { } mark ? mark with { } : null };
    private static QuickPartBlockData CopyBlock(QuickPartBlockData block) => block with
    {
        Paragraph = block.Paragraph is { } p ? CopyParagraph(p) : null,
        Table = block.Table is { } table ? table with
        {
            ColumnWidthsPt = Array.AsReadOnly(table.ColumnWidthsPt.ToArray()),
            Rows = Array.AsReadOnly(table.Rows.Select(row => row with
            { Cells = Array.AsReadOnly(row.Cells.Select(cell => cell with
                { Paragraphs = Array.AsReadOnly(cell.Paragraphs.Select(CopyParagraph).ToArray()) }).ToArray()) }).ToArray())
        } : null
    };
    internal static IEnumerable<QuickPartParagraphData> BlockParagraphs(IEnumerable<QuickPartBlockData> blocks) =>
        blocks.SelectMany(block => block.Paragraph is { } paragraph ? new[] { paragraph }
            : block.Table!.Rows.SelectMany(row => row.Cells.SelectMany(cell => cell.Paragraphs)));

    internal static Table MaterializeTable(QuickPartTableData value)
    {
        var table = new Table { Formatting = value.Formatting, TableStyleId = value.TableStyleId, Borders = value.Borders,
            PreferredWidthPt = value.PreferredWidthPt, PreferredWidthPercent = value.PreferredWidthPercent,
            Alignment = value.Alignment, IndentFromLeftPt = value.IndentFromLeftPt, RightToLeft = value.RightToLeft,
            DefaultCellMargins = value.DefaultCellMargins, CellSpacingPt = value.CellSpacingPt, AutoFit = value.AutoFit };
        table.ColumnWidthsPt.AddRange(value.ColumnWidthsPt);
        foreach (var rowData in value.Rows)
        {
            var row = new TableRow { HeightPt = rowData.HeightPt, HeightRule = rowData.HeightRule,
                AllowBreakAcrossPages = rowData.AllowBreakAcrossPages, IsRepeatingHeader = rowData.IsRepeatingHeader };
            foreach (var cellData in rowData.Cells)
            {
                var cell = new TableCell { PreferredWidth = cellData.PreferredWidth, VerticalAlignment = cellData.VerticalAlignment,
                    Margins = cellData.Margins, Borders = cellData.Borders, ShadingColorHex = cellData.ShadingColorHex,
                    TextDirection = cellData.TextDirection, WrapText = cellData.WrapText, FitText = cellData.FitText };
                cell.Paragraphs.AddRange(cellData.Paragraphs.Select(MaterializeParagraph)); row.Cells.Add(cell);
            }
            table.Rows.Add(row);
        }
        return table;
    }

    private static void ValidateBlocks(IReadOnlyList<QuickPartBlockData> blocks, List<QuickPartRichIssue> issues)
    {
        void Invalid(string code) => issues.Add(new(QuickPartRichIssueKind.InvalidData, code));
        static bool Number(double? value) => value is null || double.IsFinite(value.Value);
        static bool Margins(TableCellMargins? value) => value is null
            || new[] { value.TopPt, value.LeftPt, value.BottomPt, value.RightPt }.All(n => double.IsFinite(n) && n >= 0);
        static bool Edge(TableBorderEdge? e) => e is null || Enum.IsDefined(e.Style)
            && e.ColorToken is not null && double.IsFinite(e.WidthPt) && e.WidthPt >= 0;
        static bool CellEdge(CellBorderEdge? e) => e is null || Enum.IsDefined(e.Style)
            && e.ColorHex is not null && double.IsFinite(e.WidthPt) && e.WidthPt >= 0;
        if (!blocks.Any(block => block?.Kind == QuickPartBlockKind.Table)) Invalid("MissingTableBlock");
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            if (block is null || !Enum.IsDefined(block.Kind)
                || block.Kind == QuickPartBlockKind.Paragraph && (block.Paragraph is null || block.Table is not null)
                || block.Kind == QuickPartBlockKind.Table && (block.Table is null || block.Paragraph is not null))
            { Invalid("BlockDiscriminator"); continue; }
            if (block.Paragraph is { } p)
            { if (index < blocks.Count - 1 && p.SelectedMark is null) Invalid("UnownedInternalParagraphBreak"); continue; }
            var table = block.Table!;
            if (table.Rows is null || table.Rows.Count == 0 || table.ColumnWidthsPt is null || table.Formatting is null
                || table.Rows.Any(row => row is null || row.Cells is null || row.Cells.Count == 0))
            { Invalid("TableShape"); continue; }
            var columns = table.Rows[0].Cells.Count;
            if (table.Rows.Any(row => row.Cells.Count != columns)
                || table.ColumnWidthsPt.Count != 0 && table.ColumnWidthsPt.Count != columns
                || table.ColumnWidthsPt.Any(n => !double.IsFinite(n) || n <= 0)
                || !Number(table.PreferredWidthPt) || table.PreferredWidthPt < 0
                || !Number(table.PreferredWidthPercent) || table.PreferredWidthPercent < 0
                || !Number(table.IndentFromLeftPt) || !Number(table.CellSpacingPt) || table.CellSpacingPt < 0
                || !Enum.IsDefined(table.Alignment) || !Enum.IsDefined(table.AutoFit) || !Margins(table.DefaultCellMargins)
                || table.Borders is { } borders && !new[] { borders.Top, borders.Left, borders.Bottom,
                    borders.Right, borders.InsideHorizontal, borders.InsideVertical }.All(Edge)) Invalid("TableProperties");
            foreach (var row in table.Rows)
            {
                if (!Number(row.HeightPt) || row.HeightPt < 0 || !Enum.IsDefined(row.HeightRule)) Invalid("TableRow");
                foreach (var cell in row.Cells)
                {
                    if (cell is null || cell.Paragraphs is null || cell.Paragraphs.Count == 0
                        || cell.Paragraphs.Any(p => p is null || p.SelectedMark is null)
                        || !Enum.IsDefined(cell.VerticalAlignment) || !Enum.IsDefined(cell.TextDirection) || !Margins(cell.Margins)
                        || cell.PreferredWidth is { } width && (!Enum.IsDefined(width.Kind) || !double.IsFinite(width.Value) || width.Value < 0)
                        || cell.Borders is { } b && !new[] { b.Top, b.Left, b.Bottom, b.Right }.All(CellEdge)) Invalid("TableCell");
                }
            }
        }
    }

    private static void ValidateTableStyle(DocumentStyle style, List<QuickPartRichIssue> issues)
    {
        try
        {
            var xml = ParseXml(style.PreservedTableStyleXml)!;
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            if (style.Type != StyleType.Table || xml.Name != w + "style"
                || (string?)xml.Attribute(w + "type") != "table" || (string?)xml.Attribute(w + "styleId") != style.Id)
                issues.Add(new(QuickPartRichIssueKind.InvalidData, "TableStyleXml"));
            foreach (var (name, expected) in new[] { ("basedOn", style.BasedOnStyleId), ("next", style.NextStyleId), ("link", style.LinkedStyleId) })
                if ((string?)xml.Element(w + name)?.Attribute(w + "val") != expected)
                    issues.Add(new(QuickPartRichIssueKind.InvalidData, "TableStyleReference"));
            if (xml.Descendants().Any(e => e.Name == w + "numPr" || e.Name == w + "sectPr"))
                issues.Add(new(QuickPartRichIssueKind.MissingResource, "TableStyleNumberingOrSection"));
            if (xml.DescendantsAndSelf().Attributes().Any(a => a.Name.NamespaceName is
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships" or "http://purl.oclc.org/ooxml/officeDocument/relationships"))
                issues.Add(new(QuickPartRichIssueKind.MissingResource, "TableStyleRelationship"));
        }
        catch (XmlException) { issues.Add(new(QuickPartRichIssueKind.InvalidData, "TableStyleXml")); }
    }
}
