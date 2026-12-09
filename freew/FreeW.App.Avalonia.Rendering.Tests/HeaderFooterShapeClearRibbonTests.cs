using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Real shell startup and the registered command, rather than a direct editor Clear call.
// This is headless command-routing coverage, not physical ribbon/Cocoa input evidence.
public sealed class HeaderFooterShapeClearRibbonTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task RegisteredClearUsesSelectedHfTextboxWithoutChangingOtherStories(bool footer, bool grouped) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeClearRibbonTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(Create(footer, grouped), path);
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        var autosaves = new List<FreeWAutosaveSession>();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                quickPartLibrary: QuickPartLibrary.LoadFromPath(null),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, store, "hf-clear-ribbon-" + Guid.NewGuid().ToString("N"));
                    autosaves.Add(session); return session;
                }) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); var view = window.Editor; view.Focus().Should().BeTrue();
            var owner = Field<OpenDocumentFileSession>(window, "_documentSession"); var document = owner.Document;
            view.Document.Should().BeSameAs(document); owner.IsDirty.Should().BeFalse();
            var story = footer ? document.FinalSectionHeadersFooters.Footer : document.FinalSectionHeadersFooters.Header;
            story.Should().NotBeNull(); story!.IsReadOnly.Should().BeFalse();
            var anchor = story.Paragraphs.Should().ContainSingle().Which; anchor.Runs.Should().HaveCount(2);
            var drawing = anchor.Runs[1]; var group = drawing.DrawingGroup; Shape shape;
            if (grouped)
            {
                drawing.Shape.Should().BeNull(); group.Should().NotBeNull(); group!.IsValid.Should().BeTrue();
                group.Children.Should().HaveCount(2); shape = group.Children[1].Should().BeOfType<Shape>().Which;
            }
            else { group.Should().BeNull(); drawing.Shape.Should().NotBeNull(); shape = drawing.Shape!; }
            var target = shape.TextParagraphs.Should().ContainSingle().Which;
            var body = document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
            var originalRuns = target.Runs.ToArray(); var styles = document.Styles.ToArray();
            var bodyBefore = JsonSerializer.Serialize(body); var catalog = JsonSerializer.Serialize(styles);
            var anchorPrefix = anchor.Runs[0]; var prefixBefore = JsonSerializer.Serialize(anchorPrefix);
            var sibling = grouped ? group!.Children[0] : null; var siblingBefore = JsonSerializer.Serialize(sibling);
            var before = Snapshot(document); var initial = owner.Editing.GetCommittedState(); var saved = owner.SavedIdentity;
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            var instance = view.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, shape));
            instance.SourceTarget.AnchorParagraph.Should().BeSameAs(anchor); instance.SourceTarget.AnchorRun.Should().BeSameAs(drawing);
            view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 4).Should().BeTrue();
            for (var index = 0; index < 4; index++)
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(key); key.Handled.Should().BeTrue();
            }
            Layout(window); AssertSelection(); AssertOwners();
            var selected = target.Runs.Single(run => run.Text == "TAIL");
            selected.StyleId.Should().Be("CaseUnderline"); selected.Formatting.Italic.Should().BeTrue();
            DocumentRunFormattingResolver.Resolve(document, target, selected).Underline.Should().BeTrue();
            AssertExport(document, footer, grouped, cleared: false);
            Snapshot(document).Should().Be(before); owner.Editing.GetCommittedState().Should().Be(initial);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();

            // The former blanket font denial has been superseded by selected character-format
            // support. General-font effect/dialog semantics have independent tests; Clear keeps
            // every original source, history and export oracle below.
            view.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
            Command(window, "freew.bold").Should().BeAssignableTo<IRibbonStatefulCommand>().Which.GetState().IsEnabled.Should().BeTrue();
            Command(window, "freew.italic").Should().BeAssignableTo<IRibbonStatefulCommand>().Which.GetState().IsEnabled.Should().BeTrue();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observer = owner.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
            Command(window, "freew.clear-formatting").Execute(RibbonCommandContext.Empty); Layout(window);
            selected = target.Runs.Single(run => run.Text == "TAIL");
            // Fail fast before history tails when the shell never reaches the selected source.
            AssertClearedStyle(selected.StyleId); selected.Formatting.Should().Be(RunFormatting.Default);
            var effective = DocumentRunFormattingResolver.Resolve(document, target, selected);
            effective.Underline.Should().BeFalse(); effective.Italic.Should().BeFalse();
            view.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
            AssertSelection(); AssertOwners(); AssertUnselected();
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            var accepted = owner.Editing.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
            owner.SavedIdentity.Should().Be(saved); owner.IsDirty.Should().BeTrue();
            var after = Snapshot(document); AssertExport(document, footer, grouped, cleared: true);

            view.Undo(); Layout(window); AssertSelection(); AssertOwners(); AssertUnselected();
            Snapshot(document).Should().Be(before); target.Runs.Should().Equal(originalRuns);
            for (var index = 0; index < originalRuns.Length; index++) target.Runs[index].Should().BeSameAs(originalRuns[index]);
            owner.Editing.GetCommittedState().Identity.Should().Be(initial.Identity); owner.IsDirty.Should().BeFalse();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); AssertExport(document, footer, grouped, cleared: false);
            view.Redo(); Layout(window); AssertSelection(); AssertOwners(); AssertUnselected();
            Snapshot(document).Should().Be(after); owner.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
            owner.IsDirty.Should().BeTrue(); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            AssertExport(document, footer, grouped, cleared: true);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();

            void AssertSelection()
            {
                view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = view.HeaderFooterShapeCaretInfo!.Value;
                caret.SourceTarget.Shape.Should().BeSameAs(shape); caret.SourceTarget.AnchorParagraph.Should().BeSameAs(anchor);
                caret.SourceTarget.AnchorRun.Should().BeSameAs(drawing); caret.SourceTarget.IsCurrent.Should().BeTrue();
                caret.SourceTarget.ChildPath.Should().Equal(grouped ? new[] { 1 } : Array.Empty<int>());
                caret.Slot.Should().Be(footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header);
                caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(8); view.SelectedText.Should().Be("TAIL");
                view.ShapeTextCaretInfo.Should().BeNull(); view.HeaderFooterCaretInfo.Should().BeNull(); view.CellCaretInfo.Should().BeNull();
                var range = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
                range.IncludesParagraphMark.Should().BeFalse();
            }
            void AssertOwners()
            {
                view.Document.Should().BeSameAs(document); owner.Document.Should().BeSameAs(document);
                document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body); JsonSerializer.Serialize(body).Should().Be(bodyBefore);
                (footer ? document.FinalSectionHeadersFooters.Footer : document.FinalSectionHeadersFooters.Header).Should().BeSameAs(story);
                story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(anchor); anchor.Runs[1].Should().BeSameAs(drawing);
                anchor.Runs[0].Should().BeSameAs(anchorPrefix); JsonSerializer.Serialize(anchorPrefix).Should().Be(prefixBefore);
                shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(target); target.PlainText.Should().Be("LEFTTAILRIGHT");
                if (grouped)
                {
                    drawing.DrawingGroup.Should().BeSameAs(group); group!.Children[0].Should().BeSameAs(sibling);
                    group.Children[1].Should().BeSameAs(shape); JsonSerializer.Serialize(sibling).Should().Be(siblingBefore);
                }
                else drawing.Shape.Should().BeSameAs(shape);
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
            }
            void AssertUnselected()
            {
                target.Runs.Single(run => run.Text == "LEFT").Formatting.Should().BeSameAs(originalRuns[0].Formatting);
                target.Runs.Single(run => run.Text == "RIGHT").Formatting.Should().BeSameAs(originalRuns[2].Formatting);
            }
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try
                {
                    window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
        return true;
    }, CancellationToken.None);

    private static IRibbonCommand Command(MainWindow window, string id)
    {
        var registry = Field<IRibbonCommandRegistry>(window, "_ribbonRegistry");
        registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static T Field<T>(object source, string name) =>
        (T)source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;
    private static void AssertClearedStyle(string? style)
    {
        style.Should().NotBe("CaseUnderline");
        (style is null or "DefaultParagraphFont").Should().BeTrue("only the seeded neutral default is an allowed alias");
    }
    private static void AssertExport(TextDocument document, bool footer, bool grouped, bool cleared)
    {
        var before = Snapshot(document); using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var fresh = DocxReader.Read(stream); var story = footer ? fresh.Footer : fresh.Header;
        story.Should().NotBeNull(); story!.IsReadOnly.Should().BeFalse(); var drawing = story.Paragraphs.Single().Runs[1];
        Shape shape;
        if (grouped)
        {
            drawing.DrawingGroup.Should().NotBeNull(); drawing.DrawingGroup!.IsValid.Should().BeTrue();
            drawing.DrawingGroup.Children.Should().HaveCount(2); shape = drawing.DrawingGroup.Children[1].Should().BeOfType<Shape>().Which;
        }
        else { drawing.Shape.Should().NotBeNull(); shape = drawing.Shape!; }
        var paragraph = shape.TextParagraphs.Should().ContainSingle().Which; paragraph.PlainText.Should().Be("LEFTTAILRIGHT");
        var selected = paragraph.Runs.Single(run => run.Text == "TAIL");
        if (cleared) AssertClearedStyle(selected.StyleId); else selected.StyleId.Should().Be("CaseUnderline");
        selected.Formatting.Italic.Should().Be(!cleared);
        var effective = DocumentRunFormattingResolver.Resolve(fresh, paragraph, selected);
        effective.Underline.Should().Be(!cleared); effective.Italic.Should().Be(!cleared);
        fresh.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_TRAP");
        Snapshot(document).Should().Be(before);
    }
    private static TextDocument Create(bool footer, bool grouped)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", Underline = false, Italic = false };
        document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
        document.Styles["DefaultParagraphFont"] = new DocumentStyle
            { Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character, IsDefault = true, Run = RunFormatting.Default };
        document.Styles["CaseUnderline"] = new DocumentStyle
            { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", raw with { Bold = true }) } });
        var target = new Paragraph { StyleId = "Normal", Runs = { new ModelRun("LEFT", raw),
            new ModelRun("TAIL", RunFormatting.Default with { Italic = true }) { StyleId = "CaseUnderline" },
            new ModelRun("RIGHT", raw with { ColorHex = "#235F91" }) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 42, "#FFFFFF"); shape.TextParagraphs.Add(target);
        ModelRun drawing;
        if (grouped)
        {
            var group = new DrawingGroup { WidthPt = 260, HeightPt = 60 };
            group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12, "#FFFFFF")); group.Children.Add(shape);
            group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 5)); drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        var anchor = new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", raw), drawing } };
        var story = new HeaderFooter { Paragraphs = { anchor } }; if (footer) document.Footer = story; else document.Header = story;
        return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header, document.FinalSectionHeadersFooters.Footer,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph, document.TrackRevisions, document.Protection,
    });
    private static void Layout(MainWindow window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
