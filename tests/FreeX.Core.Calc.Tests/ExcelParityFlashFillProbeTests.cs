using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Calc.Tests;

/// <summary>Flash Fill (Range.FlashFill) outputs measured against real Excel via COM.</summary>
public sealed class ExcelParityFlashFillProbeTests
{
    // Measured-but-not-pinned (FreeX differs from Excel on purpose or needs a deeper synthesis change):
    //  - "john.smith@x.com" -> "john.smith" / "x.com": FreeX's learned program over-generalises (mary@y / org).
    //  - "abcdef" -> "ef": the synthesiser prefers a constant over "last two characters".
    //  - "09:05" / "02108": Excel drops the leading zero by converting to a number; FreeX keeps the text.
    //  - one-example "jsmith@x.com": Excel copies the literal "j"; FreeX derives the first initial (mwatson).
    private static readonly string[] Names = ["John Smith", "Mary Jane Watson", "bob jones", "Ann Lee", "Carlos Diaz", "Dee Roe"];
    private static readonly string[] Four = ["John Smith", "Mary Watson", "bob jones", "Ann Lee"];
    private static readonly string[] Lower4 = ["john smith", "mary watson", "bob jones", "ann lee"];
    private static readonly string[] Cities = ["Austin, TX 78701", "Dallas, TX 75201", "Boston, MA 02108", "Reno, NV 89501"];
    private static readonly string[] Abc = ["abcdef", "ghijkl", "mnopqr", "stuvwx"];
    private static readonly string[] Sku = ["shirt-red-xl", "pants-blue-m", "hat-green-s", "sock-black-l"];

    public static IEnumerable<object[]> Cases()
    {
        object[] C(string label, string[] inputs, string[] examples, string expected) => [label, inputs, examples, expected];
        yield return C("first name", Names, ["John"], "John | Mary | bob | Ann | Carlos | Dee");
        yield return C("first name 2 ex", Names, ["John", "Mary"], "John | Mary | bob | Ann | Carlos | Dee");
        yield return C("last name", Names, ["Smith"], "Smith | Watson | jones | Lee | Diaz | Roe");
        yield return C("last name 2 ex", Names, ["Smith", "Watson"], "Smith | Watson | jones | Lee | Diaz | Roe");
        yield return C("J. Smith", Four, ["J. Smith"], "J. Smith | M. Watson | b. jones | A. Lee");
        yield return C("upper", ["john", "mary", "bob", "ann"], ["JOHN"], "JOHN | MARY | BOB | ANN");
        yield return C("proper", Lower4, ["John Smith"], "John Smith | Mary Watson | Bob Jones | Ann Lee");
        yield return C("lower", ["JOHN", "MARY", "BOB", "ANN"], ["john"], "john | mary | bob | ann");
        yield return C("digits from code", ["ABC-123", "DEF-4567", "GH-89", "IJK-0"], ["123"], "123 | 4567 | 89 | 0");
        yield return C("phone", ["5551234567", "5559876543", "5550001111", "5552223333"], ["(555) 123-4567"], "(555) 123-4567 | (555) 987-6543 | (555) 000-1111 | (555) 222-3333");
        yield return C("phone from dashes", ["555-123-4567", "555-987-6543", "555-000-1111"], ["(555) 123-4567"], "(555) 123-4567 | (555) 987-6543 | (555) 000-1111");
        yield return C("last, first -> first last", ["Smith, John", "Watson, Mary", "Jones, Bob", "Lee, Ann"], ["John Smith"], "John Smith | Mary Watson | Bob Jones | Ann Lee");
        yield return C("first last -> last, first", ["John Smith", "Mary Watson", "Bob Jones", "Ann Lee"], ["Smith, John"], "Smith, John | Watson, Mary | Jones, Bob | Lee, Ann");
        yield return C("parens", ["abc (def)", "ghi (jk)", "l (m)", "n (opq)"], ["def"], "def | jk | m | opq");
        yield return C("prefix add", ["A1", "B22", "C3", "D44"], ["ID-A1"], "ID-A1 | ID-B22 | ID-C3 | ID-D44");
        yield return C("suffix add", ["apple", "pear", "kiwi", "plum"], ["apple_x"], "apple_x | pear_x | kiwi_x | plum_x");
        yield return C("number from text", ["Item 12 qty", "Item 7 qty", "Item 345 qty", "Item 6 qty"], ["12"], "12 | 7 | 345 | 6");
        yield return C("constant", ["a", "b", "c", "d"], ["X"], "X | X | X | X");
        yield return C("substring left 3", Abc, ["abc"], "abc | ghi | mno | stu");
        yield return C("middle 2-4", Abc, ["bcd"], "bcd | hij | nop | tuv");
        yield return C("reverse words", ["one two", "three four", "five six", "seven eight"], ["two one"], "two one | four three | six five | eight seven");
        yield return C("swap and uppercase", ["john smith", "mary watson", "bob jones"], ["SMITH, John"], "SMITH, John | WATSON, Mary | JONES, Bob");
        yield return C("initial+last lower", ["John Smith", "Mary Watson", "Bob Jones", "Ann Lee"], ["jsmith"], "jsmith | jwatson | jjones | jlee");
        yield return C("title strip", ["Mr. John Smith", "Dr. Mary Watson", "Ms. Ann Lee", "Mr. Bob Jones"], ["John Smith"], "John Smith | Mary Watson | Ann Lee | Bob Jones");
        yield return C("trailing num", ["abc12", "def345", "gh6", "ij78"], ["12"], "12 | 345 | 6 | 78");
        yield return C("first word ex2", ["hello big world", "good morning all", "one two three"], ["hello", "good"], "hello | good | one");
        yield return C("state", Cities, ["TX"], "TX | TX | MA | NV");
        yield return C("city", Cities, ["Austin"], "Austin | Dallas | Boston | Reno");
        yield return C("wrap brackets", ["alpha", "beta", "gamma", "delta"], ["[alpha]"], "[alpha] | [beta] | [gamma] | [delta]");
        yield return C("first letter only", ["john", "mary", "bob", "ann"], ["J"], "J | M | B | A");
        yield return C("first 2 words", ["a b c d", "e f g h", "i j k l", "m n o p"], ["a b"], "a b | e f | i j | m n");
        yield return C("sku size", Sku, ["XL"], "XL | M | S | L");
        yield return C("sku color", Sku, ["red"], "red | blue | green | black");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void FlashFillMatchesExcel(string label, string[] inputs, string[] examples, string expected)
    {
        var pairs = examples.Select((e, i) => (inputs[i], e)).ToList();
        var result = FlashFillService.Fill(pairs, inputs.Skip(examples.Length).ToList());
        var actual = result is null ? "(no pattern)" : string.Join(" | ", examples.Concat(result));
        actual.Should().Be(expected, label);
    }

    [Theory]
    [InlineData("Last, First", new[] { "John", "Mary", "Bob", "Ann" }, new[] { "Smith", "Watson", "Jones", "Lee" }, "Smith, John", "Smith, John | Watson, Mary | Jones, Bob | Lee, Ann")]
    [InlineData("First Last", new[] { "John", "Mary", "Bob", "Ann" }, new[] { "Smith", "Watson", "Jones", "Lee" }, "John Smith", "John Smith | Mary Watson | Bob Jones | Ann Lee")]
    [InlineData("initials", new[] { "John", "Mary", "Bob", "Ann" }, new[] { "Smith", "Watson", "Jones", "Lee" }, "JS", "JS | MW | BJ | AL")]
    [InlineData("city-state", new[] { "Austin", "Dallas", "Boston", "Reno" }, new[] { "TX", "TX", "MA", "NV" }, "Austin, TX", "Austin, TX | Dallas, TX | Boston, MA | Reno, NV")]
    public void TwoColumnFlashFillMatchesExcel(string label, string[] a, string[] b, string example, string expected)
    {
        var remaining = Enumerable.Range(1, a.Length - 1).Select(i => (IReadOnlyList<string>)new[] { a[i], b[i] }).ToList();
        var result = FlashFillService.FillFromColumns([[a[0], b[0]]], [example], remaining);
        var actual = result is null ? "(no pattern)" : string.Join(" | ", new[] { example }.Concat(result));
        actual.Should().Be(expected, label);
    }
}
