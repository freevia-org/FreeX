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

public sealed class ShapeTextCharacterClearFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicSelectedBodyShapeClearRemovesOnlyTheSelectedCharacterStyle(bool grouped) => Session.Dispatch(() =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(ShapeTextCharacterClearFormattingTests));
        var source = Create(grouped); var document = source.Document;
        using var file = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow(),
            autosave: new(ports => new FreeWAutosaveSession(ports,
                new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery")), "shape-clear-" + Guid.NewGuid().ToString("N"))));
        using var view = new DocumentView(); view.AttachDocument(file.Editing);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            var before = Snapshot(document); var initial = file.Editing.GetCommittedState(); var saved = file.SavedIdentity;
            var originalRuns = source.Target.Runs.ToArray(); var styles = document.Styles.ToArray();
            var catalog = JsonSerializer.Serialize(styles); var paragraphFormatting = source.Target.Formatting;
            var markFormatting = source.Target.MarkFormatting;
            var bodyBefore = JsonSerializer.Serialize(source.Body); var prefixBefore = JsonSerializer.Serialize(source.AnchorPrefix);
            var defaultRun = document.DefaultRun; var defaultParagraph = document.DefaultParagraph;
            var siblingBefore = JsonSerializer.Serialize(source.Sibling);
            window.Show(); Layout(view); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            view.SelectFloating(1, 1);
            if (grouped)
            {
                // The unrotated child's authored interior contains the parent's center. Use the actual
                // public parent rectangle and the real pointer route, never an injected child path.
                view.SelectedFloatingInfo.Should().NotBeNull();
                view.SelectedFloatingInfo!.Value.Kind.Should().Be("Group");
                var point = view.TranslatePoint(view.SelectedFloatingInfo.Value.Rect.Center, window);
                point.Should().NotBeNull();
                window.MouseDown(point!.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
                Layout(view);
                view.SelectedFloatingGroupChildPath.Should().Equal(1);
                view.SelectedFloatingShape().Should().BeSameAs(source.Shape);
            }
            else view.SelectedFloatingShape().Should().BeSameAs(source.Shape);
            view.EnterSelectedShapeTextEditing().Should().BeTrue(); Layout(view);
            view.ShapeTextCaretInfo.Should().NotBeNull();
            view.ShapeTextCaretInfo!.Value.Should().Be((1, 1, 0, 0, 4));
            for (var index = 0; index < 4; index++)
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(key); key.Handled.Should().BeTrue();
            }
            Layout(view); AssertSelection(); AssertOwners();
            // Prove the authored shape, child path, text and character-style roles survive ordinary
            // public DOCX before testing Clear. A navigation/provider failure is not a Clear failure.
            AssertExport(document, grouped, cleared: false);
            originalRuns[1].Formatting.Should().BeSameAs(RunFormatting.Default);
            originalRuns[1].StyleId.Should().Be("CaseUnderline");
            DocumentRunFormattingResolver.Resolve(document, source.Target, originalRuns[1]).Underline.Should().BeTrue();
            DocumentRunFormattingResolver.Resolve(document, source.Target, originalRuns[0]).Underline.Should().BeFalse();
            Snapshot(document).Should().Be(before); file.Editing.GetCommittedState().Should().Be(initial);
            file.IsDirty.Should().BeFalse(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observe = file.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

            // Raw formatting is already Default. Removing the selected style link is the whole edit.
            view.ClearFormatting(); Layout(view);
            var selected = source.Target.Runs.Single(run => run.Text == "TAIL");
            AssertClearedStyle(selected.StyleId); selected.Formatting.Should().Be(RunFormatting.Default);
            DocumentRunFormattingResolver.Resolve(document, source.Target, selected).Underline.Should().BeFalse();
            AssertSelection(); AssertOwners(); AssertUnselected();
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
            faults.Should().BeEmpty(); var accepted = file.Editing.GetCommittedState();
            accepted.Identity.Should().NotBe(initial.Identity); file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeTrue();
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var after = Snapshot(document); AssertExport(document, grouped, cleared: true);

            view.Undo(); Layout(view);
            AssertSelection(); AssertOwners(); AssertUnselected(); Snapshot(document).Should().Be(before);
            source.Target.Runs.Should().Equal(originalRuns);
            for (var index = 0; index < originalRuns.Length; index++) source.Target.Runs[index].Should().BeSameAs(originalRuns[index]);
            file.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
            file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeFalse();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); AssertExport(document, grouped, cleared: false);

            view.Redo(); Layout(view);
            AssertSelection(); AssertOwners(); AssertUnselected(); Snapshot(document).Should().Be(after);
            file.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
            file.SavedIdentity.Should().Be(saved); file.IsDirty.Should().BeTrue();
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); AssertExport(document, grouped, cleared: true);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            faults.Should().BeEmpty();

            void AssertSelection()
            {
                view.ShapeTextCaretInfo.Should().NotBeNull();
                view.ShapeTextCaretInfo!.Value.Should().Be((1, 1, 0, 1, 4));
                view.HeaderFooterShapeCaretInfo.Should().BeNull(); view.HeaderFooterCaretInfo.Should().BeNull(); view.CellCaretInfo.Should().BeNull();
                view.SelectedText.Should().Be("TAIL");
                var snapshot = view.GetSelectionRichSnapshot(); snapshot.Document.Should().BeSameAs(document);
                var range = snapshot.Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(source.Target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
                range.IncludesParagraphMark.Should().BeFalse();
                if (grouped) view.SelectedFloatingGroupChildPath.Should().Equal(1);
            }
            void AssertOwners()
            {
                view.Document.Should().BeSameAs(document); file.Editing.Document.Should().BeSameAs(document);
                document.Blocks[0].Should().BeSameAs(source.Body); document.Blocks[1].Should().BeSameAs(source.Anchor);
                source.Body.Runs.Single().Should().BeSameAs(source.BodyRun); source.Body.PlainText.Should().Be("BODY_TRAP");
                source.BodyRun.Formatting.Should().BeSameAs(source.BodyFormatting);
                JsonSerializer.Serialize(source.Body).Should().Be(bodyBefore);
                source.Anchor.Runs[0].Should().BeSameAs(source.AnchorPrefix); source.AnchorPrefix.Text.Should().Be("ANCHOR");
                JsonSerializer.Serialize(source.AnchorPrefix).Should().Be(prefixBefore);
                source.Anchor.Runs[1].Should().BeSameAs(source.DrawingRun);
                if (grouped)
                {
                    source.DrawingRun.DrawingGroup.Should().BeSameAs(source.Group);
                    source.Group!.Children[0].Should().BeSameAs(source.Sibling);
                    source.Group.Children.Should().HaveCount(2); JsonSerializer.Serialize(source.Sibling).Should().Be(siblingBefore);
                    source.Group.Children[1].Should().BeSameAs(source.Shape); source.Group.ChildOffsets.Should().Equal((0d, 0d), (40d, 20d));
                    source.DrawingRun.Text.Should().BeEmpty();
                }
                else { source.DrawingRun.Shape.Should().BeSameAs(source.Shape); source.DrawingRun.Text.Should().Be("LEFTTAILRIGHT"); }
                source.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(source.Target);
                source.Target.PlainText.Should().Be("LEFTTAILRIGHT"); source.Target.StyleId.Should().Be("Normal");
                source.Target.Formatting.Should().BeSameAs(paragraphFormatting); source.Target.MarkFormatting.Should().BeSameAs(markFormatting);
                document.DefaultRun.Should().BeSameAs(defaultRun); document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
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

    private static void AssertExport(TextDocument document, bool grouped, bool cleared)
    {
        var before = Snapshot(document);
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var fresh = DocxReader.Read(stream);
        fresh.Blocks.Should().HaveCount(2);
        ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP");
        var anchor = (Paragraph)fresh.Blocks[1]; anchor.Runs[0].Text.Should().Be("ANCHOR");
        var drawing = anchor.Runs[1]; Shape shape;
        if (grouped)
        {
            drawing.Shape.Should().BeNull(); drawing.DrawingGroup.Should().NotBeNull();
            drawing.DrawingGroup!.IsValid.Should().BeTrue(); drawing.DrawingGroup.Children.Should().HaveCount(2);
            shape = drawing.DrawingGroup.Children[1].Should().BeOfType<Shape>().Which;
            drawing.DrawingGroup.Children[0].Should().BeOfType<Shape>().Which.HasText.Should().BeFalse();
            drawing.Text.Should().BeEmpty();
        }
        else { drawing.DrawingGroup.Should().BeNull(); drawing.Shape.Should().NotBeNull(); shape = drawing.Shape!; drawing.Text.Should().Be("LEFTTAILRIGHT"); }
        var target = shape.TextParagraphs.Should().ContainSingle().Which;
        target.PlainText.Should().Be("LEFTTAILRIGHT"); target.StyleId.Should().Be("Normal");
        var selected = target.Runs.Single(run => run.Text == "TAIL");
        if (cleared) AssertClearedStyle(selected.StyleId); else selected.StyleId.Should().Be("CaseUnderline");
        selected.Formatting.Underline.Should().BeFalse(); selected.Formatting.Italic.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fresh, target, selected).Underline.Should().Be(!cleared);
        var left = target.Runs.Single(run => run.Text == "LEFT"); left.StyleId.Should().BeNull(); left.Formatting.ColorHex.Should().Be("#235F91");
        var right = target.Runs.Single(run => run.Text == "RIGHT"); right.StyleId.Should().BeNull(); right.Formatting.Italic.Should().BeTrue();
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue(); fresh.Styles["DefaultParagraphFont"].Run.Underline.Should().BeFalse();
        Snapshot(document).Should().Be(before, "ordinary export must not mutate the source or catalog");
    }

    private sealed record Source(TextDocument Document, Paragraph Body, ModelRun BodyRun, RunFormatting BodyFormatting,
        Paragraph Anchor, ModelRun AnchorPrefix, ModelRun DrawingRun, Shape Shape, Paragraph Target, DrawingGroup? Group, Shape? Sibling);

    private static Source Create(bool grouped)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", ColorHex = "#235F91" };
        document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default; document.Styles.Clear();
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
        document.Styles["DefaultParagraphFont"] = new DocumentStyle
            { Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character, IsDefault = true, Run = RunFormatting.Default };
        document.Styles["CaseUnderline"] = new DocumentStyle
            { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
        var bodyRun = new ModelRun("BODY_TRAP", raw with { Bold = true });
        var body = new Paragraph { StyleId = "Normal", Runs = { bodyRun } };
        var target = new Paragraph { StyleId = "Normal", MarkFormatting = raw,
            Runs = { new ModelRun("LEFT", raw), new ModelRun("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" },
                new ModelRun("RIGHT", raw with { Italic = true }) } };
        var placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 75, VerticalOffsetPt = 90 };
        var shape = new Shape(ShapeKind.TextBox, 220, 100, "#FFFFFF") { Placement = grouped ? null : placement };
        shape.TextParagraphs.Add(target);
        DrawingGroup? group = null; Shape? sibling = null; ModelRun drawing;
        if (grouped)
        {
            group = new DrawingGroup { WidthPt = 300, HeightPt = 140, Placement = placement };
            sibling = new Shape(ShapeKind.Rectangle, 20, 20, "#FFFFFF");
            group.Children.Add(sibling); group.Children.Add(shape); group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((40, 20));
            drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        var prefix = new ModelRun("ANCHOR", raw); var anchor = new Paragraph { StyleId = "Normal", Runs = { prefix, drawing } };
        document.Blocks.Add(body); document.Blocks.Add(anchor);
        return new(document, body, bodyRun, bodyRun.Formatting, anchor, prefix, drawing, shape, target, group, sibling);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun,
        document.DefaultParagraph, document.Page, document.Protection, document.TrackRevisions, document.Properties,
    });

    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
}
