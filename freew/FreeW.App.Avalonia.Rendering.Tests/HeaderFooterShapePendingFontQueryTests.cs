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

// A pending raw size is combined with the actual HF source character style for observation.
// This does not authorize baking effective style properties into the model or pending raw intent.
public sealed class HeaderFooterShapePendingFontQueryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public Task PublicPendingQueryKeepsTheHfCharacterStyleBeforeActualTyping() => Session.Dispatch<bool>(() =>
    {
        using var f = new Fixture(); f.View.SetSelectionFontSize(18); f.AssertUnchanged();
        f.AssertPendingQuery(); f.AssertUnchanged(); f.TypeAndCheckHistory(); return true;
    }, CancellationToken.None);

    [Fact]
    public Task ReopenedFontDialogShowsPendingSizeAndInheritedEffectsAndCancelKeepsIntent() => Session.Dispatch<bool>(async () =>
    {
        using var f = new Fixture(); f.View.SetSelectionFontSize(18); f.AssertUnchanged();
        var pending = FontDialog.ShowAndApplyAsync(f.Window, f.View);
        var dialog = f.Window.OwnedWindows.OfType<FontDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(f.Window); Layout(dialog);
        var size = Field<ComboBox>(dialog, FontDialogFieldKind.FontSize);
        size.IsVisible.Should().BeTrue(); size.IsEnabled.Should().BeTrue(); size.IsEditable.Should().BeTrue();
        TopLevel.GetTopLevel(size).Should().BeSameAs(dialog); size.ApplyTemplate(); Layout(dialog);
        var input = size.GetVisualDescendants().OfType<TextBox>().Single(control => control.Name == "PART_EditableTextBox" && control.IsVisible);
        input.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs(); dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
        f.View.IsFocused.Should().BeFalse(); size.Text.Should().Be("18"); f.AssertUnchanged();
        // Observe actual attached controls, not a separately constructed dialog-state record.
        var italic = Effect(dialog, FontDialogEffectKind.Italic); italic.IsVisible.Should().BeTrue(); italic.IsEnabled.Should().BeTrue();
        TopLevel.GetTopLevel(italic).Should().BeSameAs(dialog);
        italic.IsChecked.Should().BeTrue("the source character style remains authoritative beside pending size");
        Effect(dialog, FontDialogEffectKind.Underline).IsChecked.Should().BeTrue();
        dialog.GetLogicalDescendants().OfType<Button>().Where(button => button.IsCancel)
            .Distinct<Button>(ReferenceEqualityComparer.Instance).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await pending.WaitAsync(TimeSpan.FromSeconds(10)); f.Layout(); dialog.IsVisible.Should().BeFalse();
        f.AssertUnchanged(); f.AssertPendingQuery(); f.TypeAndCheckHistory(); return true;
    }, CancellationToken.None);

    private static T Field<T>(FontDialog dialog, FontDialogFieldKind kind) where T : Control => dialog.GetLogicalDescendants().OfType<T>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(kind).AutomationId)
        .Distinct<T>(ReferenceEqualityComparer.Instance).Single();
    private static CheckBox Effect(FontDialog dialog, FontDialogEffectKind kind) => dialog.GetLogicalDescendants().OfType<CheckBox>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Effect(kind).AutomationId)
        .Distinct<CheckBox>(ReferenceEqualityComparer.Instance).Single();
    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static Paragraph Target(TextDocument document) => document.Header!.Paragraphs.Single().Runs[1].Shape!.TextParagraphs.Single();
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document; internal readonly OpenDocumentFileSession File; internal readonly DocumentView View;
        internal readonly Window Window; private readonly Paragraph _paragraph, _body; private readonly Shape _shape;
        private readonly ModelRun[] _runs; private readonly RunFormatting? _mark; private readonly ParagraphFormatting _paragraphFormatting;
        private readonly string _before, _bodyBefore, _catalog; private readonly KeyValuePair<string, DocumentStyle>[] _styles;
        private readonly DocumentCommittedStateSnapshot _initial; private readonly DocumentStateIdentity? _saved;
        private readonly FluentTheme _theme = new();
        internal Fixture()
        {
            using var input = new MemoryStream(); DocxWriter.Write(Create(), input); input.Position = 0; Document = DocxReader.Read(input);
            _paragraph = Target(Document); _body = (Paragraph)Document.Blocks[0]; _shape = Document.Header!.Paragraphs.Single().Runs[1].Shape!;
            _runs = _paragraph.Runs.ToArray(); _mark = _paragraph.MarkFormatting; _paragraphFormatting = _paragraph.Formatting;
            _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles); _bodyBefore = JsonSerializer.Serialize(_body); _before = Snapshot(Document);
            File = new(new OpenDocumentEditingSession(Document), new DocumentPersistenceWorkflow()); _initial = File.Editing.GetCommittedState(); _saved = File.SavedIdentity;
            View = new DocumentView(); View.AttachDocument(File.Editing); global::Avalonia.Application.Current!.Styles.Add(_theme);
            Window = new Window { Content = View, Width = 900, Height = 800 };
            try
            {
                Window.Show(); Layout(); View.Focus().Should().BeTrue(); View.FindNext("BODY_TRAP").Should().BeTrue(); View.SelectedText.Should().Be("BODY_TRAP");
                var source = View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, _shape)).SourceTarget;
                View.PlaceCaretInHeaderFooterShape(source, 0, 0, 6).Should().BeTrue(); View.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue(); AssertCaret(6);
                var raw = _runs[1].Formatting; raw.FontSizePt.Should().BeNull(); raw.Italic.Should().BeFalse(); raw.Underline.Should().BeFalse(); _runs[1].StyleId.Should().Be("TypingStyle");
                var effective = DocumentRunFormattingResolver.Resolve(Document, _paragraph, _runs[1]);
                effective.FontSizePt.Should().Be(12); effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
                var initialQuery = View.GetSelectionFormatting(); initialQuery.Run.Italic.Should().BeTrue(); initialQuery.Run.Underline.Should().BeTrue(); AssertUnchanged();
            }
            catch
            {
                try { Window.Close(); View.Dispose(); }
                finally { File.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme); }
                throw;
            }
        }
        internal void Layout() => HeaderFooterShapePendingFontQueryTests.Layout(Window);
        internal void AssertPendingQuery()
        {
            var query = View.GetSelectionFormatting(); query.Run.FontSizePt.Should().Be(18);
            query.Run.Italic.Should().BeTrue("pending size must resolve alongside the same HF character style");
            query.Run.Underline.Should().BeTrue(); query.Run.FontFamily.Should().Be("Carlito"); query.Run.ColorHex.Should().Be("#602B80");
            query.ItalicIndeterminate.Should().BeFalse(); query.UnderlineIndeterminate.Should().BeFalse(); query.SizeIndeterminate.Should().BeFalse();
        }
        internal void AssertUnchanged(bool canRedo = false)
        {
            Snapshot(Document).Should().Be(_before); var state = File.Editing.GetCommittedState();
            if (canRedo)
            {
                state.Availability.Should().Be(DocumentCommittedStateAvailability.Available); state.Identity.Should().Be(_initial.Identity);
                state.ChangeSequence.Should().BeGreaterThan(_initial.ChangeSequence);
            }
            else state.Should().Be(_initial);
            for (var index = 0; index < _runs.Length; index++) _paragraph.Runs[index].Should().BeSameAs(_runs[index]);
            File.IsDirty.Should().BeFalse(); File.SavedIdentity.Should().Be(_saved); View.CanUndo.Should().BeFalse(); View.CanRedo.Should().Be(canRedo);
            View.Revisions.Should().BeEmpty(); AssertCaret(6); AssertOwners();
        }
        internal void TypeAndCheckHistory()
        {
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observer = File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
            View.Focus().Should().BeTrue(); var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Z" };
            View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(); _paragraph.PlainText.Should().Be("LEFTTAZILRIGHT");
            var typed = _paragraph.Runs.Single(run => run.Text == "Z"); typed.StyleId.Should().Be("TypingStyle");
            typed.Formatting.FontSizePt.Should().Be(18); typed.Formatting.Italic.Should().BeFalse(); typed.Formatting.Underline.Should().BeFalse();
            typed.Formatting.FontFamily.Should().BeNull(); typed.Formatting.ColorHex.Should().Be("#602B80"); typed.FormatRevision.Should().BeNull();
            var effective = DocumentRunFormattingResolver.Resolve(Document, _paragraph, typed);
            effective.FontSizePt.Should().Be(18); effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
            AssertCaret(7); AssertOwners(); AssertExport();
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            File.IsDirty.Should().BeTrue(); File.SavedIdentity.Should().Be(_saved); var accepted = File.Editing.GetCommittedState(); var after = Snapshot(Document);
            View.Undo(); Layout(); AssertUnchanged(canRedo: true);
            View.Redo(); Layout(); Snapshot(Document).Should().Be(after); File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
            _paragraph.Runs.Single(run => run.Text == "Z").Should().BeSameAs(typed); File.IsDirty.Should().BeTrue(); File.SavedIdentity.Should().Be(_saved);
            AssertCaret(7); AssertOwners(); AssertExport(); View.CanRedo.Should().BeFalse();
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();
        }
        private void AssertCaret(int offset)
        {
            View.SelectedText.Should().BeEmpty(); View.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = View.HeaderFooterShapeCaretInfo!.Value;
            caret.SourceTarget.Shape.Should().BeSameAs(_shape); caret.SourceTarget.IsCurrent.Should().BeTrue(); caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(offset);
            View.CellCaretInfo.Should().BeNull(); View.ShapeTextCaretInfo.Should().BeNull(); View.HeaderFooterCaretInfo.Should().BeNull();
        }
        private void AssertOwners()
        {
            View.Document.Should().BeSameAs(Document); Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(_body); Target(Document).Should().BeSameAs(_paragraph);
            JsonSerializer.Serialize(_body).Should().Be(_bodyBefore); _paragraph.Formatting.Should().BeSameAs(_paragraphFormatting); _paragraph.MarkFormatting.Should().BeSameAs(_mark);
            JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog); foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
        }
        private void AssertExport()
        {
            var before = Snapshot(Document); using var bytes = new MemoryStream(); DocxWriter.Write(Document, bytes); bytes.Position = 0;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true))
            {
                using var part = zip.Entries.Single(entry => entry.FullName.StartsWith("word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Open();
                var xml = XDocument.Load(part); var properties = xml.Descendants(W + "r").Single(run => run.Element(W + "t")?.Value == "Z").Element(W + "rPr")!;
                properties.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("TypingStyle"); properties.Element(W + "sz")!.Attribute(W + "val")!.Value.Should().Be("36");
                properties.Element(W + "i").Should().BeNull(); properties.Element(W + "u").Should().BeNull();
            }
            bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = Target(fresh); var typed = paragraph.Runs.Single(run => run.Text == "Z");
            typed.StyleId.Should().Be("TypingStyle"); typed.Formatting.FontSizePt.Should().Be(18); typed.Formatting.Italic.Should().BeFalse(); typed.Formatting.Underline.Should().BeFalse();
            var effective = DocumentRunFormattingResolver.Resolve(fresh, paragraph, typed); effective.Italic.Should().BeTrue(); effective.Underline.Should().BeTrue();
            paragraph.PlainText.Should().Be("LEFTTAZILRIGHT"); ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP"); Snapshot(Document).Should().Be(before);
        }
        public void Dispose()
        {
            try { foreach (var child in Window.OwnedWindows.ToArray()) child.Close(); Window.Close(); View.Dispose(); }
            finally { File.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme).Should().BeTrue(); }
        }
    }
    private static TextDocument Create()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" }; document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        document.Styles["TypingStyle"] = new DocumentStyle { Id = "TypingStyle", Name = "Typing Style", Type = StyleType.Character, Run = new RunFormatting { Italic = true, Underline = true } };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", basis) } });
        var paragraph = new Paragraph { StyleId = "Normal", MarkFormatting = basis, Runs = { new ModelRun("LEFT", basis),
            new ModelRun("TAIL", RunFormatting.Default with { ColorHex = "#602B80" }) { StyleId = "TypingStyle" }, new ModelRun("RIGHT", basis) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 42, "#FFFFFF"); shape.TextParagraphs.Add(paragraph);
        document.Header = new HeaderFooter { Paragraphs = { new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", basis), ModelRun.FromShape(shape) } } } };
        return document;
    }
}
