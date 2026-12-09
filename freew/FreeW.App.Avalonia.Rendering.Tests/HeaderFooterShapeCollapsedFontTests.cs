using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Pending font intent is ephemeral until actual input. No selected-range preparation, raw BODY
// caret, private selection hook or diagnostic test port may stand in for the collapsed HF owner.
public sealed class HeaderFooterShapeCollapsedFontTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("dialog", false, false)]
    [InlineData("dialog", true, true)]
    [InlineData("bold", false, false)]
    [InlineData("color", true, false)]
    [InlineData("size", true, true)]
    public Task CollapsedFontChoiceBecomesTypedLiteralFormattingInOneHistoryGesture(string route, bool footer, bool grouped) => Session.Dispatch<bool>(async () =>
    {
        using var f = new Fixture(footer, grouped); f.AssertCaret(6); f.AssertOwners(); f.AssertExport("", route);
        var before = Snapshot(f.Document); var beforeRuns = f.Paragraph.Runs.ToArray(); var mark = f.Paragraph.MarkFormatting;
        var initial = f.File.Editing.GetCommittedState(); var saved = f.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observer = f.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var capability = f.View.CanOpenFontDialogForCurrentTextTarget();
        if (route == "dialog")
        {
            // Execute the real public dialog even on the current unavailable capability, so the
            // baseline can distinguish capability refusal from a lost accepted typing intent.
            var pending = FontDialog.ShowAndApplyAsync(f.Window, f.View);
            var dialog = f.Window.OwnedWindows.OfType<FontDialog>().Should().ContainSingle().Which;
            dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(f.Window); Layout(dialog);
            var size = Field<ComboBox>(dialog, FontDialogFieldKind.FontSize);
            size.IsVisible.Should().BeTrue(); size.IsEnabled.Should().BeTrue(); size.IsEditable.Should().BeTrue();
            TopLevel.GetTopLevel(size).Should().BeSameAs(dialog); size.ApplyTemplate(); Layout(dialog);
            var input = size.GetVisualDescendants().OfType<TextBox>().Single(control => control.Name == "PART_EditableTextBox" && control.IsVisible);
            input.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input); f.View.IsFocused.Should().BeFalse(); size.Text = "18";
            var bold = dialog.GetLogicalDescendants().OfType<CheckBox>().Where(control => AutomationProperties.GetAutomationId(control)
                == FontDialogPlanner.Surface.Effect(FontDialogEffectKind.Bold).AutomationId).Distinct<CheckBox>(ReferenceEqualityComparer.Instance).Single();
            bold.IsChecked.Should().BeFalse(); bold.IsChecked = true;
            dialog.GetLogicalDescendants().OfType<Button>().Where(button => button.IsDefault)
                .Distinct<Button>(ReferenceEqualityComparer.Instance).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending.WaitAsync(TimeSpan.FromSeconds(10)); f.Layout(); dialog.IsVisible.Should().BeFalse();
        }
        else if (route == "bold") f.View.ToggleBold();
        else if (route == "color") f.View.SetFontColor("#264A72");
        else f.View.SetSelectionFontSize(18);
        f.Layout();
        // A collapsed choice is not a canonical formatting edit or a tracked-format revision.
        Snapshot(f.Document).Should().Be(before); f.File.Editing.GetCommittedState().Should().Be(initial);
        for (var index = 0; index < beforeRuns.Length; index++) f.Paragraph.Runs[index].Should().BeSameAs(beforeRuns[index]);
        f.Paragraph.MarkFormatting.Should().BeSameAs(mark); f.File.IsDirty.Should().BeFalse(); f.File.SavedIdentity.Should().Be(saved);
        f.View.CanUndo.Should().BeFalse(); f.View.CanRedo.Should().BeFalse(); f.View.Revisions.Should().BeEmpty(); transitions.Should().BeEmpty();
        f.AssertCaret(6); f.View.Focus().Should().BeTrue();
        var text = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Z" };
        f.View.RaiseEvent(text); text.Handled.Should().BeTrue(); f.Layout();
        f.Paragraph.PlainText.Should().Be("LEFTTAZILRIGHT"); var typed = RunAt(f.Paragraph, 6);
        // Observe actual typed formatting before capability: a capability failure must not
        // hide the action's result or grant unexecuted assertions through aggregation assumptions.
        AssertChosen(f.Document, f.Paragraph, typed, route);
        capability.Should().BeTrue("a valid collapsed HF literal owner needs the Font capability");
        typed.StyleId.Should().Be("TypingStyle"); typed.FormatRevision.Should().BeNull(); typed.Revision.Should().Be(RevisionKind.None);
        f.AssertCaret(7); f.AssertOwners(); f.AssertExport("Z", route);
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
        f.File.IsDirty.Should().BeTrue(); f.File.SavedIdentity.Should().Be(saved);
        var accepted = f.File.Editing.GetCommittedState(); var after = Snapshot(f.Document); accepted.Identity.Should().NotBe(initial.Identity);
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.AssertCaret(6); f.AssertOwners();
        for (var index = 0; index < beforeRuns.Length; index++) f.Paragraph.Runs[index].Should().BeSameAs(beforeRuns[index]);
        f.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity); f.File.IsDirty.Should().BeFalse(); f.File.SavedIdentity.Should().Be(saved);
        f.View.CanUndo.Should().BeFalse(); f.View.CanRedo.Should().BeTrue(); f.AssertExport("", route);
        f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); RunAt(f.Paragraph, 6).Should().BeSameAs(typed);
        f.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity); f.File.IsDirty.Should().BeTrue(); f.File.SavedIdentity.Should().Be(saved);
        f.AssertCaret(7); f.AssertOwners(); f.AssertExport("Z", route); f.View.CanRedo.Should().BeFalse();
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadOnlyOrReplacedEqualHfOwnerCannotPublishPendingIntentOrBorrowBody(bool replaceEqualOwner) => Session.Dispatch<bool>(() =>
    {
        using var f = new Fixture(true, true, readOnly: !replaceEqualOwner); f.AssertCaret(6);
        var body = JsonSerializer.Serialize(f.Body);
        if (!replaceEqualOwner) f.View.CanOpenFontDialogForCurrentTextTarget().Should().BeFalse();
        var beforeChoice = Snapshot(f.Document); var beforeState = f.File.Editing.GetCommittedState();
        f.View.SetSelectionFontSize(18); f.View.SetFontColor("#264A72"); f.Layout();
        Snapshot(f.Document).Should().Be(beforeChoice); f.File.Editing.GetCommittedState().Should().Be(beforeState);
        if (replaceEqualOwner)
        {
            var replacement = DocumentModelCloner.CloneHeaderFooter(f.Document.Footer, RevisionClonePolicy.Preserve)!;
            replacement.Should().NotBeSameAs(f.Story); replacement.Paragraphs.Single().Runs[1].DrawingGroup!.Children[1].Should().NotBeSameAs(f.Shape);
            f.Document.Footer = replacement; f.File.Editing.RecordExternalMutation(); f.Source.IsCurrent.Should().BeFalse();
        }
        var before = Snapshot(f.Document); var initial = f.File.Editing.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); using var observer = f.File.Editing.ObserveCommittedTransitions(transitions.Add, _ => { });
        f.View.Focus().Should().BeTrue(); var text = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Z" };
        f.View.RaiseEvent(text); text.Handled.Should().BeTrue(); f.Layout();
        Snapshot(f.Document).Should().Be(before); f.File.Editing.GetCommittedState().Should().Be(initial);
        JsonSerializer.Serialize(f.Body).Should().Be(body); f.View.CanUndo.Should().BeFalse(); f.View.CanRedo.Should().BeFalse(); transitions.Should().BeEmpty();
        Target(f.Document, true, true).PlainText.Should().Be("LEFTTAILRIGHT");
        if (replaceEqualOwner)
        {
            // Stale input/refusal was measured above. A fresh public view supplies replacement
            // layout after external mutation; this proves no intent leaks globally across views.
            using var currentView = new DocumentView(); currentView.AttachDocument(f.File.Editing);
            f.Window.Content = currentView; f.Layout(); currentView.Focus().Should().BeTrue();
            Snapshot(f.Document).Should().Be(before); f.File.Editing.GetCommittedState().Should().Be(initial);
            // A later explicit caret in the replacement owner must not inherit the retired intent.
            var currentParagraph = Target(f.Document, true, true);
            var currentShape = (Shape)f.Document.Footer!.Paragraphs.Single().Runs[1].DrawingGroup!.Children[1];
            var source = currentView.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, currentShape)).SourceTarget;
            source.IsCurrent.Should().BeTrue(); currentView.PlaceCaretInHeaderFooterShape(source, 0, 0, 6).Should().BeTrue();
            var next = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Y" };
            currentView.RaiseEvent(next); next.Handled.Should().BeTrue(); f.Layout(); currentParagraph.PlainText.Should().Be("LEFTTAYILRIGHT");
            var typed = RunAt(currentParagraph, 6); typed.StyleId.Should().Be("TypingStyle"); typed.Formatting.FontSizePt.Should().BeNull();
            typed.Formatting.ColorHex.Should().Be("#602B80"); DocumentRunFormattingResolver.Resolve(f.Document, currentParagraph, typed).FontSizePt.Should().Be(12);
            JsonSerializer.Serialize(f.Body).Should().Be(body); currentView.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before);
            currentView.Redo(); f.Layout(); currentParagraph.PlainText.Should().Be("LEFTTAYILRIGHT"); JsonSerializer.Serialize(f.Body).Should().Be(body);
        }
        return true;
    }, CancellationToken.None);

    private static void AssertChosen(TextDocument document, Paragraph paragraph, ModelRun typed, string route)
    {
        var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, typed);
        typed.StyleId.Should().Be("TypingStyle"); effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
        typed.Formatting.Bold.Should().Be(route is "bold" or "dialog"); effective.Bold.Should().Be(route is "bold" or "dialog");
        typed.Formatting.FontSizePt.Should().Be(route is "size" or "dialog" ? 18 : null);
        effective.FontSizePt.Should().Be(route is "size" or "dialog" ? 18 : 12);
        typed.Formatting.ColorHex.Should().Be(route == "color" ? "#264A72" : "#602B80");
        effective.ColorHex.Should().Be(route == "color" ? "#264A72" : "#602B80"); typed.Formatting.FontFamily.Should().BeNull();
    }
    private static ModelRun RunAt(Paragraph paragraph, int offset)
    {
        var position = 0;
        foreach (var run in paragraph.Runs) { var end = position + run.Text.Length; if (offset >= position && offset < end) return run; position = end; }
        throw new InvalidOperationException("The typed source character has no retained literal run.");
    }
    private static Paragraph Target(TextDocument document, bool footer, bool grouped)
    {
        var drawing = (footer ? document.Footer : document.Header)!.Paragraphs.Single().Runs[1];
        return (grouped ? (Shape)drawing.DrawingGroup!.Children[1] : drawing.Shape!).TextParagraphs.Single();
    }
    private static T Field<T>(FontDialog dialog, FontDialogFieldKind kind) where T : Control => dialog.GetLogicalDescendants().OfType<T>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(kind).AutomationId)
        .Distinct<T>(ReferenceEqualityComparer.Instance).Single();
    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header, document.FinalSectionHeadersFooters.Footer,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph, document.Protection });

    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document; internal readonly OpenDocumentFileSession File; internal readonly DocumentView View;
        internal readonly Window Window; internal readonly Paragraph Body, Anchor, Paragraph; internal readonly HeaderFooter Story;
        internal readonly ModelRun Drawing; internal readonly Shape Shape; internal readonly ShapeTextSourceTarget Source;
        private readonly bool _footer, _grouped; private readonly string _body, _catalog, _prefix;
        private readonly KeyValuePair<string, DocumentStyle>[] _styles; private readonly FluentTheme _theme = new();
        internal Fixture(bool footer, bool grouped, bool readOnly = false)
        {
            _footer = footer; _grouped = grouped;
            using var input = new MemoryStream(); DocxWriter.Write(Create(footer, grouped, readOnly), input); input.Position = 0; Document = DocxReader.Read(input);
            Story = (footer ? Document.Footer : Document.Header)!; Anchor = Story.Paragraphs.Single(); Drawing = Anchor.Runs[1];
            Shape = grouped ? (Shape)Drawing.DrawingGroup!.Children[1] : Drawing.Shape!; Paragraph = Shape.TextParagraphs.Single(); Body = (Paragraph)Document.Blocks[0];
            _body = JsonSerializer.Serialize(Body); _prefix = JsonSerializer.Serialize(Anchor.Runs[0]); _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles);
            File = new(new OpenDocumentEditingSession(Document), new DocumentPersistenceWorkflow()); View = new DocumentView(); View.AttachDocument(File.Editing);
            global::Avalonia.Application.Current!.Styles.Add(_theme); Window = new Window { Content = View, Width = 1000, Height = 850 };
            try
            {
                Window.Show(); Layout(); View.Focus().Should().BeTrue(); View.FindNext("BODY_TRAP").Should().BeTrue(); View.SelectedText.Should().Be("BODY_TRAP");
                Source = View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape)).SourceTarget;
                View.PlaceCaretInHeaderFooterShape(Source, 0, 0, 6).Should().BeTrue(); Layout();
                Paragraph.Runs[1].StyleId.Should().Be("TypingStyle"); var resolved = DocumentRunFormattingResolver.Resolve(Document, Paragraph, Paragraph.Runs[1]);
                resolved.Italic.Should().BeTrue(); resolved.Underline.Should().BeTrue(); resolved.Bold.Should().BeFalse(); resolved.FontSizePt.Should().Be(12);
                View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse(); File.IsDirty.Should().BeFalse();
            }
            catch
            {
                try { Window.Close(); View.Dispose(); }
                finally { File.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme); }
                throw;
            }
        }
        internal void Layout() => HeaderFooterShapeCollapsedFontTests.Layout(Window);
        internal void AssertCaret(int offset)
        {
            View.SelectedText.Should().BeEmpty(); View.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = View.HeaderFooterShapeCaretInfo!.Value;
            caret.SourceTarget.Shape.Should().BeSameAs(Shape); caret.SourceTarget.AnchorParagraph.Should().BeSameAs(Anchor); caret.SourceTarget.AnchorRun.Should().BeSameAs(Drawing);
            caret.SourceTarget.IsCurrent.Should().BeTrue(); caret.SourceTarget.ChildPath.Should().Equal(_grouped ? new[] { 1 } : Array.Empty<int>());
            caret.Slot.Should().Be(_footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header); caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(offset);
            View.ShapeTextCaretInfo.Should().BeNull(); View.CellCaretInfo.Should().BeNull(); View.HeaderFooterCaretInfo.Should().BeNull();
            View.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        }
        internal void AssertOwners()
        {
            View.Document.Should().BeSameAs(Document); Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(Body); JsonSerializer.Serialize(Body).Should().Be(_body);
            (_footer ? Document.Footer : Document.Header).Should().BeSameAs(Story); Story.Paragraphs.Single().Should().BeSameAs(Anchor); Anchor.Runs[1].Should().BeSameAs(Drawing);
            Target(Document, _footer, _grouped).Should().BeSameAs(Paragraph); JsonSerializer.Serialize(Anchor.Runs[0]).Should().Be(_prefix);
            JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog); foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
        }
        internal void AssertExport(string inserted, string route)
        {
            var before = Snapshot(Document); using var bytes = new MemoryStream(); DocxWriter.Write(Document, bytes); bytes.Position = 0;
            if (inserted.Length > 0)
            {
                using var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true);
                var part = zip.Entries.Single(entry => entry.FullName.StartsWith(_footer ? "word/footer" : "word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
                using var stream = part.Open(); var xml = XDocument.Load(stream);
                var run = xml.Descendants(W + "r").Single(item => item.Element(W + "t")?.Value == "Z"); var properties = run.Element(W + "rPr")!;
                properties.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("TypingStyle");
                if (route is "size" or "dialog") properties.Element(W + "sz")!.Attribute(W + "val")!.Value.Should().Be("36");
                if (route is "bold" or "dialog") properties.Element(W + "b").Should().NotBeNull();
                if (route == "color") properties.Element(W + "color")!.Attribute(W + "val")!.Value.Should().Be("264A72");
            }
            bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = Target(fresh, _footer, _grouped);
            paragraph.PlainText.Should().Be("LEFTTA" + inserted + "ILRIGHT"); ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP");
            if (inserted.Length > 0) AssertChosen(fresh, paragraph, RunAt(paragraph, 6), route);
            else paragraph.Runs.Single(run => run.Text == "TAIL").StyleId.Should().Be("TypingStyle");
            Snapshot(Document).Should().Be(before);
        }
        public void Dispose()
        {
            try { foreach (var child in Window.OwnedWindows.ToArray()) child.Close(); Window.Close(); View.Dispose(); }
            finally { File.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme).Should().BeTrue(); }
        }
    }
    private static TextDocument Create(bool footer, bool grouped, bool readOnly)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" }; document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Protection = new(readOnly ? ProtectionMode.ReadOnly : ProtectionMode.None);
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        document.Styles["TypingStyle"] = new DocumentStyle { Id = "TypingStyle", Name = "Typing Style", Type = StyleType.Character, Run = new RunFormatting { Italic = true, Underline = true } };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", basis) } });
        var paragraph = new Paragraph { StyleId = "Normal", MarkFormatting = basis, Runs = { new ModelRun("LEFT", basis),
            new ModelRun("TAIL", RunFormatting.Default with { ColorHex = "#602B80" }) { StyleId = "TypingStyle" }, new ModelRun("RIGHT", basis) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF"); shape.TextParagraphs.Add(paragraph); ModelRun drawing;
        if (grouped)
        {
            var group = new DrawingGroup { WidthPt = 260, HeightPt = 110 }; group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12)); group.Children.Add(shape);
            group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 5)); drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        var story = new HeaderFooter { Paragraphs = { new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", basis), drawing } } } };
        if (footer) document.Footer = story; else document.Header = story; return document;
    }
}
