using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using Xunit;
using ModelBlock = FreeW.Core.Model.Block;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using ModelTable = FreeW.Core.Model.Table;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;
using WpfTable = System.Windows.Documents.Table;

namespace FreeW.App.Host.Tests;

/// <summary>Windows runtime controls for the ordered WPF view/edit boundary.</summary>
public sealed class HeaderFooterOrderedConsumerTests
{
    [StaFact]
    public void PagedDraft_UsesCanonicalRootsAndOwnsTheEntireGraph()
    {
        var source = Mixed();
        var editor = Editor(source);
        Assert.Equal(new[] { typeof(ModelParagraph), typeof(ModelTable), typeof(ModelParagraph), typeof(ModelTable), typeof(ModelParagraph) },
            editor.Model.Blocks.Select(block => block.GetType()));
        Assert.Equal(2, editor.Document.Blocks.OfType<WpfTable>().Count());
        var draftTable = Assert.IsType<ModelTable>(editor.Model.Blocks[1]);
        Assert.NotSame(source.OrderedBlocks![1], draftTable);
        Assert.NotSame(((ModelTable)source.OrderedBlocks[1]).Rows[0].Cells[0], draftTable.Rows[0].Cells[0]);
        Assert.Equal(new[] { "before", "cell", "after", "other", "" }, source.Paragraphs.Select(p => p.PlainText));
    }

    [StaFact]
    public void NativeEdit_PreservesMixedRootsWrappersMarkAndSeparateAcceptedGraph()
    {
        var roots = Mixed().OrderedBlocks!.ToArray();
        var wrapper = new BlockContentControl(BlockContentControlKind.RichText, Tag: "root-owner");
        var custom = new BlockCustomXml("root", "urn:generated");
        // Each direct block has one supported envelope; independent groups may share an owner.
        roots[0].BlockContentControl = roots[1].BlockContentControl = wrapper;
        roots[2].BlockCustomXml = roots[3].BlockCustomXml = custom;
        // Wrapper ownership is sealed only after constructing the authored graph.
        var source = HeaderFooter.FromOrderedBlocks(roots);
        var editor = Editor(source);
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        native.ContentEnd.InsertTextInRun("!");
        var output = Export(editor);
        Assert.True(output.HasOrderedBlocks);
        Assert.Equal("before!", Assert.IsType<ModelParagraph>(output.OrderedBlocks![0]).PlainText);
        Assert.Equal("before", Assert.IsType<ModelParagraph>(source.OrderedBlocks![0]).PlainText);
        Assert.Equal(5, output.OrderedBlocks.Count);
        Assert.Same(output.OrderedBlocks[0].BlockContentControl, output.OrderedBlocks[1].BlockContentControl);
        Assert.Same(output.OrderedBlocks[2].BlockCustomXml, output.OrderedBlocks[3].BlockCustomXml);
        Assert.Null(output.OrderedBlocks[0].BlockCustomXml);
        Assert.Null(output.OrderedBlocks[2].BlockContentControl);
        Assert.Null(output.OrderedBlocks[4].BlockContentControl);
        Assert.Null(output.OrderedBlocks[4].BlockCustomXml);
        Assert.NotSame(wrapper, output.OrderedBlocks[0].BlockContentControl);
        Assert.NotSame(custom, output.OrderedBlocks[2].BlockCustomXml);
        Assert.Equal(27, Assert.IsType<ModelParagraph>(output.OrderedBlocks[^1]).MarkFormatting!.FontSizePt);
        var outputCell = Assert.IsType<ModelTable>(output.OrderedBlocks[1]).Rows[0].Cells[0];
        Assert.Same(outputCell.Paragraphs[0], output.Paragraphs[1]);
        native.ContentEnd.InsertTextInRun(" later");
        Assert.Equal("before!", Assert.IsType<ModelParagraph>(output.OrderedBlocks[0]).PlainText);
    }

    [StaFact]
    public void PositionedRoots_StayAtSourceAnchorsAroundAnEditedTableStory()
    {
        var frame = Frame();
        var first = new ModelParagraph("shape-one") { LegacyTextBoxFrame = frame };
        var second = new ModelParagraph("shape-two") { LegacyTextBoxFrame = frame };
        var source = HeaderFooter.FromOrderedBlocks([new ModelParagraph("before"), first, second, Table("cell"), new ModelParagraph("after")]);
        var editor = Editor(source);
        Assert.Equal(new[] { "before", "after" }, editor.Document.Blocks.OfType<WpfParagraph>()
            .Select(paragraph => new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text));
        Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
        var output = Export(editor);
        Assert.Equal(new[] { "before!", "shape-one", "shape-two", "cell", "after" }, output.Paragraphs.Select(p => p.PlainText));
        Assert.Same(output.Paragraphs[1].LegacyTextBoxFrame, output.Paragraphs[2].LegacyTextBoxFrame);
        Assert.NotSame(first, output.Paragraphs[1]);
        Assert.Equal("before", source.Paragraphs[0].PlainText);
    }

    [StaFact]
    public void AllPositionedRoots_DoNotAcquirePlaceholderUntilTypedAndKeepSourceOrder()
    {
        var frame = Frame();
        var source = HeaderFooter.FromOrderedBlocks([
            new ModelParagraph("shape-one") { LegacyTextBoxFrame = frame },
            new ModelParagraph("shape-two") { LegacyTextBoxFrame = frame }]);
        var editor = Editor(source);
        Assert.Equal(2, Export(editor).OrderedBlocks!.Count);
        Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("new");
        var output = Export(editor);
        Assert.Equal(new[] { "shape-one", "shape-two", "new" }, output.Paragraphs.Select(p => p.PlainText));
        Assert.Equal(2, source.OrderedBlocks!.Count);
    }

    [StaFact]
    public void NestedReadOnlyHost_KeepsFullOwnerAndUsesEditedNativeBlockOrder()
    {
        var outer = Table("before");
        var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs.Add(new ModelParagraph("after"));
        cell.NestedTables.Add(Table("nested"));
        cell.NestedTableParagraphOffsets.Add(1);
        var source = HeaderFooter.FromOrderedBlocks([new ModelParagraph("root"), outer]);
        var editor = Editor(source);
        var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
        var host = Assert.Single(nativeCell.Blocks.OfType<BlockUIContainer>());
        Assert.True(Assert.IsType<RichTextBox>(host.Child).IsReadOnly);
        nativeCell.Blocks.InsertBefore(host, new WpfParagraph(new WpfRun("inserted")));
        var result = Export(editor);
        var edited = Assert.IsType<ModelTable>(result.OrderedBlocks![1]).Rows[0].Cells[0];
        Assert.Equal(new[] { "before", "inserted", "after" }, edited.Paragraphs.Select(p => p.PlainText));
        Assert.Equal(new[] { 2 }, edited.NestedTableParagraphOffsets);
        var nestedCell = edited.NestedTables[0].Rows[0].Cells[0];
        var path = result.ResolveCellContainer(nestedCell);
        Assert.Equal(2, path.Path.Count);
        Assert.Same(edited, path.Path[0].Cell);
        Assert.Same(nestedCell, path.Path[1].Cell);
        Assert.Same(nestedCell.Paragraphs[0], result.Paragraphs[3]);
        Assert.Equal(new[] { 1 }, cell.NestedTableParagraphOffsets);
        Assert.Equal(new[] { "before", "after" }, cell.Paragraphs.Select(p => p.PlainText));
    }

    [StaFact]
    public void NestedReadOnlyFocus_RoutedPreviewEnterDoesNotSplitTheStaleOuterCaret()
    {
        var table = Table("outer cell");
        table.Rows[0].Cells[0].NestedTables.Add(Table("read-only nested"));
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        table.Rows[0].Cells[0].Paragraphs.Add(new ModelParagraph("after nested"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([new ModelParagraph("stale outer caret"), table]));
        // Exercise the continuous HF input surface without its unrelated page-break overlay.
        editor.SetViewMode(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft);
        Assert.Equal(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft, editor.ViewMode);
        Assert.False(editor.PrintLayoutEnabled);
        editor.MaxHeight = double.PositiveInfinity;
        editor.MinHeight = 0;
        var window = new Window
        {
            Content = editor, Width = 640, Height = 480, WindowState = WindowState.Normal,
            ShowInTaskbar = false, ShowActivated = true
        };
        try
        {
            window.Show();
            Assert.DoesNotContain(AdornerLayer.GetAdornerLayer(editor)?.GetAdorners(editor) ?? Array.Empty<Adorner>(),
                adorner => adorner.GetType().Name == "PageBreakAdorner");
            window.Activate();
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            var outerParagraph = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
            editor.Focus();
            editor.CaretPosition = outerParagraph.Inlines.OfType<WpfRun>().Single().ContentStart.GetPositionAtOffset(2)!;
            var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
            var inner = Assert.IsType<RichTextBox>(Assert.Single(nativeCell.Blocks.OfType<BlockUIContainer>()).Child);
            Assert.True(inner.IsReadOnly);
            inner.Focus();
            Keyboard.Focus(inner);
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Assert.Same(inner, Keyboard.FocusedElement); // A focus/setup failure is not a product RED.
            Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
            editor.CommitToModel();
            var before = editor.Model.PlainText;
            var beforeCaretParagraph = editor.CaretPosition.Paragraph;
            Assert.NotNull(beforeCaretParagraph);
            var beforeCaret = new TextRange(beforeCaretParagraph.ContentStart, editor.CaretPosition).Text;
            var canUndo = editor.Commands.CanUndo;
            var canRedo = editor.Commands.CanRedo;
            var presentation = PresentationSource.FromVisual(inner);
            Assert.NotNull(presentation);
            var enter = new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Enter)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            inner.RaiseEvent(enter); // Real WPF tunnel from the actual nested host; no physical-key claim.
            Assert.Equal(before, editor.Model.PlainText);
            Assert.Same(beforeCaretParagraph, editor.CaretPosition.Paragraph);
            Assert.Equal(beforeCaret, new TextRange(beforeCaretParagraph.ContentStart, editor.CaretPosition).Text);
            Assert.Equal(canUndo, editor.Commands.CanUndo);
            Assert.Equal(canRedo, editor.Commands.CanRedo);
            editor.CommitToModel();
            Assert.Equal(before, editor.Model.PlainText);
        }
        finally
        {
            window.Close();
        }
    }

    [StaTheory]
    [InlineData(Key.Back)]
    [InlineData(Key.Delete)]
    public void NestedReadOnlyFocus_DeletionKeysLeaveOuterStateUnchanged(Key key)
    {
        WithFocusedNestedInput((editor, inner, presentation) =>
        {
            var before = CaptureOuterInput(editor);
            inner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            AssertOuterInputUnchanged(editor, before);
        });
    }

    [StaFact]
    public void NestedReadOnlyFocus_TrackedTextCompositionLeavesOuterStateUnchanged()
    {
        WithFocusedNestedInput((editor, inner, _) =>
        {
            editor.TrackChangesEnabled = true; // Force the model-first typing branch at the stale outer caret.
            var before = CaptureOuterInput(editor);
            var composition = new TextComposition(InputManager.Current, inner, "X");
            inner.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            {
                RoutedEvent = TextCompositionManager.PreviewTextInputEvent
            });
            AssertOuterInputUnchanged(editor, before);
        });
    }

    [StaFact]
    public void NestedReadOnlyContentElement_RoutedEnterLeavesOuterStateUnchanged()
    {
        WithFocusedNestedInput((editor, inner, presentation) =>
        {
            var before = CaptureOuterInput(editor);
            var run = NestedLiteral(inner).Inlines.OfType<WpfRun>().Single();
            run.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Enter)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            AssertOuterInputUnchanged(editor, before);
        });
    }

    [StaFact]
    public void NestedReadOnlyFocus_ArrowRouteAndNativeCaretNavigationRemainAvailable()
    {
        WithFocusedNestedInput((editor, inner, presentation) =>
        {
            var before = CaptureOuterInput(editor);
            var paragraph = NestedLiteral(inner);
            // WPF disables caret-navigation commands on a read-only editor unless its caret is visible.
            // Establish that native mode explicitly; a true CanExecute from an ancestor is not evidence.
            inner.IsReadOnlyCaretVisible = true;
            inner.CaretPosition = paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
            Assert.True(inner.Selection.IsEmpty);
            Assert.Equal(string.Empty, new TextRange(paragraph.ContentStart, inner.CaretPosition).Text);
            var arrow = new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Right)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            var outerObserved = false;
            var innerObserved = false;
            editor.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, args) =>
            {
                if (!ReferenceEquals(args, arrow)) return;
                outerObserved = true;
                Assert.False(args.Handled, "The outer editor must leave navigation on the native route.");
            }), handledEventsToo: true);
            inner.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, args) =>
            {
                if (ReferenceEquals(args, arrow)) innerObserved = true;
            }), handledEventsToo: true);
            inner.RaiseEvent(arrow);
            Assert.True(outerObserved);
            Assert.True(innerObserved);
            var innerCommandObserved = false;
            inner.AddHandler(CommandManager.ExecutedEvent, new ExecutedRoutedEventHandler((_, args) =>
            {
                if (ReferenceEquals(args.Command, EditingCommands.MoveRightByCharacter))
                    innerCommandObserved = true;
            }), handledEventsToo: true);
            Assert.True(EditingCommands.MoveRightByCharacter.CanExecute(null, inner));
            EditingCommands.MoveRightByCharacter.Execute(null, inner);
            Assert.True(innerCommandObserved, "The native command must actually traverse the attached inner editor.");
            Assert.Equal("r", new TextRange(paragraph.ContentStart, inner.CaretPosition).Text);
            AssertOuterInputUnchanged(editor, before);
        });
    }

    [StaFact]
    public void NestedReadOnlyCommands_KeepTheirOwnSelectionAndOuterHistory()
    {
        WithFocusedNestedInput((editor, _, _) =>
        {
            editor.InsertText("X"); // Real outer model edit makes an accidental outer Undo observable.
            Assert.True(editor.Commands.CanUndo);
            // The edit replaces the FlowDocument. Complete its layout/loaded work before acquiring
            // and focusing the current child, rather than focusing a not-yet-attached replacement.
            var window = Assert.IsType<Window>(Window.GetWindow(editor));
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            var inner = AttachedNestedEditor(editor, window);
            inner.Focus();
            Keyboard.Focus(inner);
            inner.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Assert.Same(inner, Keyboard.FocusedElement);
            Assert.True(inner.IsReadOnly);
            var outerRun = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).Inlines.OfType<WpfRun>().First();
            editor.Selection.Select(outerRun.ContentStart, outerRun.ContentStart.GetPositionAtOffset(1)!);
            Assert.False(editor.Selection.IsEmpty); // An accidental outer Cut would also be enabled.
            Assert.Same(inner, Keyboard.FocusedElement);
            inner.SelectAll();
            var before = CaptureOuterInput(editor);
            var innerBefore = new TextRange(inner.Document.ContentStart, inner.Document.ContentEnd).Text;
            // Query clipboard commands without reading/writing clipboard contents.
            Assert.True(ApplicationCommands.Copy.CanExecute(null, inner));
            Assert.False(ApplicationCommands.Cut.CanExecute(null, inner));
            Assert.False(ApplicationCommands.Paste.CanExecute(null, inner));
            Assert.False(EditingCommands.Delete.CanExecute(null, inner));
            Assert.False(ApplicationCommands.Undo.CanExecute(null, inner));
            Assert.False(ApplicationCommands.Redo.CanExecute(null, inner));
            EditingCommands.Delete.Execute(null, inner);
            ApplicationCommands.Undo.Execute(null, inner);
            ApplicationCommands.Redo.Execute(null, inner);
            Assert.Equal(innerBefore, new TextRange(inner.Document.ContentStart, inner.Document.ContentEnd).Text);
            AssertOuterInputUnchanged(editor, before);
            editor.Focus();
            Keyboard.Focus(editor);
            Assert.Same(editor, Keyboard.FocusedElement);
            Assert.True(ApplicationCommands.Cut.CanExecute(null, editor));
        });
    }

    [StaFact]
    public void OuterFocusedContentElement_RoutedEnterStillSplitsTheOuterParagraph()
    {
        WithFocusedNestedInput((editor, _, presentation) =>
        {
            editor.Focus();
            Assert.Same(editor, Keyboard.FocusedElement);
            var paragraph = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
            var run = paragraph.Inlines.OfType<WpfRun>().Single();
            editor.CaretPosition = run.ContentStart.GetPositionAtOffset(2)!;
            run.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, presentation, Environment.TickCount, Key.Enter)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            Assert.Equal(new[] { "st", "ale outer caret", "outer cell", "read-only nested", "after nested" },
                Export(editor).Paragraphs.Select(p => p.PlainText));
            Assert.True(editor.Commands.CanUndo);
        });
    }

    [StaFact]
    public void OuterFocusedTrackedTextCompositionStillEditsTheOuterParagraph()
    {
        WithFocusedNestedInput((editor, _, _) =>
        {
            editor.Focus();
            Assert.Same(editor, Keyboard.FocusedElement);
            editor.TrackChangesEnabled = true;
            var paragraph = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
            editor.CaretPosition = paragraph.Inlines.OfType<WpfRun>().Single().ContentStart.GetPositionAtOffset(2)!;
            var composition = new TextComposition(InputManager.Current, editor, "X");
            editor.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            {
                RoutedEvent = TextCompositionManager.PreviewTextInputEvent
            });
            Assert.Equal("stXale outer caret", Assert.IsType<ModelParagraph>(editor.Model.Blocks[0]).PlainText);
            Assert.True(editor.Commands.CanUndo);
        });
    }

    [StaFact]
    public void InputOwnership_DetachedAndPlainOuterSourcesAreNotNestedEditors()
    {
        var editor = Editor(HeaderFooter.FromOrderedBlocks([new ModelParagraph("plain")]));
        Assert.False(editor.IsInputFromNestedReadOnlyEditor(null));
        Assert.False(editor.IsInputFromNestedReadOnlyEditor(new RichTextBox { IsReadOnly = true }));
        Assert.False(editor.IsInputFromNestedReadOnlyEditor(new WpfRun("detached")));
        Assert.False(editor.IsInputFromNestedReadOnlyEditor(editor));
        Assert.False(editor.IsInputFromNestedReadOnlyEditor(Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock)
            .Inlines.OfType<WpfRun>().Single()));
    }

    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnchangedEmptyStories_DoNotAcquireNativePlaceholderRoots(bool zeroRowTable)
    {
        var source = HeaderFooter.FromOrderedBlocks(zeroRowTable ? [new ModelTable()] : Array.Empty<ModelBlock>());
        var result = Export(Editor(source));
        Assert.True(result.HasOrderedBlocks);
        Assert.Equal(source.OrderedBlocks!.Count, result.OrderedBlocks!.Count);
        if (zeroRowTable) Assert.Empty(Assert.IsType<ModelTable>(result.OrderedBlocks[0]).Rows);
    }

    [StaFact]
    public void EditingAnotherRoot_PreservesRunlessTerminalCellParagraphWithoutExtraChrome()
    {
        var table = Table("unused");
        var terminal = new ModelParagraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 27 } };
        table.Rows[0].Cells[0].Paragraphs[0] = terminal;
        var source = HeaderFooter.FromOrderedBlocks([new ModelParagraph("root"), table, new ModelTable()]);
        var editor = Editor(source);
        Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
        var output = Export(editor);
        var paragraph = Assert.Single(Assert.IsType<ModelTable>(output.OrderedBlocks![1]).Rows[0].Cells[0].Paragraphs);
        Assert.Empty(paragraph.Runs);
        Assert.Equal(27, paragraph.MarkFormatting!.FontSizePt);
        Assert.Same(terminal, Assert.Single(table.Rows[0].Cells[0].Paragraphs));
        Assert.Empty(terminal.Runs);
        Assert.Empty(Assert.IsType<ModelTable>(output.OrderedBlocks[2]).Rows);
    }

    [StaFact]
    public void FormattingRunlessTerminalCellParagraph_PreservesTheAuthoredParagraph()
    {
        var table = Table("unused");
        var terminal = new ModelParagraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 27 } };
        table.Rows[0].Cells[0].Paragraphs[0] = terminal;
        var editor = Editor(HeaderFooter.FromOrderedBlocks([new ModelParagraph("root"), table]));
        var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
        nativeCell.Blocks.OfType<WpfParagraph>().Single().TextAlignment = System.Windows.TextAlignment.Right;
        Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
        var output = Export(editor);
        var paragraph = Assert.Single(Assert.IsType<ModelTable>(output.OrderedBlocks![1]).Rows[0].Cells[0].Paragraphs);
        Assert.Equal(FreeW.Core.Model.TextAlignment.Right, paragraph.Formatting.Alignment);
        Assert.Empty(paragraph.Runs);
        Assert.Equal(27, paragraph.MarkFormatting!.FontSizePt);
        Assert.Same(terminal, Assert.Single(table.Rows[0].Cells[0].Paragraphs));
        Assert.Empty(terminal.Runs);
        Assert.Equal(FreeW.Core.Model.TextAlignment.Left, terminal.Formatting.Alignment);
    }

    [StaFact]
    public void FloatingTableMetadata_IsPreservedWithoutInventingReservationOrRootBlanks()
    {
        var table = Table("floating");
        table.FloatingPosition = new TableFloatingPosition(VerticalAnchor: TableVerticalAnchor.Text, VerticalOffsetPt: 1);
        table.FloatingTableAllowsOverlap = false;
        table.Rows[0].IsRepeatingHeader = true;
        table.Rows[0].HeightPt = 20;
        table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        table.BlockCustomXml = new BlockCustomXml("table", "urn:generated");
        var source = HeaderFooter.FromOrderedBlocks([table, new ModelParagraph("footer")]);
        var editor = Editor(source);
        var native = editor.Document.Blocks.OfType<WpfParagraph>().Last();
        native.ContentEnd.InsertTextInRun("!");
        var result = Export(editor);
        Assert.Equal(2, result.OrderedBlocks!.Count);
        var output = Assert.IsType<ModelTable>(result.OrderedBlocks[0]);
        Assert.Equal(table.FloatingPosition, output.FloatingPosition);
        Assert.Equal(table.FloatingTableAllowsOverlap, output.FloatingTableAllowsOverlap);
        Assert.True(output.Rows[0].IsRepeatingHeader);
        Assert.Equal(20, output.Rows[0].HeightPt);
        Assert.Equal(TableRowHeightRule.Exact, output.Rows[0].HeightRule);
        Assert.Equal(table.BlockCustomXml, output.BlockCustomXml);
        Assert.Equal("footer!", Assert.IsType<ModelParagraph>(result.OrderedBlocks[1]).PlainText);
        Assert.Equal("footer", source.Paragraphs[^1].PlainText);
    }

    [StaFact]
    public void Band_UsesAuthoredTrailingMarkAndTablePrefixForFrames()
    {
        var model = TextDocument.CreateEmpty();
        var table = Table("table");
        table.Rows[0].HeightPt = 40;
        table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        var tableOnly = HeaderFooter.FromOrderedBlocks([table]);
        var mark = new ModelParagraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 27 } };
        var withMark = HeaderFooter.FromOrderedBlocks([table, mark]);
        var measured = HeaderFooterBandRenderer.Measure(model, withMark, true, 400, 400, includeEmptyParagraphs: true);
        var prefix = HeaderFooterBandRenderer.Measure(model, tableOnly, true, 400, 400, includeEmptyParagraphs: true);
        Assert.True(measured.HeightDip > prefix.HeightDip + 20);
        var frame = new ModelParagraph("framed") { FrameHorizontalAlignment = FreeW.Core.Model.TextAlignment.Right };
        var framed = HeaderFooterBandRenderer.Measure(model, HeaderFooter.FromOrderedBlocks([table, frame]), true, 400, 400);
        Assert.Single(framed.FrameTopsDip);
        Assert.InRange(framed.FrameTopsDip[0], prefix.HeightDip - 0.01, prefix.HeightDip + 0.01);
    }

    [StaFact]
    public void RichEnter_KeepsMarkAndPartitionedBookmarkOwnersAndIsUndoable()
    {
        var paragraph = new ModelParagraph("abcd") { MarkFormatting = RunFormatting.Default with { FontSizePt = 19 },
            BlockCustomXml = new BlockCustomXml("rich", "urn:generated") };
        paragraph.Runs.Clear();
        paragraph.Runs.AddRange([new FreeW.Core.Model.Run("ab"), new FreeW.Core.Model.Run("cd")]);
        paragraph.BookmarkNames.Add("generated-bookmark");
        paragraph.BookmarkBoundaries.AddRange([
            new BookmarkBoundary("cut", BookmarkBoundaryKind.Start, 1, "generated-cut"),
            new BookmarkBoundary("cut", BookmarkBoundaryKind.End, 1)]);
        var source = HeaderFooter.FromOrderedBlocks([paragraph, Table("tail")]);
        var editor = Editor(source);
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        editor.CaretPosition = native.Inlines.OfType<WpfRun>().First(run => run.Text.StartsWith("ab", StringComparison.Ordinal)).ContentStart.GetPositionAtOffset(2)!;
        var semantic = new TextRange(native.ContentStart, editor.CaretPosition).Text;
        Assert.Equal("ab", semantic);
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var result = Export(editor);
        Assert.Equal(new[] { "ab", "cd", "tail" }, result.Paragraphs.Select(p => p.PlainText));
        Assert.All(result.OrderedBlocks!.OfType<ModelParagraph>(), p => Assert.Equal(19, p.MarkFormatting!.FontSizePt));
        Assert.Same(result.OrderedBlocks![0].BlockCustomXml, result.OrderedBlocks[1].BlockCustomXml);
        Assert.Equal(new[] { "generated-bookmark" }, result.Paragraphs[0].BookmarkNames);
        Assert.Empty(result.Paragraphs[1].BookmarkNames);
        Assert.Empty(result.Paragraphs[0].BookmarkBoundaries);
        Assert.Equal(new[] { BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End },
            result.Paragraphs[1].BookmarkBoundaries.Select(boundary => boundary.Kind));
        editor.Undo();
        Assert.Equal(new[] { "abcd", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
        editor.Redo();
        Assert.Equal(new[] { "ab", "cd", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
        Assert.Equal("abcd", paragraph.PlainText);
    }

    [StaFact]
    public void RichEnter_RefusesInteriorOfResolvedFieldRatherThanSplittingCacheByDisplayLength()
    {
        var paragraph = new ModelParagraph("before");
        var field = FreeW.Core.Model.Run.PageNumberField();
        field.Text = "cached-source";
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new FreeW.Core.Model.Run("after"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([paragraph]));
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var fieldRun = native.Inlines.OfType<WpfRun>().First(run => run.Text == "23");
        editor.CaretPosition = fieldRun.ContentStart.GetPositionAtOffset(1)!;
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var result = Export(editor);
        Assert.Single(result.OrderedBlocks!);
        Assert.Equal("beforecached-sourceafter", result.Paragraphs[0].PlainText);
    }

    [StaFact]
    public void RichEnter_ReplacesOneParagraphSelectionUsingSourcePolicy()
    {
        var paragraph = new ModelParagraph("abcdef") { MarkFormatting = RunFormatting.Default with { FontSizePt = 19 } };
        var editor = Editor(HeaderFooter.FromOrderedBlocks([paragraph, Table("tail")]));
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var run = native.Inlines.OfType<WpfRun>().Single();
        editor.Selection.Select(run.ContentStart.GetPositionAtOffset(2)!, run.ContentStart.GetPositionAtOffset(4)!);
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var result = Export(editor);
        Assert.Equal(new[] { "ab", "ef", "tail" }, result.Paragraphs.Select(p => p.PlainText));
        Assert.Equal("abcdef", paragraph.PlainText);
        editor.Undo();
        Assert.Equal(new[] { "abcdef", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
    }

    [StaFact]
    public void RichEnter_AtResolvedFieldEndpointKeepsOneAtomicFieldAndSplitsOnlyTheLiteral()
    {
        var paragraph = new ModelParagraph("before");
        var field = FreeW.Core.Model.Run.PageNumberField();
        field.Text = "cached-source";
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new FreeW.Core.Model.Run("after"));
        var source = HeaderFooter.FromOrderedBlocks([paragraph, Table("tail")]);
        var editor = Editor(source);
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var fieldRun = native.Inlines.OfType<WpfRun>().First(run => run.Text == "23");
        editor.CaretPosition = fieldRun.ContentEnd;
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var output = Export(editor);
        Assert.Equal(3, output.OrderedBlocks!.Count);
        Assert.Equal("beforecached-source", output.Paragraphs[0].PlainText);
        Assert.Equal("after", output.Paragraphs[1].PlainText);
        var outputField = Assert.Single(output.Paragraphs.SelectMany(p => p.Runs), run => run.FieldKind == field.FieldKind);
        Assert.Equal("cached-source", outputField.Text);
        Assert.NotSame(paragraph, output.Paragraphs[0]);
        Assert.NotSame(field, outputField);
        Assert.Equal("cached-source", field.Text);
        editor.Undo();
        Assert.Equal(new[] { "beforecached-sourceafter", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
        editor.Redo();
        Assert.Equal(new[] { "beforecached-source", "after", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
    }

    [StaTheory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void RichEnter_FieldStorageAndHyperlinkKeepSourceCacheThroughSplitAndHistory(int storage, bool hyperlink)
    {
        var paragraph = new ModelParagraph("before");
        var field = CachedPageField(storage);
        if (hyperlink) field.HyperlinkUrl = "https://example.invalid/field";
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new FreeW.Core.Model.Run("after"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([paragraph, Table("tail")]));
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var fieldRun = hyperlink
            ? Assert.Single(native.Inlines.OfType<Hyperlink>()).Inlines.OfType<WpfRun>().Single()
            : native.Inlines.OfType<WpfRun>().Single(run => run.Text == "23");
        Assert.Equal("23", fieldRun.Text);
        editor.CaretPosition = fieldRun.ContentEnd;
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());

        var output = Export(editor);
        Assert.Equal(new[] { "beforecached-source", "after", "tail" }, output.Paragraphs.Select(p => p.PlainText));
        var outputField = Assert.Single(output.Paragraphs.SelectMany(p => p.Runs), IsPageField);
        Assert.Equal("cached-source", outputField.Text);
        Assert.Equal(field.FieldKind, outputField.FieldKind);
        Assert.Equal(field.ComplexField, outputField.ComplexField);
        Assert.Equal(field.HyperlinkUrl, outputField.HyperlinkUrl);
        Assert.NotSame(paragraph, output.Paragraphs[0]);
        Assert.NotSame(field, outputField);
        Assert.NotSame(Assert.IsType<ModelParagraph>(editor.Model.Blocks[0]), output.Paragraphs[0]);

        editor.Undo();
        Assert.Equal(new[] { "beforecached-sourceafter", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
        editor.Redo();
        Assert.Equal(new[] { "beforecached-source", "after", "tail" }, Export(editor).Paragraphs.Select(p => p.PlainText));
        outputField.Text = "accepted-only";
        Assert.Equal("cached-source", field.Text);
        Assert.Equal("cached-source", Assert.Single(Export(editor).Paragraphs.SelectMany(p => p.Runs), IsPageField).Text);
        Assert.Equal("beforecached-sourceafter", paragraph.PlainText);
    }

    [StaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RichEnter_InsideLinkedAtomicFieldRefusesTheCutWithoutChangingSourceOrHistory(int storage)
    {
        var field = CachedPageField(storage);
        field.HyperlinkUrl = "https://example.invalid/field";
        var paragraph = new ModelParagraph("before");
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new FreeW.Core.Model.Run("after"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([paragraph]));
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var fieldRun = Assert.Single(native.Inlines.OfType<Hyperlink>()).Inlines.OfType<WpfRun>().Single();
        Assert.Equal("23", fieldRun.Text);
        editor.CaretPosition = fieldRun.ContentStart.GetPositionAtOffset(1)!;
        var canUndo = editor.Commands.CanUndo;
        var canRedo = editor.Commands.CanRedo;
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var output = Export(editor);
        Assert.Single(output.OrderedBlocks!);
        Assert.Equal("beforecached-sourceafter", output.Paragraphs[0].PlainText);
        Assert.Equal(canUndo, editor.Commands.CanUndo);
        Assert.Equal(canRedo, editor.Commands.CanRedo);
        Assert.Equal("cached-source", field.Text);
    }

    [StaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void BodyFieldCommitStillUsesTheResolvedDisplayCache(int storage)
    {
        var model = TextDocument.CreateEmpty();
        model.Blocks.Clear();
        var paragraph = new ModelParagraph();
        paragraph.Runs.Add(CachedPageField(storage));
        model.Blocks.Add(paragraph);
        var editor = new FreeW.App.Host.Editing.DocumentView();
        editor.LoadModel(model);
        Assert.Null(HeaderFooterEditDraft.For(editor.Model));
        var native = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
        var display = Assert.Single(native.Inlines.OfType<WpfRun>()).Text;
        Assert.Equal("1", display);
        editor.CommitToModel();
        var output = Assert.Single(Assert.IsType<ModelParagraph>(editor.Model.Blocks[0]).Runs, IsPageField);
        Assert.Equal(display, output.Text);
    }

    private static bool IsPageField(FreeW.Core.Model.Run run) =>
        run.FieldKind == RunFieldKind.PageNumber || run.ComplexField?.Keyword == "PAGE";

    private static FreeW.Core.Model.Run CachedPageField(int storage)
    {
        var field = storage == 0
            ? FreeW.Core.Model.Run.PageNumberField()
            : FreeW.Core.Model.Run.ComplexFieldRun(" PAGE ");
        if (storage == 2)
            field.ComplexField = field.ComplexField! with { SimpleField = new SimpleFieldMetadata() };
        field.Text = "cached-source";
        return field;
    }

    [StaFact]
    public void RichEnter_InCellBeforeNestedHostKeepsItsCanonicalOrderAndCellOwner()
    {
        var table = Table("abcd");
        table.Rows[0].Cells[0].NestedTables.Add(Table("nested"));
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        table.Rows[0].Cells[0].Paragraphs.Add(new ModelParagraph("after nested"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([table]));
        var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
        var native = nativeCell.Blocks.OfType<WpfParagraph>().First();
        Assert.Equal("abcd", new TextRange(native.ContentStart, native.ContentEnd).Text);
        editor.CaretPosition = native.Inlines.OfType<WpfRun>().Single().ContentStart.GetPositionAtOffset(2)!;
        Assert.True(editor.TrySplitOrderedHeaderFooterParagraph());
        var output = Export(editor);
        var cell = Assert.IsType<ModelTable>(Assert.Single(output.OrderedBlocks!)).Rows[0].Cells[0];
        Assert.Equal(new[] { "ab", "cd", "after nested" }, cell.Paragraphs.Select(p => p.PlainText));
        Assert.Equal(new[] { 2 }, cell.NestedTableParagraphOffsets);
        Assert.Equal(2, output.ResolveCellContainer(cell.NestedTables[0].Rows[0].Cells[0]).Path.Count);
        Assert.Same(cell.Paragraphs[1], output.Paragraphs[1]);
    }

    [StaTheory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.FirstFooter)]
    [InlineData(HeaderFooterSlotKind.EvenHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    public void SlotCommand_UndoRestoresExactOriginalInstance(HeaderFooterSlotKind slot)
    {
        var editor = new FreeW.App.Host.Editing.DocumentView();
        var model = TextDocument.CreateEmpty();
        var original = Mixed();
        var owner = model.FinalSectionHeadersFooters;
        HeaderFooterDialogPlanner.SetSlot(owner, slot, original);
        editor.LoadModel(model);
        var replacement = Export(Editor(original));
        editor.Commands.Execute(new SetHeaderFooterSlotCommand(owner, slot, replacement));
        Assert.Same(replacement, HeaderFooterDialogPlanner.GetSlot(owner, slot));
        editor.Undo();
        Assert.Same(original, HeaderFooterDialogPlanner.GetSlot(owner, slot));
        editor.Redo();
        Assert.Same(replacement, HeaderFooterDialogPlanner.GetSlot(owner, slot));
    }

    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlotCommand_ExistingCrossOwnerRefusalPreservesSlotCaretAndHistory(bool undo)
    {
        var model = TextDocument.CreateEmpty();
        var original = Mixed();
        var replacement = Mixed();
        var owner = model.FinalSectionHeadersFooters;
        owner.Header = original;
        var editor = new FreeW.App.Host.Editing.DocumentView();
        editor.LoadModel(model);
        var command = new SetHeaderFooterSlotCommand(owner, HeaderFooterSlotKind.Header, replacement);
        if (undo) editor.Commands.Execute(command);
        var active = owner.Header!;
        model.Blocks.Add(active.OrderedBlocks![0]); // Unsupported owner attachment after rendering.
        var caret = editor.CaretPosition;
        var canUndo = editor.Commands.CanUndo;
        var canRedo = editor.Commands.CanRedo;
        Assert.Throws<HeaderFooterIntegrityException>(() =>
        {
            if (undo) editor.Commands.Undo();
            else editor.Commands.Execute(command);
        });
        Assert.Same(active, owner.Header);
        Assert.Equal(0, caret.CompareTo(editor.CaretPosition));
        Assert.Equal(canUndo, editor.Commands.CanUndo);
        Assert.Equal(canRedo, editor.Commands.CanRedo);
    }

    [StaFact]
    public void DockedLinkedEdit_PreservesTablesAndUndoTargetsTheTrueOwner()
    {
        ReusableFreeWMainWindowSession.Run(window =>
        {
            window.SetViewModeForTests(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft);
            var model = TextDocument.CreateEmpty();
            model.Blocks.Clear();
            model.Blocks.Add(new ModelParagraph("first") { SectionBreak = new FreeW.Core.Model.Section(new PageSettings()) });
            model.Blocks.Add(new ModelParagraph("second"));
            var original = Mixed();
            model.Sections[0].HeadersFooters.Header = original;
            window.BodyEditorForTests.LoadModel(model);
            window.BodyEditorForTests.MoveCaretToBlockForTest(1, 0);
            try
            {
                window.OpenHeaderFooterPaneForTests("header");
                var sub = window.HeaderFooterSubEditorForTests;
                Assert.Equal(2, sub.Document.Blocks.OfType<WpfTable>().Count());
                Assert.IsType<WpfParagraph>(sub.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
                window.CloseHeaderFooterPaneForTests();
                var output = model.Sections[0].HeadersFooters.Header!;
                Assert.True(output.HasOrderedBlocks);
                Assert.Equal(5, output.OrderedBlocks!.Count);
                Assert.Null(model.Sections[1].HeadersFooters.Header);
                window.BodyEditorForTests.Undo();
                Assert.Same(original, model.Sections[0].HeadersFooters.Header);
            }
            finally
            {
                if (window.IsHeaderFooterPaneOpenForTests) window.CloseHeaderFooterPaneForTests();
            }
        });
    }

    [StaFact]
    public void LegacyLayoutTable_StillUsesTheLegacyPath()
    {
        var table = Table("legacy");
        var slot = new HeaderFooter { Table = table };
        slot.Paragraphs.Add(table.Rows[0].Cells[0].Paragraphs[0]);
        var editor = Editor(slot);
        Assert.False(slot.HasOrderedBlocks);
        Assert.Single(editor.Model.Blocks);
        Assert.IsType<ModelTable>(editor.Model.Blocks[0]);
        Assert.Null(HeaderFooterEditDraft.For(editor.Model));
    }

    private sealed record OuterInputSnapshot(string Text, WpfParagraph Paragraph, string CaretPrefix, string SelectionText, bool CanUndo, bool CanRedo);

    private static OuterInputSnapshot CaptureOuterInput(FreeW.App.Host.Editing.DocumentView editor)
    {
        editor.CommitToModel();
        var paragraph = editor.CaretPosition.Paragraph;
        Assert.NotNull(paragraph);
        return new(editor.Model.PlainText, paragraph,
            new TextRange(paragraph.ContentStart, editor.CaretPosition).Text, editor.Selection.Text,
            editor.Commands.CanUndo, editor.Commands.CanRedo);
    }

    private static void AssertOuterInputUnchanged(FreeW.App.Host.Editing.DocumentView editor, OuterInputSnapshot before)
    {
        Assert.Equal(before.Text, editor.Model.PlainText);
        Assert.Same(before.Paragraph, editor.CaretPosition.Paragraph);
        Assert.Equal(before.CaretPrefix, new TextRange(before.Paragraph.ContentStart, editor.CaretPosition).Text);
        Assert.Equal(before.SelectionText, editor.Selection.Text);
        Assert.Equal(before.CanUndo, editor.Commands.CanUndo);
        Assert.Equal(before.CanRedo, editor.Commands.CanRedo);
        editor.CommitToModel();
        Assert.Equal(before.Text, editor.Model.PlainText);
    }

    private static WpfParagraph NestedLiteral(RichTextBox inner) => inner.Document.Blocks.OfType<WpfTable>().Single()
        .RowGroups[0].Rows[0].Cells[0].Blocks.OfType<WpfParagraph>().Single();

    private static RichTextBox AttachedNestedEditor(FreeW.App.Host.Editing.DocumentView editor, Window window)
    {
        var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
        var inner = Assert.IsType<RichTextBox>(Assert.Single(nativeCell.Blocks.OfType<BlockUIContainer>()).Child);
        Assert.True(window.IsVisible);
        Assert.Same(window, Window.GetWindow(inner));
        Assert.True(inner.IsLoaded);
        Assert.True(inner.IsVisible);
        Assert.NotNull(PresentationSource.FromVisual(inner));
        return inner;
    }

    private static void WithFocusedNestedInput(Action<FreeW.App.Host.Editing.DocumentView, RichTextBox, PresentationSource> inspect)
    {
        var table = Table("outer cell");
        table.Rows[0].Cells[0].NestedTables.Add(Table("read-only nested"));
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        table.Rows[0].Cells[0].Paragraphs.Add(new ModelParagraph("after nested"));
        var editor = Editor(HeaderFooter.FromOrderedBlocks([new ModelParagraph("stale outer caret"), table]));
        editor.SetViewMode(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft);
        editor.MaxHeight = double.PositiveInfinity;
        editor.MinHeight = 0;
        var window = new Window { Content = editor, Width = 640, Height = 480,
            WindowState = WindowState.Normal, ShowInTaskbar = false, ShowActivated = true };
        try
        {
            window.Show();
            window.Activate();
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Assert.False(editor.PrintLayoutEnabled);
            Assert.DoesNotContain(AdornerLayer.GetAdornerLayer(editor)?.GetAdorners(editor) ?? Array.Empty<Adorner>(),
                adorner => adorner.GetType().Name == "PageBreakAdorner");
            var paragraph = Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock);
            editor.Focus();
            editor.CaretPosition = paragraph.Inlines.OfType<WpfRun>().Single().ContentStart.GetPositionAtOffset(2)!;
            var nativeCell = editor.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
            var inner = Assert.IsType<RichTextBox>(Assert.Single(nativeCell.Blocks.OfType<BlockUIContainer>()).Child);
            inner.Focus();
            Keyboard.Focus(inner);
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Assert.True(inner.IsReadOnly);
            Assert.Same(inner, Keyboard.FocusedElement);
            Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
            var presentation = PresentationSource.FromVisual(inner);
            Assert.NotNull(presentation);
            inspect(editor, inner, presentation);
        }
        finally
        {
            window.Close();
        }
    }

    private static FreeW.App.Host.Editing.DocumentView Editor(HeaderFooter source) => PageBox.BuildHfSubEditor(
        TextDocument.CreateEmpty(), source, 0, 0, true, true, hfPageNumber: 23, hfPageCount: 30);

    private static HeaderFooter Export(FreeW.App.Host.Editing.DocumentView editor)
    {
        editor.CommitToModel();
        return HeaderFooterEditDraft.For(editor.Model)!.Export(editor.Model);
    }

    private static HeaderFooter Mixed() => HeaderFooter.FromOrderedBlocks([
        new ModelParagraph("before"), Table("cell"), new ModelParagraph("after"), Table("other"),
        new ModelParagraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 27 } }]);

    private static LegacyTextBoxFrame Frame() => new(false, 80, 25, null, null, 0,
        LegacyFrameHorizontalAlignment.None, 0, LegacyFrameReference.Margin,
        LegacyFrameVerticalAlignment.None, 0, LegacyFrameReference.Text, false, LegacyFrameTextAnchor.Top);

    private static ModelTable Table(string text)
    {
        var table = new ModelTable();
        var row = new FreeW.Core.Model.TableRow();
        var cell = new FreeW.Core.Model.TableCell();
        cell.Paragraphs.Add(new ModelParagraph(text));
        row.Cells.Add(cell);
        table.Rows.Add(row);
        table.ColumnWidthsPt.Add(140);
        return table;
    }
}
