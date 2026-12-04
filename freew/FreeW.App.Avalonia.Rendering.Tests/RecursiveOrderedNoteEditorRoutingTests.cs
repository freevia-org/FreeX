using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RecursiveOrderedNoteEditorRoutingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Token = "NESTED_TOKEN";
    private const string Cache = "cached-source";
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FreshOpeningDescendsTwoAuthoredFirstTablesAndTypesAfterTheActualLeadingMark(bool footnote) => InWindow(window =>
    {
        // Both ancestor cells contain their nested table FIRST and only their required final
        // paragraph after it. A before-paragraph would be the correct initial target instead.
        var f = Create(footnote, authoredFirst: true); var editor = Open(window, f); Focus(window, editor);
        editor.SelectedText.Should().BeEmpty(); AssertNativeCell(editor, f);
        window.Editor.CanUndo.Should().BeFalse(); editor.InsertText("X"); Pump();
        AssertSource(f, "X" + Cache + Token); AssertDecoys(f);
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token); window.Editor.CanUndo.Should().BeFalse();
        window.Editor.Redo(); Pump(); AssertSource(f, "X" + Cache + Token); AssertDecoys(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FindSelectsTheSameDeepParagraphAndRealPointerHitTypesThereWithOwnerHistory(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, authoredFirst: false); var editor = Open(window, f); SelectNested(window, editor, f);
        var point = new Point(editor.CaretLeft, editor.CaretTop + 2);
        WriteNativePointerDiagnostics(editor, f, point, "before-pointer");
        var windowPoint = VisibleNoteCaretPoint(window, editor);
        window.MouseDown(windowPoint, MouseButton.Left); window.MouseUp(windowPoint, MouseButton.Left); Pump();
        WriteNativePointerDiagnostics(editor, f, point, "after-pointer");
        editor.SelectedText.Should().BeEmpty(); AssertNativeCell(editor, f);
        editor.InsertText("X"); Pump(); AssertSource(f, Cache + Token + "X"); AssertDecoys(f);
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token);
        window.Editor.Redo(); Pump(); AssertSource(f, Cache + Token + "X");
        SelectNested(window, editor, f); editor.InsertText("replacement"); Pump(); AssertSource(f, Cache + "replacementX");
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token + "X");
        window.Editor.Redo(); Pump(); AssertSource(f, Cache + "replacementX"); AssertDecoys(f);
    });

    [Theory]
    [InlineData(true, PageVerticalAlignment.Center)]
    [InlineData(false, PageVerticalAlignment.Bottom)]
    public Task VerticallyAlignedRecursiveNotesKeepTheirRealPointerTarget(bool footnote, PageVerticalAlignment alignment) => InWindow(window =>
    {
        // A short authored page keeps both imported alignment modes genuinely visible in the
        // note pane. Compare against its real Top layout rather than assigning any caret geometry.
        var top = Create(footnote, authoredFirst: true); top.Document.Page.HeightPt = 420;
        var topEditor = Open(window, top); SelectNested(window, topEditor, top);
        var topY = topEditor.CaretTop; topEditor.CaretLeft.Should().BeGreaterThan(0); topY.Should().BeGreaterThan(0);
        var f = Create(footnote, authoredFirst: true); f.Document.Page.HeightPt = 420; f.Document.Page.VerticalAlignment = alignment;
        var editor = Open(window, f); SelectNested(window, editor, f);
        editor.Document.Page.VerticalAlignment.Should().Be(alignment);
        editor.CaretLeft.Should().BeGreaterThan(0); editor.CaretTop.Should().BeGreaterThan(topY + 10);
        var windowPoint = VisibleNoteCaretPoint(window, editor);
        window.MouseDown(windowPoint, MouseButton.Left); window.MouseUp(windowPoint, MouseButton.Left); Pump();
        editor.SelectedText.Should().BeEmpty(); AssertNativeCell(editor, f);
        editor.InsertText("X"); Pump(); AssertSource(f, Cache + Token + "X"); AssertDecoys(f);
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token); AssertDecoys(f);
        window.Editor.Redo(); Pump(); AssertSource(f, Cache + Token + "X"); AssertDecoys(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task EnterBackspaceAndOwnerUndoRedoKeepTheDeepParagraphEnvelopeAndRawFieldCache(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, authoredFirst: false); var editor = Open(window, f); SelectNested(window, editor, f);
        Press(window, Key.Right, PhysicalKey.ArrowRight); Press(window, Key.Enter, PhysicalKey.Enter);
        f.TargetCell.Paragraphs.Should().HaveCount(2); f.TargetCell.Paragraphs[0].Should().BeSameAs(f.Paragraph);
        f.TargetCell.Paragraphs[1].BlockContentControl.Should().BeSameAs(f.Paragraph.BlockContentControl);
        AssertNativeCell(editor, f); AssertSource(f, Cache + Token);
        Press(window, Key.Back, PhysicalKey.Backspace); f.TargetCell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        AssertSource(f, Cache + Token); AssertDecoys(f);
        window.Editor.Undo(); Pump(); f.TargetCell.Paragraphs.Should().HaveCount(2);
        window.Editor.Undo(); Pump(); f.TargetCell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        window.Editor.Redo(); Pump(); f.TargetCell.Paragraphs.Should().HaveCount(2);
        window.Editor.Redo(); Pump(); f.TargetCell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        AssertSource(f, Cache + Token); AssertDecoys(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task EqualDataAncestorReplacementCannotRetargetTheCapturedDeepSelectionOrClearRedo(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, authoredFirst: false); var editor = Open(window, f); SeedRedo(window); SelectNested(window, editor, f);
        var captured = f.Owner.ParagraphAddress(f.Paragraph); captured.Container.Cell.Should().BeSameAs(f.TargetCell);
        var replacement = (Table)DocumentModelCloner.CloneBlock(f.Middle, RevisionClonePolicy.Preserve);
        replacement.Rows.Clear(); replacement.Rows.AddRange(f.Middle.Rows); // Same actual rows/cells/paragraphs; different table owner.
        f.OuterCell.NestedTables[f.MiddleIndex] = replacement;
        Action typing = () => editor.InsertText("X"); typing.Should().NotThrow(); Pump();
        captured.IsCurrent.Should().BeFalse();
        f.Paragraph.PlainText.Should().Be(Cache + Token); f.TargetCell.Paragraphs[0].Should().BeSameAs(f.Paragraph); AssertDecoys(f);
        f.OuterCell.NestedTables[f.MiddleIndex].Should().BeSameAs(replacement);
        Action readRoots = () => _ = f.Owner.Roots; readRoots.Should().Throw<NoteStoryIntegrityException>();
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        // Restore only the test's external corruption before validating the complete original graph.
        f.OuterCell.NestedTables[f.MiddleIndex] = f.Middle;
        AssertSource(f, Cache + Token); AssertDecoys(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnAncestorLockedAfterSelectionRefusesTypingBeforeModelOrOwnerHistoryChanges(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, authoredFirst: false); var editor = Open(window, f); SeedRedo(window); SelectNested(window, editor, f);
        var captured = f.Owner.ParagraphAddress(f.Paragraph); var originalControl = f.MiddleCell.CellContentControl;
        var locked = new TableContentControl(new FreeW.Core.Model.ContentControl(ContentControlKind.RichText,
            Tag: "late-ancestor-lock", LockMode: ContentControlLockMode.ContentLocked));
        f.MiddleCell.CellContentControl = locked;
        Action typing = () => editor.InsertText("X"); typing.Should().NotThrow(); Pump();
        captured.IsCurrent.Should().BeFalse();
        f.Paragraph.PlainText.Should().Be(Cache + Token); f.TargetCell.Paragraphs[0].Should().BeSameAs(f.Paragraph); AssertDecoys(f);
        f.MiddleCell.CellContentControl.Should().BeSameAs(locked);
        Action readRoots = () => _ = f.Owner.Roots; readRoots.Should().Throw<NoteStoryIntegrityException>();
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        f.MiddleCell.CellContentControl = originalControl;
        AssertSource(f, Cache + Token); AssertDecoys(f);
    });

    private sealed record Fixture(TextDocument Document, NoteStoryOwner Owner, bool Footnote, Table Outer, TableCell OuterCell,
        int MiddleIndex, Table Middle, TableCell MiddleCell, Table Inner, TableCell TargetCell, Paragraph Paragraph,
        Paragraph[] Decoys, string[] DecoyText, Block Body, string BodyText, Paragraph OtherNote);

    private static Fixture Create(bool footnote, bool authoredFirst)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY " + Token); body.Runs.Add(footnote ? Run.FootnoteReference(47) : Run.EndnoteReference(47)); document.Blocks.Add(body);
        (footnote ? document.FootnoteNumbering : document.EndnoteNumbering).StartAt = 23;
        var p = new Paragraph { MarkFormatting = DocumentEmbeddedFontTests.Formatting(),
            BlockContentControl = new(BlockContentControlKind.Group, Tag: "deep-editable-envelope", LockMode: ContentControlLockMode.ControlLocked) };
        p.Runs.Add(new Run("", DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript })
            { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        p.Runs.Add(new Run(Cache) { FieldKind = RunFieldKind.PageNumber }); p.Runs.Add(new Run(Token, DocumentEmbeddedFontTests.Formatting()));
        var outer = Table.Create(1, authoredFirst ? 1 : 2); var middle = Table.Create(1, authoredFirst ? 1 : 2); var inner = Table.Create(1, authoredFirst ? 1 : 2);
        var outerCell = outer.Rows[0].Cells.Last(); var middleCell = middle.Rows[0].Cells.Last(); var target = inner.Rows[0].Cells.Last();
        if (!authoredFirst)
        {
            outer.Rows[0].GridBefore = 1; outer.Rows[0].Cells[0].GridSpan = 2;
            middle.Rows[0].GridBefore = 2; middle.Rows[0].Cells[0].GridSpan = 2;
            inner.Rows[0].GridBefore = 1; inner.Rows[0].Cells[0].GridSpan = 2;
        }
        foreach (var table in new[] { outer, middle, inner })
            foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("cell decoy")); }
        target.Paragraphs.Clear(); target.Paragraphs.Add(p);
        SetFlow(middleCell, inner, "middle", authoredFirst); SetFlow(outerCell, middle, "outer", authoredFirst);
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [outer]);
        var other = new Paragraph("OTHER " + Token);
        if (footnote) document.Endnotes[48] = new Endnote(48) { Content = { other } };
        else document.Footnotes[48] = new Footnote(48) { Content = { other } };
        var owner = NoteStoryOwner.Capture(document, 47, footnote);
        owner.ParagraphAddress(p).Container.Cell.Should().BeSameAs(target);
        var decoys = TextDocumentStoryTraversal.EnumerateBlockParagraphs(owner.Roots,
            TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs | TextDocumentStoryTraversalOptions.IncludeNestedTables).Where(item => !ReferenceEquals(item, p)).ToArray();
        return new(document, owner, footnote, outer, outerCell, authoredFirst ? 0 : 1, middle, middleCell, inner, target, p,
            decoys, decoys.Select(item => item.PlainText).ToArray(), body, body.PlainText, other);
    }

    private static void SetFlow(TableCell cell, Table nested, string label, bool authoredFirst)
    {
        cell.Paragraphs.Clear();
        if (!authoredFirst) cell.Paragraphs.Add(new Paragraph(label + " before"));
        cell.Paragraphs.Add(new Paragraph(label + " final"));
        if (!authoredFirst)
        {
            var decoy = Table.Create(1, 1); decoy.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(label + " nested decoy"));
            cell.NestedTables.Add(decoy); cell.NestedTableParagraphOffsets.Add(1);
        }
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(authoredFirst ? 0 : 1);
    }

    private static void AssertSource(Fixture f, string text)
    {
        f.Paragraph.PlainText.Should().Be(text); f.TargetCell.Paragraphs[0].Should().BeSameAs(f.Paragraph);
        f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(f.Footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote);
        f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.Runs.Count(run => run.NoteReferenceMark is not null).Should().Be(1);
        f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be(Cache);
        f.Paragraph.BlockContentControl!.Tag.Should().Be("deep-editable-envelope");
        f.MiddleCell.NestedTables[f.MiddleIndex].Should().BeSameAs(f.Inner);
        f.Owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Outer);
    }

    private static void AssertDecoys(Fixture f)
    {
        for (var index = 0; index < f.Decoys.Length; index++) f.Decoys[index].PlainText.Should().Be(f.DecoyText[index]);
        f.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(f.Body); ((Paragraph)f.Body).PlainText.Should().Be(f.BodyText);
        f.OtherNote.PlainText.Should().Be("OTHER " + Token);
    }

    private static void AssertNativeCell(DocumentView editor, Fixture f)
    {
        var context = editor.CaretTableContext(); context.Should().NotBeNull();
        context!.Table.Should().BeSameAs(f.Inner); context.Cell.Should().BeSameAs(f.TargetCell);
    }

    private static void SelectNested(MainWindow window, DocumentView editor, Fixture f)
    {
        editor.FindNext(Token).Should().BeTrue(); Focus(window, editor); editor.SelectedText.Should().Be(Token);
        editor.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue();
        source.Should().BeSameAs(f.Paragraph); projection.SelectedText.Should().Be(Token); AssertNativeCell(editor, f);
        f.Owner.ParagraphAddress(source).Container.Cell.Should().BeSameAs(f.TargetCell);
    }

    private static void SeedRedo(MainWindow window)
    {
        window.Editor.InsertText("history"); window.Editor.Undo(); Pump();
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
    }

    private void WriteNativePointerDiagnostics(DocumentView editor, Fixture f, Point clickedPoint, string phase)
    {
        // Read-only geometry evidence: no private method invocation, field writes, caret setters,
        // model changes, or replacement hit policy. The public input and all assertions stay intact.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static object? Read(object? value, string name) => value is null ? null
            : value.GetType().GetProperty(name, flags)?.GetValue(value) ?? value.GetType().GetField(name, flags)?.GetValue(value);
        object[] Items(string name) => ((IEnumerable)typeof(DocumentView).GetField(name, flags)!.GetValue(editor)!).Cast<object>().ToArray();
        static Paragraph? Source(object? target) => Read(target, "Address") is NoteParagraphAddress address ? address.Paragraph : null;
        static Rect Bounds(object glyph) => new((double)Read(glyph, "X")!, (double)Read(glyph, "Y")!,
            (double)Read(glyph, "W")!, (double)Read(glyph, "LineHeight")!);
        var regions = Items("_nativeNoteRegions"); var glyphs = Items("_placed");
        var containingTargets = regions.Where(region => ((Rect)Read(region, "Item1")!).Contains(clickedPoint))
            .Select(region => Read(region, "Item2")).ToArray();
        object DescribeGlyph(object glyph) => new
        {
            Bounds = Bounds(glyph).ToString(), Offset = Read(glyph, "CellParaOffset"), Sentinel = Read(glyph, "Sentinel"),
            Character = Read(glyph, "Ch")?.ToString(), ShapedText = Read(glyph, "ShapedText"),
            IsTargetParagraph = ReferenceEquals(Source(Read(glyph, "NoteTarget")), f.Paragraph),
            SourceText = Source(Read(glyph, "NoteTarget"))?.PlainText,
        };
        var caret = typeof(DocumentView).GetField("_nativeNoteCaret", flags)!.GetValue(editor);
        var viewport = editor.GetVisualAncestors().OfType<ScrollViewer>().First();
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Phase = phase, ClickedPoint = clickedPoint.ToString(), CurrentCaret = new Point(editor.CaretLeft, editor.CaretTop).ToString(),
            EditorBounds = editor.Bounds.ToString(), Viewport = viewport.Viewport.ToString(), ScrollOffset = viewport.Offset.ToString(),
            ViewportPoint = editor.TranslatePoint(clickedPoint, viewport)?.ToString(), WindowPoint = editor.TranslatePoint(clickedPoint, TopLevel.GetTopLevel(editor)!)?.ToString(),
            CapturedOffset = Read(caret, "Offset"), CapturedTargetIsSource = ReferenceEquals(Source(Read(caret, "Target")), f.Paragraph),
            SameInnerTable = ReferenceEquals(editor.CaretTableContext()?.Table, f.Inner),
            TargetGlyphs = glyphs.Where(glyph => ReferenceEquals(Source(Read(glyph, "NoteTarget")), f.Paragraph)).Select(DescribeGlyph).ToArray(),
            Regions = regions.Select(region => new
            {
                Bounds = ((Rect)Read(region, "Item1")!).ToString(), ContainsPoint = ((Rect)Read(region, "Item1")!).Contains(clickedPoint),
                IsTargetParagraph = ReferenceEquals(Source(Read(region, "Item2")), f.Paragraph), SourceText = Source(Read(region, "Item2"))?.PlainText,
            }).ToArray(),
            HitCandidates = glyphs.Where(glyph => Read(glyph, "NoteTarget") is { } target
                && containingTargets.Any(candidate => ReferenceEquals(candidate, target))).Select(DescribeGlyph).ToArray(),
        }));
    }

    private static Point VisibleNoteCaretPoint(MainWindow window, DocumentView editor)
    {
        var point = new Point(editor.CaretLeft, editor.CaretTop + 2);
        double.IsFinite(point.X).Should().BeTrue(); double.IsFinite(point.Y).Should().BeTrue();
        point.X.Should().BeGreaterThan(0); point.Y.Should().BeGreaterThan(2);
        var viewport = editor.GetVisualAncestors().OfType<ScrollViewer>().First();
        var viewportPoint = editor.TranslatePoint(point, viewport); viewportPoint.Should().NotBeNull();
        var diagnostics = $"caret={point}, editor={editor.Bounds}, viewport={viewport.Viewport}, offset={viewport.Offset}, viewportPoint={viewportPoint}";
        new Rect(editor.Bounds.Size).Contains(point).Should().BeTrue(diagnostics);
        new Rect(viewport.Viewport).Contains(viewportPoint!.Value).Should().BeTrue(diagnostics);
        var windowPoint = editor.TranslatePoint(point, window); windowPoint.Should().NotBeNull(diagnostics);
        return windowPoint!.Value;
    }

    private static DocumentView Open(MainWindow window, Fixture f)
    {
        window.Editor.LoadDocument(f.Document); Pump(); window.UpdateLayout();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(f.Footnote, 47); Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        window.UpdateLayout(); Pump(); editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); return editor;
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        TopLevel.GetTopLevel(editor).Should().BeSameAs(window); editor.Focus().Should().BeTrue(); Pump();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void Press(Window window, Key key, PhysicalKey physical)
    { window.KeyPress(key, RawInputModifiers.None, physical, null); window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump(); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1400, Height = 1200 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { app.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }, CancellationToken.None);
}
