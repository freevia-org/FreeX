using System.Windows.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowRibbonKeyTipTests
{
    // Excel's Table Design key tips, read from Excel through UI Automation: Alt, J T, then
    // R toggles Banded Rows and T the Total Row.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableDesign_JtThenR_TogglesBandedRowsLikeExcel(bool altJHeldAsChord)
    {
        RunSta(() =>
        {
            StructuredTableModel? table = null;
            using var harness = MainWindowHarness.Create(workbook =>
            {
                var sheet = workbook.Sheets[0];
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Pear"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(3));
                table = new StructuredTableModel
                {
                    Id = 1,
                    Name = "Table1",
                    DisplayName = "Table1",
                    Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
                    ShowRowStripes = true,
                };
                sheet.StructuredTables.Add(table);
            });
            harness.SetActiveCell(2, 2);
            harness.RefreshViewport();
            harness.ContextualTabIsVisible("TableDesignTab").Should().BeTrue();

            if (altJHeldAsChord)
            {
                // Alt+J pressed together, then T: the J must start the two-letter tab key tip.
                harness.HandleDirectTopLevelKeyTip(Key.J).Should().BeTrue();
            }
            else
            {
                harness.EnterKeyTipScope("TopLevel");
                harness.OverlayBadgeTexts.Should().Contain("JT");
                harness.HandleKeyTip(Key.J);
            }

            harness.HandleKeyTip(Key.T);
            harness.SelectedRibbonTabHeader.Should().Be("Table Design");
            harness.KeyTipScope.Should().Be("Commands");
            harness.VisibleCommandKeyTips("R").Should().ContainSingle("Banded Rows");
            harness.HandleKeyTip(Key.R);

            harness.Workbook.Sheets[0].StructuredTables.Single().ShowRowStripes.Should().BeFalse();
        });
    }
}
