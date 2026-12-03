using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Paste Special "All" + arithmetic operation, measured against real Excel via COM: the source's
/// hyperlink and conditional format replace the destination's (a source without them removes the
/// destination's), for every pasted cell -- even one whose value the arithmetic leaves alone (text).
/// </summary>
public sealed class ExcelParityPasteOperationCompanionsTests
{
    private static (Workbook Wb, Sheet Sheet, CellAddress Source, ICommandContext Ctx) Fixture(bool sourceHasCompanions = true)
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(source, Cell.FromValue(new NumberValue(5)));
        if (sourceHasCompanions)
        {
            sheet.Hyperlinks[source] = "https://example.com/a";
            sheet.ConditionalFormats.Add(new ConditionalFormat
            {
                AppliesTo = new GridRange(source, source),
                RuleType = CfRuleType.Formula,
                FormulaText = "A1=3",
                FormatIfTrue = new CellStyle { FillColor = new CellColor(0, 255, 0) },
            });
        }

        return (wb, sheet, source, new TestCommandContext(wb));
    }

    private static IWorkbookCommand Paste(Workbook wb, Sheet sheet, CellAddress source, GridRange destination, PasteSpecialContentKind kind = PasteSpecialContentKind.Default) =>
        PasteCommandFactory.CreateInternalPasteCommand(
            wb,
            sheet.Id,
            new GridRange(source, source),
            [(source, sheet.GetCell(source)!.Clone())],
            destination,
            PasteCellsMode.All,
            new PasteSpecialOptions(Operation: PasteSpecialOperation.Add, ContentKind: kind));

    private static GridRange One(Sheet s, uint row) => new(new CellAddress(s.Id, row, 2), new CellAddress(s.Id, row, 2));

    [Fact]
    public void AllPlusAdd_CarriesHyperlinkAndConditionalFormat_AndCombinesValue()
    {
        var (wb, sheet, source, ctx) = Fixture();
        var dest = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(dest, Cell.FromValue(new NumberValue(10)));

        Paste(wb, sheet, source, One(sheet, 1)).Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(dest).Should().Be(new NumberValue(15));
        sheet.Hyperlinks[dest].Should().Be("https://example.com/a");
        sheet.ConditionalFormats.Should().Contain(rule => rule.AppliesTo.Start.Equals(dest) && rule.FormulaText == "B1=3");
    }

    [Fact]
    public void AllPlusAdd_ReplacesDestinationHyperlink_AndSourceWithoutCompanionsRemovesThem()
    {
        var (wb, sheet, source, ctx) = Fixture(sourceHasCompanions: false);
        var dest = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(dest, Cell.FromValue(new NumberValue(10)));
        sheet.Hyperlinks[dest] = "https://example.com/old";
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(dest, dest),
            RuleType = CfRuleType.Formula,
            FormulaText = "B1=77",
            FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 255, 0) },
        });

        var command = Paste(wb, sheet, source, One(sheet, 1));
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.Hyperlinks.Should().NotContainKey(dest);
        sheet.ConditionalFormats.Should().BeEmpty();

        command.Revert(ctx);
        sheet.Hyperlinks[dest].Should().Be("https://example.com/old");
        sheet.ConditionalFormats.Should().ContainSingle();
        sheet.GetValue(dest).Should().Be(new NumberValue(10));
    }

    [Fact]
    public void AllPlusAdd_TextDestination_KeepsValueButStillGetsHyperlinkAndFormat()
    {
        var (wb, sheet, source, ctx) = Fixture();
        sheet.GetCell(source)!.StyleId = wb.RegisterStyle(new CellStyle { Bold = true });
        var dest = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(dest, Cell.FromValue(new TextValue("txt")));

        Paste(wb, sheet, source, One(sheet, 1)).Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(dest).Should().Be(new TextValue("txt"));
        sheet.Hyperlinks[dest].Should().Be("https://example.com/a");
        wb.GetStyle(sheet.GetCell(dest)!.StyleId).Bold.Should().BeTrue();
        sheet.ConditionalFormats.Should().Contain(rule => rule.AppliesTo.Start.Equals(dest));
    }

    [Fact]
    public void AllPlusAdd_TiledDestination_CarriesHyperlinkAndConditionalFormatToEveryCell()
    {
        var (wb, sheet, source, ctx) = Fixture();
        var top = new CellAddress(sheet.Id, 1, 2);
        var bottom = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(top, Cell.FromValue(new NumberValue(10)));
        sheet.SetCell(bottom, Cell.FromValue(new NumberValue(20)));

        Paste(wb, sheet, source, new GridRange(top, bottom)).Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(top).Should().Be(new NumberValue(15));
        sheet.GetValue(bottom).Should().Be(new NumberValue(25));
        sheet.Hyperlinks[top].Should().Be("https://example.com/a");
        sheet.Hyperlinks[bottom].Should().Be("https://example.com/a");
        sheet.ConditionalFormats.Should().Contain(rule => rule.AppliesTo.Contains(top) || rule.AllRanges.Any(r => r.Contains(top)));
    }

    [Fact]
    public void ValuesPlusAdd_DoesNotCarryHyperlinkOrConditionalFormat()
    {
        var (wb, sheet, source, ctx) = Fixture();
        var dest = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(dest, Cell.FromValue(new NumberValue(10)));

        PasteCommandFactory.CreateInternalPasteCommand(
                wb, sheet.Id, new GridRange(source, source), [(source, sheet.GetCell(source)!.Clone())], dest,
                PasteCellsMode.Values, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add))
            .Apply(ctx).Success.Should().BeTrue();

        sheet.Hyperlinks.Should().NotContainKey(dest);
        sheet.ConditionalFormats.Should().NotContain(rule => rule.AppliesTo.Start.Equals(dest));
    }
}
