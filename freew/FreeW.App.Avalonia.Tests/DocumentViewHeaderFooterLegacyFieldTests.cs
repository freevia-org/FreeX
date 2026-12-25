using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Threading;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterLegacyFieldTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Protected_story_fields_can_be_edited_and_navigated(bool footer)
        => await Session.Dispatch(() => EditStory(footer), CancellationToken.None);

    private static void EditStory(bool footer)
    {
        var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Name: "));
        paragraph.Runs.Add(new Run("Bob")
        {
            ComplexField = new ComplexField("FORMTEXT", FormField: field)
        });
        paragraph.Runs.Add(new Run(" / "));
        paragraph.Runs.Add(new Run("Sue")
        {
            ComplexField = new ComplexField("FORMTEXT", FormField: field with { Name = "Second" })
        });
        var story = new HeaderFooter();
        story.Paragraphs.Clear();
        story.Paragraphs.Add(paragraph);
        var document = TextDocument.CreateEmpty();
        if (footer)
            document.FinalSectionHeadersFooters.Footer = story;
        else
            document.FinalSectionHeadersFooters.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.FillingForms);
        view.Measure(new Size(816, 4000));
        view.PlaceCaretInHeaderFooter(footer, 0, 9);
        view.InsertText("by");
        paragraph.Runs[1].Text.Should().Be("Bobby");
        view.BackspaceForTest();
        paragraph.Runs[1].Text.Should().Be("Bobb");
        view.Undo();
        paragraph.Runs[1].Text.Should().Be("Bobby");
        view.SimulateKeyForTest(Key.Tab);
        view.SelectedText.Should().Be("Sue");
        view.InsertText("Ann");
        paragraph.Runs[3].Text.Should().Be("Ann");
        paragraph.Runs[0].Text.Should().Be("Name: ");
        paragraph.Runs[2].Text.Should().Be(" / ");
    }
}
