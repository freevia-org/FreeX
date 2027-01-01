using System.Collections;
using System.Reflection;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ImportedConditionalBorderRenderingTests
{
    [Fact]
    public async Task ImportedRowBorders_RenderWithDirectOverrideAndNil()
    {
        await HeadlessUiThread.Run(() =>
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
            var table = Table.Create(3, 1);
            table.TableStyleId = "Rows";
            table.Formatting = table.Formatting with { HeaderRow = true, LastRow = true, Borders = false };
            table.Rows[0].Cells[0].Borders = new CellBorders
            {
                Top = new CellBorderEdge(BorderLineStyle.Thick, "#0000AA", 1), NoBottom = true
            };
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 4000));
            view.Arrange(new Rect(0, 0, 800, 4000));

            var surfaces = (IEnumerable)typeof(DocumentView).GetField("_rects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            var plans = surfaces.Cast<object>().Select(surface => (TableCellBorderVisualPlan?)surface.GetType()
                .GetProperty("CellBorderPlan")!.GetValue(surface)).ToArray();
            Assert.Equal(3, plans.Length);
            Assert.NotNull(plans[0]);
            Assert.Equal(BorderLineStyle.Thick, plans[0]!.Edge(TableCellBorderVisualEdge.Top).Style);
            Assert.Equal("#0000AA", plans[0]!.Edge(TableCellBorderVisualEdge.Top).ColorHex);
            Assert.False(plans[0]!.Edge(TableCellBorderVisualEdge.Bottom).IsVisible);
            Assert.Null(plans[1]);
            Assert.NotNull(plans[2]);
            Assert.Equal(BorderLineStyle.Dashed, plans[2]!.Edge(TableCellBorderVisualEdge.Bottom).Style);
            Assert.Equal("#00AA00", plans[2]!.Edge(TableCellBorderVisualEdge.Bottom).ColorHex);
            Assert.True(table.Rows[0].Cells[0].Borders!.NoBottom);
        });
    }
}
