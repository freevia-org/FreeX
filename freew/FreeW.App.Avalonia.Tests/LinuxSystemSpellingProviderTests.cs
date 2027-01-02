using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxSystemSpellingProviderTests
{
    [Theory]
    [InlineData("en-GB", "en-US", "en_GB")]
    [InlineData("EN", "en-GB", "en_GB")]
    [InlineData("fr", "en-US", "fr_FR")]
    [InlineData(null, "en-US", "en_US")]
    [InlineData("de-DE", "en-US", null)]
    [InlineData("en-AU", "en-US", null)]
    public void Language_resolution_respects_explicit_regions_and_installed_dictionaries(
        string? requested, string preferred, string? expected)
    {
        string[] installed = ["en_US", "en_GB", "fr_FR"];
        LinuxSystemSpellingProvider.ResolveLanguage(requested, preferred, installed).Should().Be(expected);
    }

    [Fact]
    public void Neutral_language_does_not_guess_between_unknown_regional_variants()
    {
        LinuxSystemSpellingProvider.ResolveLanguage("zz", "en-US", ["zz_AA", "zz_BB"])
            .Should().BeNull();
        LinuxSystemSpellingProvider.ResolveLanguage("zz", "en-US", ["zz_AA"])
            .Should().Be("zz_AA");
    }

    [Fact]
    public void System_dictionary_checks_and_supplies_menu_suggestions_when_available()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var provider = LinuxSystemSpellingProvider.Default;
        var required = Environment.GetEnvironmentVariable("FREEW_REQUIRE_SYSTEM_SPELLING") == "1";
        if (provider?.Check("hello", "en-US") is not { IsCorrect: true })
        {
            required.Should().BeFalse("the Linux gate requires a working Enchant English dictionary");
            return;
        }

        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("The speling is clear.", new RunFormatting { LanguageTag = "en-US" }));
        document.Blocks.Add(paragraph);
        var editor = new DocumentView(new CustomDictionaryStore(null)) { SpellingProvider = provider };
        editor.LoadDocument(document);
        var diagnostic = editor.BuildVisibleProofingDiagnostics().Should().ContainSingle().Which;
        diagnostic.Word.Should().Be("speling");
        diagnostic.SuggestionsOrEmpty.Select(suggestion => suggestion.Replacement).Should().Contain("spelling");
        var menu = FreeWContextMenuPlanner.BuildSpelling(new FreeWSpellingContextMenuState(diagnostic, true, true, true));
        menu.Items.Select(item => item.Header).Should().Contain("spelling");
    }
}
