using System.Reflection;
using Xunit.Abstractions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Automation;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Presentation.DocumentView;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ReadAloudSourceCaptureTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task ProductionSessionStartsAtTheExactDisplayedCaretSuffix() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("SKIP suffix"), new Paragraph("following"));
        CaretAt(window.Editor, "suffix");
        Start(window).Should().NotBeNull();
        engine.Spoken.Should().Equal("suffix");
        engine.Complete(); engine.Spoken.Should().Equal("suffix", "following");
    });

    [Fact]
    public Task MultiRunSelectionIsFiniteAndDoesNotReadTheUnselectedSuffix() => InWindow((window, engine) =>
    {
        var paragraph = new Paragraph("SKIP "); paragraph.Runs.Add(new Run("SEL"));
        paragraph.Runs.Add(new Run("ECTED", RunFormatting.Default with { Italic = true })); paragraph.Runs.Add(new Run(" SKIP"));
        Load(window, paragraph, new Paragraph("UNSELECTED"));
        window.Editor.FindNext("SELECTED").Should().BeTrue();
        Start(window); engine.Spoken.Should().Equal("SELECTED"); engine.Complete();
        engine.Spoken.Should().Equal("SELECTED");
    });

    [Fact]
    public Task MultiParagraphSelectionClipsBothBoundariesAndStops() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("SKIP begin"), new Paragraph("end SKIP"), new Paragraph("UNSELECTED"));
        CaretAt(window.Editor, "begin");
        for (var index = 0; index < 9; index++) SendKey(window.Editor, Key.Right, KeyModifiers.Shift);
        window.Editor.SelectedText.Should().Be("begin\nend");
        Start(window); engine.Spoken.Should().Equal("begin"); engine.Complete();
        engine.Spoken.Should().Equal("begin", "end"); engine.Complete(); engine.Spoken.Should().Equal("begin", "end");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FocusedProtectedLiveNoteReadsItsOwnSuffixAndNeverTheBody(bool endnote) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY"); body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        document.Blocks.Add(body); document.MarkedAsFinal = true;
        if (endnote) document.Endnotes[1] = new Endnote(1, "SKIP NOTE_SUFFIX"); else document.Footnotes[1] = new Footnote(1, "SKIP NOTE_SUFFIX");
        window.Editor.LoadDocument(document);
        var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(!endnote, 1); Pump(window);
        var note = pane.CurrentEditor!; note.Should().NotBeNull(); note.IsEditingLocked.Should().BeTrue();
        CaretAt(note, "NOTE_SUFFIX");
        Start(window); engine.Spoken.Should().Equal("NOTE_SUFFIX"); engine.Complete(); engine.Spoken.Should().Equal("NOTE_SUFFIX");
    });

    [Fact]
    public Task FocusedSplitUsesItsOwnCaretRatherThanThePrimarySelection() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("SKIP SPLIT_SUFFIX"));
        window.ToggleSplit(); Pump(window); var split = Field<DocumentView>(window, "_splitEditor");
        split.IsSharedDocumentBindingCurrent.Should().BeTrue();
        CaretAt(split, "SPLIT_SUFFIX");
        Start(window); engine.Spoken.Should().Equal("SPLIT_SUFFIX");
    });

    [Fact]
    public Task VoiceAndRateChangesRetainTheFiniteSelectedScope() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("FINITE"), new Paragraph("UNSELECTED")); window.Editor.FindNext("FINITE").Should().BeTrue();
        var session = Start(window); engine.Spoken.Should().Equal("FINITE");
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeTrue();
        engine.Spoken.Should().Equal("FINITE", "FINITE"); engine.Complete();
        engine.Spoken.Should().Equal("FINITE", "FINITE"); session.IsActive.Should().BeFalse();
    });

    [Theory]
    [InlineData(false, ReviewDisplayMode.AllMarkup)]
    [InlineData(false, ReviewDisplayMode.NoMarkup)]
    [InlineData(false, ReviewDisplayMode.SimpleMarkup)]
    [InlineData(false, ReviewDisplayMode.Original)]
    [InlineData(true, ReviewDisplayMode.AllMarkup)]
    [InlineData(true, ReviewDisplayMode.NoMarkup)]
    [InlineData(true, ReviewDisplayMode.SimpleMarkup)]
    [InlineData(true, ReviewDisplayMode.Original)]
    public Task OriginalDisplayOffsetsAreClippedBeforeHiddenAndCurrentReviewFiltering(bool cell, ReviewDisplayMode mode) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles["hidden-character"] = new DocumentStyle { Id = "hidden-character", Name = "Hidden", Type = StyleType.Character,
            Run = RunFormatting.Default with { Hidden = true } };
        var paragraph = new Paragraph("SKIP"); paragraph.Runs.Add(new Run("SECRET") { StyleId = "hidden-character" });
        paragraph.Runs.Add(new Run("TARGET")); paragraph.Runs.Add(new Run("deleted") { Revision = RevisionKind.Deleted });
        paragraph.Runs.Add(new Run("inserted") { Revision = RevisionKind.Inserted });
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }; paragraph.Runs.Add(field);
        var reference = Run.FootnoteReference(1); paragraph.Runs.Add(reference); paragraph.Runs.Add(new Run("TAIL"));
        document.Footnotes[1] = new Footnote(1, "Not body speech"); document.FootnoteNumbering.StartAt = 23;
        if (cell) { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table); }
        else document.Blocks.Add(paragraph);
        var before = paragraph.Runs.ToArray(); window.Editor.LoadDocument(document); Pump(window); window.Editor.ApplyDisplayForReview(mode);
        CaretAt(window.Editor, "TARGET"); window.Editor.AutomationSnapshot().CaretOffset.Should().Be(10);
        Start(window);
        var expected = "TARGET" + (mode is ReviewDisplayMode.AllMarkup or ReviewDisplayMode.Original ? "deleted" : "")
            + (mode != ReviewDisplayMode.Original ? "inserted" : "") + "123TAIL";
        engine.Spoken.Should().Equal(expected); paragraph.Runs.Should().Equal(before);
        field.Text.Should().Be("cached-source"); reference.Text.Should().Be("1");
    });

    [Theory]
    [InlineData(DocumentViewMode.PrintLayout, "TARGETWEBTAIL")]
    [InlineData(DocumentViewMode.WebLayout, "TARGETTAIL")]
    public Task WebHiddenUsesTheCapturedEditorsActualViewMode(DocumentViewMode mode, string expected) => InWindow((window, engine) =>
    {
        var paragraph = new Paragraph("SKIP TARGET"); paragraph.Runs.Add(new Run("WEB", RunFormatting.Default with { WebHidden = true })); paragraph.Runs.Add(new Run("TAIL"));
        Load(window, paragraph); window.Editor.ViewMode = mode; Pump(window); CaretAt(window.Editor, "TARGET");
        Start(window); engine.Spoken.Should().Equal(expected);
    });

    [Fact]
    public Task NativeAtomicDisplayInteriorCanBeReadWithoutFabricatingAModelBoundary() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.FootnoteNumbering.StartAt = 23;
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FootnoteReference(1)); paragraph.Runs.Add(new Run("TAIL"));
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
        document.Blocks.Add(table); document.Footnotes[1] = new Footnote(1, "NOTE");
        window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus(); window.Editor.PlaceCaretInCell(0, 0, 0, 0, 1);
        Start(window); engine.Spoken.Should().Equal("3TAIL"); paragraph.PlainText.Should().Be("1TAIL");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InvalidSurrogateOrRectangularTargetRefusesWithoutRetryingTheBody(bool rectangle) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY DECOY"));
        var table = Table.Create(1, 2); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("A😀B"));
        document.Blocks.Add(table); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        if (rectangle) window.Editor.SetCellBlockSelection(1, 0, 0, 0, 1); else window.Editor.PlaceCaretInCell(1, 0, 0, 0, 2);
        var session = ProductionSession(window); session.Start().Should().BeFalse(); engine.Spoken.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedBodyAndNoteCellsStartAtTheCanonicalDeepSuffixInAuthoredOrder(bool note) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs.Clear(); inner.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("SKIP DEEP_SUFFIX"));
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph("PARENT_BEFORE")); cell.Paragraphs.Add(new Paragraph("PARENT_AFTER"));
        cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(1);
        if (note)
        {
            var body = new Paragraph("BODY DECOY"); body.Runs.Add(Run.FootnoteReference(1)); document.Blocks.Add(body);
            document.Footnotes[1] = Footnote.FromOrderedBlocks(1, [outer]);
        }
        else { document.Blocks.Add(outer); document.Blocks.Add(new Paragraph("BODY_TAIL")); }
        window.Editor.LoadDocument(document); Pump(window); var editor = window.Editor;
        if (note) { var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(true, 1); Pump(window); editor = pane.CurrentEditor!; }
        CaretAt(editor, "DEEP_SUFFIX"); Start(window); engine.Spoken.Should().Equal("DEEP_SUFFIX");
        engine.Complete(); engine.Spoken.Should().Equal("DEEP_SUFFIX", "PARENT_AFTER"); engine.Complete();
        engine.Spoken.Should().Equal(note ? ["DEEP_SUFFIX", "PARENT_AFTER"] : ["DEEP_SUFFIX", "PARENT_AFTER", "BODY_TAIL"]);
    });

    [Fact]
    public Task MergedContinuationIsSkippedAndDistinctCanonicalOccurrencesAreNotDeduplicated() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("START"));
        var table = Table.Create(2, 2); var repeated = new Paragraph("SAME");
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(repeated); table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(repeated);
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue; table.Rows[1].Cells[0].Paragraphs.Clear(); table.Rows[1].Cells[0].Paragraphs.Add(new Paragraph("MERGED_DECOY"));
        table.Rows[1].Cells[1].Paragraphs.Clear(); table.Rows[1].Cells[1].Paragraphs.Add(new Paragraph("LAST"));
        document.Blocks.Add(table); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        Start(window); for (var index = 0; index < 4; index++) engine.Complete();
        engine.Spoken.Should().Equal("START", "SAME", "SAME", "LAST");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RetainedScopeIgnoresLaterCaretAndFocusButRejectsEqualDataSourceReplacement(bool replace) => InWindow((window, engine) =>
    {
        var paragraph = new Paragraph("FINITE"); Load(window, paragraph, new Paragraph("OTHER")); window.Editor.FindNext("FINITE").Should().BeTrue();
        var session = Start(window); window.Editor.TryCaptureReadAloudSource(out var captured).Should().BeTrue();
        CaretAt(window.Editor, "OTHER"); captured.Scope.IsCurrent.Should().BeTrue();
        var actorId = Environment.CurrentManagedThreadId; int workerId = 0; bool workerCheckAccess = true; bool? workerCurrency = null;
        var worker = new Thread(() => { workerId = Environment.CurrentManagedThreadId; workerCheckAccess = Dispatcher.UIThread.CheckAccess(); workerCurrency = captured.Scope.IsCurrent; }); worker.Start();
        worker.Join(TimeSpan.FromSeconds(5)).Should().BeTrue();
        workerId.Should().NotBe(actorId);
        output.WriteLine($"Captured actor={actorId}; dedicated worker={workerId}; prior CheckAccess-only gate={workerCheckAccess}; captured source currency={workerCurrency}");
        workerCheckAccess.Should().BeFalse("the prior CheckAccess-only gate must be measured independently of the stronger source guard");
        workerCurrency.Should().BeFalse("a dedicated engine thread must not access native visual state");
        if (replace)
        {
            paragraph.Runs[0] = new Run("FINITE"); captured.Scope.IsCurrent.Should().BeFalse();
            session.MoveNext().Should().BeFalse(); session.IsActive.Should().BeFalse();
        }
        else
        {
            session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 3)); engine.Complete();
            engine.Spoken.Should().Equal("FINITE", "FINITE");
        }
    });

    [MacSpeechTheory]
    [InlineData(false, "enter")]
    [InlineData(true, "enter")]
    [InlineData(false, "pointer")]
    [InlineData(true, "pointer")]
    public Task ActualRibbonThenFloatingPlayRetainsTheNewProtectedNoteOwnerAfterABodySession(bool endnote, string route) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY"); body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1)); document.Blocks.Add(body);
        if (endnote) document.Endnotes[1] = new Endnote(1, "SKIP NOTE_SUFFIX"); else document.Footnotes[1] = new Footnote(1, "SKIP NOTE_SUFFIX");
        window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        ClickSpeechRibbon(window, route); var first = window.OwnedWindows.OfType<ReadAloudWindow>().Single();
        ClickPlay(first); engine.Spoken.Should().Equal("BODY1"); first.Close(); Dispatcher.UIThread.RunJobs();
        document.MarkedAsFinal = true;
        var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(!endnote, 1); Pump(window);
        pane.FontEditor.Should().BeNull(); var note = pane.CurrentEditor!; CaretAt(note, "NOTE_SUFFIX");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(note);
        ClickSpeechRibbon(window, route); var controls = window.OwnedWindows.OfType<ReadAloudWindow>().Single();
        ClickPlay(controls); engine.Spoken.Should().Equal("BODY1", "NOTE_SUFFIX");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CompletedOrActiveCaptureReleasesOldDocumentGraphOnLoad(bool complete) => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("OLD")); var session = Start(window);
        if (complete) { engine.Complete(); session.IsActive.Should().BeFalse(); }
        ReadField(window, "_readAloudSourceCapture").Should().NotBeNull();
        Load(window, new Paragraph("NEW"));
        ReadField(window, "_readAloudSourceCapture").Should().BeNull();
        ReadField(window, "_readAloudObservedEditor").Should().BeNull();
        session.IsActive.Should().BeFalse(); engine.Spoken.Should().Equal("OLD");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CompletedNoteCaptureIsReleasedOnPaneHideOrNoteSwitch(bool hide) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        document.Footnotes[1] = new Footnote(1, "OLD_NOTE"); document.Footnotes[2] = new Footnote(2, "NEW_NOTE");
        window.Editor.LoadDocument(document); var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(true, 1); Pump(window);
        pane.CurrentEditor!.Focus(); var session = Start(window); engine.Complete(); session.IsActive.Should().BeFalse();
        if (hide) pane.Toggle(); else pane.ShowAndSelect(true, 2);
        Pump(window); ReadField(window, "_readAloudSourceCapture").Should().BeNull();
        ReadField(window, "_readAloudObservedEditor").Should().BeNull(); engine.Spoken.Should().Equal("OLD_NOTE");
    });

    [Fact]
    public Task WindowCloseUnhooksAndClearsTheRetainedSource() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("OLD")); Start(window); engine.Complete();
        CloseAndPump(window);
        ReadField(window, "_readAloudSourceCapture").Should().BeNull();
        ReadField(window, "_readAloudObservedEditor").Should().BeNull();
    });

    private static object? ReadField(MainWindow window, string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CanonicalNoteRootOrderRetiresAStillUnrefreshedProjection(bool endnote) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY DECOY"));
        var first = new Paragraph("FIRST"); var second = new Paragraph("SECOND");
        if (endnote) document.Endnotes[1] = new Endnote(1) { Content = { first, second } };
        else document.Footnotes[1] = new Footnote(1) { Content = { first, second } };
        window.Editor.LoadDocument(document); var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(!endnote, 1); Pump(window);
        var editor = pane.CurrentEditor!; editor.Focus(); editor.FindNext("FIRST").Should().BeTrue();
        var session = Start(window); editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue();
        var roots = endnote ? document.Endnotes[1].Content : document.Footnotes[1].Content;
        roots.Reverse(); roots[0].Should().BeSameAs(second);
        editor.Document.Blocks[0].Should().BeSameAs(first, "this control must leave the projection stale rather than asking it to refresh");
        capture.Scope.IsCurrent.Should().BeFalse("the canonical note order is the source authority, even while every paragraph is still a member");
        session.MoveNext().Should().BeFalse(); session.IsActive.Should().BeFalse(); engine.Spoken.Should().Equal("FIRST");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedOrderedCellFlowChangesRetireTheOriginalLocationWitness(bool note) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear(); nested.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("DEEP"));
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph("BEFORE")); cell.Paragraphs.Add(new Paragraph("AFTER")); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        if (note) { document.Blocks.Add(new Paragraph("BODY DECOY")); document.Footnotes[1] = Footnote.FromOrderedBlocks(1, [outer]); }
        else document.Blocks.Add(outer);
        window.Editor.LoadDocument(document); Pump(window); var editor = window.Editor;
        if (note) { var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(true, 1); Pump(window); editor = pane.CurrentEditor!; }
        CaretAt(editor, "DEEP"); Start(window); editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue();
        cell.NestedTableParagraphOffsets[0] = 0;
        capture.Scope.IsCurrent.Should().BeFalse("a retained table/cell owner path must not silently adopt a new authored flow");
        engine.Spoken.Should().Equal("DEEP");
    });

    private static void ClickSpeechRibbon(MainWindow window, string route)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));
        tabs.ApplyTemplate(); var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        items.ApplyTemplate(); Pump(window);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review")); Pump(window);
        ((TabItem)tabs.SelectedItem!).Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
        var button = window.GetVisualDescendants().OfType<Button>().SingleOrDefault(item => Equals(item.Tag, "freew.read-aloud") && item.IsVisible);
        if (button is not null)
        {
            button.IsEnabled.Should().BeTrue(); button.Focus().Should().BeTrue();
            if (route == "enter")
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            }
            else
            {
                var point = button.TranslatePoint(new global::Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
                point.Should().NotBeNull(); window.MouseMove(point!.Value); window.MouseDown(point.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
            }
        }
        else
        {
            var anchor = window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, "collapsed:speech") && item.IsVisible);
            anchor.Focus().Should().BeTrue(); var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
            flyout.ShowAt(anchor); Pump(window); var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, "freew.read-aloud"));
            item.IsEnabled.Should().BeTrue(); item.Focus().Should().BeTrue();
            try
            {
                if (route == "enter")
                {
                    var popup = TopLevel.GetTopLevel(item)!;
                    popup.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    popup.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                }
                else
                {
                    var popup = TopLevel.GetTopLevel(item)!;
                    var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), popup);
                    point.Should().NotBeNull(); popup.MouseMove(point!.Value); popup.MouseDown(point.Value, MouseButton.Left); popup.MouseUp(point.Value, MouseButton.Left);
                }
            }
            finally { flyout.Hide(); }
        }
        Pump(window);
    }
    private static void ClickPlay(ReadAloudWindow controls)
    {
        controls.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var button = controls.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ReadAloudPlayPause");
        button.IsEnabled.Should().BeTrue(); button.Focus().Should().BeTrue();
        var invoke = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>();
        invoke.Should().NotBeNull(); invoke!.Invoke(); Dispatcher.UIThread.RunJobs();
    }

    private static ReadAloudSession Start(MainWindow window)
    {
        var session = ProductionSession(window);
        session.Start().Should().BeTrue(); return session;
    }
    private static ReadAloudSession ProductionSession(MainWindow window) => (ReadAloudSession)typeof(MainWindow).GetMethod("EnsureReadAloudSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
    private static void CaretAt(DocumentView editor, string text)
    {
        editor.Focus().Should().BeTrue(); editor.FindNext(text).Should().BeTrue(); SendKey(editor, Key.Left);
        editor.SelectedText.Should().BeEmpty();
    }
    private static void SendKey(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
        editor.RaiseEvent(args); args.Handled.Should().BeTrue();
    }
    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static void Load(MainWindow window, params Paragraph[] paragraphs)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.AddRange(paragraphs);
        window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
    }
    private static void CloseAndPump(MainWindow window)
    {
        if (!window.IsVisible) return;
        var closed = false; void OnClosed(object? sender, EventArgs args) => closed = true;
        window.Closed += OnClosed;
        try
        {
            window.Close(); var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!closed && watch.Elapsed < TimeSpan.FromSeconds(5))
            { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
            closed.Should().BeTrue("the asynchronous close gate must actually complete before cleanup assertions");
        }
        finally { window.Closed -= OnClosed; }
    }
    private static void Pump(MainWindow window) { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
    private static Task InWindow(Action<MainWindow, Engine> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current!; var fluent = new FluentTheme(); application.Styles.Add(fluent);
        MainWindow? window = null;
        try
        {
            var engine = new Engine();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true, createReadAloudEngine: _ => engine) { Width = 1600, Height = 1000 };
            window.Show(); Pump(window); action(window, engine);
        }
        finally
        {
            if (window is not null) { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); CloseAndPump(window); }
            application.Styles.Remove(fluent).Should().BeTrue();
        }
    }, CancellationToken.None);
    private sealed class Engine : ISpeechEngine
    {
        public List<string> Spoken { get; } = []; private Action? _completed;
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); _completed = onCompleted; }
        public void Complete() { var callback = _completed; _completed = null; callback?.Invoke(); }
        public void Pause() { } public void Resume() { } public void Stop() => _completed = null;
    }
    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) => Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print submission in speech checks.");
    }
}
