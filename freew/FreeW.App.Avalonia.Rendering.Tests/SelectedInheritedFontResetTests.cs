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

// Real dialog resets of inherited effects. Raw source, canonical selection and native
// OOXML remain separate observations; these controls make no Cocoa or Word metric claim.
public sealed class SelectedInheritedFontResetTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false, "hidden")]
    [InlineData(true, "hidden")]
    [InlineData(false, "double-strike")]
    [InlineData(true, "double-strike")]
    [InlineData(false, "superscript")]
    [InlineData(true, "superscript")]
    [InlineData(false, "subscript")]
    [InlineData(true, "subscript")]
    public Task ActualFontDialogResetsTheInheritedEffectWithoutRemovingItsStyle(bool header, string effect) => Session.Dispatch<bool>(async () =>
    {
        using var input = new MemoryStream(); DocxWriter.Write(Create(header, effect), input); input.Position = 0;
        var document = DocxReader.Read(input);
        var body = document.Blocks[0].Should().BeOfType<Paragraph>().Which;
        var target = Target(document, header); var originalRuns = target.Runs.ToArray();
        var original = target.Runs.Single(run => run.Text == "TAIL"); var raw = original.Formatting;
        var paragraphFormatting = target.Formatting; var mark = target.MarkFormatting;
        var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(styles);
        var bodyBefore = JsonSerializer.Serialize(body); var before = Snapshot(document);
        var anchor = header ? document.Header!.Paragraphs.Single() : null; var drawing = anchor?.Runs[1];
        var anchorPrefix = anchor?.Runs[0]; var prefixBefore = JsonSerializer.Serialize(anchorPrefix);
        RawScalarIsReset(raw, effect); original.StyleId.Should().Be("InheritedReset");
        IsEnabled(DocumentRunFormattingResolver.Resolve(document, target, original), effect).Should().BeTrue();
        AssertExport(document, header, effect, false);
        using var file = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow());
        var owner = file.Editing; var saved = file.SavedIdentity;
        using var view = new DocumentView(); view.AttachDocument(owner);
        var window = new Window { Content = view, Width = 1000, Height = 850 };
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        try
        {
            window.Show(); Layout(window); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            if (header)
            {
                var shape = document.Header!.Paragraphs.Single().Runs[1].Shape!;
                var source = view.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, shape)).SourceTarget;
                source.IsCurrent.Should().BeTrue(); view.PlaceCaretInHeaderFooterShape(source, 0, 0, 4).Should().BeTrue();
                for (var index = 0; index < 4; index++)
                {
                    var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                    view.RaiseEvent(key); key.Handled.Should().BeTrue();
                }
            }
            else view.FindNext("TAIL").Should().BeTrue();
            Layout(window); AssertSelection(); view.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
            IsEnabled(view.GetSelectionFormatting().Run, effect).Should().BeTrue();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var initial = owner.GetCommittedState(); Snapshot(document).Should().Be(before); file.IsDirty.Should().BeFalse();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observer = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
            var pending = FontDialog.ShowAndApplyAsync(window, view);
            var dialog = window.OwnedWindows.OfType<FontDialog>().Should().ContainSingle().Which;
            dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window);
            Layout(dialog); var size = FieldControl<ComboBox>(dialog, FontDialogFieldKind.FontSize);
            size.IsVisible.Should().BeTrue(); size.IsEnabled.Should().BeTrue(); size.IsEditable.Should().BeTrue();
            TopLevel.GetTopLevel(size).Should().BeSameAs(dialog); size.ApplyTemplate(); Layout(dialog);
            var inputField = size.GetVisualDescendants().OfType<TextBox>()
                .Single(control => control.Name == "PART_EditableTextBox" && control.IsVisible);
            inputField.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(inputField); view.IsFocused.Should().BeFalse();
            var control = EffectControl(dialog, Effect(effect));
            control.IsVisible.Should().BeTrue(); control.IsEnabled.Should().BeTrue();
            TopLevel.GetTopLevel(control).Should().BeSameAs(dialog); control.IsChecked.Should().BeTrue();
            control.IsChecked = false;
            if (effect is "superscript" or "subscript")
            {
                EffectControl(dialog, FontDialogEffectKind.Superscript).IsChecked.Should().BeFalse();
                EffectControl(dialog, FontDialogEffectKind.Subscript).IsChecked.Should().BeFalse();
            }
            dialog.GetLogicalDescendants().OfType<Button>().Where(button => button.IsDefault)
                .Distinct<Button>(ReferenceEqualityComparer.Instance).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending.WaitAsync(TimeSpan.FromSeconds(10)); Layout(window); dialog.IsVisible.Should().BeFalse();
            var acceptedRun = target.Runs.Single(run => run.Text == "TAIL");
            // Feature boundary: all attachment, selection, initial IO and dialog gates precede this.
            acceptedRun.StyleId.Should().Be("InheritedReset"); RawScalarIsReset(acceptedRun.Formatting, effect);
            IsEnabled(DocumentRunFormattingResolver.Resolve(document, target, acceptedRun), effect).Should().BeFalse(
                "the dialog reset must override the inherited effect while retaining its named style");
            IsEnabled(document.Styles["InheritedReset"].Run!, effect).Should().BeTrue();
            acceptedRun.Formatting.FontFamily.Should().Be(raw.FontFamily); acceptedRun.Formatting.FontSizePt.Should().Be(raw.FontSizePt);
            acceptedRun.Formatting.ColorHex.Should().Be(raw.ColorHex); acceptedRun.Formatting.Bold.Should().Be(raw.Bold);
            acceptedRun.Formatting.Italic.Should().Be(raw.Italic); acceptedRun.Formatting.Underline.Should().Be(raw.Underline);
            acceptedRun.FormatRevision.Should().BeNull();
            AssertSelection(); AssertUnrelated(); AssertExport(document, header, effect, true);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
            faults.Should().BeEmpty(); owner.GetCommittedState().Identity.Should().NotBe(initial.Identity);
            file.IsDirty.Should().BeTrue(); file.SavedIdentity.Should().Be(saved);
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var accepted = owner.GetCommittedState(); var after = Snapshot(document);
            view.Undo(); Layout(window); Snapshot(document).Should().Be(before);
            for (var index = 0; index < originalRuns.Length; index++) target.Runs[index].Should().BeSameAs(originalRuns[index]);
            owner.GetCommittedState().Identity.Should().Be(initial.Identity); file.IsDirty.Should().BeFalse(); file.SavedIdentity.Should().Be(saved); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            IsEnabled(DocumentRunFormattingResolver.Resolve(document, target, original), effect).Should().BeTrue();
            AssertSelection(); AssertUnrelated(); AssertExport(document, header, effect, false);
            view.Redo(); Layout(window); Snapshot(document).Should().Be(after);
            target.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(acceptedRun);
            owner.GetCommittedState().Identity.Should().Be(accepted.Identity); file.IsDirty.Should().BeTrue(); file.SavedIdentity.Should().Be(saved); view.CanRedo.Should().BeFalse();
            AssertSelection(); AssertUnrelated(); AssertExport(document, header, effect, true);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();

            void AssertSelection()
            {
                view.SelectedText.Should().Be("TAIL"); var selection = view.GetSelectionRichSnapshot();
                selection.Document.Should().BeSameAs(document);
                var range = selection.Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
                range.IncludesParagraphMark.Should().BeFalse(); view.CellCaretInfo.Should().BeNull(); view.ShapeTextCaretInfo.Should().BeNull();
                if (header)
                {
                    view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = view.HeaderFooterShapeCaretInfo!.Value;
                    caret.SourceTarget.Shape.Should().BeSameAs(document.Header!.Paragraphs.Single().Runs[1].Shape);
                    caret.SourceTarget.IsCurrent.Should().BeTrue(); caret.ParagraphIndex.Should().Be(0); caret.ParagraphOffset.Should().Be(8);
                }
                else view.HeaderFooterShapeCaretInfo.Should().BeNull();
            }
            void AssertUnrelated()
            {
                view.Document.Should().BeSameAs(document); Target(document, header).Should().BeSameAs(target);
                JsonSerializer.Serialize(body).Should().Be(bodyBefore); target.PlainText.Should().Be("LEFTTAILRIGHT");
                target.Formatting.Should().BeSameAs(paragraphFormatting); target.MarkFormatting.Should().BeSameAs(mark);
                target.Runs.Single(run => run.Text == "LEFT").Formatting.Should().BeSameAs(originalRuns[0].Formatting);
                target.Runs.Single(run => run.Text == "RIGHT").Formatting.Should().BeSameAs(originalRuns[2].Formatting);
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
                if (header)
                {
                    document.Header!.Paragraphs.Single().Should().BeSameAs(anchor); anchor!.Runs[1].Should().BeSameAs(drawing);
                    anchor.Runs[0].Should().BeSameAs(anchorPrefix); JsonSerializer.Serialize(anchorPrefix).Should().Be(prefixBefore);
                }
                view.Revisions.Should().BeEmpty();
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close(); application.Styles.Remove(theme).Should().BeTrue();
        }
        return true;
    }, CancellationToken.None);

    private static void AssertExport(TextDocument document, bool header, string effect, bool reset)
    {
        var before = Snapshot(document); using var stream = new MemoryStream(); DocxWriter.Write(document, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
        {
            var part = header ? zip.Entries.Single(entry => entry.FullName.StartsWith("word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
                : zip.GetEntry("word/document.xml")!;
            using var xmlStream = part.Open(); var xml = XDocument.Load(xmlStream);
            var run = xml.Descendants(W + "r").Single(element => string.Concat(element.Elements(W + "t").Select(text => text.Value)) == "TAIL");
            var properties = run.Element(W + "rPr"); properties.Should().NotBeNull();
            properties!.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("InheritedReset");
            var tag = effect switch { "hidden" => "vanish", "double-strike" => "dstrike", _ => "vertAlign" };
            var authored = properties.Element(W + tag);
            if (!reset) authored.Should().BeNull("the original run inherits the effect rather than authoring it");
            else
            {
                authored.Should().NotBeNull("the reset needs an explicit native override, not omission");
                if (effect is "hidden" or "double-strike") authored!.Attribute(W + "val")!.Value.Should().BeOneOf("0", "false", "off");
                else authored!.Attribute(W + "val")!.Value.Should().Be("baseline");
            }
        }
        stream.Position = 0; var fresh = DocxReader.Read(stream); var paragraph = Target(fresh, header);
        var selected = paragraph.Runs.Single(run => run.Text == "TAIL"); selected.StyleId.Should().Be("InheritedReset");
        RawScalarIsReset(selected.Formatting, effect);
        IsEnabled(DocumentRunFormattingResolver.Resolve(fresh, paragraph, selected), effect).Should().Be(!reset);
        IsEnabled(fresh.Styles["InheritedReset"].Run!, effect).Should().BeTrue();
        paragraph.PlainText.Should().Be("LEFTTAILRIGHT"); ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP");
        Snapshot(document).Should().Be(before);
    }
    private static TextDocument Create(bool header, string effect)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" };
        document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        var inherited = effect switch
        {
            "hidden" => RunFormatting.Default with { Hidden = true },
            "double-strike" => RunFormatting.Default with { DoubleStrikethrough = true },
            "superscript" => RunFormatting.Default with { VerticalAlign = VerticalAlign.Superscript },
            "subscript" => RunFormatting.Default with { VerticalAlign = VerticalAlign.Subscript },
            _ => throw new ArgumentOutOfRangeException(nameof(effect)),
        };
        document.Styles["InheritedReset"] = new DocumentStyle { Id = "InheritedReset", Name = "Inherited Reset", Type = StyleType.Character, Run = inherited };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", basis) } });
        var target = new Paragraph { StyleId = "Normal", MarkFormatting = basis, Runs = { new ModelRun("LEFT", basis),
            new ModelRun("TAIL", RunFormatting.Default with { ColorHex = "#602B80" }) { StyleId = "InheritedReset" }, new ModelRun("RIGHT", basis) } };
        if (header)
        {
            var shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF"); shape.TextParagraphs.Add(target);
            document.Header = new HeaderFooter { Paragraphs = { new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", basis), ModelRun.FromShape(shape) } } } };
        }
        else document.Blocks.Add(target);
        return document;
    }
    private static Paragraph Target(TextDocument document, bool header) => header
        ? document.Header!.Paragraphs.Single().Runs[1].Shape!.TextParagraphs.Single() : (Paragraph)document.Blocks[1];
    private static bool IsEnabled(RunFormatting format, string effect) => effect switch
    {
        "hidden" => format.Hidden, "double-strike" => format.DoubleStrikethrough,
        "superscript" => format.VerticalAlign == VerticalAlign.Superscript,
        "subscript" => format.VerticalAlign == VerticalAlign.Subscript, _ => throw new ArgumentOutOfRangeException(nameof(effect)),
    };
    private static void RawScalarIsReset(RunFormatting format, string effect)
    {
        if (effect == "hidden") format.Hidden.Should().BeFalse();
        else if (effect == "double-strike") format.DoubleStrikethrough.Should().BeFalse();
        else format.VerticalAlign.Should().Be(VerticalAlign.Baseline);
    }
    private static FontDialogEffectKind Effect(string effect) => effect switch
    {
        "hidden" => FontDialogEffectKind.Hidden, "double-strike" => FontDialogEffectKind.DoubleStrikethrough,
        "superscript" => FontDialogEffectKind.Superscript, "subscript" => FontDialogEffectKind.Subscript,
        _ => throw new ArgumentOutOfRangeException(nameof(effect)),
    };
    private static T FieldControl<T>(FontDialog dialog, FontDialogFieldKind kind) where T : Control => dialog.GetLogicalDescendants().OfType<T>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(kind).AutomationId)
        .Distinct<T>(ReferenceEqualityComparer.Instance).Single();
    private static CheckBox EffectControl(FontDialog dialog, FontDialogEffectKind kind) => dialog.GetLogicalDescendants().OfType<CheckBox>()
        .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Effect(kind).AutomationId)
        .Distinct<CheckBox>(ReferenceEqualityComparer.Instance).Single();
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header,
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph,
    });
    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
