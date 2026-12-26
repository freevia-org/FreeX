using System.Globalization;
using System.Threading;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class ExcelParityModernTextTests
{
    private readonly FormulaEvaluator _eval = new();

    // R60-formula-text-clean-6-1: the *B functions' DBCS 2-byte-per-character width only applies
    // under a DBCS-language culture (ja/zh/ko) -- under any other culture (e.g. en-US) they behave
    // like their non-B counterparts regardless of content. Tests that assert DBCS width must force
    // a DBCS culture for the duration of the assertion.
    private static void UnderDbcsCulture(Action action)
    {
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ja-JP");
            action();
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"abc\",\"\",100)", "")]
    [InlineData("=TEXTAFTER(\"abc\",\"\",100)", "abc")]
    [InlineData("=TEXTBEFORE(\"abc\",\"\",-100)", "abc")]
    [InlineData("=TEXTAFTER(\"abc\",\"\",-100)", "")]
    [InlineData("=TEXTBEFORE(\"abc\",{\"x\",\"\"},4)", "")]
    [InlineData("=TEXTAFTER(\"abc\",{\"x\",\"\"},-4)", "")]
    [InlineData("=TEXTBEFORE(\"abc\",\"\",4,0,0,\"fallback\")", "")]
    public void TextBeforeAfter_EmptyDelimiterRemainsBoundaryForLargeInstance(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"Little Red Riding Hood's red hood\",\"Red\")", "Little ")]
    [InlineData("=TEXTBEFORE(\"Little red Riding Hood's red hood\",\"red\",2)", "Little red Riding Hood's ")]
    [InlineData("=TEXTBEFORE(\"Little red Riding Hood's red hood\",\"red\",-2)", "Little ")]
    [InlineData("=TEXTBEFORE(\"Socrates\",\" \",,,1)", "Socrates")]
    [InlineData("=TEXTBEFORE(\"abc\",\"\",1)", "")]
    [InlineData("=TEXTBEFORE(\"abc\",\"\",-1)", "abc")]
    [InlineData("=TEXTBEFORE(\"x\",\"x\")", "")]
    [InlineData("=TEXTBEFORE(\"\",\"\",-1)", "")]
    [InlineData("=TEXTAFTER(\"Little Red Riding Hood's red hood\",\"Red\")", " Riding Hood's red hood")]
    [InlineData("=TEXTAFTER(\"Little red Riding Hood's red hood\",\"red\",2)", " hood")]
    [InlineData("=TEXTAFTER(\"Little red Riding Hood's red hood\",\"red\",-2)", " Riding Hood's red hood")]
    [InlineData("=TEXTAFTER(\"Marcus Aurelius\",\" \",,,1)", "Aurelius")]
    [InlineData("=TEXTAFTER(\"abc\",\"\",1)", "abc")]
    [InlineData("=TEXTAFTER(\"abc\",\"\",-1)", "")]
    [InlineData("=TEXTAFTER(\"x\",\"x\")", "")]
    [InlineData("=TEXTAFTER(\"\",\"\",1)", "")]
    public void TextBeforeAfter_ReturnDocumentedExcelResults(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void TextBeforeAfter_SupportCaseInsensitiveSearchAndFallback()
    {
        _eval.Evaluate("=TEXTBEFORE(\"alpha-BETA-gamma\",\"beta\",,1)", Sheet())
            .Should().Be(new TextValue("alpha-"));
        _eval.Evaluate("=TEXTAFTER(\"alpha-BETA-gamma\",\"beta\",,1)", Sheet())
            .Should().Be(new TextValue("-gamma"));
        _eval.Evaluate("=TEXTBEFORE(\"alpha\",\"z\",,,,\"missing\")", Sheet())
            .Should().Be(new TextValue("missing"));
        _eval.Evaluate("=TEXTAFTER(\"alpha\",\"z\",,,,\"missing\")", Sheet())
            .Should().Be(new TextValue("missing"));
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"alpha\",\"z\")")]
    [InlineData("=TEXTAFTER(\"alpha\",\"z\")")]
    public void TextBeforeAfter_ReturnNaWhenDelimiterIsMissing(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"\",\"x\",1)")]
    [InlineData("=TEXTAFTER(\"\",\"x\",-1)")]
    [InlineData("=TEXTBEFORE(\"\",\"x\",1,0,1,\"missing\")")]
    [InlineData("=TEXTAFTER(\"\",\"x\",1,0,0,\"missing\")")]
    [InlineData("=TEXTBEFORE(A1,\"x\",1)")]
    [InlineData("=TEXTAFTER(A1,\"x\",1)")]
    public void TextBeforeAfter_ExplicitInstanceOnEmptyTextReturnsValueError(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"\",\"x\")")]
    [InlineData("=TEXTAFTER(\"\",\"x\")")]
    public void TextBeforeAfter_OmittedInstanceOnEmptyTextReturnsNa(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"\",\"x\",,,,\"missing\")")]
    [InlineData("=TEXTAFTER(\"\",\"x\",,,,\"missing\")")]
    public void TextBeforeAfter_OmittedInstanceOnEmptyTextUsesFallback(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue("missing"));
    }

    [Theory]
    [InlineData("=TEXTBEFORE(1/0,NA())")]
    [InlineData("=TEXTAFTER(1/0,NA())")]
    public void TextBeforeAfter_DirectTextArgumentErrorTakesPrecedenceOverDelimiterErrors(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"alpha\",\"a\",0)")]
    [InlineData("=TEXTAFTER(\"alpha\",\"a\",0)")]
    [InlineData("=TEXTBEFORE(\"alpha\",\"a\",6)")]
    [InlineData("=TEXTAFTER(\"alpha\",\"a\",6)")]
    [InlineData("=TEXTBEFORE(\"alpha\",\"a\",,2)")]
    [InlineData("=TEXTAFTER(\"alpha\",\"a\",,,2)")]
    public void TextBeforeAfter_ReturnValueForExcelArgumentDomainErrors(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=TEXTBEFORE(\"😀\",\"x\",2)")]
    [InlineData("=TEXTAFTER(\"😀\",\"x\",-2)")]
    public void TextBeforeAfter_InstanceNumBeyondOccurrenceCountReturnsNA(string formula)
    {
        // 😀 is 2 UTF-16 code units; instanceNum 2 does not exceed textLength (2),
        // so the bound-check passes. The delimiter "x" has 0 occurrences, so the
        // 2nd occurrence doesn't exist → #N/A (not #VALUE!).
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void TextBeforeAfter_SpillOverTextRanges()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("a-b")),
            (2, 1, new TextValue("c-d")));

        AssertColumn(_eval.Evaluate("=TEXTBEFORE(A1:A2,\"-\")", sheet), new TextValue("a"), new TextValue("c"));
        AssertColumn(_eval.Evaluate("=TEXTAFTER(A1:A2,\"-\")", sheet), new TextValue("b"), new TextValue("d"));
    }

    [Theory]
    [InlineData("=LENB(\"A\u754cB\")", 4)]
    [InlineData("=FINDB(\"\u754c\",\"A\u754cB\")", 2)]
    [InlineData("=SEARCHB(\"?B\",\"A\u754cB\")", 2)]
    public void ByteTextFunctions_CountDbcsCharactersAsTwoBytes(string formula, double expected)
    {
        UnderDbcsCulture(() =>
            _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected)));
    }

    [Theory]
    [InlineData("=SEARCH(\"~*\",\"a*b\")", 2)]
    [InlineData("=SEARCH(\"~~\",\"a~b\")", 2)]
    [InlineData("=SEARCHB(\"~*\",\"A*\u754c\")", 2)]
    [InlineData("=SEARCHB(\"~~\",\"A~\u754c\")", 2)]
    public void SearchFunctions_TildeEscapesWildcardCharacters(string formula, double expected)
    {
        UnderDbcsCulture(() =>
            _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected)));
    }

    [Theory]
    [InlineData("=LEFTB(\"A\u754cB\",3)", "A\u754c")]
    [InlineData("=RIGHTB(\"A\u754cB\",3)", "\u754cB")]
    [InlineData("=MIDB(\"A\u754cB\",2,2)", "\u754c")]
    [InlineData("=REPLACEB(\"A\u754cB\",2,2,\"X\")", "AXB")]
    public void ByteTextFunctions_SliceAndReplaceByDbcsByteOffsets(string formula, string expected)
    {
        UnderDbcsCulture(() =>
            _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected)));
    }

    [Fact]
    public void ByteTextFunctions_SpillOverTextRanges()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("A\u754c")),
            (2, 1, new TextValue("BC")));

        UnderDbcsCulture(() =>
        {
            AssertColumn(_eval.Evaluate("=LENB(A1:A2)", sheet), new NumberValue(3), new NumberValue(2));
            AssertColumn(_eval.Evaluate("=LEFTB(A1:A2,2)", sheet), new TextValue("A"), new TextValue("BC"));
        });
    }

    // R60-formula-text-clean-6-1 (new coverage): under a non-DBCS culture (e.g. en-US), the *B
    // functions must behave exactly like their non-B counterparts even for CJK content -- the bug
    // this finding fixes was content-driven double-counting regardless of culture.
    [Fact]
    public void ByteTextFunctions_UnderNonDbcsCulture_BehaveLikeNonByteCounterparts()
    {
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

            _eval.Evaluate("=LENB(\"A\u754cB\")", Sheet()).Should().Be(new NumberValue(3));
            _eval.Evaluate("=LEFTB(\"A\u754cB\",2)", Sheet()).Should().Be(new TextValue("A\u754c"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData("=CODE(\"\u0100\")")]
    [InlineData("=CODE(\"\u754c\")")]
    public void Code_ReturnsAnsiReplacementCodeForUnmappableUnicodeCharacters(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(63));
    }

    [Fact]
    public void Textsplit_SplitsColumnsRowsAndPadsRaggedRows()
    {
        var rv = _eval.Evaluate("=TEXTSPLIT(\"1,2;3\",\",\",\";\",FALSE,0,\"x\")", Sheet())
            .Should().BeOfType<RangeValue>().Subject;

        rv.RowCount.Should().Be(2);
        rv.ColCount.Should().Be(2);
        rv.At(1, 1).Should().Be(new TextValue("1"));
        rv.At(1, 2).Should().Be(new TextValue("2"));
        rv.At(2, 1).Should().Be(new TextValue("3"));
        rv.At(2, 2).Should().Be(new TextValue("x"));
    }

    [Fact]
    public void Textsplit_UsesDelimiterArraysAndIgnoreEmpty()
    {
        AssertRow(
            _eval.Evaluate("=TEXTSPLIT(\"Do. Or-do\",{\".\",\"-\"},,TRUE)", Sheet()),
            "Do",
            " Or",
            "do");

        AssertColumn(
            _eval.Evaluate("=TEXTSPLIT(\"Do. Or-do\",,{\".\",\"-\"},TRUE)", Sheet()),
            new TextValue("Do"),
            new TextValue(" Or"),
            new TextValue("do"));
    }

    [Fact]
    public void Textsplit_MatchModeSupportsCaseInsensitiveDelimiters()
    {
        AssertRow(
            _eval.Evaluate("=TEXTSPLIT(\"oneXtwoxtHree\",\"x\",,,,)", Sheet()),
            "oneXtwo",
            "tHree");

        AssertRow(
            _eval.Evaluate("=TEXTSPLIT(\"oneXtwoxtHree\",\"x\",,FALSE,1)", Sheet()),
            "one",
            "two",
            "tHree");
    }

    [Fact]
    public void Textsplit_DefaultPaddingIsNa()
    {
        var rv = _eval.Evaluate("=TEXTSPLIT(\"a,b;c\",\",\",\";\")", Sheet())
            .Should().BeOfType<RangeValue>().Subject;

        rv.At(2, 2).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void Textsplit_ExplicitlyOmittedPaddingDefaultsToNa()
    {
        var rv = _eval.Evaluate("=TEXTSPLIT(\"a,b;c\",\",\",\";\",,,)", Sheet())
            .Should().BeOfType<RangeValue>().Subject;

        rv.At(2, 2).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=TEXTSPLIT(\"abc\",,)")]
    [InlineData("=TEXTSPLIT(\"abc\",\"\")")]
    [InlineData("=TEXTSPLIT(\"abc\",\"a\",,,2)")]
    public void Textsplit_ReturnsValueForExcelArgumentDomainErrors(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=ARABIC(\"LVII\")", 57)]
    [InlineData("=ARABIC(\"mcmxii\")", 1912)]
    [InlineData("=ARABIC(\"mxmvii\")", 1997)]
    [InlineData("=ARABIC(\"  MMXI  \")", 2011)]
    [InlineData("=ARABIC(\"-MMXI\")", -2011)]
    [InlineData("=ARABIC(\"\")", 0)]
    [InlineData("=ARABIC(\"MMMM\")", 4000)]
    public void Arabic_ReturnsExcelArabicNumbers(string formula, double expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=ARABIC(1)")]
    [InlineData("=ARABIC(TRUE)")]
    [InlineData("=ARABIC(\"not roman\")")]
    [InlineData("=ARABIC(\"IXIX\")")]
    [InlineData("=ARABIC(\"-\")")]
    public void Arabic_ReturnsValueForExcelArgumentDomainErrors(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Arabic_ReturnsValueWhenTextArgumentExceedsExcelLengthLimit()
    {
        var text = new string('M', 256);
        _eval.Evaluate($"=ARABIC(\"{text}\")", Sheet()).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Arabic_SpillsOverTextRanges()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("ID")),
            (2, 1, new TextValue("IC")));

        AssertColumn(
            _eval.Evaluate("=ARABIC(A1:A2)", sheet),
            new NumberValue(499),
            new NumberValue(99));
    }

    [Theory]
    [InlineData("=ROMAN(499)", "CDXCIX")]
    [InlineData("=ROMAN(499,0)", "CDXCIX")]
    [InlineData("=ROMAN(499,1)", "LDVLIV")]
    [InlineData("=ROMAN(499,2)", "XDIX")]
    [InlineData("=ROMAN(499,3)", "VDIV")]
    [InlineData("=ROMAN(499,4)", "ID")]
    [InlineData("=ROMAN(1999,0)", "MCMXCIX")]
    [InlineData("=ROMAN(1999,1)", "MLMVLIV")]
    [InlineData("=ROMAN(1999,2)", "MXMIX")]
    [InlineData("=ROMAN(1999,3)", "MVMIV")]
    [InlineData("=ROMAN(1999,4)", "MIM")]
    [InlineData("=ROMAN(0)", "")]
    [InlineData("=ROMAN(12.9)", "XII")]
    [InlineData("=ROMAN(499,TRUE)", "CDXCIX")]
    [InlineData("=ROMAN(499,FALSE)", "ID")]
    public void Roman_ReturnsExcelRomanText(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Theory]
    [InlineData("=ROMAN(-1)")]
    [InlineData("=ROMAN(4000)")]
    [InlineData("=ROMAN(\"text\")")]
    [InlineData("=ROMAN(10,-1)")]
    [InlineData("=ROMAN(10,5)")]
    [InlineData("=ROMAN(10,\"text\")")]
    public void Roman_ReturnsValueForExcelArgumentDomainErrors(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void Roman_SpillsOverNumberRanges()
    {
        var sheet = Sheet(
            (1, 1, new NumberValue(49)),
            (2, 1, new NumberValue(99)));

        AssertColumn(
            _eval.Evaluate("=ROMAN(A1:A2,2)", sheet),
            new TextValue("IL"),
            new TextValue("IC"));
    }

    [Theory]
    [InlineData("=VALUETOTEXT(TRUE,0)", "TRUE")]
    [InlineData("=VALUETOTEXT(1234.01234,0)", "1234.01234")]
    [InlineData("=VALUETOTEXT(\"Hello\",0)", "Hello")]
    [InlineData("=VALUETOTEXT(TRUE,1)", "TRUE")]
    [InlineData("=VALUETOTEXT(1234.01234,1)", "1234.01234")]
    [InlineData("=VALUETOTEXT(\"Hello\",1)", "\"Hello\"")]
    [InlineData("=VALUETOTEXT(\"He said \"\"hi\"\"\",1)", "\"He said \"\"hi\"\"\"")]
    public void ValueToText_ReturnsExcelConciseAndStrictText(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void ValueToText_TreatsSingleCellReferencesAsScalarValues()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("Hello")),
            (2, 1, new BoolValue(true)),
            (3, 1, ErrorValue.Value));

        _eval.Evaluate("=VALUETOTEXT(A1,0)", sheet).Should().Be(new TextValue("Hello"));
        _eval.Evaluate("=VALUETOTEXT(A1,1)", sheet).Should().Be(new TextValue("\"Hello\""));
        _eval.Evaluate("=VALUETOTEXT(A2,1)", sheet).Should().Be(new TextValue("TRUE"));
        _eval.Evaluate("=VALUETOTEXT(A3,1)", sheet).Should().Be(new TextValue("#VALUE!"));
    }

    [Fact]
    public void ValueToText_FormatsErrorsAndArrayValues()
    {
        _eval.Evaluate("=VALUETOTEXT(NA(),0)", Sheet()).Should().Be(new TextValue("#N/A"));
        // VALUETOTEXT works per element over an array (Excel, measured through COM); ARRAYTOTEXT joins.
        var elementwise = _eval.Evaluate("=VALUETOTEXT({TRUE,#VALUE!;1234,\"Seattle\"},0)", Sheet())
            .Should().BeOfType<RangeValue>().Subject;
        elementwise.At(1, 1).Should().Be(new TextValue("TRUE"));
        elementwise.At(1, 2).Should().Be(new TextValue("#VALUE!"));
        elementwise.At(2, 2).Should().Be(new TextValue("Seattle"));
        _eval.Evaluate("=ARRAYTOTEXT({TRUE,#VALUE!;1234,\"Seattle\"},0)", Sheet())
            .Should().Be(new TextValue("TRUE, #VALUE!, 1234, Seattle"));
        _eval.Evaluate("=ARRAYTOTEXT({TRUE,#VALUE!;1234,\"Seattle\"},1)", Sheet())
            .Should().Be(new TextValue("{TRUE,#VALUE!;1234,\"Seattle\"}"));
        _eval.Evaluate("=ARRAYTOTEXT(NA())", Sheet()).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void ArrayToText_ReturnsExcelConciseAndStrictArrayText()
    {
        var sheet = Sheet(
            (1, 1, new BoolValue(true)),
            (1, 2, ErrorValue.Value),
            (2, 1, new NumberValue(1234.01234)),
            (2, 2, new TextValue("Seattle")),
            (3, 1, new TextValue("Hello")),
            (3, 2, new NumberValue(1123)));

        _eval.Evaluate("=ARRAYTOTEXT(A1:B3,0)", sheet)
            .Should().Be(new TextValue("TRUE, #VALUE!, 1234.01234, Seattle, Hello, 1123"));
        _eval.Evaluate("=ARRAYTOTEXT(A1:B3,1)", sheet)
            .Should().Be(new TextValue("{TRUE,#VALUE!;1234.01234,\"Seattle\";\"Hello\",1123}"));
    }

    [Theory]
    [InlineData("=VALUETOTEXT(\"x\",2)")]
    [InlineData("=ARRAYTOTEXT({1,2},2)")]
    public void ValueTextFunctions_ReturnValueForUnsupportedFormat(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=REGEXTEST(\"abc-123\",\"[0-9]+\")", true)]
    [InlineData("=REGEXTEST(\"abc\",\"[0-9]+\")", false)]
    [InlineData("=REGEXTEST(\"Alpha\",\"alpha\")", false)]
    [InlineData("=REGEXTEST(\"Alpha\",\"alpha\",1)", true)]
    public void RegexTest_ReturnsExcelBooleanMatchResults(string formula, bool expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new BoolValue(expected));
    }

    [Fact]
    public void RegexTest_SpillsOverTextRanges()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("A-100")),
            (2, 1, new TextValue("pending")));

        AssertColumn(
            _eval.Evaluate("=REGEXTEST(A1:A2,\"[0-9]+\")", sheet),
            new BoolValue(true),
            new BoolValue(false));
    }

    [Theory]
    [InlineData("=REGEXEXTRACT(\"Order ID: SO-12345\",\"[A-Z]{2}-[0-9]+\")", "SO-12345")]
    [InlineData("=REGEXEXTRACT(\"Alpha\",\"alpha\",0,1)", "Alpha")]
    public void RegexExtract_ReturnsFirstMatch(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void RegexExtract_ReturnsAllMatchesAsRow()
    {
        // return_mode 1 spills horizontally in Excel (measured through COM).
        var result = _eval.Evaluate("=REGEXEXTRACT(\"A1 B22 C333\",\"[0-9]+\",1)", Sheet())
            .Should().BeOfType<RangeValue>().Subject;
        result.RowCount.Should().Be(1);
        result.ColCount.Should().Be(3);
        result.At(1, 1).Should().Be(new TextValue("1"));
        result.At(1, 2).Should().Be(new TextValue("22"));
        result.At(1, 3).Should().Be(new TextValue("333"));
    }

    [Fact]
    public void RegexExtract_ReturnsCaptureGroupsAsRow()
    {
        var result = _eval.Evaluate("=REGEXEXTRACT(\"Ada Lovelace\",\"(\\w+)\\s+(\\w+)\",2)", Sheet())
            .Should().BeOfType<RangeValue>().Subject;

        result.RowCount.Should().Be(1);
        result.ColCount.Should().Be(2);
        result.At(1, 1).Should().Be(new TextValue("Ada"));
        result.At(1, 2).Should().Be(new TextValue("Lovelace"));
    }

    [Fact]
    public void RegexExtract_ReturnsNaWhenNoMatchOrNoCaptureGroup()
    {
        _eval.Evaluate("=REGEXEXTRACT(\"abc\",\"[0-9]+\")", Sheet()).Should().Be(ErrorValue.NA);
        // A pattern without capture groups under return_mode 2 is #VALUE! in Excel (not #N/A).
        _eval.Evaluate("=REGEXEXTRACT(\"abc\",\"[a-z]+\",2)", Sheet()).Should().Be(ErrorValue.Value);
    }

    [Theory]
    [InlineData("=REGEXREPLACE(\"abc-123-def\",\"[0-9]+\",\"###\")", "abc-###-def")]
    [InlineData("=REGEXREPLACE(\"one two three\",\"\\w+\",\"X\",2)", "one X three")]
    [InlineData("=REGEXREPLACE(\"one two three\",\"\\w+\",\"X\",-1)", "one two X")]
    [InlineData("=REGEXREPLACE(\"one two three\",\"\\w+\",\"X\",-2)", "one X three")]
    [InlineData("=REGEXREPLACE(\"one two three\",\"\\w+\",\"X\",-4)", "one two three")]
    [InlineData("=REGEXREPLACE(\"John Smith\",\"(\\w+)\\s+(\\w+)\",\"$2, $1\")", "Smith, John")]
    [InlineData("=REGEXREPLACE(\"Alpha\",\"alpha\",\"beta\",0,1)", "beta")]
    [InlineData("=REGEXREPLACE(\"abc\",\"[0-9]+\",\"#\",1)", "abc")]
    public void RegexReplace_ReturnsExcelReplacementText(string formula, string expected)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void RegexReplace_NegativeOccurrenceSpillsOverTextRanges()
    {
        var sheet = Sheet(
            (1, 1, new TextValue("A-100-B-200")),
            (2, 1, new TextValue("C-300-D-400")));

        AssertColumn(
            _eval.Evaluate("=REGEXREPLACE(A1:A2,\"[0-9]+\",\"#\",-1)", sheet),
            new TextValue("A-100-B-#"),
            new TextValue("C-300-D-#"));
    }

    [Theory]
    [InlineData("=REGEXTEST(\"abc\",\"[\")")]
    [InlineData("=REGEXEXTRACT(\"abc\",\"[\",0)")]
    [InlineData("=REGEXREPLACE(\"abc\",\"[\",\"x\")")]
    [InlineData("=REGEXTEST(\"abc\",\"abc\",2)")]
    [InlineData("=REGEXEXTRACT(\"abc\",\"abc\",3)")]
    public void RegexFunctions_ReturnValueForInvalidPatternOrMode(string formula)
    {
        _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    [Fact]
    public void RegexFunctions_ReturnValueWhenMatchTimesOut()
    {
        var hostileText = new string('a', 10_000) + "!";
        var formulas = new[]
        {
            $"=REGEXTEST(\"{hostileText}\",\"^(a+)+$\")",
            $"=REGEXEXTRACT(\"{hostileText}\",\"^(a+)+$\")",
            $"=REGEXREPLACE(\"{hostileText}\",\"^(a+)+$\",\"x\")"
        };

        foreach (var formula in formulas)
            _eval.Evaluate(formula, Sheet()).Should().Be(ErrorValue.Value);
    }

    private static Sheet Sheet(params (int Row, int Col, ScalarValue Value)[] cells)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        foreach (var (row, col, value) in cells)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row, (uint)col), value);
        return sheet;
    }

    private static void AssertRow(ScalarValue value, params string[] expected)
    {
        var range = value.Should().BeOfType<RangeValue>().Subject;
        range.RowCount.Should().Be(1);
        range.ColCount.Should().Be(expected.Length);
        for (int col = 0; col < expected.Length; col++)
            range.At(1, col + 1).Should().Be(new TextValue(expected[col]));
    }

    private static void AssertColumn(ScalarValue value, params ScalarValue[] expected)
    {
        var range = value.Should().BeOfType<RangeValue>().Subject;
        range.RowCount.Should().Be(expected.Length);
        range.ColCount.Should().Be(1);
        for (int row = 0; row < expected.Length; row++)
            range.At(row + 1, 1).Should().Be(expected[row]);
    }
}
