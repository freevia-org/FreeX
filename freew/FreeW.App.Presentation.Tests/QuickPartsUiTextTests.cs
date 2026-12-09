using System.Xml.Linq;
using FreeW.App.Localization;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests;

public sealed class QuickPartsUiTextTests
{
    [Fact]
    public void MissingLookupUsesFriendlyFallbacksAndKeepsTheNineFieldConstructor()
    {
        foreach (var lookup in new Func<string, string?>[] { _ => null, _ => string.Empty, key => key, Loc.CreateMissingText })
        {
            var text = QuickPartCommandPlanner.ResolveText(lookup);
            text.UnsupportedSelectionMessage.Should().Be("This selection cannot be saved as a Quick Part yet.");
            text.InsertionRefusalMessage.Should().Be("The Quick Part could not be inserted at the original selection. Select an editable location and try again.");
            text.SaveFailureMessage.Should().Be("The Quick Part could not be saved.");
        }
        var old = new QuickPartCommandText("save", "name", "empty selection", "empty library", "insert", "item", "go", "ok", "cancel");
        var (save, name, emptySelection, emptyLibrary, insert, item, go, ok, cancel) = old;
        new[] { save, name, emptySelection, emptyLibrary, insert, item, go, ok, cancel }
            .Should().Equal("save", "name", "empty selection", "empty library", "insert", "item", "go", "ok", "cancel");
        old.UnsupportedSelectionMessage.Should().Be("This selection cannot be saved as a Quick Part yet.");
    }

    [Fact]
    public void NewMessagesResolveThroughTheLookupWithoutChangingExistingKeys()
    {
        var requested = new List<string>();
        var text = QuickPartCommandPlanner.ResolveText(key => { requested.Add(key); return "translated:" + key; });
        text.UnsupportedSelectionMessage.Should().Be("translated:QuickParts_UnsupportedSelection_Message");
        text.InsertionRefusalMessage.Should().Be("translated:QuickParts_InsertionRefusal_Message");
        text.SaveFailureMessage.Should().Be("translated:QuickParts_SaveFailure_Message");
        text.SaveTitle.Should().Be("translated:QuickParts_Save_Title");
        text.CancelButton.Should().Be("translated:Common_Cancel");
        requested.Should().Equal(QuickPartCommandPlanner.RequiredResourceKeys);
        requested.Take(9).Should().Equal("QuickParts_Save_Title", "QuickParts_Name_Label", "QuickParts_EmptySelection_Message",
            "QuickParts_EmptyLibrary_Message", "QuickParts_Insert_Title", "QuickParts_Item_Label", "QuickParts_Insert_Button", "Common_Ok", "Common_Cancel");
        requested.Should().OnlyHaveUniqueItems(); requested.Should().HaveCount(12);
    }

    [Fact]
    public void NeutralAndFrenchResourcesOwnAllThreeMessageKeys()
    {
        var keys = new[] { "QuickParts_UnsupportedSelection_Message", "QuickParts_InsertionRefusal_Message", "QuickParts_SaveFailure_Message" };
        var expected = new[]
        {
            new[] { "This selection cannot be saved as a Quick Part yet.", "The Quick Part could not be inserted at the original selection. Select an editable location and try again.", "The Quick Part could not be saved." },
            new[] { "Cette sélection ne peut pas encore être enregistrée comme composant QuickPart.", "Le composant QuickPart n'a pas pu être inséré à l'emplacement de la sélection d'origine. Sélectionnez un emplacement modifiable et réessayez.", "Le composant QuickPart n'a pas pu être enregistré." }
        };
        var files = new[] { "Strings.resx", "Strings.fr-FR.resx" };
        for (var language = 0; language < files.Length; language++)
        {
            var resource = XDocument.Load(TestWorkspaceFileLocator.Find("freew", "FreeW.App.Localization", "Resources", files[language]));
            for (var message = 0; message < keys.Length; message++)
            {
                var matching = resource.Root!.Elements("data").Where(element => (string?)element.Attribute("name") == keys[message]).ToArray();
                matching.Should().ContainSingle();
                matching[0].Element("value")!.Value.Should().Be(expected[language][message]);
            }
        }
        QuickPartCommandPlanner.RequiredResourceKeys.Should().Contain(keys);
        Loc.GetNeutralResourceKeys().Should().Contain(keys);
    }
}
