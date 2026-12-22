using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>Modern approximate lookup compares values across type classes.</summary>
public sealed class R47b_XmatchFastPathTypeClassTests
{
    private readonly FormulaEvaluator _eval = new();

    private static Sheet MakeSheet(params (int row, int col, ScalarValue val)[] cells)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        foreach (var (r, c, v) in cells)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r, (uint)c), v);
        return sheet;
    }

    [Fact]
    public void Xmatch_FastPath_Approximate_TextCandidateCanQualifyAsNextLarger()
    {
        // Excel 16.0 returns row 3 ("Apple") as the next larger value after 15.
        var sheet = MakeSheet(
            (1, 1, new NumberValue(5)),
            (2, 1, new TextValue("Banana")),
            (3, 1, new TextValue("Apple")));

        _eval.Evaluate("=XMATCH(15,A1:A3,1)", sheet).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void Xmatch_FastPath_Approximate_QualifyingNumericCandidate_StillMatches()
    {
        // Sibling no-regression guard: with a genuine qualifying numeric candidate (20 >= 15)
        // present alongside a text value, the numeric candidate is the closest larger value.
        var sheet = MakeSheet(
            (1, 1, new NumberValue(5)),
            (2, 1, new NumberValue(20)),
            (3, 1, new TextValue("Banana")));

        _eval.Evaluate("=XMATCH(15,A1:A3,1)", sheet).Should().Be(new NumberValue(2));
    }
}
