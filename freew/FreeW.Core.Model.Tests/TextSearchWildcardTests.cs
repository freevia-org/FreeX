using System.Linq;
using Xunit;

namespace FreeW.Core.Model.Tests;

/// <summary>
/// Pure unit tests for <see cref="TextSearch"/> wildcard support: the Word-style wildcard→regex
/// translation (<see cref="TextSearch.WildcardToRegex"/>) and the resulting find behaviour
/// (<see cref="TextSearch.FindAll"/> with <c>useWildcards: true</c>). All tests are synchronous
/// and need no WPF surface.
/// </summary>
public sealed class TextSearchWildcardTests
{
    private const string Atom = @"[^\r\n\f\u0001\u0002\u0003\u0005\u0007\u000E\u0013\u0015\u0016\uFFFC]";
    // ── WildcardToRegex translation table ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("hello",        @"hello")]           // plain literal — no metachar → escaped verbatim
    [InlineData("*",            Atom + "*?")]
    [InlineData("?",            Atom)]
    [InlineData("h*",           "h" + Atom + "*?")]
    [InlineData("h?llo",        "h" + Atom + "llo")]
    [InlineData("[abc]",        "(?:(?=" + Atom + ")[abc])")]
    [InlineData("[a-z]",        "(?:(?=" + Atom + ")[a-z])")]
    [InlineData("[!abc]",       "(?:(?=" + Atom + ")[^abc])")]
    [InlineData("<word",        @"\b(?=\w)word")]    // < = word-start boundary
    [InlineData("word>",        @"word\b(?<=\w)")]   // > = word-end boundary
    [InlineData("<cat>",        @"\b(?=\w)cat\b(?<=\w)")] // < … > = whole word via wildcards
    [InlineData("h[ae]llo",    "h(?:(?=" + Atom + ")[ae])llo")]
    [InlineData("t*[aeiou]t",  "t" + Atom + "*?(?:(?=" + Atom + ")[aeiou])t")]
    [InlineData("a.b",          @"a\.b")]            // . is not a wildcard — must be escaped
    [InlineData("(test)",       @"(?:test)")]
    [InlineData(@"\(test\)",  @"\(test\)")]
    [InlineData("a@",           @"a+")]
    [InlineData("(ab){2,3}",   @"(?:ab){2,3}")]
    [InlineData("[a-z]{2,}",    "(?:(?=" + Atom + ")[a-z]){2,}")]
    [InlineData("a+b",          @"a\+b")]            // + is literal
    public void WildcardToRegex_ProducesExpectedPattern(string wildcard, string expectedRegex)
    {
        var actual = TextSearch.WildcardToRegex(wildcard);
        Assert.Equal(expectedRegex, actual);
    }

    [Theory]
    [InlineData('\r')]
    [InlineData('\n')]
    [InlineData('\f')]
    [InlineData(FindSpecialCodes.CellMark)]
    [InlineData(FindSpecialCodes.ObjectPlaceholder)]
    [InlineData(FindSpecialCodes.GraphicMark)]
    [InlineData(FindSpecialCodes.FootnoteMark)]
    [InlineData(FindSpecialCodes.EndnoteMark)]
    [InlineData(FindSpecialCodes.CommentMark)]
    [InlineData(FindSpecialCodes.FieldStart)]
    [InlineData(FindSpecialCodes.FieldEnd)]
    [InlineData(FindSpecialCodes.SectionBreakMark)]
    [InlineData(FindSpecialCodes.ColumnBreak)]
    public void WildcardsCannotConsumeStructuralBoundaries(char boundary)
    {
        var text = "a" + boundary + "b";
        foreach (var pattern in new[] { "a?b", "a*b", "a[!x]b" })
            Assert.Empty(TextSearch.FindAll(text, pattern, true, false, true));
    }

    [Fact]
    public void WildcardsStillMatchTabsAndExplicitBreaks()
    {
        Assert.Single(TextSearch.FindAll("a\tb", "a?b", true, false, true));
        Assert.Single(TextSearch.FindAll("a\rb", "a^13b", true, false, true));
        Assert.Single(TextSearch.FindAll("a\nb", "a^lb", true, false, true));
        Assert.Single(TextSearch.FindAll("a\tb", "a^tb", true, false, true));
    }

    [Theory]
    [InlineData("aa b aaa", "a@", "aa|aaa")]
    [InlineData("ab abab ababab", "(ab){2,3}", "abab|ababab")]
    [InlineData("a12 b123 c1234", "[0-9]{2,3}", "12|123|123")]
    [InlineData("(cat) cat", @"\(cat\)", "(cat)")]
    [InlineData("a@b aaab", @"a\@b", "a@b")]
    public void FindAll_WordRepetitionAndEscapes(string text, string pattern, string expected)
    {
        var matches = TextSearch.FindAll(text, pattern, matchCase: true, wholeWord: false, useWildcards: true)
            .Select(m => text.Substring(m.Start, m.Length));
        Assert.Equal(expected, string.Join("|", matches));
    }

    [Theory]
    [InlineData("the the cat cat dog", @"(<[a-z]@>) \1", "the the|cat cat", true)]
    [InlineData("The the THE fox", @"(<[a-z]@>) \1", "The the", false)]
    [InlineData("aabb abab abba", @"(a(b))\2\1", "", true)]
    [InlineData("abbab", @"(a(b))\2\1", "abbab", true)]
    [InlineData(@"x\1 x1", @"x\\1", @"x\1", true)]
    [InlineData("cat cat Cat CAT", @"(<[a-z]@>) \1", "cat cat|Cat CAT", false)]
    public void FindAll_WordBackreferencesUseClosedGroups(
        string text, string pattern, string expected, bool matchCase)
    {
        var matches = TextSearch.FindAll(text, pattern, matchCase, wholeWord: false, useWildcards: true)
            .Select(m => text.Substring(m.Start, m.Length));
        Assert.Equal(expected, string.Join("|", matches));
    }

    [Theory]
    [InlineData("(abc")]
    [InlineData("abc)")]
    [InlineData(@"abc\")]
    [InlineData("a{3,2}")]
    public void FindAll_MalformedWordPatternReturnsNoMatches(string pattern)
    {
        Assert.Empty(TextSearch.FindAll("abc aaa", pattern, matchCase: true, wholeWord: false, useWildcards: true));
    }

    // ── FindAll with useWildcards: basic matching ──────────────────────────────────────────────────

    [Fact]
    public void FindAll_Wildcard_Star_MatchesZeroOrMoreChars()
    {
        // hel*o → hel.*?o: matches "helo" (zero middle chars), "hello" (one), "helllo" (three).
        var matches = TextSearch.FindAll("helo hello helllo", "hel*o", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Equal(3, matches.Count);
        Assert.Equal((0, 4), matches[0]);   // "helo" — * matches ""
        Assert.Equal((5, 5), matches[1]);   // "hello"
        Assert.Equal((11, 6), matches[2]);  // "helllo"
    }

    [Fact]
    public void FindAll_Wildcard_QuestionMark_MatchesAnySingleChar()
    {
        var matches = TextSearch.FindAll("cat cot cut", "c?t", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Equal(3, matches.Count);
    }

    [Fact]
    public void FindAll_Wildcard_CharClass_MatchesSetMembers()
    {
        var matches = TextSearch.FindAll("bat cat rat mat", "[bcr]at", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        // bat, cat, rat — but NOT mat
        Assert.Equal(3, matches.Count);
        Assert.Equal((0, 3), matches[0]);
        Assert.Equal((4, 3), matches[1]);
        Assert.Equal((8, 3), matches[2]);
    }

    [Fact]
    public void FindAll_Wildcard_NegatedClass_MatchesNonMembers()
    {
        // [!aeiou]at → a consonant followed by "at"
        var matches = TextSearch.FindAll("bat eat rat oat", "[!aeiou]at", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Equal(2, matches.Count); // bat, rat
    }

    [Fact]
    public void FindAll_Wildcard_WordBoundaryAnchors_MatchWholeWord()
    {
        // "<cat>" should match "cat" but not "concatenate"
        var matches = TextSearch.FindAll("The cat in concatenate", "<cat>", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Single(matches);
        Assert.Equal((4, 3), matches[0]);
    }

    [Fact]
    public void FindAll_Wildcard_CaseInsensitive_HonoursMatchCaseFalse()
    {
        var matches = TextSearch.FindAll("Hello HELLO hello", "hel*o", matchCase: false, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Equal(3, matches.Count);
    }

    [Fact]
    public void FindAll_Wildcard_CaseSensitive_HonoursMatchCaseTrue()
    {
        var matches = TextSearch.FindAll("Hello HELLO hello", "hel*o", matchCase: true, wholeWord: false, useWildcards: true)
                                .ToList();
        Assert.Single(matches); // only lowercase "hello"
    }

    [Fact]
    public void FindAll_Wildcard_SpecialCodesAndEscapesMatchTheirCharacters()
    {
        const string text = "a\rb\tc\nd ^13 ^t";
        Assert.Equal(new[] { (0, 3) }, TextSearch.FindAll(text, "a^13b", true, false, true));
        Assert.Equal(new[] { (2, 3) }, TextSearch.FindAll(text, "b^Tc", true, false, true));
        Assert.Equal(new[] { (4, 3) }, TextSearch.FindAll(text, "c^ld", true, false, true));
        Assert.Equal(new[] { (8, 3) }, TextSearch.FindAll(text, @"\^13", true, false, true));
        Assert.Equal(new[] { (12, 2) }, TextSearch.FindAll(text, "^^t", true, false, true));
        Assert.Equal(new[] { (8, 3) }, TextSearch.FindAll(text, "^13", true, false));
    }

    [Fact]
    public void FindAll_Wildcard_EmptyPattern_YieldsNoMatches()
    {
        var matches = TextSearch.FindAll("anything", "", matchCase: true, wholeWord: false, useWildcards: true).ToList();
        Assert.Empty(matches);
    }

    [Fact]
    public void FindAll_Wildcard_NoMatch_YieldsEmpty()
    {
        var matches = TextSearch.FindAll("hello world", "xyz*", matchCase: true, wholeWord: false, useWildcards: true).ToList();
        Assert.Empty(matches);
    }

    [Fact]
    public void FindAll_Wildcard_DotLiteral_DoesNotMatchAnyChar()
    {
        // Without wildcards, '.' matches only literal '.'; with wildcards it should still be a literal
        // because only *, ?, [, <, > are special — '.' is not a wildcard metachar.
        var matches = TextSearch.FindAll("a.b axb", "a.b", matchCase: true, wholeWord: false, useWildcards: true).ToList();
        Assert.Single(matches);
        Assert.Equal((0, 3), matches[0]);
    }

    // ── Non-wildcard path unaffected ────────────────────────────────────────────────────────────

    [Fact]
    public void FindAll_NoWildcard_StarTreatedAsLiteral()
    {
        // When useWildcards is false, '*' in the pattern is a literal and must not match "hello".
        var matches = TextSearch.FindAll("hel*lo hello", "hel*lo", matchCase: true, wholeWord: false, useWildcards: false).ToList();
        Assert.Single(matches);
        Assert.Equal((0, 6), matches[0]);
    }

    [Fact]
    public void FindAll_NoWildcard_PlainSearchStillWorks()
    {
        var matches = TextSearch.FindAll("the quick brown fox", "quick", matchCase: true, wholeWord: false, useWildcards: false).ToList();
        Assert.Single(matches);
        Assert.Equal((4, 5), matches[0]);
    }
}
