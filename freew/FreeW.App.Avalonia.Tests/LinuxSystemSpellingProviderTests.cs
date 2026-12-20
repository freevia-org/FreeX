using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxSystemSpellingProviderTests
{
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
