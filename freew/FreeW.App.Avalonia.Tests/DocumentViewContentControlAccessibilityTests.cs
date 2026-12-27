using System.Threading;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// AV-A11Y: a content control is a form field, and a screen reader has to be told so. Until now the
/// accessibility projection had no node for one, so a field reached assistive technology as ordinary
/// text: no name, no control type, no indication that the document forbids editing it. These walk the
/// real automation peer tree the way a screen reader does.
/// </summary>
public sealed class DocumentViewContentControlAccessibilityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task A_field_is_an_edit_element_named_by_its_title_and_valued_by_its_text() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.PlainTextControl("Bob", alias: "Applicant"));

                var field = FindContentControlPeer(view);

                field.Should().NotBeNull("a form field must appear in the accessibility tree");
                field!.GetAutomationControlType().Should().Be(AutomationControlType.Edit);
                field.GetName().Should().Be("Applicant, plain-text field");
                field.GetHelpText().Should().Be("Plain-text field");
                field.GetProvider<IValueProvider>()!.Value.Should().Be("Bob");
                field.GetProvider<IValueProvider>()!.IsReadOnly.Should().BeFalse();
            },
            CancellationToken.None);

    [Fact]
    public async Task A_check_box_field_reports_its_toggle_state() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.CheckBoxControl(@checked: true, alias: "Reviewed"));

                var field = FindContentControlPeer(view);

                field!.GetAutomationControlType().Should().Be(AutomationControlType.CheckBox);
                field.GetProvider<IToggleProvider>()!.ToggleState.Should().Be(ToggleState.On);
            },
            CancellationToken.None);

    /// <summary>
    /// r153 remediation. The toggle state used to be inferred by comparing the run's rendered text to
    /// the app's own fixed tick character. A .docx may author its own symbols through w14 checked/
    /// unchecked state metadata -- a tick and a cross, say -- and such a box was announced as UNTICKED
    /// to a screen reader even though the model and the committed run text were both correct. Only the
    /// announcement was wrong, which is exactly the kind of defect a sighted test never notices.
    /// </summary>
    [Fact]
    public async Task A_check_box_field_with_the_documents_own_glyphs_still_reports_the_right_toggle_state() =>
        await Session.Dispatch(
            () =>
            {
                // U+2714 heavy check mark / U+2716 heavy multiplication x -- neither is the app default.
                var metadata = new ContentControlCheckBoxMetadata(
                    CheckedState: new ContentControlCheckBoxStateMetadata(GlyphCodePoint: "2714"),
                    UncheckedState: new ContentControlCheckBoxStateMetadata(GlyphCodePoint: "2716"));

                var ticked = new Run("✔")
                {
                    Control = new ContentControl(
                        ContentControlKind.CheckBox,
                        Tag: null,
                        Alias: "Reviewed",
                        Checked: true,
                        CheckBoxMetadata: metadata),
                };

                var view = LoadFieldDocument(ticked);

                FindContentControlPeer(view)!.GetProvider<IToggleProvider>()!.ToggleState
                    .Should().Be(
                        ToggleState.On,
                        "a ticked box must announce itself as ticked whichever symbol the document uses");
            },
            CancellationToken.None);

    /// <summary>
    /// Sibling no-regression: a box using the app's own glyphs must keep reporting correctly, and an
    /// unticked custom-glyph box must not now report as ticked.
    /// </summary>
    [Fact]
    public async Task An_unticked_check_box_reports_off_for_both_default_and_document_glyphs() =>
        await Session.Dispatch(
            () =>
            {
                var metadata = new ContentControlCheckBoxMetadata(
                    CheckedState: new ContentControlCheckBoxStateMetadata(GlyphCodePoint: "2714"),
                    UncheckedState: new ContentControlCheckBoxStateMetadata(GlyphCodePoint: "2716"));

                var customUnticked = new Run("✖")
                {
                    Control = new ContentControl(
                        ContentControlKind.CheckBox,
                        Tag: null,
                        Alias: "Reviewed",
                        Checked: false,
                        CheckBoxMetadata: metadata),
                };

                FindContentControlPeer(LoadFieldDocument(customUnticked))!
                    .GetProvider<IToggleProvider>()!.ToggleState.Should().Be(ToggleState.Off);

                FindContentControlPeer(LoadFieldDocument(Run.CheckBoxControl(@checked: false, alias: "Reviewed")))!
                    .GetProvider<IToggleProvider>()!.ToggleState.Should().Be(ToggleState.Off);
            },
            CancellationToken.None);

    [Fact]
    public async Task Toggling_a_check_box_field_through_automation_actually_ticks_it() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.CheckBoxControl(@checked: false, alias: "Reviewed"));

                FindContentControlPeer(view)!.GetProvider<IToggleProvider>()!.Toggle();

                // The editor replaces the run through its command bus, so read the live document.
                LiveField(view).Control!.Checked.Should().BeTrue(
                    "ticking the box is the whole interaction of a check-box field");
                view.CanUndo.Should().BeTrue("it goes through the editor, so it is undoable");
                FindContentControlPeer(view)!.GetProvider<IToggleProvider>()!.ToggleState
                    .Should().Be(ToggleState.On);
            },
            CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Check_box_changes_notify_toggle_state_on_toggle_undo_and_redo(bool legacy) =>
        await Session.Dispatch(
            () =>
            {
                var run = legacy
                    ? new Run("☐") { ComplexField = new ComplexField("FORMCHECKBOX",
                        FormField: LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox, "Reviewed")) }
                    : Run.CheckBoxControl(@checked: false, alias: "Reviewed");
                var view = LoadFieldDocument(run);
                var field = FindContentControlPeer(view)!;
                var toggle = field.GetProvider<IToggleProvider>()!;
                var changes = new List<(ToggleState Old, ToggleState New)>();
                field.PropertyChanged += (_, args) =>
                {
                    if (args.Property == global::Avalonia.Automation.TogglePatternIdentifiers.ToggleStateProperty)
                        changes.Add(((ToggleState)args.OldValue!, (ToggleState)args.NewValue!));
                };

                toggle.Toggle();
                view.Undo();
                view.Redo();

                FindContentControlPeer(view)!.GetProvider<IToggleProvider>()!.ToggleState.Should().Be(ToggleState.On);
                changes.Should().Equal(
                    (ToggleState.Off, ToggleState.On),
                    (ToggleState.On, ToggleState.Off),
                    (ToggleState.Off, ToggleState.On));
            },
            CancellationToken.None);

    [Fact]
    public async Task Legacy_fields_expose_editable_values_and_toggle_in_nested_tables_and_headers() =>
        await Session.Dispatch(
            () =>
            {
                var textField = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text, "Applicant");
                var checkField = LegacyFormField.CreateDefault(LegacyFormFieldKind.CheckBox, "Reviewed");
                var outer = Table.Create(1, 1);
                var inner = Table.Create(1, 1);
                var textParagraph = inner.Rows[0].Cells[0].Paragraphs[0];
                textParagraph.Runs.Add(new Run("Bob") { ComplexField = new ComplexField("FORMTEXT", FormField: textField) });
                outer.Rows[0].Cells[0].NestedTables.Add(inner);
                var header = new HeaderFooter();
                var checkParagraph = new Paragraph();
                checkParagraph.Runs.Add(new Run("☐") { ComplexField = new ComplexField("FORMCHECKBOX", FormField: checkField) });
                header.Paragraphs.Add(checkParagraph);
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(outer);
                document.FinalSectionHeadersFooters.Header = header;
                var view = new DocumentView();
                view.LoadDocument(document);
                view.SetProtection(ProtectionMode.FillingForms);
                var peers = Descendants(view.CreateAutomationPeerForTests()).ToArray();
                var text = peers.Single(p => p.GetName() == "Applicant, text field").GetProvider<IValueProvider>()!;
                text.IsReadOnly.Should().BeFalse();
                text.SetValue("Alice");
                textParagraph.PlainText.Should().Be("Alice");
                var check = peers.Single(p => p.GetName() == "Reviewed, check box").GetProvider<IToggleProvider>()!;
                check.ToggleState.Should().Be(ToggleState.Off);
                check.Toggle();
                checkParagraph.Runs[0].ComplexField!.FormField!.IsChecked.Should().BeTrue();
                view.Undo();
                view.Undo();
                textParagraph.PlainText.Should().Be("Bob");
                checkParagraph.Runs[0].ComplexField!.FormField!.IsChecked.Should().BeFalse();
            },
            CancellationToken.None);

    [Fact]
    public async Task Legacy_dropdown_automation_selects_only_existing_entries_and_undoes() =>
        await Session.Dispatch(
            () =>
            {
                var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.DropDown, "Colour") with
                {
                    DropDownEntries = ["Red", "Blue"],
                    DropDownResult = 0
                };
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run("Red") { ComplexField = new ComplexField("FORMDROPDOWN", FormField: field) });
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(paragraph);
                var view = new DocumentView();
                view.LoadDocument(document);
                view.SetProtection(ProtectionMode.FillingForms);
                var peer = Descendants(view.CreateAutomationPeerForTests()).Single(p => p.GetName() == "Colour, drop-down list");
                var value = peer.GetProvider<IValueProvider>()!;
                value.IsReadOnly.Should().BeFalse();
                var invalid = () => value.SetValue("Green");
                invalid.Should().Throw<NotSupportedException>();
                paragraph.PlainText.Should().Be("Red");
                value.SetValue("Blue");
                paragraph.PlainText.Should().Be("Blue");
                paragraph.Runs[0].ComplexField!.FormField!.SelectedIndex.Should().Be(1);
                view.Undo();
                paragraph.PlainText.Should().Be("Red");
                paragraph.Runs[0].ComplexField!.FormField!.SelectedIndex.Should().Be(0);
            },
            CancellationToken.None);

    [Fact]
    public async Task Header_table_fields_use_their_flat_story_addresses_for_automation() =>
        await Session.Dispatch(
            () =>
            {
                var table = Table.Create(1, 3);
                table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.PlainTextControl("Left", alias: "Left"));
                table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(Run.PlainTextControl("Middle", alias: "Middle"));
                table.Rows[0].Cells[2].Paragraphs[0].Runs.Add(Run.CheckBoxControl(@checked: false, alias: "Right"));
                var story = new HeaderFooter { Table = table };
                foreach (var cell in table.Rows[0].Cells)
                    story.Paragraphs.AddRange(cell.Paragraphs);
                var document = TextDocument.CreateEmpty();
                document.FinalSectionHeadersFooters.Header = story;
                var view = new DocumentView();
                view.LoadDocument(document);
                var peers = Descendants(view.CreateAutomationPeerForTests()).ToArray();
                var middle = peers.Single(p => p.GetName() == "Middle, plain-text field").GetProvider<IValueProvider>()!;
                middle.IsReadOnly.Should().BeFalse();
                middle.SetValue("Updated");
                table.Rows[0].Cells[1].PlainText.Should().Be("Updated");
                table.Rows[0].Cells[0].PlainText.Should().Be("Left");
                var right = peers.Single(p => p.GetName() == "Right, check box").GetProvider<IToggleProvider>()!;
                right.Toggle();
                table.Rows[0].Cells[2].Paragraphs[0].Runs.Single(r => r.Control is not null).Control!.Checked
                    .Should().BeTrue();
                view.Undo();
                view.Undo();
                table.Rows[0].Cells[1].PlainText.Should().Be("Middle");
                table.Rows[0].Cells[2].Paragraphs[0].Runs.Single(r => r.Control is not null).Control!.Checked
                    .Should().BeFalse();
            },
            CancellationToken.None);

    [Fact]
    public async Task Setting_a_text_field_value_uses_the_undoable_editor_command() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.PlainTextControl("Bob", alias: "Applicant"));
                var value = FindContentControlPeer(view)!.GetProvider<IValueProvider>()!;
                value.SetValue("Alice");
                LiveField(view).Text.Should().Be("Alice");
                view.CanUndo.Should().BeTrue();
                view.Undo();
                LiveField(view).Text.Should().Be("Bob");
            },
            CancellationToken.None);

    [Fact]
    public async Task Setting_a_nested_text_field_value_does_not_modify_the_outer_cell() =>
        await Session.Dispatch(
            () =>
            {
                var outer = Table.Create(1, 1);
                var inner = Table.Create(1, 1);
                outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.PlainTextControl("Outer", alias: "Outer"));
                inner.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.PlainTextControl("Inner", alias: "Inner"));
                outer.Rows[0].Cells[0].NestedTables.Add(inner);
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(outer);
                var view = new DocumentView();
                view.LoadDocument(document);
                var peer = Descendants(view.CreateAutomationPeerForTests()).Single(p => p.GetName() == "Inner, plain-text field");
                peer.GetProvider<IValueProvider>()!.SetValue("Updated");
                inner.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("Updated");
                outer.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("Outer");
                view.Undo();
                inner.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("Inner");
            },
            CancellationToken.None);

    [Fact]
    public async Task Setting_a_locked_text_field_value_is_rejected() =>
        await Session.Dispatch(
            () =>
            {
                var field = Run.PlainTextControl("Bob", alias: "Applicant");
                field.Control = field.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var view = LoadFieldDocument(field);
                var value = FindContentControlPeer(view)!.GetProvider<IValueProvider>()!;
                value.IsReadOnly.Should().BeTrue();
                var set = () => value.SetValue("Alice");
                set.Should().Throw<NotSupportedException>();
                LiveField(view).Text.Should().Be("Bob");
            },
            CancellationToken.None);

    [Fact]
    public async Task Toggling_a_nested_check_box_targets_the_nested_field_and_can_be_undone() =>
        await Session.Dispatch(
            () =>
            {
                var outer = Table.Create(1, 1);
                var middle = Table.Create(1, 1);
                var inner = Table.Create(1, 1);
                var decoy = Run.CheckBoxControl(@checked: false, alias: "Outer");
                var field = Run.CheckBoxControl(@checked: false, alias: "Inner");
                outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(decoy);
                inner.Rows[0].Cells[0].Paragraphs[0].Runs.Add(field);
                middle.Rows[0].Cells[0].NestedTables.Add(inner);
                outer.Rows[0].Cells[0].NestedTables.Add(middle);
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(outer);
                var view = new DocumentView();
                view.LoadDocument(document);
                var root = view.CreateAutomationPeerForTests();
                var peer = Descendants(root).Single(p => p.GetName() == "Inner, check box");
                peer.GetProvider<IToggleProvider>()!.Toggle();
                outer.Rows[0].Cells[0].Paragraphs[0].Runs.Single(r => r.Control is not null).Control!.Checked
                    .Should().BeFalse();
                inner.Rows[0].Cells[0].Paragraphs[0].Runs.Single(r => r.Control is not null).Control!.Checked
                    .Should().BeTrue();
                view.Undo();
                inner.Rows[0].Cells[0].Paragraphs[0].Runs.Single(r => r.Control is not null).Control!.Checked
                    .Should().BeFalse();
            },
            CancellationToken.None);

    [Fact]
    public async Task A_text_field_offers_no_toggle_pattern_and_a_locked_check_box_refuses() =>
        await Session.Dispatch(
            () =>
            {
                var text = LoadFieldDocument(Run.PlainTextControl("Bob", alias: "Applicant"));
                FindContentControlPeer(text)!.GetProvider<IToggleProvider>()
                    .Should().BeNull("a text field has no on/off state to advertise");

                var locked = Run.CheckBoxControl(@checked: false, alias: "Reviewed");
                locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var lockedView = LoadFieldDocument(locked);

                var toggle = () => FindContentControlPeer(lockedView)!.GetProvider<IToggleProvider>()!.Toggle();

                toggle.Should().Throw<NotSupportedException>(
                    "automation must not bypass the lock the editor enforces");
                LiveField(lockedView).Control!.Checked.Should().BeFalse();
            },
            CancellationToken.None);

    [Fact]
    public async Task Date_picker_automation_formats_valid_dates_and_undoes() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.DatePickerControl("2027-01-05", alias: "Due", dateFormat: "yyyy-MM-dd"));
                view.SetProtection(ProtectionMode.FillingForms);
                var value = FindContentControlPeer(view)!.GetProvider<IValueProvider>()!;
                value.IsReadOnly.Should().BeFalse();
                var invalid = () => value.SetValue("not a date");
                invalid.Should().Throw<NotSupportedException>();
                value.SetValue("2027-02-14");
                LiveField(view).Text.Should().Be("2027-02-14");
                view.Undo();
                LiveField(view).Text.Should().Be("2027-01-05");

                var locked = Run.DatePickerControl("2027-01-05", dateFormat: "yyyy-MM-dd");
                locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var lockedValue = FindContentControlPeer(LoadFieldDocument(locked))!.GetProvider<IValueProvider>()!;
                lockedValue.IsReadOnly.Should().BeTrue();
                var set = () => lockedValue.SetValue("2027-02-14");
                set.Should().Throw<NotSupportedException>();
            },
            CancellationToken.None);

    [Fact]
    public async Task Drop_down_automation_selects_only_list_entries_and_undoes() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.DropDownListControl(
                    [new ContentControlListItem("Red", "R"), new ContentControlListItem("Blue", "B")],
                    alias: "Colour"));
                view.SetProtection(ProtectionMode.FillingForms);
                var value = FindContentControlPeer(view)!.GetProvider<IValueProvider>()!;
                value.IsReadOnly.Should().BeFalse();
                var invalid = () => value.SetValue("Green");
                invalid.Should().Throw<NotSupportedException>();
                value.SetValue("Blue");
                LiveField(view).Text.Should().Be("Blue");
                view.Undo();
                LiveField(view).Text.Should().NotBe("Blue");

                var locked = Run.DropDownListControl([new ContentControlListItem("Red", "R")], alias: "Locked");
                locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var lockedValue = FindContentControlPeer(LoadFieldDocument(locked))!.GetProvider<IValueProvider>()!;
                lockedValue.IsReadOnly.Should().BeTrue();
                var set = () => lockedValue.SetValue("Red");
                set.Should().Throw<NotSupportedException>();
            },
            CancellationToken.None);

    [Fact]
    public async Task A_drop_down_field_reports_as_a_combo_box() =>
        await Session.Dispatch(
            () =>
            {
                var view = LoadFieldDocument(Run.DropDownListControl(
                    [new ContentControlListItem("Red", "R")],
                    alias: "Colour"));

                FindContentControlPeer(view)!.GetAutomationControlType()
                    .Should().Be(AutomationControlType.ComboBox);
            },
            CancellationToken.None);

    [Fact]
    public async Task A_field_the_document_will_not_let_the_user_edit_reports_read_only() =>
        await Session.Dispatch(
            () =>
            {
                var locked = Run.PlainTextControl("Bob", alias: "Applicant");
                locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var view = LoadFieldDocument(locked);

                var field = FindContentControlPeer(view);

                field!.GetProvider<IValueProvider>()!.IsReadOnly.Should().BeTrue(
                    "announcing a locked field as editable invites the user to type what the document refuses");
                field.GetHelpText().Should().Be("Plain-text field, locked");
            },
            CancellationToken.None);

    [Fact]
    public async Task Moving_the_caret_into_a_field_announces_which_field_it_is() =>
        await Session.Dispatch(
            () =>
            {
                var locked = Run.PlainTextControl("Bob", alias: "Applicant");
                locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
                var view = LoadFieldDocument(locked);

                view.MoveCaretToBlockForTest(0, 0);
                var outsideStatus = view.AutomationSelectionStatus();
                view.MoveCaretToBlockForTest(0, 7);
                var insideStatus = view.AutomationSelectionStatus();

                outsideStatus.Should().StartWith("Caret ", "ordinary body text keeps the existing status");
                insideStatus.Should().StartWith(
                    "Applicant, plain-text field, Plain-text field, locked; ",
                    "being in a form field — and that it is locked — leads the announcement");
                insideStatus.Should().Contain("paragraph 1 of 1", "the positional status still follows");
            },
            CancellationToken.None);

    private static Run LiveField(DocumentView view) =>
        view.Document.Paragraphs.SelectMany(paragraph => paragraph.Runs).Single(run => run.Control is not null);

    private static AutomationPeer? FindContentControlPeer(DocumentView view)
    {
        var root = view.CreateAutomationPeerForTests();
        return Descendants(root).FirstOrDefault(peer =>
            peer.GetClassName() == "Document" + DocumentAccessibilityNodeKind.ContentControl);
    }

    private static IEnumerable<AutomationPeer> Descendants(AutomationPeer peer)
    {
        foreach (var child in peer.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static DocumentView LoadFieldDocument(Run control)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Name: "));
        paragraph.Runs.Add(control);
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 1200));
        return view;
    }
}
