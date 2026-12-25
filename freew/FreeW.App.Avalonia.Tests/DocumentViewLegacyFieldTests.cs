using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewLegacyFieldTests
{
    [Fact]
    public void Protected_text_field_can_be_filled_deleted_and_undone_without_changing_body()
    {
        var (view, paragraph) = BuildView();
        view.SetProtection(ProtectionMode.FillingForms);
        view.MoveCaretToBlockForTest(0, 9);
        view.SimulateTextInputForTest("by");
        paragraph.Runs[1].Text.Should().Be("Bobby");
        view.BackspaceForTest();
        paragraph.Runs[1].Text.Should().Be("Bobb");
        view.Undo();
        paragraph.Runs[1].Text.Should().Be("Bobby");
        paragraph.Runs[0].Text.Should().Be("Name: ");
        paragraph.Runs[2].Text.Should().Be(" / ");
    }

    [Fact]
    public void Protected_tab_selects_legacy_fields_in_document_order()
    {
        var (view, _) = BuildView();
        view.SetProtection(ProtectionMode.FillingForms);
        view.MoveCaretToBlockForTest(0, 0);
        view.SimulateKeyForTest(Key.Tab);
        view.SelectedText.Should().Be("Bob");
        view.SimulateKeyForTest(Key.Tab);
        view.SelectedText.Should().Be("Sue");
        view.SimulateKeyForTest(Key.Tab, shift: true);
        view.SelectedText.Should().Be("Bob");
        view.InsertText("Ann");
        view.SelectedText.Should().BeEmpty();
    }

    [Fact]
    public void Read_only_protection_does_not_allow_legacy_field_edits()
    {
        var (view, paragraph) = BuildView();
        view.SetProtection(ProtectionMode.ReadOnly);
        view.MoveCaretToBlockForTest(0, 9);
        view.InsertText("!");
        view.BackspaceForTest();
        paragraph.Runs[1].Text.Should().Be("Bob");
    }

    [Fact]
    public void Tab_formats_a_protected_text_field_before_moving_to_the_next_field()
    {
        var (view, paragraph) = BuildView();
        paragraph.Runs[1].ComplexField = paragraph.Runs[1].ComplexField! with
        {
            FormField = paragraph.Runs[1].ComplexField!.FormField! with { TextFormat = "UPPERCASE" }
        };
        view.SetProtection(ProtectionMode.FillingForms);
        view.MoveCaretToBlockForTest(0, 7);
        view.SimulateKeyForTest(Key.Tab);
        paragraph.Runs[1].Text.Should().Be("BOB");
        view.SelectedText.Should().Be("Sue");
    }

    [Fact]
    public void Protected_checkbox_toggles_with_space_and_undo()
    {
        var (view, paragraph) = BuildView();
        var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox);
        paragraph.Runs[1].ComplexField = new ComplexField("FORMCHECKBOX", FormField: field);
        paragraph.Runs[1].Text = field.DisplayText(null);
        view.SetProtection(ProtectionMode.FillingForms);
        view.MoveCaretToBlockForTest(0, 6);
        view.InsertText(" ");
        paragraph.Runs[1].ComplexField!.FormField!.IsChecked.Should().Be(!field.IsChecked);
        view.Undo();
        paragraph.Runs[1].ComplexField!.FormField!.IsChecked.Should().Be(field.IsChecked);
    }

    private static (DocumentView, Paragraph) BuildView()
    {
        var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Name: "));
        paragraph.Runs.Add(new Run("Bob") { ComplexField = new ComplexField("FORMTEXT", FormField: field) });
        paragraph.Runs.Add(new Run(" / "));
        paragraph.Runs.Add(new Run("Sue") { ComplexField = new ComplexField("FORMTEXT", FormField: field with { Name = "Second" }) });
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (view, paragraph);
    }
}
