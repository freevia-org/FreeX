using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionInfoOriginEvaluationContextTests
{
    [Fact]
    public void InfoOrigin_RecalculationUsesInitiatingWindowViewportAndReferenceStyle()
    {
        using var root = new WorkbookSessionFactory().CreateNew(240, 320);
        var sibling = root.CreateSiblingView(240, 320);
        using (sibling)
        {
            var sheet = root.ActiveSheet;
            var formulaAddress = new CellAddress(sheet.Id, 9, 4);
            var useR1C1 = false;
            root.SetUseR1C1ReferenceStyleProvider(() => useR1C1);
            sibling.SetUseR1C1ReferenceStyleProvider(() => useR1C1);

            root.SetViewportOrigin(9, 4).Should().BeTrue();
            root.SelectCell(formulaAddress);
            root.CommitCellText("=INFO(\"origin\")").Success.Should().BeTrue();
            sheet.GetCell(formulaAddress)!.Value.Should().Be(new TextValue("$A:$D$9"));

            // Excel leaves this non-volatile formula's cached result alone when a different window
            // merely scrolls; the new window's context is applied when that view recalculates.
            sibling.SetViewportOrigin(12, 5).Should().BeTrue();
            useR1C1 = true;
            sheet.GetCell(formulaAddress)!.Value.Should().Be(new TextValue("$A:$D$9"));

            sibling.RecalculateWorkbook();
            sheet.GetCell(formulaAddress)!.Value.Should().Be(new TextValue("$A:R12C5"));

            useR1C1 = false;
            root.RecalculateWorkbook();
            sheet.GetCell(formulaAddress)!.Value.Should().Be(new TextValue("$A:$D$9"));
        }
    }
}
