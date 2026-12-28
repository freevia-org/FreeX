using Avalonia.Input;
using Avalonia;
using Avalonia.Headless;
using System.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewLegacyFieldTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(true, "Applicant, text field, Text field; ")]
    [InlineData(false, "Applicant, text field, Text field, locked; ")]
    public async Task Legacy_field_status_announces_name_and_lock_then_clears_on_exit(bool enabled, string expected)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text, "Applicant") with { Enabled = enabled };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Prefix "));
            paragraph.Runs.Add(new Run("Bob") { ComplexField = new ComplexField("FORMTEXT", FormField: field) });
            paragraph.Runs.Add(new Run(" suffix"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.MoveCaretToBlockForTest(0, 8);
            Assert.StartsWith(expected, view.AutomationSelectionStatus());
            view.MoveCaretToBlockForTest(0, 1);
            Assert.StartsWith("Caret ", view.AutomationSelectionStatus());
            view.MoveCaretToBlockForTest(0, 12);
            Assert.StartsWith("Caret ", view.AutomationSelectionStatus());
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Double_click_options_target_the_rendered_field_only_when_editable()
        => await Session.Dispatch(() =>
        {
            var (view, paragraph) = BuildView();
            view.Measure(new Size(816, 4000));
            view.MoveCaretToBlockForTest(0, 7);
            var rect = view.CaretRectForTest!.Value;
            var point = new Point(rect.X + 1, rect.Y + rect.Height / 2);
            ComplexField? requested = null;
            view.LegacyFormFieldOptionsRequested += field => requested = field;

            view.TryRequestLegacyFieldOptions(point).Should().BeTrue();
            requested.Should().BeSameAs(paragraph.Runs[1].ComplexField);
            requested = null;
            view.SetProtection(ProtectionMode.FillingForms);
            view.TryRequestLegacyFieldOptions(point).Should().BeFalse();
            requested.Should().BeNull();
            return true;
        }, CancellationToken.None);

    [Fact]
    public async Task Clicking_a_protected_table_checkbox_toggles_the_field()
        => await Session.Dispatch(ClickTableCheckbox, CancellationToken.None);

    private static void ClickTableCheckbox()
    {
        var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(field.DisplayText(null))
        {
            ComplexField = new ComplexField("FORMCHECKBOX", FormField: field)
        });
        var cell = new TableCell();
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(paragraph);
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.FillingForms);
        view.Measure(new Size(816, 4000));
        view.PlaceCaretInCell(0, 0, 0, 0, 0);
        var rect = view.CaretRectForTest!.Value;
        view.ActivateLegacyFieldAtForTest(new Point(rect.X + 2, rect.Y + rect.Height / 2)).Should().BeTrue();
        paragraph.Runs[0].ComplexField!.FormField!.IsChecked.Should().Be(!field.IsChecked);
    }

    [Fact]
    public async Task Leaving_a_protected_field_by_pointer_formats_it()
        => await Session.Dispatch(LeaveFieldByPointer, CancellationToken.None);

    private static void LeaveFieldByPointer()
    {
        var (view, paragraph) = BuildView();
        paragraph.Runs[1].ComplexField = paragraph.Runs[1].ComplexField! with
        {
            FormField = paragraph.Runs[1].ComplexField!.FormField! with { TextFormat = "UPPERCASE" }
        };
        view.SetProtection(ProtectionMode.FillingForms);
        view.Measure(new Size(816, 4000));
        view.MoveCaretToBlockForTest(0, 7);
        view.LeaveLegacyFieldAtForTest(new Point(0, 0)).Should().BeFalse();
        paragraph.Runs[1].Text.Should().Be("BOB");
    }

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
