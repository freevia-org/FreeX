using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using Free.Shared.Ribbon.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MergedBorderNeighborParityTests
{
    [Fact]
    public async Task MergeUsesExteriorNeighborsInsteadOfInteriorCells()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var workbook = window.Session.Workbook;
                CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
                void Style(uint row, uint col, CellStyle style)
                {
                    var address = Address(row, col);
                    sheet.SetCell(address, new BlankValue());
                    sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(style);
                }

                var thin = new CellBorder(BorderStyle.Thin, CellColor.Black);
                var thick = new CellBorder(BorderStyle.Thick, CellColor.Black);
                Style(3, 2, new CellStyle { BorderTop = thick });
                Style(2, 3, new CellStyle { BorderLeft = thick });
                Style(5, 2, new CellStyle { BorderTop = thin });
                Style(2, 5, new CellStyle { BorderLeft = thin });
                Style(1, 2, new CellStyle { BorderBottom = thin });
                Style(2, 1, new CellStyle { BorderRight = thin });

                var method = typeof(MainWindow).GetMethod("ResolveCellBorderNeighborEdges",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var edges = method.Invoke(window, [Address(2, 2), new GridRange(Address(2, 2), Address(4, 4))])!;
                foreach (var name in new[] { "Above", "Below", "Left", "Right" })
                    Assert.Equal(thin, (CellBorder)edges.GetType().GetProperty(name)!.GetValue(edges)!);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
