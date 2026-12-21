using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AdvancedFilterRecalculationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ApplyAdvancedFilter_UpdatesVisibilityDependentFormulasOnlyForInPlace(bool copy) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("AdvancedFilterRecalc");
                window.Session.SelectSheet(sheet.Id);
                void Set(uint row, uint col, ScalarValue value) =>
                    sheet.SetCell(new CellAddress(sheet.Id, row, col), value);

                Set(1, 1, new TextValue("Region"));
                Set(1, 2, new TextValue("Amount"));
                Set(2, 1, new TextValue("North"));
                Set(2, 2, new NumberValue(10));
                Set(3, 1, new TextValue("South"));
                Set(3, 2, new NumberValue(20));
                Set(1, 4, new TextValue("Region"));
                Set(2, 4, new TextValue("North"));
                var total = new CellAddress(sheet.Id, 4, 2);
                sheet.SetFormula(total, "SUBTOTAL(109,B2:B3)");
                window.Session.RecalculateWorkbook();
                sheet.GetValue(total).Should().Be(new NumberValue(30));

                var result = AdvancedFilterPlanner.CreatePlan(
                    sheet.Id, "A1:B3", "D1:D2", copy ? "F1" : null,
                    copy ? AdvancedFilterOutputMode.CopyToAnotherLocation : AdvancedFilterOutputMode.FilterInPlace,
                    uniqueRecordsOnly: false);
                result.Success.Should().BeTrue();
                typeof(MainWindow).GetMethod("ApplyAdvancedFilterPlan", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [result.Plan!]);

                if (copy)
                {
                    sheet.FilterHiddenRows.Should().BeEmpty();
                    sheet.GetValue(new CellAddress(sheet.Id, 1, 6)).Should().Be(new TextValue("Region"));
                    sheet.GetValue(new CellAddress(sheet.Id, 2, 6)).Should().Be(new TextValue("North"));
                    sheet.GetValue(new CellAddress(sheet.Id, 2, 7)).Should().Be(new NumberValue(10));
                    sheet.GetValue(total).Should().Be(new NumberValue(30));
                }
                else
                {
                    sheet.FilterHiddenRows.Should().BeEquivalentTo([3u]);
                    sheet.GetValue(total).Should().Be(new NumberValue(10));
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
}
