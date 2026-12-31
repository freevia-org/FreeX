using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Controls;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using ModelTable = FreeW.Core.Model.Table;

namespace FreeW.App.Host.Tests;

public sealed class ImportedConditionalBorderRenderingTests
{
    [StaFact]
    public void ImportedRowBorders_RenderWithDirectOverrideAndNil()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["Rows"] = new DocumentStyle
        {
            Id = "Rows", Name = "Rows", Type = StyleType.Table,
            PreservedTableStyleXml = """
                <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:tblStylePr w:type="firstRow"><w:tcPr><w:tcBorders><w:top w:val="double" w:sz="8" w:color="AA0000"/><w:bottom w:val="single" w:sz="8" w:color="AA0000"/></w:tcBorders></w:tcPr></w:tblStylePr>
                  <w:tblStylePr w:type="lastRow"><w:tcPr><w:tcBorders><w:bottom w:val="dashed" w:sz="8" w:color="00AA00"/></w:tcBorders></w:tcPr></w:tblStylePr>
                </w:style>
                """
        };
        var table = ModelTable.Create(3, 1);
        table.TableStyleId = "Rows";
        table.Formatting = table.Formatting with { HeaderRow = true, LastRow = true, Borders = false };
        table.Rows[0].Cells[0].Borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Thick, "#0000AA", 1), NoBottom = true
        };
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadModel(document);
        var rows = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single().RowGroups[0].Rows;

        static TableCellBorderVisualPlan? Plan(System.Windows.Documents.TableCell cell) => cell.Blocks.OfType<BlockUIContainer>()
            .Select(block => block.Child).OfType<Grid>()
            .SelectMany(grid => grid.Children.OfType<TableCellBorderChrome>())
            .Select(chrome => JsonSerializer.Deserialize<TableCellBorderVisualPlan>(chrome.PlanToken)).FirstOrDefault();

        var first = Plan(rows[0].Cells[0]);
        Assert.NotNull(first);
        Assert.Equal(BorderLineStyle.Thick, first!.Edge(TableCellBorderVisualEdge.Top).Style);
        Assert.Equal("#0000AA", first.Edge(TableCellBorderVisualEdge.Top).ColorHex);
        Assert.False(first.Edge(TableCellBorderVisualEdge.Bottom).IsVisible);
        Assert.Null(Plan(rows[1].Cells[0]));
        var last = Plan(rows[2].Cells[0]);
        Assert.NotNull(last);
        Assert.Equal(BorderLineStyle.Dashed, last!.Edge(TableCellBorderVisualEdge.Bottom).Style);
        Assert.Equal("#00AA00", last.Edge(TableCellBorderVisualEdge.Bottom).ColorHex);
        Assert.True(table.Rows[0].Cells[0].Borders!.NoBottom);
    }
}
