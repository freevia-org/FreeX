using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Threading;

namespace FreeW.App.Avalonia.Tests;

public sealed class ProtectedShapeControlTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Legacy_text_and_checkbox_fields_are_navigable_and_undoable()
        => await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(new Run("Bob") { ComplexField = new ComplexField("FORMTEXT",
                FormField: LegacyFormField.CreateDefault(LegacyFormFieldKind.Text)) });
            paragraph.Runs.Add(new Run("☐") { ComplexField = new ComplexField("FORMCHECKBOX",
                FormField: LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox)) });
            paragraph.Runs.Add(new Run(" suffix"));
            var originalChecked = paragraph.Runs[2].ComplexField!.FormField!.Checked;
            var shape = new Shape(ShapeKind.TextBox, 120, 60)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            shape.TextParagraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            var owner = (Paragraph)document.Blocks[0];
            owner.Runs.Add(new Run(string.Empty) { Shape = shape });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.SelectFloating(0, owner.Runs.Count - 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.InsertText("Alice");
            paragraph.Runs[1].Text.Should().Be("Alice");
            view.SimulateKeyForTest(Key.Tab);
            view.SimulateTextInputForTest(" ");
            paragraph.Runs[2].ComplexField!.FormField!.Checked.Should().BeTrue();
            view.Undo();
            paragraph.Runs[2].ComplexField!.FormField!.Checked.Should().Be(originalChecked);
            owner.Runs[^1].Text.Should().Be(shape.PlainText);
            view.SimulateKeyForTest(Key.Home);
            view.SimulateKeyForTest(Key.Left);
            view.SimulateKeyForTest(Key.Left);
            view.InsertText("BAD");
            paragraph.Runs[0].Text.Should().Be("Name: ");
        }, CancellationToken.None);

    [Fact]
    public async Task Forms_protection_can_enter_and_toggle_a_text_box_checkbox()
        => await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Approve: "));
            paragraph.Runs.Add(Run.CheckBoxControl(false));
            paragraph.Runs.Add(Run.PlainTextControl("Name"));
            var shape = new Shape(ShapeKind.TextBox, 120, 60)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            shape.TextParagraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            var owner = (Paragraph)document.Blocks[0];
            owner.Runs.Add(new Run(string.Empty) { Shape = shape });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.SelectFloating(0, owner.Runs.Count - 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.SimulateTextInputForTest(" ");
            shape.TextParagraphs[0].Runs[1].Control!.Checked.Should().BeTrue();
            view.Undo();
            shape.TextParagraphs[0].Runs[1].Control!.Checked.Should().BeFalse();
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Alice");
            shape.TextParagraphs[0].Runs[2].Text.Should().Be("Alice");
        }, CancellationToken.None);

    [Fact]
    public async Task Forms_protection_edits_only_selected_text_box_controls()
        => await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(Run.PlainTextControl("Ann"));
            paragraph.Runs.Add(Run.PlainTextControl("Bob"));
            paragraph.Runs.Add(new Run(" suffix"));
            var shape = new Shape(ShapeKind.TextBox, 120, 60)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            shape.TextParagraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            var owner = (Paragraph)document.Blocks[0];
            owner.Runs.Add(new Run(string.Empty) { Shape = shape });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.SelectFloating(0, owner.Runs.Count - 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.InsertText("Alice");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBob suffix");
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Ben");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
            view.BackspaceForTest();
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBe suffix");
            view.Undo();
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
            view.SimulateKeyForTest(Key.Home);
            view.SimulateKeyForTest(Key.Left);
            view.SimulateKeyForTest(Key.Left);
            view.InsertText("BAD");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
        }, CancellationToken.None);
}
