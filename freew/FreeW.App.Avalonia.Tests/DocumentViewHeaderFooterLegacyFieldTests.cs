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
    public async Task Pointer_activation_uses_the_rendered_checkbox_identity(bool footer)
        => await Session.Dispatch(() =>
        {
            var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(field.DisplayText(null))
            {
                ComplexField = new ComplexField("FORMCHECKBOX", FormField: field)
            });
            paragraph.Runs.Add(new Run(field.DisplayText(null))
            {
                ComplexField = new ComplexField("FORMCHECKBOX", FormField: field with { Name = "Second" })
            });
            var second = paragraph.Runs[1].ComplexField;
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

            Point? hit = null;
            for (var y = 0; y < 1200 && hit is null; y += 4)
                for (var x = 0; x < 816; x += 2)
                    if (ReferenceEquals(view.LegacyHeaderFooterFieldAt(new Point(x, y)), second))
                    {
                        hit = new Point(x, y);
                        break;
                    }
            hit.Should().NotBeNull();
            view.ActivateHfLegacyField(hit!.Value).Should().BeTrue();
            paragraph.Runs[0].ComplexField!.FormField!.IsChecked.Should().Be(field.IsChecked);
            paragraph.Runs[1].ComplexField!.FormField!.IsChecked.Should().Be(!field.IsChecked);
            view.Undo();
            paragraph.Runs[1].ComplexField!.FormField!.IsChecked.Should().Be(field.IsChecked);
            view.ActivateHfLegacyField(new Point(0, 0)).Should().BeFalse();
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Options_hit_the_rendered_story_field_not_the_body(bool footer)
        => await Session.Dispatch(() =>
        {
            var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(new Run("Bob")
            {
                ComplexField = new ComplexField("FORMTEXT", FormField: field)
            });
            paragraph.Runs.Add(new Run("\t"));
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
            view.Measure(new Size(816, 4000));
            ComplexField? requested = null;
            view.LegacyFormFieldOptionsRequested += value => requested = value;
            var hits = new HashSet<ComplexField>();
            for (var y = 0; y < 1200; y += 8)
                for (var x = 0; x < 816; x += 8)
                {
                    var point = new Point(x, y);
                    if (view.LegacyHeaderFooterFieldAt(point) is not { } hit)
                        continue;
                    view.TryRequestLegacyFieldOptions(point).Should().BeTrue();
                    hits.Add(requested!);
                    requested.Should().BeSameAs(hit);
                }
            hits.Should().BeEquivalentTo(new[] { paragraph.Runs[1].ComplexField, paragraph.Runs[3].ComplexField });
            view.SetProtection(ProtectionMode.FillingForms);
            view.TryRequestLegacyFieldOptions(new Point(0, 0)).Should().BeFalse();
            return true;
        }, CancellationToken.None);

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
