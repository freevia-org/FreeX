using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPermissionRangeTests
{
    private const string W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}";

    private static TextDocument Document(string group = "everyone", bool malformed = false)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.AddRange([new Run("locked "), new Run("editable"), new Run(" tail")]);
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
            [new(W + "id", "7"), new(W + "edGrp", group)]));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.End, 2,
            [new(W + "id", malformed ? "8" : "7")]));
        document.Blocks.Add(paragraph);
        document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        return document;
    }

    [Fact]
    public async Task Interior_typing_preserves_markers_and_does_not_apply_to_locked_text_or_edges()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var view = new DocumentView();
            view.LoadDocument(document);
            var paragraph = (Paragraph)document.Blocks[0];
            var markers = paragraph.PermissionBoundaries.ToArray();

            view.MoveCaretToBlock(0, 7); // start of grant
            view.InsertText("X");
            view.MoveCaretToBlock(0, 15); // end of grant
            view.InsertText("X");
            view.MoveCaretToBlock(0, 2); // outside grant
            view.InsertText("X");
            Assert.Equal("locked editable tail", paragraph.PlainText);

            view.MoveCaretToBlock(0, 10);
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" });
            view.InsertText("Y");
            Assert.Equal("locked ediXYtable tail", paragraph.PlainText);
            Assert.Equal(markers, paragraph.PermissionBoundaries);
            var planner = PermissionRangeEditPlanner.Build([paragraph]);
            Assert.True(planner.IsValid);
            Assert.True(planner.ContainsMutation(new(0, 10), new(0, 10)));
            Assert.False(planner.ContainsMutation(new(0, 17), new(0, 17)));
        }));
    }

    [Theory]
    [InlineData("administrators", false, false)]
    [InlineData("everyone", true, false)]
    [InlineData("everyone", false, true)]
    public async Task Unsupported_or_final_grants_do_not_allow_typing(string group, bool malformed, bool final)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document(group, malformed);
            document.MarkedAsFinal = final;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" });
            Assert.Equal("locked editable tail", ((Paragraph)document.Blocks[0]).PlainText);
        }));
    }

    [Fact]
    public async Task Nonparagraph_story_and_structural_text_fail_closed()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            document.Blocks.Add(new Table());
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            Assert.Equal("locked editable tail", ((Paragraph)document.Blocks[0]).PlainText);

            document.Blocks.RemoveAt(1);
            view.InsertText("\n");
            Assert.Equal("locked editable tail", ((Paragraph)document.Blocks[0]).PlainText);
        }));
    }

    [Fact]
    public async Task Multi_paragraph_grant_is_revalidated_after_each_edit()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var first = (Paragraph)document.Blocks[0];
            first.PermissionBoundaries.RemoveAt(1);
            var second = new Paragraph("second paragraph");
            second.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.End, 1,
                [new(W + "id", "7")]));
            document.Blocks.Add(second);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(1, 6);
            view.InsertText("X");
            view.InsertText("Y");
            Assert.Equal("secondXY paragraph", second.PlainText);
            view.MoveCaretToBlock(1, second.PlainText.Length);
            view.InsertText("Z");
            Assert.Equal("secondXY paragraph", second.PlainText);
            Assert.True(PermissionRangeEditPlanner.Build([first, second]).IsValid);
        }));
    }

    [Fact]
    public async Task Unicode_elements_and_nonordinary_runs_are_not_split()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            paragraph.Runs[1].Text = "a\u0301bc";
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 8); // between base and combining mark
            view.InsertText("X");
            Assert.Equal("locked a\u0301bc tail", paragraph.PlainText);
            view.MoveCaretToBlock(0, 9);
            view.InsertText("X");
            Assert.Equal("locked a\u0301Xbc tail", paragraph.PlainText);
            paragraph.Runs[1].Control = new ContentControl(ContentControlKind.PlainText);
            view.InsertText("Y");
            Assert.Equal("locked a\u0301Xbc tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Named_grants_and_other_protection_modes_are_not_permission_exceptions()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            paragraph.PermissionBoundaries[0] = new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
                [new(W + "id", "7"), new(W + "ed", "editor@example.invalid")]);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            Assert.Equal("locked editable tail", paragraph.PlainText);
            paragraph.PermissionBoundaries[0] = new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
                [new(W + "id", "7"), new(W + "edGrp", "everyone")]);
            view.SetProtection(ProtectionMode.CommentsOnly);
            view.InsertText("X");
            view.SetProtection(ProtectionMode.FillingForms);
            view.InsertText("X");
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Selection_replacement_and_deletion_preserve_markers(bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var markers = paragraph.PermissionBoundaries.ToArray();
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, reverse ? 12 : 9);
            for (var i = 0; i < 3; i++)
                view.MoveCaret(reverse ? -1 : 1, extend: true);
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Q" });
            Assert.Equal("locked edQble tail", paragraph.PlainText);
            Assert.Equal(markers, paragraph.PermissionBoundaries);

            view.MoveCaretToBlock(0, 10);
            view.Backspace();
            Assert.Equal("locked edble tail", paragraph.PlainText);
            Assert.Equal(markers, paragraph.PermissionBoundaries);
            Assert.True(PermissionRangeEditPlanner.Build([paragraph]).IsValid);

            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked edQble tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
            Assert.True(view.CanRedo);
            view.Redo();
            Assert.Equal("locked edQble tail", paragraph.PlainText);
            view.Redo();
            Assert.Equal("locked edble tail", paragraph.PlainText);
            Assert.Equal(markers, paragraph.PermissionBoundaries);
        }));
    }

    [Fact]
    public async Task Selected_delete_and_forward_delete_stay_inside_the_grant()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 9);
            view.MoveCaret(1, extend: true);
            view.MoveCaret(1, extend: true);
            Assert.True(view.TryDeleteSelection());
            Assert.Equal("locked edable tail", paragraph.PlainText);

            view.MoveCaretToBlock(0, 9);
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
            Assert.Equal("locked edble tail", paragraph.PlainText);

            // Removing the first character would end at the grant boundary.
            view.MoveCaretToBlock(0, 8);
            view.Backspace();
            Assert.Equal("locked edble tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Cross_run_and_boundary_selections_are_rejected()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            paragraph.Runs[1].Text = "edit";
            paragraph.Runs.Insert(2, new Run("able"));
            paragraph.PermissionBoundaries[1] = paragraph.PermissionBoundaries[1] with { RunIndex = 3 };
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.MoveCaret(1, extend: true);
            view.MoveCaret(1, extend: true);
            view.InsertText("X");
            Assert.False(view.TryDeleteSelection());
            view.Backspace();
            Assert.Equal("locked editable tail", paragraph.PlainText);

            view.MoveCaretToBlock(0, 7);
            view.MoveCaret(1, extend: true);
            view.InsertText("X");
            Assert.False(view.TryDeleteSelection());
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }
    [Fact]
    public async Task History_rechecks_grant_and_leaves_stacks_unchanged_on_rejection()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            var grant = paragraph.PermissionBoundaries[0];
            paragraph.PermissionBoundaries[0] = new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
                [new(W + "id", "7"), new(W + "edGrp", "administrators")]);
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            paragraph.PermissionBoundaries[0] = grant;
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
            paragraph.PermissionBoundaries[0] = new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
                [new(W + "id", "7"), new(W + "edGrp", "administrators")]);
            Assert.False(view.CanRedo);
            view.Redo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
            paragraph.PermissionBoundaries[0] = grant;
            Assert.True(view.CanRedo);
            view.Redo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task History_rejects_stale_run_and_changed_protection_without_consuming_entry()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            var run = paragraph.Runs[1];
            var text = run.Text;
            run.Text = "changed";
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("changed", paragraph.Runs[1].Text);
            run.Text = text;
            var marker = paragraph.PermissionBoundaries[0];
            paragraph.PermissionBoundaries[0] = marker with { };
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal(text, paragraph.Runs[1].Text);
            paragraph.PermissionBoundaries[0] = marker;
            var protection = document.Protection;
            document.Protection = protection with { SpinCount = protection.SpinCount + 1 };
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal(text, paragraph.Runs[1].Text);
            document.Protection = protection;
            document.MarkedAsFinal = true;
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal(text, paragraph.Runs[1].Text);
            document.MarkedAsFinal = false;
            document.TrackRevisions = true;
            Assert.False(view.CanUndo);
            view.Undo();
            document.TrackRevisions = false;
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Ordinary_history_above_a_permission_edit_is_not_authorized()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            view.SetProtection(ProtectionMode.None);
            view.MoveCaretToBlock(0, 2);
            view.InsertText("Y");
            view.SetProtection(ProtectionMode.ReadOnly);
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("loYcked ediXtable tail", paragraph.PlainText);
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            view.SetProtection(ProtectionMode.ReadOnly);
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Removing_protection_allows_history_but_changed_protection_does_not()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var protection = document.Protection;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            view.InsertText("X");
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
            Assert.True(view.CanRedo);
            view.Redo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);

            document.Protection = protection with { SpinCount = protection.SpinCount + 1 };
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            view.SetProtection(ProtectionMode.CommentsOnly);
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            document.Protection = protection;
            Assert.True(view.CanUndo);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    private static void Type(DocumentView view, string text) =>
        view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });

    [Fact]
    public async Task Adjacent_permission_typing_is_one_guarded_history_entry()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var markers = paragraph.PermissionBoundaries.ToArray();
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            Type(view, "X");
            Type(view, "Y");
            Type(view, "Z");
            Assert.Equal("locked ediXYZtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
            Assert.False(view.CanUndo);
            view.Redo();
            Assert.Equal("locked ediXYZtable tail", paragraph.PlainText);
            Assert.Equal(markers, paragraph.PermissionBoundaries);
        }));
    }

    [Fact]
    public async Task Losing_focus_breaks_permission_typing()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            Type(view, "X");
            view.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
            Type(view, "Y");
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Navigation_selection_and_protection_break_permission_typing()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            Type(view, "X");
            view.MoveCaret(-1, false);
            view.MoveCaret(1, false);
            Type(view, "Y");
            view.SetProtection(ProtectionMode.None);
            view.SetProtection(ProtectionMode.ReadOnly);
            Type(view, "Z");
            view.MoveCaret(-1, true);
            Type(view, "Q");
            Assert.Equal("locked ediXYQtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked ediXYZtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked ediXYtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Permission_typing_timeout_and_changed_grant_do_not_join()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = (Paragraph)document.Blocks[0];
            var view = new DocumentView();
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, 10);
            Type(view, "X");
            System.Threading.Thread.Sleep(1100);
            Type(view, "Y");
            var grant = paragraph.PermissionBoundaries[0];
            paragraph.PermissionBoundaries[0] = new PermissionBoundary(BookmarkBoundaryKind.Start, 1,
                [new(W + "id", "7"), new(W + "edGrp", "administrators")]);
            Type(view, "Z");
            Assert.False(view.CanUndo);
            view.Undo();
            Assert.Equal("locked ediXYtable tail", paragraph.PlainText);
            paragraph.PermissionBoundaries[0] = grant;
            view.Undo();
            Assert.Equal("locked ediXtable tail", paragraph.PlainText);
            view.Undo();
            Assert.Equal("locked editable tail", paragraph.PlainText);
        }));
    }

    private sealed class CommandContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }

    [Fact]
    public void Joining_applied_permission_inserts_checks_witnesses_and_mints_a_new_history_stamp()
    {
        var document = Document();
        var paragraph = (Paragraph)document.Blocks[0];
        var bus = new DocumentCommandBus(new CommandContext(document));
        bus.Execute(new PermissionRangeTextCommand(document, 0, 1, 3, 0, "X"));
        var firstStamp = bus.HistoryVersion;
        bus.Execute(new PermissionRangeTextCommand(document, 0, 1, 4, 0, "Y"));
        var secondStamp = bus.HistoryVersion;
        IDocumentCommand? Join(IDocumentCommand first, IDocumentCommand last) =>
            first is PermissionRangeTextCommand a && last is PermissionRangeTextCommand b
                ? PermissionRangeTextCommand.TryJoinInsert(a, b, document) : null;

        var marker = paragraph.PermissionBoundaries[0];
        paragraph.PermissionBoundaries[0] = marker with { };
        Assert.False(bus.TryJoinAppliedTyping(firstStamp, secondStamp, Join));
        Assert.Equal(secondStamp, bus.HistoryVersion);
        Assert.False(bus.CanRedo);
        paragraph.PermissionBoundaries[0] = marker;
        Assert.False(bus.TryJoinAppliedTyping(firstStamp + 100, secondStamp, Join));
        Assert.Equal(secondStamp, bus.HistoryVersion);
        Assert.True(bus.TryJoinAppliedTyping(firstStamp, secondStamp, Join));
        var joinedStamp = bus.HistoryVersion;
        Assert.NotEqual(firstStamp, joinedStamp);
        Assert.NotEqual(secondStamp, joinedStamp);
        bool UndoAllowed(IDocumentCommand command, IDocumentCommandContext context) =>
            command is PermissionRangeTextCommand edit && edit.CanUndo(context.Document);
        bool RedoAllowed(IDocumentCommand command, IDocumentCommandContext context) =>
            command is PermissionRangeTextCommand edit && edit.CanRedo(context.Document);
        Assert.True(bus.TryUndoAuthorized(UndoAllowed));
        Assert.Equal("locked editable tail", paragraph.PlainText);
        Assert.False(bus.CanUndo);
        Assert.True(bus.TryRedoAuthorized(RedoAllowed));
        Assert.Equal("locked ediXYtable tail", paragraph.PlainText);
        Assert.Equal(joinedStamp, bus.HistoryVersion);
    }

}
