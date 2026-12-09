using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Selected literal character formatting in an actual header textbox. The raw-format
/// twins distinguish this domain's command routing from character-style removal. No marked text,
/// tracked formatting, other HF slots or physical Cocoa behavior is inferred.</summary>
public sealed class HeaderFooterShapeSelectedClearFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public Task PublicSelectedHeaderTextboxClearRemovesOnlySelectedCharacterFormatting(bool grouped, bool styleBacked) => Session.Dispatch(() =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeSelectedClearFormattingTests));
        var source = Create(grouped, styleBacked); var document = source.Document;
        using var file = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow(),
            autosave: new(ports => new FreeWAutosaveSession(ports,
                new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery")), "hf-shape-clear-" + Guid.NewGuid().ToString("N"))));
        using var view = new DocumentView(); view.AttachDocument(file.Editing);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            var before = Snapshot(document); var initial = file.Editing.GetCommittedState(); var saved = file.SavedIdentity;
            var originalRuns = source.Target.Runs.ToArray(); var styles = document.Styles.ToArray();
            var catalog = JsonSerializer.Serialize(styles); var paragraphFormatting = source.Target.Formatting;
            var markFormatting = source.Target.MarkFormatting; var bodyBefore = JsonSerializer.Serialize(source.Body);
            var anchorFormatting = source.Anchor.Formatting; var anchorMark = source.Anchor.MarkFormatting;
            var prefixBefore = JsonSerializer.Serialize(source.AnchorPrefix); var siblingBefore = JsonSerializer.Serialize(source.Sibling);
            var defaultRun = document.DefaultRun; var defaultParagraph = document.DefaultParagraph;
            window.Show(); Layout(view); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            var instance = view.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, source.Shape));
            instance.SourceTarget.IsCurrent.Should().BeTrue();
            instance.SourceTarget.AnchorParagraph.Should().BeSameAs(source.Anchor);
            instance.SourceTarget.AnchorRun.Should().BeSameAs(source.DrawingRun);
            instance.SourceTarget.ChildPath.Should().Equal(grouped ? new[] { 1 } : Array.Empty<int>());
            view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 4).Should().BeTrue();
            for (var index = 0; index < 4; index++)
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(key); key.Handled.Should().BeTrue();
            }
            Layout(view); AssertSelection(); AssertOwners();
            // Public import/export and the actual source range must work before the formatting oracle.
            AssertExport(document, grouped, styleBacked, cleared: false);
            originalRuns[1].StyleId.Should().Be(styleBacked ? "CaseUnderline" : null);
            if (styleBacked) originalRuns[1].Formatting.Should().BeSameAs(RunFormatting.Default);
            else { originalRuns[1].Formatting.Underline.Should().BeTrue(); originalRuns[1].Formatting.Italic.Should().BeTrue(); }
            var effective = DocumentRunFormattingResolver.Resolve(document, source.Target, originalRuns[1]);
            effective.Underline.Should().BeTrue(); effective.Italic.Should().Be(!styleBacked);
            DocumentRunFormattingResolver.Resolve(document, source.Target, originalRuns[0]).Underline.Should().BeFalse();
            Snapshot(document).Should().Be(before); file.Editing.GetCommittedState().Should().Be(initial);
            file.IsDirty.Should().BeFalse(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observe = file.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

            view.ClearFormatting(); Layout(view);
            var selected = source.Target.Runs.Single(run => run.Text == "TAIL");
            // Fail at the first unmet capability. History/export tails are not credited on a no-op.
            AssertClearedStyle(selected.StyleId); selected.Formatting.Should().Be(RunFormatting.Default);
            var cleared = DocumentRunFormattingResolver.Resolve(document, source.Target, selected);
            cleared.Underline.Should().BeFalse(); cleared.Italic.Should().BeFalse();
            selected.FormatRevision.Should().BeNull("this baseline has tracking disabled");
            AssertSelection(); AssertOwners(); AssertUnselected();
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
            faults.Should().BeEmpty(); var accepted = file.Editing.GetCommittedState();
            accepted.Identity.Should().NotBe(initial.Identity); file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeTrue();
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var after = Snapshot(document); AssertExport(document, grouped, styleBacked, cleared: true);

            view.Undo(); Layout(view);
            AssertSelection(); AssertOwners(); AssertUnselected(); Snapshot(document).Should().Be(before);
            source.Target.Runs.Should().Equal(originalRuns);
            for (var index = 0; index < originalRuns.Length; index++) source.Target.Runs[index].Should().BeSameAs(originalRuns[index]);
            file.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
            file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeFalse();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            AssertExport(document, grouped, styleBacked, cleared: false);

            view.Redo(); Layout(view);
            AssertSelection(); AssertOwners(); AssertUnselected(); Snapshot(document).Should().Be(after);
            file.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
            file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeTrue();
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            AssertExport(document, grouped, styleBacked, cleared: true);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            faults.Should().BeEmpty();

            void AssertSelection()
            {
                view.HeaderFooterShapeCaretInfo.Should().NotBeNull();
                var caret = view.HeaderFooterShapeCaretInfo!.Value;
                caret.SourceTarget.Document.Should().BeSameAs(document); caret.SourceTarget.IsCurrent.Should().BeTrue();
                caret.SourceTarget.Shape.Should().BeSameAs(source.Shape);
                caret.SourceTarget.AnchorParagraph.Should().BeSameAs(source.Anchor);
                caret.SourceTarget.AnchorRun.Should().BeSameAs(source.DrawingRun);
                caret.SourceTarget.ChildPath.Should().Equal(grouped ? new[] { 1 } : Array.Empty<int>());
                caret.Slot.Should().Be(StoryHeaderFooterSlot.Header); caret.PhysicalPageIndex.Should().Be(0);
                caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(8);
                view.ShapeTextCaretInfo.Should().BeNull(); view.HeaderFooterCaretInfo.Should().BeNull(); view.CellCaretInfo.Should().BeNull();
                view.SelectedText.Should().Be("TAIL");
                var snapshot = view.GetSelectionRichSnapshot(); snapshot.Document.Should().BeSameAs(document);
                var range = snapshot.Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(source.Target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
                range.IncludesParagraphMark.Should().BeFalse();
            }
            void AssertOwners()
            {
                view.Document.Should().BeSameAs(document); file.Editing.Document.Should().BeSameAs(document);
                document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(source.Body);
                source.Body.Runs.Single().Should().BeSameAs(source.BodyRun); source.Body.PlainText.Should().Be("BODY_TRAP");
                JsonSerializer.Serialize(source.Body).Should().Be(bodyBefore);
                document.FinalSectionHeadersFooters.Header.Should().BeSameAs(source.Story);
                source.Story.IsReadOnly.Should().BeFalse(); source.Story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(source.Anchor);
                source.Anchor.Runs[0].Should().BeSameAs(source.AnchorPrefix); source.AnchorPrefix.Text.Should().Be("ANCHOR");
                JsonSerializer.Serialize(source.AnchorPrefix).Should().Be(prefixBefore);
                source.Anchor.Runs[1].Should().BeSameAs(source.DrawingRun);
                source.Anchor.StyleId.Should().Be("Normal"); source.Anchor.Formatting.Should().BeSameAs(anchorFormatting);
                source.Anchor.MarkFormatting.Should().BeSameAs(anchorMark);
                if (grouped)
                {
                    source.DrawingRun.DrawingGroup.Should().BeSameAs(source.Group);
                    source.Group!.Children.Should().HaveCount(2); source.Group.Children[0].Should().BeSameAs(source.Sibling);
                    source.Group.Children[1].Should().BeSameAs(source.Shape); source.Group.ChildOffsets.Should().Equal((0d, 0d), (20d, 10d));
                    JsonSerializer.Serialize(source.Sibling).Should().Be(siblingBefore); source.DrawingRun.Text.Should().BeEmpty();
                }
                else { source.DrawingRun.Shape.Should().BeSameAs(source.Shape); source.DrawingRun.Text.Should().Be("LEFTTAILRIGHT"); }
                source.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(source.Target);
                source.Target.PlainText.Should().Be("LEFTTAILRIGHT"); source.Target.StyleId.Should().Be("Normal");
                source.Target.Formatting.Should().BeSameAs(paragraphFormatting); source.Target.MarkFormatting.Should().BeSameAs(markFormatting);
                document.DefaultRun.Should().BeSameAs(defaultRun); document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
                document.TrackRevisions.Should().BeFalse(); document.DoNotTrackFormatting.Should().BeFalse();
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
            }
            void AssertUnselected()
            {
                var left = source.Target.Runs.Single(run => run.Text == "LEFT");
                left.StyleId.Should().BeNull(); left.Formatting.Should().BeSameAs(originalRuns[0].Formatting);
                var right = source.Target.Runs.Single(run => run.Text == "RIGHT");
                right.StyleId.Should().BeNull(); right.Formatting.Should().BeSameAs(originalRuns[2].Formatting);
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static void AssertClearedStyle(string? style)
    {
        style.Should().NotBe("CaseUnderline");
        (style is null or "DefaultParagraphFont").Should().BeTrue("only the seeded neutral default is an allowed alias");
    }

    private static void AssertExport(TextDocument document, bool grouped, bool styleBacked, bool cleared)
    {
        var before = Snapshot(document);
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var fresh = DocxReader.Read(stream);
        fresh.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_TRAP");
        var story = fresh.FinalSectionHeadersFooters.Header; story.Should().NotBeNull(); story!.IsReadOnly.Should().BeFalse();
        var anchor = story.Paragraphs.Should().ContainSingle().Which;
        anchor.Runs[0].Text.Should().Be("ANCHOR"); var drawing = anchor.Runs[1]; Shape shape;
        if (grouped)
        {
            drawing.Shape.Should().BeNull(); drawing.DrawingGroup.Should().NotBeNull();
            drawing.DrawingGroup!.IsValid.Should().BeTrue(); drawing.DrawingGroup.Children.Should().HaveCount(2);
            drawing.DrawingGroup.Children[0].Should().BeOfType<Shape>().Which.HasText.Should().BeFalse();
            shape = drawing.DrawingGroup.Children[1].Should().BeOfType<Shape>().Which; drawing.Text.Should().BeEmpty();
        }
        else { drawing.DrawingGroup.Should().BeNull(); drawing.Shape.Should().NotBeNull(); shape = drawing.Shape!; drawing.Text.Should().Be("LEFTTAILRIGHT"); }
        var target = shape.TextParagraphs.Should().ContainSingle().Which;
        target.PlainText.Should().Be("LEFTTAILRIGHT"); target.StyleId.Should().Be("Normal");
        var selected = target.Runs.Single(run => run.Text == "TAIL");
        if (cleared) AssertClearedStyle(selected.StyleId); else selected.StyleId.Should().Be(styleBacked ? "CaseUnderline" : null);
        selected.Formatting.Underline.Should().Be(!cleared && !styleBacked);
        selected.Formatting.Italic.Should().Be(!cleared && !styleBacked);
        var effective = DocumentRunFormattingResolver.Resolve(fresh, target, selected);
        effective.Underline.Should().Be(!cleared); effective.Italic.Should().Be(!cleared && !styleBacked);
        var left = target.Runs.Single(run => run.Text == "LEFT"); left.StyleId.Should().BeNull(); left.Formatting.ColorHex.Should().Be("#235F91");
        var right = target.Runs.Single(run => run.Text == "RIGHT"); right.StyleId.Should().BeNull(); right.Formatting.Italic.Should().BeTrue();
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue(); fresh.Styles["DefaultParagraphFont"].Run.Underline.Should().BeFalse();
        Snapshot(document).Should().Be(before, "ordinary export must not mutate the source or catalog");
    }

    private sealed record Source(TextDocument Document, Paragraph Body, ModelRun BodyRun, HeaderFooter Story,
        Paragraph Anchor, ModelRun AnchorPrefix, ModelRun DrawingRun, Shape Shape, Paragraph Target, DrawingGroup? Group, Shape? Sibling);

    private static Source Create(bool grouped, bool styleBacked)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", ColorHex = "#235F91", Underline = false, Italic = false };
        document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default; document.Styles.Clear();
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
        document.Styles["DefaultParagraphFont"] = new DocumentStyle
            { Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character, IsDefault = true, Run = RunFormatting.Default };
        document.Styles["CaseUnderline"] = new DocumentStyle
            { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
        var bodyRun = new ModelRun("BODY_TRAP", raw with { Bold = true });
        var body = new Paragraph { StyleId = "Normal", Runs = { bodyRun } }; document.Blocks.Add(body);
        var selected = new ModelRun("TAIL", styleBacked ? RunFormatting.Default : RunFormatting.Default with { Underline = true, Italic = true })
            { StyleId = styleBacked ? "CaseUnderline" : null };
        var target = new Paragraph { StyleId = "Normal", MarkFormatting = raw,
            Runs = { new ModelRun("LEFT", raw), selected, new ModelRun("RIGHT", raw with { Italic = true }) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF"); shape.TextParagraphs.Add(target);
        DrawingGroup? group = null; Shape? sibling = null; ModelRun drawing;
        if (grouped)
        {
            group = new DrawingGroup { WidthPt = 260, HeightPt = 110 };
            sibling = new Shape(ShapeKind.Rectangle, 12, 12, "#FFFFFF");
            group.Children.Add(sibling); group.Children.Add(shape); group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 10));
            drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        var prefix = new ModelRun("ANCHOR", raw); var anchor = new Paragraph { StyleId = "Normal", Runs = { prefix, drawing } };
        var story = new HeaderFooter { Paragraphs = { anchor } }; document.Header = story;
        return new(document, body, bodyRun, story, anchor, prefix, drawing, shape, target, group, sibling);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), header = document.FinalSectionHeadersFooters.Header,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph, document.Page,
        document.Protection, document.TrackRevisions, document.DoNotTrackFormatting, document.Properties,
    });

    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
}
