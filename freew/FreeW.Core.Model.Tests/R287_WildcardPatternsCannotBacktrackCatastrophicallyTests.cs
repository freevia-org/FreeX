using System.Diagnostics;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

/// <summary>
/// r287: wildcard syntax must not let a typed needle smuggle regex syntax through.
///
/// <para>Word groups and repeats are translated explicitly. Regex operators such as plus and
/// alternation must remain literal; a typed pattern must not bypass the Word grammar.</para>
///
/// <para><b>r397 corrects this class's original conclusion.</b> It said the absence of a nested
/// quantifier was why the missing match timeout was survivable. That does not follow: the classic
/// exponential case needs no group at all. <c>*a*a*a*a*a*a*a*a*b</c> translates to
/// <c>.*?a.*?a...b</c>, where each wildcard can split the text many ways and the failures multiply.
/// The original measurement used ten CONSECUTIVE stars, which collapses immediately -- stars
/// SEPARATED by literals are the dangerous shape, and eight of them did not finish in five seconds
/// against a 40-character string. TextSearch now passes an explicit match timeout; see
/// R397_WildcardSearchCannotFreezeTheWindowTests. The lesson worth keeping is that "this syntax
/// cannot express the textbook bad pattern" is not the same claim as "this syntax cannot be slow".</para>
/// </summary>
public sealed class R287_WildcardPatternsCannotBacktrackCatastrophicallyTests
{
    /// <summary>
    /// Word grouping must not activate unrelated regex operators.
    [Theory]
    [InlineData("(a+)+b", @"(?:a\+)\+b")]
    [InlineData("(x|x)*y", @"(?:x\|x)[^\r\n\f\u0001\u0002\u0003\u0005\u0007\u000E\u0013\u0015\u0016\uFFFC]*?y")]
    [InlineData("a{1,9999}", @"a{1,9999}")]
    [InlineData("^(a|b)+$", @"\^(?:a\|b)\+\$")]
    public void RegexOperatorsOutsideWordGrammarAreLiteral(string needle, string expected)
    {
        TextSearch.WildcardToRegex(needle).Should().Be(expected);
    }

    /// <summary>
    /// The translated pattern must still be a pattern the engine accepts -- a guard that escapes
    /// everything into nonsense would pass the test above while breaking search.
    /// </summary>
    [Theory]
    [InlineData("(a+)+b")]
    [InlineData("plain")]
    [InlineData("a*b?c")]
    [InlineData("[abc]d")]
    [InlineData("[!abc]d")]
    public void TheTranslatedPatternIsAValidRegex(string needle)
    {
        var act = () => Regex.Match("sample text", TextSearch.WildcardToRegex(needle));

        act.Should().NotThrow();
    }

    /// <summary>
    /// Wildcards still have to work. Escaping is only safe if it escapes the right things.
    /// </summary>
    [Theory]
    [InlineData("h*o", "hello", true)]
    [InlineData("h?llo", "hello", true)]
    [InlineData("h?o", "hello", false)]
    [InlineData("(a+)+b", "hello", false)]
    [InlineData("(a+)+b", "(a+)+b", false)]
    [InlineData(@"\(a\+\)\+b", "(a+)+b", true)]
    public void WildcardSearchStillMatchesWhatItShould(string needle, string haystack, bool expected) =>
        TextSearch.FindAll(haystack, needle, matchCase: true, wholeWord: false, useWildcards: true)
            .Any().Should().Be(expected);

    /// <summary>
    /// The measurement, kept as a test. Generous bound: the point is to catch a change that turns
    /// milliseconds into minutes, not to police normal variation on a busy machine.
    /// </summary>
    [Fact]
    public void ManyConsecutiveWildcardsDoNotBlowUp()
    {
        var haystack = new string('a', 400);
        var needle = new string('*', 10) + "z";

        var stopwatch = Stopwatch.StartNew();
        TextSearch.FindAll(haystack, needle, matchCase: true, wholeWord: false, useWildcards: true)
            .Any().Should().BeFalse();
        stopwatch.Stop();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5),
            "the Find regex carries no match timeout, so a pattern that backtracks freezes the "
            + "window with no way for the user to cancel it");
    }
}
