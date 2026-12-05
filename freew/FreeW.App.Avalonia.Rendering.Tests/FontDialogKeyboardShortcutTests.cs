using System.Text.Json;
using System.Runtime.ExceptionServices;
using Xunit.Abstractions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;
using FreeW.Core.IO;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontDialogKeyboardShortcutTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true, KeyModifiers.Meta, true)]
    [InlineData(true, KeyModifiers.Control, false)]
    [InlineData(true, KeyModifiers.None, false)]
    [InlineData(true, KeyModifiers.Meta | KeyModifiers.Shift, false)]
    [InlineData(true, KeyModifiers.Meta | KeyModifiers.Alt, false)]
    [InlineData(true, KeyModifiers.Meta | KeyModifiers.Shift | KeyModifiers.Alt, false)]
    [InlineData(true, KeyModifiers.Control | KeyModifiers.Meta, false)]
    [InlineData(true, KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift, false)]
    [InlineData(false, KeyModifiers.Control, true)]
    [InlineData(false, KeyModifiers.Meta, false)]
    [InlineData(false, KeyModifiers.None, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Shift, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Alt, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Meta, false)]
    [InlineData(false, KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift, false)]
    public void NativeModifierPolicyKeepsCommandAndPhysicalControlDistinct(
        bool isMacOS, KeyModifiers modifiers, bool expected) =>
        FreeWKeyboardGestures.IsFontDialog(new KeyEventArgs { Key = Key.D, KeyModifiers = modifiers }, isMacOS)
            .Should().Be(expected);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeFontGestureDoesNotAliasOtherKeysOrCommandRedo(bool isMacOS)
    {
        var args = new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift };
        FreeWKeyboardGestures.IsFontDialog(args, isMacOS).Should().BeFalse();
        FreeWKeyboardGestures.IsCommandRedo(args).Should().BeTrue();
    }

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    public Task NativePrimaryOpensExistingDialogForTheSelectedTextOwnerAndCancelPreservesIt(string surface) =>
        InWindow(window =>
        {
            var document = BaseDocument();
            var target = TargetParagraph();
            if (surface == "body") document.Blocks.Add(target);
            else
            {
                document.Blocks.Add(new Paragraph { Runs = { new Run("outer sentinel", Format(14)) } });
                if (surface == "cell") document.Blocks.Add(TableWith(target));
                else document.Header = new HeaderFooter { Paragraphs = { target } };
            }
            Load(window, document);
            var editor = window.Editor;
            if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
            else if (surface == "header") editor.PlaceCaretInHeaderFooter(false, 0, 0);
            editor.FindNext("target").Should().BeTrue();
            editor.SelectedText.Should().Be("target");
            Focus(window, editor);
            AssertSelectedTargetSourceAndDialogSeed(editor);
            var before = Snapshot(editor);

            Press(window, Primary);

            var dialog = OwnedFontDialog(window);
            SizeBox(dialog).Text.Should().Be("22");
            Cancel(dialog);
            Snapshot(editor).Should().BeEquivalentTo(before);
        });

    [Theory]
    [InlineData("wrong-primary")]
    [InlineData("shift")]
    [InlineData("alt")]
    [InlineData("both-primary")]
    [InlineData("shift-alt")]
    public Task OtherNativeChordsDoNotOpenFontOrMutateTheSelection(string variant) => InWindow(window =>
    {
        Load(window, DocumentWithTarget());
        window.Editor.FindNext("target").Should().BeTrue(); Focus(window, window.Editor);
        var before = Snapshot(window.Editor);
        var modifiers = variant switch
        {
            "wrong-primary" => OperatingSystem.IsMacOS() ? RawInputModifiers.Control : RawInputModifiers.Meta,
            "shift" => Primary | RawInputModifiers.Shift,
            "alt" => Primary | RawInputModifiers.Alt,
            "both-primary" => RawInputModifiers.Control | RawInputModifiers.Meta,
            _ => Primary | RawInputModifiers.Shift | RawInputModifiers.Alt,
        };

        Press(window, modifiers);

        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        Snapshot(window.Editor).Should().BeEquivalentTo(before);
    });

    [Fact]
    public Task FocusedRibbonTextInputCannotFallBackToAStaleDocumentSelection() => InWindow(window =>
    {
        Load(window, DocumentWithTarget());
        window.Editor.FindNext("target").Should().BeTrue(); Focus(window, window.Editor);
        SelectTab(window, "home");
        var combo = window.GetVisualDescendants().OfType<ComboBox>()
            .Single(control => Equals(control.Tag, "freew.font-family") && control.IsVisible);
        combo.IsEditable.Should().BeTrue(); combo.ApplyTemplate(); window.UpdateLayout();
        var input = combo.GetVisualDescendants().OfType<TextBox>()
            .Single(control => control.Name == "PART_EditableTextBox" && control.IsVisible);
        input.IsVisible.Should().BeTrue(); input.IsEnabled.Should().BeTrue();
        input.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
        var before = Snapshot(window.Editor);

        Press(window, Primary);

        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        Snapshot(window.Editor).Should().BeEquivalentTo(before);
    });

    [Fact]
    public Task ReadOnlyNestedFindCueCannotOpenFontForTheOuterBody() => InWindow(window =>
    {
        var document = BaseDocument();
        var outerBody = new Paragraph { Runs = { new Run("outer sentinel", Format(14)) } };
        document.Blocks.Add(outerBody);
        var protectedChild = TargetParagraph();
        protectedChild.BlockContentControl = new(BlockContentControlKind.Group,
            Tag: "protected-nested-child", LockMode: ContentControlLockMode.ContentLocked);
        var nested = TableWith(protectedChild); var outer = TableWith(new Paragraph("outer cell"));
        // Missing hints are legal model-builder input: the nested child precedes the final paragraph.
        outer.Rows[0].Cells[0].NestedTables.Add(nested);
        document.Blocks.Add(outer); Load(window, document);
        var editor = window.Editor;
        editor.FindNext("outer sentinel").Should().BeTrue();
        editor.IsEditingLocked.Should().BeFalse("only the nested child is protected");
        editor.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue("the stale outer body remains editable");
        editor.FindNext("target").Should().BeTrue(); editor.SelectedText.Should().Be("target");
        editor.TryGetDisplaySelectionProjection(out var source, out var selection).Should().BeTrue();
        source.Should().BeSameAs(protectedChild); selection.SelectedText.Should().Be("target");
        editor.CaretTableCell()!.Value.Table.Should().BeSameAs(nested);
        protectedChild.BlockContentControl.LockMode.Should().Be(ContentControlLockMode.ContentLocked);
        Focus(window, editor);
        editor.CanOpenFontDialogForCurrentTextTarget().Should().BeFalse();
        var before = Snapshot(editor); var childBefore = JsonSerializer.Serialize(protectedChild);
        var outerBefore = JsonSerializer.Serialize(outerBody);

        Press(window, Primary);

        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        editor.TryGetDisplaySelectionProjection(out var afterSource, out var afterSelection).Should().BeTrue();
        afterSource.Should().BeSameAs(protectedChild); afterSelection.SelectedText.Should().Be("target");
        JsonSerializer.Serialize(protectedChild).Should().Be(childBefore);
        JsonSerializer.Serialize(outerBody).Should().Be(outerBefore);
        outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().BeEmpty();
        Snapshot(editor).Should().BeEquivalentTo(before);
    });

    [Fact]
    public Task LockedDocumentTextDoesNotOpenTheFormattingDialog() => InWindow(window =>
    {
        Load(window, DocumentWithTarget());
        var editor = window.Editor; editor.FindNext("target").Should().BeTrue();
        editor.SetProtection(ProtectionMode.ReadOnly); editor.IsEditingLocked.Should().BeTrue();
        Focus(window, editor); var before = Snapshot(editor);

        Press(window, Primary);

        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        Snapshot(editor).Should().BeEquivalentTo(before);
    });

    [Fact]
    public Task EligibilityRefusesAnInvalidOrderedOwnerAfterAValidSetupAndRecoversAfterRepair() => InWindow(window =>
    {
        var document = BaseDocument();
        document.Blocks.Add(new Paragraph("outer sentinel"));
        document.Header = HeaderFooter.FromOrderedBlocks(new Block[] { TableWith(TargetParagraph()) });
        Load(window, document); var editor = window.Editor;
        editor.PlaceCaretInHeaderFooter(false, 0, 0); Focus(window, editor);
        HeaderFooter.ValidateOrderedDocumentOwnership(editor.Document);
        editor.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
        var sharedTable = (Table)editor.Document.Header!.OrderedBlocks!.Single();
        editor.Document.Blocks.Add(sharedTable); // Explicit public corruption only after proving the valid owner.
        try
        {
            Action validate = () => HeaderFooter.ValidateOrderedDocumentOwnership(editor.Document);
            validate.Should().Throw<HeaderFooterIntegrityException>();
            editor.CanOpenFontDialogForCurrentTextTarget().Should().BeFalse();
            editor.CanUndo.Should().BeFalse();
            window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        }
        finally { editor.Document.Blocks.Remove(sharedTable); }
        HeaderFooter.ValidateOrderedDocumentOwnership(editor.Document);
        editor.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
    });

    [Fact]
    public Task DrawingSelectionIsRefusedButActualShapeTextUsesItsOwnDialogSeed() => InWindow(window =>
    {
        var document = BaseDocument();
        var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
        {
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront },
        };
        shape.TextParagraphs.Add(new Paragraph { Runs = { new Run("shape target", Format(26)) } });
        var paragraph = new Paragraph { Runs = { new Run("outer sentinel", Format(14)) } };
        paragraph.Runs.Add(new Run(shape.PlainText) { Shape = shape }); document.Blocks.Add(paragraph);
        Load(window, document); var editor = window.Editor;
        editor.SelectFloating(0, 1); Focus(window, editor);
        editor.SelectedDrawingObjectInfo.Should().NotBeNull(); editor.ShapeTextCaretInfo.Should().BeNull();
        var objectBefore = Snapshot(editor);

        Press(window, Primary);

        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        Snapshot(editor).Should().BeEquivalentTo(objectBefore);
        editor.EnterSelectedShapeTextEditing().Should().BeTrue(); editor.SelectAllText();
        editor.ShapeTextCaretInfo.Should().NotBeNull(); editor.SelectedText.Should().Be("shape target");
        Focus(window, editor); var textBefore = Snapshot(editor);

        Press(window, Primary);

        var dialog = OwnedFontDialog(window); SizeBox(dialog).Text.Should().Be("26"); Cancel(dialog);
        Snapshot(editor).Should().BeEquivalentTo(textBefore);
    });

    [Fact]
    public Task FocusedSplitEditorOwnsKeyboardAndRibbonAndInvalidLastOwnerDoesNotRetryBody() => InWindow(window =>
    {
        Load(window, DocumentWithTarget());
        window.Editor.FindNext("before").Should().BeTrue(); Focus(window, window.Editor);
        SelectTab(window, "view");
        var splitButton = window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(control => Equals(control.Tag, "freew.split-window") && control.IsVisible);
        splitButton.IsEnabled.Should().BeTrue(); splitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        var split = window.GetVisualDescendants().OfType<DocumentView>()
            .Single(editor => !ReferenceEquals(editor, window.Editor) && editor.IsVisible);
        split.FindNext("target").Should().BeTrue(); Focus(window, split);
        AssertSelectedTargetSourceAndDialogSeed(split);
        var bodyBefore = Snapshot(window.Editor); var splitBefore = Snapshot(split);

        Press(window, Primary);

        var dialog = OwnedFontDialog(window); SizeBox(dialog).Text.Should().Be("22"); Cancel(dialog);
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore); Snapshot(split).Should().BeEquivalentTo(splitBefore);
        Focus(window, split); SelectTab(window, "home");
        var launcher = window.GetVisualDescendants().OfType<Button>()
            .Single(control => Equals(control.Tag, "freew.font-dialog") && control.IsVisible);
        launcher.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(launcher);
        launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        dialog = OwnedFontDialog(window); SizeBox(dialog).Text.Should().Be("22"); Cancel(dialog);
        Focus(window, split); launcher.Focus().Should().BeTrue(); split.IsEnabled = false;
        launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SelectedNoteDraftOwnsFontDialogAndCancelPreservesBothHistories(bool endnote) => InWindow(window =>
    {
        var document = DocumentWithTarget();
        var source = TargetParagraph();
        source.StyleId = "NoteInheritedSize";
        document.Styles[source.StyleId] = new DocumentStyle
        {
            Id = source.StyleId, Name = "Note inherited size", Run = Format(22),
        };
        source.Runs[1].Formatting = source.Runs[1].Formatting with { FontSizePt = null };
        source.Runs[1].Formatting.FontSizePt.Should().BeNull("the actual dialog must resolve the note style");
        if (endnote) document.Endnotes[1] = new Endnote(1) { Content = { source } };
        else document.Footnotes[1] = new Footnote(1) { Content = { source } };
        ((Paragraph)document.Blocks[0]).Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        Load(window, document);
        window.Editor.FindNext("before").Should().BeTrue(); Focus(window, window.Editor);
        var bodyBefore = Snapshot(window.Editor); var raw = source.Runs.Select(run => run.Formatting).ToArray();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(!endnote, 1); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.FindNext("target").Should().BeTrue(); Focus(window, draft);
        var draftBefore = Snapshot(draft);

        Press(window, Primary);

        var dialog = OwnedFontDialog(window); SizeBox(dialog).Text.Should().Be("22"); Cancel(dialog);
        Snapshot(draft).Should().BeEquivalentTo(draftBefore);
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore);
        source.Runs.Select(run => run.Formatting).Should().Equal(raw);
        source.Runs[1].Formatting.FontSizePt.Should().BeNull("Cancel must not materialize the inherited size");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteFontRibbonUsesLiveOwnerForStateExecutionFocusAndChronologicalUndo(bool endnote) => InWindow(window =>
    {
        var document = DocumentWithTarget(); var source = TargetParagraph();
        source.Runs[1].HyperlinkUrl = "https://example.invalid/note";
        source.Runs[1].HyperlinkTooltip = "note tooltip";
        source.Runs[1].Formatting = source.Runs[1].Formatting with { LanguageTag = "en-US" };
        if (endnote) document.Endnotes[1] = new Endnote(1) { Content = { source } };
        else document.Footnotes[1] = new Footnote(1) { Content = { source } };
        ((Paragraph)document.Blocks[0]).Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        document.Footnotes[900] = new Footnote(900, "OTHER_FOOTNOTE");
        document.Endnotes[901] = new Endnote(901, "OTHER_ENDNOTE");
        var unrelatedBefore = JsonSerializer.Serialize(new { body = document.Blocks, footnote = document.Footnotes[900], endnote = document.Endnotes[901] });
        Load(window, document); window.Editor.FindNext("before").Should().BeTrue(); Focus(window, window.Editor);
        var bodyBefore = Snapshot(window.Editor); var raw = source.Runs.Select(run => run.Formatting).ToArray();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(!endnote, 1); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.FindNext("target").Should().BeTrue(); Focus(window, draft); SelectTab(window, "home");
        var bold = window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(button => Equals(button.Tag, "freew.bold") && button.IsVisible);
        bold.IsChecked.Should().BeFalse(); bold.Focus().Should().BeTrue();

        bold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();

        draft.GetSelectionFormatting().Run.Bold.Should().BeTrue(); bold.IsChecked.Should().BeTrue();
        AcceptedTarget().Formatting.Should().Be(raw[1] with { Bold = true });
        window.Editor.CanUndo.Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(draft);
        AssertBodyUnchanged();
        AssertAccepted();
        draft.SelectedText.Should().Be("target", "the next Font command must still address selected text");
        AssertBodyUnchanged();
        var size = window.GetVisualDescendants().OfType<ComboBox>()
            .Single(control => Equals(control.Tag, "freew.font-size") && control.IsVisible);
        size.Text.Should().Be("22", "ribbon state must come from the selected note run, not the body");
        var input = size.GetVisualDescendants().OfType<TextBox>().Single();
        draft.SelectedText.Should().Be("target", "typing format at a collapsed caret is not a selected-run edit");
        input.Focus().Should().BeTrue(); input.SelectAll(); window.KeyTextInput("24");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r"); Dispatcher.UIThread.RunJobs();
        draft.GetSelectionFormatting().Run.FontSizePt.Should().Be(24);
        draft.SelectedText.Should().Be("target");
        DraftTarget().Formatting.Should().Be(raw[1] with { Bold = true, FontSizePt = 24 },
            "the model run itself, not only pending typing format, must receive the selected size");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(draft);
        AssertAccepted(); AcceptedTarget().Formatting.Should().Be(raw[1] with { Bold = true, FontSizePt = 24 });
        // Both actual formatting commands remain independently undoable. Generic formatting
        // history may collapse selection, so inspect the model rather than a pending/caret seed.
        ObserveHistory("before-undo-size");
        window.Editor.Undo(); DraftTarget().Formatting.Should().Be(raw[1] with { Bold = true }); AssertAccepted();
        ObserveHistory("after-undo-size"); AssertBodyUnchanged();
        AcceptedTarget().Formatting.Should().Be(raw[1] with { Bold = true });
        window.Editor.Undo(); DraftTarget().Formatting.Should().Be(raw[1]); AssertAccepted();
        ObserveHistory("after-undo-bold"); AssertBodyUnchanged();
        AcceptedTarget().Formatting.Should().Be(raw[1]); window.Editor.CanUndo.Should().BeFalse();
        window.Editor.Redo(); DraftTarget().Formatting.Should().Be(raw[1] with { Bold = true }); AssertAccepted();
        ObserveHistory("after-redo-bold"); AssertBodyUnchanged();
        window.Editor.Redo(); DraftTarget().Formatting.Should().Be(raw[1] with { Bold = true, FontSizePt = 24 }); AssertAccepted();
        ObserveHistory("after-redo-size"); AssertBodyUnchanged();
        AssertBodyUnchanged();
        AssertAccepted();
        var accepted = Accepted();
        window.Editor.SelectedText.Should().Be(bodyBefore.Selection);
        var acceptedTarget = accepted.Runs.Single(run => run.Text == "target");
        acceptedTarget.Formatting.Should().Be(raw[1] with { Bold = true, FontSizePt = 24 });
        acceptedTarget.HyperlinkUrl.Should().Be("https://example.invalid/note");
        acceptedTarget.HyperlinkTooltip.Should().Be("note tooltip");
        using var package = new MemoryStream(); DocxWriter.Write(document, package); package.Position = 0;
        var reopened = DocxReader.Read(package);
        var saved = (endnote ? reopened.Endnotes[1].Content : reopened.Footnotes[1].Content)[0]
            .Runs.Single(run => run.Text == "target");
        saved.Formatting.Bold.Should().BeTrue(); saved.Formatting.FontSizePt.Should().Be(24);
        saved.Formatting.LanguageTag.Should().Be("en-US"); saved.HyperlinkUrl.Should().Be("https://example.invalid/note");
        saved.HyperlinkTooltip.Should().Be("note tooltip");

        Paragraph Accepted() => endnote ? document.Endnotes[1].Content[0] : document.Footnotes[1].Content[0];
        Run AcceptedTarget() => Accepted().Runs.Single(run => run.Text == "target");
        void AssertAccepted()
        {
            Accepted().Should().BeEquivalentTo((Paragraph)draft.Document.Blocks.Single());
            draft.CanUndo.Should().Be(window.Editor.CanUndo); draft.CanRedo.Should().Be(window.Editor.CanRedo);
            pane.GetVisualDescendants().OfType<Button>()
                .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
        }
        void ObserveHistory(string stage)
        {
            if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
            Directory.CreateDirectory(directory);
            var ownerState = Snapshot(window.Editor); var noteState = Snapshot(draft);
            File.WriteAllText(Path.Combine(directory, (endnote ? "endnote-" : "footnote-") + "font-history-" + stage + ".json"),
                JsonSerializer.Serialize(new
                {
                    stage, physicalInput = false,
                    owner = new { ownerState.Text, ownerState.Selection, ownerState.Formatting, ownerState.CanUndo, ownerState.CanRedo },
                    note = new { noteState.Text, noteState.Selection, noteState.Formatting, noteState.CanUndo, noteState.CanRedo },
                    accepted = Accepted(),
                    ownerFocused = ReferenceEquals(window.FocusManager!.GetFocusedElement(), window.Editor),
                    noteFocused = ReferenceEquals(window.FocusManager!.GetFocusedElement(), draft),
                }, new JsonSerializerOptions { WriteIndented = true }));
        }
        void AssertBodyUnchanged()
        {
            JsonSerializer.Serialize(new { body = document.Blocks, footnote = document.Footnotes[900], endnote = document.Endnotes[901] })
                .Should().Be(unrelatedBefore);
            var current = Snapshot(window.Editor);
            current.Should().BeEquivalentTo(bodyBefore with { CanUndo = current.CanUndo, CanRedo = current.CanRedo });
        }
        Run DraftTarget() => ((Paragraph)draft.Document.Blocks.Single()).Runs.Single(run => run.Text == "target");
    });

    [Fact]
    public Task SwitchingSelectedNoteWhileFontIsOpenRefusesTheCapturedDraftTarget() => InWindow(window =>
    {
        var document = DocumentWithTarget();
        document.Footnotes[1] = new Footnote(1) { Content = { TargetParagraph() } };
        document.Footnotes[2] = new Footnote(2, "second note");
        ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(1));
        ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(2));
        Load(window, document); var bodyBefore = Snapshot(window.Editor);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 1); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.FindNext("target").Should().BeTrue(); Focus(window, draft); Press(window, Primary);
        var dialog = OwnedFontDialog(window); SizeBox(dialog).Text = "30";
        pane.ShowAndSelect(true, 2); var replacement = Snapshot(draft);
        dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Snapshot(draft).Should().BeEquivalentTo(replacement);
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore);
        document.Footnotes[1].Content[0].Runs.Single(run => run.Text == "target").Formatting.FontSizePt.Should().Be(22);
        document.Footnotes[2].PlainText.Should().Be("second note");
    });

    [Fact]
    public Task ReplacedNoteOwnerCannotMakeARepeatedFontLauncherClickFallBackToTheBody() => InWindow(window =>
    {
        var document = DocumentWithTarget();
        document.Footnotes[1] = new Footnote(1) { Content = { TargetParagraph() } };
        ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(1));
        Load(window, document); var bodyBefore = Snapshot(window.Editor);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 1); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.FindNext("target").Should().BeTrue(); Focus(window, draft);
        document.Footnotes[1] = new Footnote(1, "replacement owner");
        SelectTab(window, "home");
        var launcher = window.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Tag, "freew.font-dialog") && button.IsVisible);
        launcher.Focus().Should().BeTrue();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            window.OwnedWindows.OfType<FontDialog>().Should().BeEmpty();
        }
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore);
        document.Footnotes[1].PlainText.Should().Be("replacement owner");
    });

    [Fact]
    public Task ReplacingCanonicalNoteWhileFontIsOpenWithoutReloadRefusesDraftMutation() => InWindow(window =>
    {
        var document = DocumentWithTarget();
        var original = new Footnote(1) { Content = { TargetParagraph() } };
        document.Footnotes[1] = original;
        ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(1));
        Load(window, document); var bodyBefore = Snapshot(window.Editor);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 1); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.FindNext("target").Should().BeTrue(); Focus(window, draft);
        var wrapper = draft.Document; var draftBefore = Snapshot(draft);
        Press(window, Primary); var dialog = OwnedFontDialog(window); SizeBox(dialog).Text = "30";
        var replacement = new Footnote(1, "replacement owner");
        document.Footnotes[1] = replacement; // Deliberately no pane refresh or wrapper reload.
        draft.Document.Should().BeSameAs(wrapper);

        dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        draft.Document.Should().BeSameAs(wrapper);
        Snapshot(draft).Should().BeEquivalentTo(draftBefore);
        Snapshot(window.Editor).Should().BeEquivalentTo(bodyBefore);
        document.Footnotes[1].Should().BeSameAs(replacement);
        replacement.PlainText.Should().Be("replacement owner");
        original.Content[0].Runs.Single(run => run.Text == "target").Formatting.FontSizePt.Should().Be(22);
    });

    private static RawInputModifiers Primary => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current
            ?? throw new InvalidOperationException("The normal Skia test application must be initialized.");
        var priorStyles = application.Styles.ToArray();
        var normalApplicationStyles = priorStyles;
        Exception? primaryError = null;
        var cleanupErrors = new List<Exception>();
        var fluent = new FluentTheme();
        MainWindow? window = null;
        application.Styles.Add(fluent);
        try
        {
            // Match normal startup: Fluent resources exist before the shell's controls attach
            // and resolve their implicit themes. This assembly runs these scoped fixtures serially.
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var tabTheme)
                .Should().BeTrue();
            tabTheme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            {
                Width = 1400, Height = 1000,
            };
            window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            window.IsVisible.Should().BeTrue();
            // Each Dispatch owns a fresh PerTest Application. Normal shell startup installs
            // application-owned popup styles once; keep them consistent with its installer until
            // the headless scope disposes that application. Only Fluent belongs to this fixture.
            var startedStyles = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray();
            startedStyles.Take(priorStyles.Length).Should().Equal(priorStyles);
            normalApplicationStyles = startedStyles;
            action(window);
        }
        catch (Exception error) { primaryError = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray())
                {
                    try { child.Close(); }
                    catch (Exception error) { cleanupErrors.Add(error); }
                }
                try { window.Close(); Dispatcher.UIThread.RunJobs(); }
                catch (Exception error) { cleanupErrors.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); }
            catch (Exception error) { cleanupErrors.Add(error); }
            try { application.Styles.Should().Equal(normalApplicationStyles); }
            catch (Exception error) { cleanupErrors.Add(error); }
        }
        if (primaryError is not null && cleanupErrors.Count > 0)
            throw new AggregateException("The shortcut fixture and its cleanup both failed.", new[] { primaryError }.Concat(cleanupErrors));
        if (primaryError is not null) ExceptionDispatchInfo.Capture(primaryError).Throw();
        if (cleanupErrors.Count > 0) throw new AggregateException("The shortcut fixture cleanup failed.", cleanupErrors);
    }, CancellationToken.None);

    private static void Load(MainWindow window, TextDocument document)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        window.Editor.IsVisible.Should().BeTrue();
    }

    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue();
        TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }

    private static void Press(Window window, RawInputModifiers modifiers)
    {
        window.KeyPress(Key.D, modifiers, PhysicalKey.D, null);
        window.KeyRelease(Key.D, RawInputModifiers.None, PhysicalKey.D, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static FontDialog OwnedFontDialog(Window owner)
    {
        var dialog = owner.OwnedWindows.OfType<FontDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(owner); return dialog;
    }

    private ComboBox SizeBox(FontDialog dialog)
    {
        var matches = dialog.GetLogicalDescendants().OfType<ComboBox>()
            .Where(control => AutomationProperties.GetAutomationId(control)
                == FontDialogPlanner.Surface.Field(FontDialogFieldKind.FontSize).AutomationId).ToArray();
        var distinct = matches.Distinct<ComboBox>(ReferenceEqualityComparer.Instance).ToArray();
        output.WriteLine($"Size field logical matches={matches.Length}; distinct references={distinct.Length}; "
            + $"all same reference={matches.Length > 0 && matches.All(control => ReferenceEquals(control, matches[0]))}");
        // TabItem.Content and the active content presenter can expose the same logical field.
        // Distinct control identities with this automation id must still fail the single-field proof.
        var field = distinct.Should().ContainSingle().Which;
        field.IsVisible.Should().BeTrue();
        dialog.GetVisualDescendants().OfType<ComboBox>().Should().Contain(field);
        return field;
    }

    private void Cancel(FontDialog dialog)
    {
        var matches = dialog.GetLogicalDescendants().OfType<Button>().Where(button => button.IsCancel).ToArray();
        var distinct = matches.Distinct<Button>(ReferenceEqualityComparer.Instance).ToArray();
        output.WriteLine($"Cancel logical matches={matches.Length}; distinct references={distinct.Length}");
        var cancel = distinct.Should().ContainSingle().Which;
        cancel.IsVisible.Should().BeTrue();
        dialog.GetVisualDescendants().OfType<Button>().Should().Contain(cancel);
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs(); dialog.IsVisible.Should().BeFalse();
    }

    private static void SelectTab(MainWindow window, string id)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>()
            .Single(control => control.Items.OfType<TabItem>().Any(tab => Equals(tab.Tag, id)));
        var selected = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Tag, id));
        // The real Fluent template must prepare containers before TabControl can present
        // selected content. A SelectedItem reference alone does not establish that setup.
        tabs.Template.Should().NotBeNull(); tabs.ApplyTemplate();
        var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>()
            .Single(presenter => presenter.Name == "PART_ItemsPresenter");
        items.ApplyTemplate();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        tabs.ContainerFromIndex(tabs.Items.IndexOf(selected)).Should().BeSameAs(selected);
        var keyTip = id switch { "home" => "H", "view" => "W", _ => throw new ArgumentOutOfRangeException(nameof(id)) };
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        tabs.SelectedItem.Should().BeSameAs(selected); selected.IsSelected.Should().BeTrue();
        var content = selected.Content.Should().BeAssignableTo<Control>().Which;
        tabs.SelectedContent.Should().BeSameAs(content);
        var host = tabs.GetVisualDescendants().OfType<ContentPresenter>()
            .Single(presenter => presenter.Name == "PART_SelectedContentHost");
        host.Content.Should().BeSameAs(content); host.Child.Should().BeSameAs(content);
        host.IsVisible.Should().BeTrue(); content.IsVisible.Should().BeTrue();
        content.GetVisualAncestors().OfType<Control>().Should().OnlyContain(ancestor => ancestor.IsVisible);
        TopLevel.GetTopLevel(content).Should().BeSameAs(window);
        content.Bounds.Width.Should().BeGreaterThan(0); content.Bounds.Height.Should().BeGreaterThan(0);
    }

    private static void AssertSelectedTargetSourceAndDialogSeed(DocumentView editor)
    {
        editor.SelectedText.Should().Be("target");
        var snapshot = editor.GetSelectionRichSnapshot();
        snapshot.Document.Should().BeSameAs(editor.Document);
        var range = snapshot.Ranges.Should().ContainSingle().Which;
        range.Paragraph.PlainText.Should().Be("before target after");
        range.StartOffset.Should().Be(7); range.EndOffset.Should().Be(13);
        range.IncludesParagraphMark.Should().BeFalse();
        range.Paragraph.Runs.Single(run => run.Text == "target").Formatting.FontSizePt.Should().Be(22);
        var selected = DocumentSelectionFormattingPlanner.ResolveSelectedFormatting(snapshot.Document, snapshot.Ranges);
        selected.Should().ContainSingle().Which.FontSizePt.Should().Be(22);
        var seed = editor.GetSelectionFormatting();
        seed.SizeIndeterminate.Should().BeFalse();
        seed.Run.FontSizePt.Should().Be(22, "the Font dialog must seed the selected run, not the preceding insertion run");
    }

    private sealed record State(string Text, string Selection, RunFormatting Formatting,
        bool CanUndo, bool CanRedo, (int, int, string, global::Avalonia.Rect)? Drawing, (int, int, int, int, int)? ShapeCaret);

    private static State Snapshot(DocumentView editor) => new(editor.Document.PlainText, editor.SelectedText,
        editor.GetSelectionFormatting().Run, editor.CanUndo, editor.CanRedo, editor.SelectedDrawingObjectInfo, editor.ShapeTextCaretInfo);

    private static RunFormatting Format(double size) => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = size, NoProof = true };
    private static Paragraph TargetParagraph() => new()
    {
        Runs = { new Run("before ", Format(14)), new Run("target", Format(22)), new Run(" after", Format(14)) },
    };

    private static TextDocument BaseDocument()
    {
        var doc = DocumentEmbeddedFontTests.Document(); doc.Blocks.Clear(); doc.Styles.Clear(); doc.DefaultRun = RunFormatting.Default; return doc;
    }

    private static TextDocument DocumentWithTarget() { var doc = BaseDocument(); doc.Blocks.Add(TargetParagraph()); return doc; }
    private static Table TableWith(Paragraph paragraph)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); return table;
    }
}
