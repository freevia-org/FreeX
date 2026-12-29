using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacSystemSpellingProviderTests
{
    private sealed class Checker : IMacSpellChecker
    {
        public bool IsMainThread { get; set; } = true;
        public List<(string Word, string? Language)> Calls { get; } = [];
        public ProofingSpellingResult? Result { get; set; }

        public ProofingSpellingResult? Check(string word, string? languageTag)
        {
            Calls.Add((word, languageTag));
            return Result;
        }
    }

    [Fact]
    public void Checks_cache_by_word_and_language_and_preserve_suggestions()
    {
        var checker = new Checker { Result = new ProofingSpellingResult(false, ["spelling"]) };
        var provider = new MacSystemSpellingProvider(checker);

        provider.Check("speling", "en-US")!.Suggestions.Should().Equal("spelling");
        provider.Check("speling", "en-US")!.IsCorrect.Should().BeFalse();
        checker.Result = new ProofingSpellingResult(true, []);
        provider.Check("speling", "fr-FR")!.IsCorrect.Should().BeTrue();
        checker.Calls.Should().Equal(("speling", "en-US"), ("speling", "fr-FR"));
    }

    [Fact]
    public void Unavailable_and_non_main_thread_checks_allow_portable_fallback()
    {
        var checker = new Checker { IsMainThread = false };
        var provider = new MacSystemSpellingProvider(checker);
        provider.Check("word", null).Should().BeNull();
        checker.Calls.Should().BeEmpty();

        checker.IsMainThread = true;
        provider.Check(" ", null).Should().BeNull();
        provider.Check("word", null).Should().BeNull();
        checker.Result = new ProofingSpellingResult(true, []);
        provider.Check("word", null)!.IsCorrect.Should().BeTrue();
        checker.Calls.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("en-US", "en_US")]
    [InlineData("fr-FR", "fr_FR")]
    [InlineData("de-DE", null)]
    public void Language_selection_only_uses_available_dictionaries(string requested, string? expected)
    {
        MacSpellChecker.FindLanguage(["en_US", "fr_FR"], requested).Should().Be(expected);
    }

    [Fact]
    public void Language_selection_prefers_exact_then_available_neutral_dictionary()
    {
        MacSpellChecker.FindLanguage(["en", "en_US"], "en-US").Should().Be("en_US");
        MacSpellChecker.FindLanguage(["en"], "en-GB").Should().Be("en");
        MacSpellChecker.FindLanguage(["en_US"], "en-GB").Should().BeNull();
    }

    [Fact]
    public void Ranges_are_bounded_by_utf16_length()
    {
        var word = "a\U0001F600b";
        word.Length.Should().Be(4);
        MacSpellChecker.IsValidRange(1, 2, word.Length).Should().BeTrue();
        MacSpellChecker.IsValidRange(3, 2, word.Length).Should().BeFalse();
        MacSpellChecker.IsValidRange(nuint.MaxValue, 1, word.Length).Should().BeFalse();
        MacSpellChecker.IsValidRange(0, 0, word.Length).Should().BeFalse();
    }

    [Fact]
    public void Factory_selects_the_mac_provider_on_macos()
    {
        if (OperatingSystem.IsMacOS())
            SystemSpellingProvider.Create().Should().BeOfType<MacSystemSpellingProvider>();
    }
}
