using System.IO;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// Source-only stories remain an opt-in IO foundation. These tests cover editor refusal only;
/// they do not enable their blank display projection or claim PDF/print support.
/// </summary>
public sealed class OpaqueHeaderFooterEntryGuardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    public static IEnumerable<object[]> EntryCases()
    {
        foreach (var slot in Enum.GetValues<HeaderFooterSlotKind>())
        {
            yield return [slot, "go-to"];
            yield return [slot, "edit-slot"];
            if (slot is HeaderFooterSlotKind.Header or HeaderFooterSlotKind.Footer)
                yield return [slot, "direct-caret"];
        }
    }

    public static IEnumerable<object[]> StaleMutationCases()
    {
        foreach (var footer in new[] { false, true })
        foreach (var mutation in new[] { "type", "enter", "delete", "backspace", "bold", "font-size", "date", "document-info", "page-number" })
            yield return [footer, mutation];
    }

    [Theory]
    [MemberData(nameof(EntryCases))]
    public Task OpaqueSlotEntryPreservesTheBodySelectionAndDoesNotCreateAnEditablePlaceholder(
        HeaderFooterSlotKind slot, string entry) => OnUi(() =>
    {
        var (document, story) = OpaqueDocument(slot);
        var view = View(document);
        view.SetSelectionRangePublic(0, 1, 0, 3);
        var caret = view.CaretPositionForTest;
        var selected = view.SelectedText;
        var changes = 0;
        var caretMoves = 0;
        view.DocumentChanged += () => changes++;
        view.CaretMoved += () => caretMoves++;

        Action navigate = () =>
        {
            if (entry == "go-to") view.GoToHeaderFooterSlot(slot);
            else if (entry == "edit-slot") view.EditHeaderFooterSlot(slot);
            else view.PlaceCaretInHeaderFooter(slot == HeaderFooterSlotKind.Footer, offset: 1);
        };
        navigate.Should().NotThrow();

        view.HeaderFooterCaretInfo.Should().BeNull("an opaque source has no editable paragraph");
        view.CaretPositionForTest.Should().Be(caret);
        view.SelectedText.Should().Be(selected);
        ReadPrivate(view, "_emptyHeaderFooterStore").Should().BeNull("source-only is not an empty editable slot");
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeFalse();
        changes.Should().Be(0);
        caretMoves.Should().Be(0);
        AssertOpaqueSourceUnchanged(document, slot, story);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefusedEntryLeavesNormalBodyTypingAndFormattingAvailable(bool footer) => OnUi(() =>
    {
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var (document, story) = OpaqueDocument(slot);
        var body = (Paragraph)document.Blocks[0];
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 2);

        view.GoToHeaderFooterSlot(slot);
        Action type = () => view.InsertText("X");
        type.Should().NotThrow();
        body.PlainText.Should().Be("boXdy");
        view.SetSelectionRangePublic(0, 0, 0, 2);
        view.ToggleBold();
        body.Runs.SelectMany(run => run.Text.Select(_ => run.Formatting.Bold)).Take(2)
            .Should().Equal(true, true);
        view.HeaderFooterCaretInfo.Should().BeNull();
        AssertOpaqueSourceUnchanged(document, slot, story);

        view.Undo();
        view.Undo();
        body.PlainText.Should().Be("body");
        AssertOpaqueSourceUnchanged(document, slot, story);
    });

    [Theory]
    [InlineData(false, "go-to")]
    [InlineData(true, "go-to")]
    [InlineData(false, "edit-slot")]
    [InlineData(true, "edit-slot")]
    [InlineData(false, "direct-caret")]
    [InlineData(true, "direct-caret")]
    public Task RefusedEntryFromAnotherEditableStoryDoesNotMoveThatStorysCaret(bool opaqueFooter, string entry) => OnUi(() =>
    {
        var opaqueSlot = opaqueFooter ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var editableSlot = opaqueFooter ? HeaderFooterSlotKind.Header : HeaderFooterSlotKind.Footer;
        var (document, story) = OpaqueDocument(opaqueSlot);
        var editable = new HeaderFooter("editable");
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, editableSlot, editable);
        var view = View(document);
        view.PlaceCaretInHeaderFooter(footer: !opaqueFooter, offset: 1);
        var caret = view.HeaderFooterCaretInfo;
        caret.Should().NotBeNull();
        var changes = 0;
        var caretMoves = 0;
        view.DocumentChanged += () => changes++;
        view.CaretMoved += () => caretMoves++;

        Action navigate = () =>
        {
            if (entry == "go-to") view.GoToHeaderFooterSlot(opaqueSlot);
            else if (entry == "edit-slot") view.EditHeaderFooterSlot(opaqueSlot);
            else view.PlaceCaretInHeaderFooter(opaqueFooter, offset: 2);
        };
        navigate.Should().NotThrow();

        view.HeaderFooterCaretInfo.Should().Be(caret);
        editable.PlainText.Should().Be("editable");
        ReadPrivate(view, "_emptyHeaderFooterStore").Should().BeNull();
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeFalse();
        changes.Should().Be(0);
        caretMoves.Should().Be(0);
        AssertOpaqueSourceUnchanged(document, opaqueSlot, story);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefusedNavigationPreservesAnExistingBodyRedoBranch(bool footer) => OnUi(() =>
    {
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var (document, story) = OpaqueDocument(slot);
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 0);
        view.InsertText("undoable ");
        view.Undo();
        view.CanRedo.Should().BeTrue();
        var changes = 0;
        view.DocumentChanged += () => changes++;

        view.GoToHeaderFooterSlot(slot);

        view.HeaderFooterCaretInfo.Should().BeNull();
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeTrue();
        changes.Should().Be(0);
        view.Redo();
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("undoable body");
        AssertOpaqueSourceUnchanged(document, slot, story);
    });

    [Theory]
    [MemberData(nameof(StaleMutationCases))]
    public Task ExistingHeaderFooterCaretCannotEditAReplacementOpaqueStoryOrFallThroughToTheBody(
        bool footer, string mutation) => OnUi(() =>
    {
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var (document, story) = OpaqueDocument(slot);
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, new HeaderFooter("editable"));
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 2);
        view.PlaceCaretInHeaderFooter(footer, offset: 2);
        view.HeaderFooterCaretInfo.Should().NotBeNull("the stale context must begin at a real editable caret");
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, story);
        var caret = view.HeaderFooterCaretInfo;
        var bodyCaret = view.CaretPositionForTest;
        var pendingFormat = ReadPrivate(view, "_pendingRunFmt");
        var changes = 0;
        var caretMoves = 0;
        view.DocumentChanged += () => changes++;
        view.CaretMoved += () => caretMoves++;

        Action edit = () => Mutate(view, footer, mutation);
        edit.Should().NotThrow("the replacement source is read-only and has no editable projection");

        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("body");
        view.HeaderFooterCaretInfo.Should().Be(caret);
        view.CaretPositionForTest.Should().Be(bodyCaret);
        ReadPrivate(view, "_pendingRunFmt").Should().Be(pendingFormat,
            "a refused header/footer edit must not change pending body formatting");
        ReadPrivate(view, "_emptyHeaderFooterStore").Should().BeNull();
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeFalse();
        changes.Should().Be(0);
        caretMoves.Should().Be(0);
        AssertOpaqueSourceUnchanged(document, slot, story);
    });

    [Theory]
    [InlineData("date")]
    [InlineData("document-info")]
    [InlineData("page-number")]
    [InlineData("footer-page-number")]
    public Task ExplicitHeaderFooterInsertionCannotFallBackToTheBodyWhenItsSlotIsOpaque(string insertion) => OnUi(() =>
    {
        var footer = insertion == "footer-page-number";
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var (document, story) = OpaqueDocument(slot);
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 2);
        var caret = view.CaretPositionForTest;
        var changes = 0;
        var caretMoves = 0;
        view.DocumentChanged += () => changes++;
        view.CaretMoved += () => caretMoves++;

        Action insert = () => Mutate(view, footer, insertion == "footer-page-number" ? "page-number" : insertion);
        insert.Should().NotThrow();

        var body = document.Blocks.OfType<Paragraph>().Single();
        body.PlainText.Should().Be("body");
        body.Runs.Should().OnlyContain(run => run.ComplexField == null);
        view.CaretPositionForTest.Should().Be(caret);
        view.HeaderFooterCaretInfo.Should().BeNull();
        ReadPrivate(view, "_emptyHeaderFooterStore").Should().BeNull();
        changes.Should().Be(0);
        caretMoves.Should().Be(0);
        view.CanUndo.Should().BeFalse();
        AssertOpaqueSourceUnchanged(document, slot, story);
    });

    [Theory]
    [InlineData(false, "missing")]
    [InlineData(true, "missing")]
    [InlineData(false, "legacy")]
    [InlineData(true, "legacy")]
    [InlineData(false, "ordered")]
    [InlineData(true, "ordered")]
    public Task TrulyEmptySlotsStillMaterializeFirstTypingAsOneUndoableEdit(bool footer, string kind) => OnUi(() =>
    {
        var document = TextDocument.CreateEmpty();
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var initial = kind == "missing" ? null : kind == "legacy" ? new HeaderFooter()
            : HeaderFooter.FromOrderedBlocks(Array.Empty<Block>());
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, initial);
        var view = View(document);

        view.PlaceCaretInHeaderFooter(footer);
        view.IsHeaderFooterCaretActive.Should().BeTrue();
        view.CanUndo.Should().BeFalse("empty-slot navigation does not author content");
        view.InsertText("X");
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().Be("X");
        view.Undo();
        (HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)?.PlainText).Should().BeNullOrEmpty();
        view.CanUndo.Should().BeFalse("materialization and typing share one history entry");
        view.Redo();
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().Be("X");
    });

    [Fact]
    public Task AnOpaqueFooterDoesNotDisableAnEditableHeader() => OnUi(() =>
    {
        var (document, story) = OpaqueDocument(HeaderFooterSlotKind.Footer);
        document.Header = new HeaderFooter("editable");
        var view = View(document);

        view.PlaceCaretInHeaderFooter(footer: false);
        view.InsertText("X");

        document.Header.PlainText.Should().Be("Xeditable");
        view.CanUndo.Should().BeTrue();
        AssertOpaqueSourceUnchanged(document, HeaderFooterSlotKind.Footer, story);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task CommandReplacementWithAnOpaqueStoryRebindsWithoutCreatingAnEditableProjection(bool footer, bool ordered) => OnUi(() =>
    {
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var (document, story) = OpaqueDocument(slot);
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, EditableStory(ordered));
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 2);
        view.PlaceCaretInHeaderFooter(footer, offset: 2);
        view.SimulateKeyForTest(Key.Right, shift: true);
        view.SelectedText.Should().Be("i", "the original live selection carries its original owner address");
        var changes = 0;
        view.DocumentChanged += () => changes++;

        // A real command raises the session's Changed notification and the view's OnModelChanged.
        Action replace = () => Commands(view).Execute(new ReplaceHeaderFooterSlotCommand(0, slot, story));
        replace.Should().NotThrow();

        changes.Should().Be(1);
        view.HeaderFooterCaretInfo.Should().NotBeNull("the stale read-only context must not become a body insertion target");
        Action queryAndNavigate = () =>
        {
            view.SelectedText.Should().BeEmpty("an old ordered source address or anchor cannot survive the replacement");
            view.SimulateKeyForTest(Key.Right);
        };
        queryAndNavigate.Should().NotThrow();
        Action type = () => view.InsertText("must not reach body");
        type.Should().NotThrow();
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("body");
        ReadPrivate(view, "_emptyHeaderFooterStore").Should().BeNull();
        changes.Should().Be(1, "refused text does not add another model notification or history entry");
        AssertOpaqueSourceUnchanged(document, slot, story);

        Action undo = view.Undo;
        undo.Should().NotThrow();
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().Be("editable");
        view.CanUndo.Should().BeFalse("the only command was the explicit slot replacement");
        Action redo = view.Redo;
        redo.Should().NotThrow();
        AssertOpaqueSourceUnchanged(document, slot, story);
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("body");
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task OppositeEditableSlotCommandsNotifyWhileTheExistingCaretTargetsAnOpaqueStory(bool opaqueFooter, bool ordered) => OnUi(() =>
    {
        var opaqueSlot = opaqueFooter ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var oppositeSlot = opaqueFooter ? HeaderFooterSlotKind.Header : HeaderFooterSlotKind.Footer;
        var (document, story) = OpaqueDocument(opaqueSlot);
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, opaqueSlot, EditableStory(ordered));
        var view = View(document);
        view.MoveCaretToBlockForTest(0, 2);
        view.PlaceCaretInHeaderFooter(opaqueFooter, offset: 2);
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, opaqueSlot, story);
        var changes = 0;
        view.DocumentChanged += () => changes++;

        Action insert = () => view.InsertHeaderFooterPageNumber(footer: !opaqueFooter);
        insert.Should().NotThrow("the opposite slot is independently editable and its model notification must rebind safely");

        HeaderFooterDialogPlanner.HasPageNumber(
            HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, oppositeSlot)).Should().BeTrue();
        changes.Should().Be(1);
        view.HeaderFooterCaretInfo!.Value.Slot.Should().Be(opaqueSlot);
        Action queryAndNavigate = () =>
        {
            view.SelectedText.Should().BeEmpty();
            view.SimulateKeyForTest(Key.Right);
        };
        queryAndNavigate.Should().NotThrow();
        Action type = () => view.InsertText("must not reach body");
        type.Should().NotThrow();
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("body");
        changes.Should().Be(1);
        AssertOpaqueSourceUnchanged(document, opaqueSlot, story);

        Action undo = view.Undo;
        undo.Should().NotThrow();
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, oppositeSlot).Should().BeNull();
        Action redo = view.Redo;
        redo.Should().NotThrow();
        HeaderFooterDialogPlanner.HasPageNumber(
            HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, oppositeSlot)).Should().BeTrue();

        view.CloseHeaderFooterEditing();
        view.InsertText("X");
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("boXdy");
        AssertOpaqueSourceUnchanged(document, opaqueSlot, story);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task CommandReplacementWithATrulyEmptyStoryStillRebindsAnEditableDraft(bool footer, bool ordered) => OnUi(() =>
    {
        var document = TextDocument.CreateEmpty();
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, new HeaderFooter("editable"));
        var view = View(document);
        view.PlaceCaretInHeaderFooter(footer, offset: 2);
        var empty = ordered ? HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()) : new HeaderFooter();

        Action replace = () => Commands(view).Execute(new ReplaceHeaderFooterSlotCommand(0, slot, empty));
        replace.Should().NotThrow();
        view.HeaderFooterCaretInfo.Should().NotBeNull();
        view.InsertText("X");
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().Be("X");
        view.Undo();
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().BeEmpty();
        view.Redo();
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.PlainText.Should().Be("X");
    });

    private static DocumentCommandBus Commands(DocumentView view) =>
        (DocumentCommandBus)typeof(DocumentView).GetProperty("_bus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;

    private static HeaderFooter EditableStory(bool ordered) => ordered
        ? HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("editable") })
        : new HeaderFooter("editable");

    private static void Mutate(DocumentView view, bool footer, string mutation)
    {
        switch (mutation)
        {
            case "type": view.InsertText("X"); break;
            case "enter": view.InsertParagraphBreakForTest(); break;
            case "delete": view.DeleteForwardForTest(); break;
            case "backspace": view.BackspaceForTest(); break;
            case "bold": view.ToggleBold(); break;
            case "font-size": view.SetSelectionFontSize(24); break;
            case "date": view.InsertHeaderFooterDateTime(); break;
            case "document-info": view.InsertHeaderFooterDocumentInfo(); break;
            case "page-number": view.InsertHeaderFooterPageNumber(footer); break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation));
        }
    }

    private static (TextDocument Document, HeaderFooter Story) OpaqueDocument(HeaderFooterSlotKind slot)
    {
        var document = TextDocument.CreateEmpty();
        ((Paragraph)document.Blocks[0]).Runs.Add(new Run("body"));
        document.Page.DifferentFirstPage = true;
        document.Page.DifferentOddEvenPages = true;
        var header = slot is HeaderFooterSlotKind.Header or HeaderFooterSlotKind.FirstHeader or HeaderFooterSlotKind.EvenHeader;
        var root = header ? "hdr" : "ftr";
        var partName = header ? "/word/header1.xml" : "/word/footer1.xml";
        var xml = $"<w:{root} xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:sdt><w:sdtContent><w:customXml><w:p><w:r><w:t>opaque source</w:t></w:r></w:p></w:customXml></w:sdtContent></w:sdt></w:{root}>";
        XDocument.Parse(xml).Root!.Name.LocalName.Should().Be(root);
        var part = new PreservedPart(partName, Encoding.UTF8.GetBytes(xml),
            $"application/vnd.openxmlformats-officedocument.wordprocessingml.{(header ? "header" : "footer")}+xml");
        document.Preserved.Parts.Add(part);
        var source = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(partName,
            "NestedWrapper", [part], isHeader: header));
        source.EnsurePreservedSourceProjectionUnchanged();
        source.OriginalSource!.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, source);

        // Exercise the real opt-in reader rather than assigning an invalid pseudo-story to the view.
        using var package = new MemoryStream();
        var adapter = DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);
        adapter.Save(document, package);
        package.Position = 0;
        var loaded = adapter.Load(package);
        var story = HeaderFooterDialogPlanner.GetSlot(loaded.FinalSectionHeadersFooters, slot)!;
        story.IsReadOnly.Should().BeTrue();
        AssertOpaqueSourceUnchanged(loaded, slot, story);
        return (loaded, story);
    }

    private static void AssertOpaqueSourceUnchanged(TextDocument document, HeaderFooterSlotKind slot, HeaderFooter story)
    {
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeSameAs(story);
        story.Paragraphs.Should().BeEmpty();
        story.Table.Should().BeNull();
        story.HasOrderedBlocks.Should().BeFalse();
        story.EnsurePreservedSourceProjectionUnchanged();
        story.OriginalSource.Should().NotBeNull();
        story.OriginalSource!.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
    }

    private static object? ReadPrivate(DocumentView view, string name) =>
        typeof(DocumentView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view);

    private static DocumentView View(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        view.Arrange(new Rect(0, 0, 816, 4000));
        return view;
    }

    private static Task OnUi(Action action) => Session.Dispatch(action, CancellationToken.None);
}
