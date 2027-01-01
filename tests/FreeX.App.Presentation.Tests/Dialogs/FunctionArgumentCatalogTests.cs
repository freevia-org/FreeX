using FluentAssertions;
using FreeX.App.Presentation.Dialogs;

namespace FreeX.App.Presentation.Tests.Dialogs;

public sealed class FunctionArgumentCatalogTests
{
    [Fact]
    public void GetArgumentSpecs_Sum_HasRequiredAndOptional()
    {
        var args = FunctionArgumentCatalog.GetArgumentSpecs("SUM");

        args.Should().HaveCount(2);
        args[0].Should().BeEquivalentTo(new { Name = "Number1", Optional = false });
        args[1].Optional.Should().BeTrue();
    }

    [Fact]
    public void GetArgumentSpecs_IsCaseInsensitive()
    {
        FunctionArgumentCatalog.GetArgumentSpecs("sum")
            .Should().BeEquivalentTo(FunctionArgumentCatalog.GetArgumentSpecs("SUM"));
    }

    [Fact]
    public void GetArgumentSpecs_If_HasTwoRequiredOneOptional()
    {
        var args = FunctionArgumentCatalog.GetArgumentSpecs("IF");

        args.Should().HaveCount(3);
        args.Take(2).Should().OnlyContain(spec => !spec.Optional);
        args[2].Optional.Should().BeTrue();
        FunctionArgumentCatalog.RequiredArgumentCount("IF").Should().Be(2);
    }

    [Fact]
    public void GetArgumentSpecs_Vlookup_RangeLookupOptional()
    {
        var args = FunctionArgumentCatalog.GetArgumentSpecs("VLOOKUP");

        args.Should().HaveCount(4);
        args[^1].Name.Should().Be("Range_lookup");
        args[^1].Optional.Should().BeTrue();
        FunctionArgumentCatalog.RequiredArgumentCount("VLOOKUP").Should().Be(3);
    }

    [Fact]
    public void GetArgumentSpecs_NoArgFunction_IsEmpty()
    {
        FunctionArgumentCatalog.GetArgumentSpecs("TODAY").Should().BeEmpty();
        FunctionArgumentCatalog.RequiredArgumentCount("TODAY").Should().Be(0);
        FunctionArgumentCatalog.HasArgumentSpecs("TODAY").Should().BeTrue();
    }

    [Theory]
    [InlineData("ROUNDUP", 2, "Number", "Num_digits")]
    [InlineData("ROUNDDOWN", 2, "Number", "Num_digits")]
    [InlineData("SUMPRODUCT", 1, "Array1", "Array2")]
    [InlineData("SUBTOTAL", 2, "Function_num", "Ref2")]
    [InlineData("AGGREGATE", 3, "Function_num", "Ref2")]
    [InlineData("SUMIFS", 3, "Sum_range", "Criteria2")]
    [InlineData("AVERAGEIFS", 3, "Average_range", "Criteria2")]
    [InlineData("COUNTIFS", 2, "Criteria_range1", "Criteria2")]
    [InlineData("MAXIFS", 3, "Max_range", "Criteria2")]
    [InlineData("MINIFS", 3, "Min_range", "Criteria2")]
    [InlineData("SEQUENCE", 1, "Rows", "Step")]
    [InlineData("SORT", 1, "Array", "By_col")]
    [InlineData("UNIQUE", 1, "Array", "Exactly_once")]
    [InlineData("TEXTSPLIT", 2, "Text", "Pad_with")]
    [InlineData("TEXTBEFORE", 2, "Text", "If_not_found")]
    [InlineData("TEXTAFTER", 2, "Text", "If_not_found")]
    [InlineData("TOCOL", 1, "Array", "Scan_by_column")]
    [InlineData("TOROW", 1, "Array", "Scan_by_column")]
    [InlineData("WRAPROWS", 2, "Vector", "Pad_with")]
    [InlineData("WRAPCOLS", 2, "Vector", "Pad_with")]
    public void CommonFunctions_ExposeTheirOrderedArguments(string name, int required, string first, string last)
    {
        var specs = FunctionArgumentCatalog.GetArgumentSpecs(name);
        FunctionArgumentCatalog.HasArgumentSpecs(name).Should().BeTrue();
        FunctionArgumentCatalog.RequiredArgumentCount(name).Should().Be(required);
        specs[0].Name.Should().Be(first);
        specs[^1].Name.Should().Be(last);
        specs.Should().OnlyContain(spec => !string.IsNullOrWhiteSpace(spec.Description));
    }

    [Theory]
    [InlineData("SUM", 2, "Number3", 1)]
    [InlineData("SUBTOTAL", 3, "Ref3", 1)]
    [InlineData("SUMIFS", 5, "Criteria_range3", 2)]
    [InlineData("COUNTIFS", 4, "Criteria_range3", 2)]
    [InlineData("IFS", 4, "Logical_test3", 2)]
    public void RepeatableArguments_ReturnTheNextGroup(string name, int count, string first, int size)
    {
        var group = FunctionArgumentCatalog.GetNextArgumentGroup(name, count);
        group.Should().HaveCount(size);
        group[0].Name.Should().Be(first);
        group.Should().OnlyContain(spec => spec.Optional);
    }

    [Fact]
    public void RepeatableArguments_StopAtExcelLimitOrForFixedFunctions()
    {
        FunctionArgumentCatalog.GetNextArgumentGroup("SUM", 255).Should().BeEmpty();
        FunctionArgumentCatalog.GetNextArgumentGroup("SUMIFS", 255).Should().BeEmpty();
        FunctionArgumentCatalog.GetNextArgumentGroup("SUMIFS", 4).Should().BeEmpty();
        FunctionArgumentCatalog.GetNextArgumentGroup("IF", 3).Should().BeEmpty();
    }

    [Fact]
    public void GetArgumentSpecs_UnknownFunction_FallsBackToGenericArgument()
    {
        FunctionArgumentCatalog.HasArgumentSpecs("ZZZNOTAFUNC").Should().BeFalse();

        var args = FunctionArgumentCatalog.GetArgumentSpecs("ZZZNOTAFUNC");

        args.Should().HaveCount(1);
        args[0].Optional.Should().BeFalse();
    }

    [Fact]
    public void EveryCatalogedFunction_HasNonEmptyArgumentDescriptions()
    {
        foreach (var name in new[] { "SUM", "IF", "XLOOKUP", "FILTER", "DATE", "SUBSTITUTE" })
        {
            FunctionArgumentCatalog.GetArgumentSpecs(name)
                .Should().OnlyContain(spec => !string.IsNullOrWhiteSpace(spec.Description), $"{name} args need help text");
        }
    }

    // ----- Preview builder -----

    [Fact]
    public void BuildFormula_TwoArguments_RendersCallWithoutEqualsPrefix()
    {
        FunctionArgumentCatalog.BuildFormula("SUM", ["A1", "A2"]).Should().Be("SUM(A1, A2)");
    }

    [Fact]
    public void BuildFormula_TrimsTrailingBlankArguments()
    {
        FunctionArgumentCatalog.BuildFormula("IF", ["A1>0", "1", "   "]).Should().Be("IF(A1>0, 1)");
    }

    [Fact]
    public void BuildPreview_TwoArguments_RendersCommaSeparated()
    {
        FunctionArgumentCatalog.BuildPreview("SUM", ["A1", "A2"]).Should().Be("=SUM(A1, A2)");
    }

    [Fact]
    public void BuildPreview_NormalizesFunctionNameToUpper()
    {
        FunctionArgumentCatalog.BuildPreview("sum", ["A1"]).Should().Be("=SUM(A1)");
    }

    [Fact]
    public void BuildPreview_TrimsTrailingBlankArguments()
    {
        FunctionArgumentCatalog.BuildPreview("IF", ["A1>0", "1", "   "]).Should().Be("=IF(A1>0, 1)");
    }

    [Fact]
    public void BuildPreview_PreservesInteriorBlankSlots()
    {
        FunctionArgumentCatalog.BuildPreview("VLOOKUP", ["A1", "", "2"]).Should().Be("=VLOOKUP(A1, , 2)");
    }

    [Fact]
    public void BuildPreview_NoArguments_RendersEmptyParens()
    {
        FunctionArgumentCatalog.BuildPreview("TODAY", []).Should().Be("=TODAY()");
    }

    [Fact]
    public void BuildPreview_AllBlankArguments_RendersEmptyParens()
    {
        FunctionArgumentCatalog.BuildPreview("SUM", ["", "  "]).Should().Be("=SUM()");
    }

    [Fact]
    public void BuildPreview_TrimsIndividualArgumentWhitespace()
    {
        FunctionArgumentCatalog.BuildPreview("SUM", ["  A1  ", " A2 "]).Should().Be("=SUM(A1, A2)");
    }
}
