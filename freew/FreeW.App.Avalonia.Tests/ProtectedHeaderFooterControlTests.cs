using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Threading;

namespace FreeW.App.Avalonia.Tests;

public sealed class ProtectedHeaderFooterControlTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Protected_story_text_is_editable_without_exposing_or_changing_surrounding_text(bool footer)
        => await Session.Dispatch(() => EditText(footer), CancellationToken.None);

    private static void EditText(bool footer)
    {
        var (view, paragraph) = Build(footer, Run.PlainTextControl("Bob"));
        view.PlaceCaretInHeaderFooter(footer, 0, 9);
        view.ImeContextForTest().Should().Be(("Bob", 3, 3));
        view.SetImeSelectionForTest(1, 3);
        view.InsertText("ill");
        paragraph.Runs[1].Text.Should().Be("Bill");
        view.BackspaceForTest();
        paragraph.Runs[1].Text.Should().Be("Bil");
        view.Undo();
        paragraph.Runs[1].Text.Should().Be("Bill");
        paragraph.Runs[0].Text.Should().Be("Name: ");
        paragraph.Runs[2].Text.Should().Be(" / ");
    }

    [Fact]
    public async Task Protected_story_tab_and_checkbox_use_form_field_commands()
        => await Session.Dispatch(() =>
        {
            var (view, paragraph) = Build(false, Run.CheckBoxControl(@checked: false, tag: "Approved"));
            view.PlaceCaretInHeaderFooter(false, 0, 7);
            view.ActivateHfContentControlForTest().Should().BeTrue();
            paragraph.Runs[1].Control!.Checked.Should().BeTrue();
            view.Undo();
            paragraph.Runs[1].Control!.Checked.Should().BeFalse();
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.SimulateKeyForTest(Key.Tab);
            view.SelectedText.Should().NotBeEmpty();
            view.SimulateTextInputForTest(" ");
            paragraph.Runs[1].Control!.Checked.Should().BeTrue();
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tab_visits_adjacent_story_controls_in_both_directions(bool footer)
        => await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph
            {
                Runs = { new Run("Prefix "), Run.PlainTextControl("A"), Run.PlainTextControl("B"), new Run(" suffix") }
            };
            var story = new HeaderFooter();
            story.Paragraphs.Clear();
            story.Paragraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            if (footer) document.FinalSectionHeadersFooters.Footer = story;
            else document.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 0);

            view.SimulateKeyForTest(Key.Tab);
            view.SelectedText.Should().Be("A");
            view.SimulateKeyForTest(Key.Tab);
            view.SelectedText.Should().Be("B");
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.SelectedText.Should().Be("A");
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.SelectedText.Should().Be("B");
        }, CancellationToken.None);

    private static (DocumentView, Paragraph) Build(bool footer, Run control)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Name: "));
        paragraph.Runs.Add(control);
        paragraph.Runs.Add(new Run(" / "));
        var story = new HeaderFooter();
        story.Paragraphs.Clear();
        story.Paragraphs.Add(paragraph);
        var document = TextDocument.CreateEmpty();
        if (footer) document.FinalSectionHeadersFooters.Footer = story;
        else document.FinalSectionHeadersFooters.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.FillingForms);
        view.Measure(new Size(816, 4000));
        return (view, paragraph);
    }
}
