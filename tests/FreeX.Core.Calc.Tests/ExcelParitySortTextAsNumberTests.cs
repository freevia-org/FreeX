using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// "Sort anything that looks like a number, as a number" measured against real Excel
/// (Range.Sort with DataOption1 = xlSortTextAsNumbers) on a 21-row mixed column.
/// </summary>
public sealed class ExcelParitySortTextAsNumberTests
{
    // r1..r21 in source order; the key column holds these values, column B holds "r{n}".
    private static readonly ScalarValue[] Source =
    [
        new NumberValue(10), new TextValue("9"), new TextValue("100"), new NumberValue(5), new TextValue("abc"),
        new TextValue("  7 "), new TextValue("1e2"), new TextValue("$5"), new TextValue("1,000"), new TextValue("-3"),
        new TextValue("0x10"), new TextValue("1/2/2020"), new TextValue(".5"), new TextValue("12abc"), new TextValue("TRUE"),
        new BoolValue(true), new TextValue("+4"), new TextValue("(5)"), new TextValue("5%"), new TextValue("Abc"),
        new TextValue("007"),
    ];

    private static string Sort(bool ascending, bool textAsNumber)
    {
        var (_, sheet, ctx) = TestWorkbookFixture.CreateContext();
        for (var i = 0; i < Source.Length; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 1), Cell.FromValue(Source[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 2), Cell.FromValue(new TextValue($"r{i + 1}")));
        }

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, (uint)Source.Length, 2));
        new SortCommand(sheet.Id, range, [new SortKey(0, ascending)], new SortOptions { TextAsNumber = textAsNumber })
            .Apply(ctx).Success.Should().BeTrue();
        return string.Join(",", Enumerable.Range(1, Source.Length).Select(r => ((TextValue)sheet.GetValue((uint)r, 2)).Value));
    }

    [Fact]
    public void TextAsNumber_Ascending_MatchesExcel() =>
        Sort(ascending: true, textAsNumber: true).Should().Be(
            "r18,r10,r19,r13,r17,r4,r8,r6,r21,r2,r1,r3,r7,r9,r12,r11,r14,r5,r20,r15,r16");

    [Fact]
    public void TextAsNumber_Descending_MatchesExcel() =>
        Sort(ascending: false, textAsNumber: true).Should().Be(
            "r16,r15,r5,r20,r14,r11,r12,r9,r3,r7,r1,r2,r6,r21,r4,r8,r17,r13,r19,r10,r18");

    [Fact]
    public void DefaultSort_KeepsTextSeparateFromNumbers() =>
        Sort(ascending: true, textAsNumber: false).Should().Be(
            "r4,r1,r6,r8,r18,r13,r17,r21,r11,r9,r12,r3,r14,r7,r10,r19,r2,r5,r20,r15,r16");
}
