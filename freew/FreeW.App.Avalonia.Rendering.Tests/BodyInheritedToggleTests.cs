using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Public selected-BODY toggle behavior, independent of the Font dialog desired-value route.
public sealed class BodyInheritedToggleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("bold")]
    [InlineData("italic")]
    [InlineData("underline")]
    [InlineData("strike")]
    [InlineData("all-caps")]
    [InlineData("small-caps")]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("superscript")]
    [InlineData("subscript")]
    public Task PublicToggleTurnsOffTheInheritedEffectWithoutRemovingTheCharacterStyle(string effect) => Session.Dispatch<bool>(() =>
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(Create(effect), bytes); bytes.Position = 0;
        var document = DocxReader.Read(bytes); var paragraph = (Paragraph)document.Blocks[1];
        var trap = (Paragraph)document.Blocks[0]; var trapBefore = JsonSerializer.Serialize(trap);
        var originalRuns = paragraph.Runs.ToArray(); var original = originalRuns[1]; var raw = original.Formatting;
        var paragraphFormatting = paragraph.Formatting; var mark = paragraph.MarkFormatting;
        var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(styles); var before = Snapshot(document);
        original.Text.Should().Be("TAIL"); original.StyleId.Should().Be("InheritedToggle");
        Enabled(raw, effect).Should().BeFalse(); raw.ExplicitlyOff.Should().Be(RunToggleOverrides.None);
        raw.VerticalAlignExplicitBaseline.Should().BeFalse();
        Enabled(DocumentRunFormattingResolver.Resolve(document, paragraph, original), effect).Should().BeTrue();
        AssertExport(document, effect, false);
        using var file = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow());
        using var view = new DocumentView(); view.AttachDocument(file.Editing);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); Layout(); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            view.FindNext("TAIL").Should().BeTrue(); Layout(); AssertSelection();
            Enabled(view.GetSelectionFormatting().Run, effect).Should().BeTrue();
            file.IsDirty.Should().BeFalse(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var initial = file.Editing.GetCommittedState(); var saved = file.SavedIdentity;
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observer = file.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
            Snapshot(document).Should().Be(before);

            Toggle(view, effect); Layout();
            var acceptedRun = paragraph.Runs.Single(run => run.Text == "TAIL");
            // Fail at what the real public action did, before granting history/serialization tails.
            Enabled(DocumentRunFormattingResolver.Resolve(document, paragraph, acceptedRun), effect).Should().BeFalse(
                "one selected BODY toggle must turn off an already effective inherited value");
            Enabled(acceptedRun.Formatting, effect).Should().BeFalse();
            if (effect is "superscript" or "subscript")
            {
                acceptedRun.Formatting.VerticalAlign.Should().Be(VerticalAlign.Baseline);
                acceptedRun.Formatting.VerticalAlignExplicitBaseline.Should().BeTrue();
            }
            else (acceptedRun.Formatting.ExplicitlyOff & Mask(effect)).Should().Be(Mask(effect));
            acceptedRun.StyleId.Should().Be("InheritedToggle"); acceptedRun.FormatRevision.Should().BeNull();
            acceptedRun.Formatting.ColorHex.Should().Be(raw.ColorHex); acceptedRun.Formatting.CharacterSpacingPt.Should().Be(raw.CharacterSpacingPt);
            acceptedRun.Formatting.FontFamily.Should().Be(raw.FontFamily); acceptedRun.Formatting.FontSizePt.Should().Be(raw.FontSizePt);
            Enabled(document.Styles["InheritedToggle"].Run, effect).Should().BeTrue();
            AssertSelection(); AssertUnrelated(); AssertExport(document, effect, true);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            file.IsDirty.Should().BeTrue(); file.SavedIdentity.Should().Be(saved); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var accepted = file.Editing.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity); var after = Snapshot(document);
            view.Undo(); Layout(); Snapshot(document).Should().Be(before);
            for (var index = 0; index < originalRuns.Length; index++) paragraph.Runs[index].Should().BeSameAs(originalRuns[index]);
            file.Editing.GetCommittedState().Identity.Should().Be(initial.Identity); file.IsDirty.Should().BeFalse(); file.SavedIdentity.Should().Be(saved);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); AssertSelection(); AssertUnrelated(); AssertExport(document, effect, false);
            view.Redo(); Layout(); Snapshot(document).Should().Be(after); paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(acceptedRun);
            file.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity); file.IsDirty.Should().BeTrue(); file.SavedIdentity.Should().Be(saved);
            view.CanRedo.Should().BeFalse(); AssertSelection(); AssertUnrelated(); AssertExport(document, effect, true);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();

            void AssertSelection()
            {
                view.SelectedText.Should().Be("TAIL"); var selected = view.GetSelectionRichSnapshot(); selected.Document.Should().BeSameAs(document);
                var range = selected.Ranges.Should().ContainSingle().Which; range.Paragraph.Should().BeSameAs(paragraph);
                range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8); range.IncludesParagraphMark.Should().BeFalse();
                view.CellCaretInfo.Should().BeNull(); view.ShapeTextCaretInfo.Should().BeNull();
                view.HeaderFooterCaretInfo.Should().BeNull(); view.HeaderFooterShapeCaretInfo.Should().BeNull();
            }
            void AssertUnrelated()
            {
                view.Document.Should().BeSameAs(document); document.Blocks[0].Should().BeSameAs(trap); document.Blocks[1].Should().BeSameAs(paragraph);
                JsonSerializer.Serialize(trap).Should().Be(trapBefore); paragraph.PlainText.Should().Be("LEFTTAILRIGHT");
                paragraph.Formatting.Should().BeSameAs(paragraphFormatting); paragraph.MarkFormatting.Should().BeSameAs(mark);
                paragraph.Runs.Single(run => run.Text == "LEFT").Formatting.Should().BeSameAs(originalRuns[0].Formatting);
                paragraph.Runs.Single(run => run.Text == "RIGHT").Formatting.Should().BeSameAs(originalRuns[2].Formatting);
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
                view.Revisions.Should().BeEmpty();
            }
            void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    private static TextDocument Create(string effect)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" };
        document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        var inherited = effect switch
        {
            "bold" => new RunFormatting { Bold = true }, "italic" => new RunFormatting { Italic = true },
            "underline" => new RunFormatting { Underline = true }, "strike" => new RunFormatting { Strikethrough = true },
            "all-caps" => new RunFormatting { AllCaps = true }, "small-caps" => new RunFormatting { SmallCaps = true },
            "hidden" => new RunFormatting { Hidden = true }, "double-strike" => new RunFormatting { DoubleStrikethrough = true },
            "superscript" => new RunFormatting { VerticalAlign = VerticalAlign.Superscript },
            "subscript" => new RunFormatting { VerticalAlign = VerticalAlign.Subscript }, _ => throw new ArgumentOutOfRangeException(nameof(effect)),
        };
        document.Styles["InheritedToggle"] = new DocumentStyle { Id = "InheritedToggle", Name = "Inherited Toggle", Type = StyleType.Character, Run = inherited };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", basis) } });
        document.Blocks.Add(new Paragraph { StyleId = "Normal", MarkFormatting = basis, Runs = { new ModelRun("LEFT", basis),
            new ModelRun("TAIL", RunFormatting.Default with { ColorHex = "#602B80", CharacterSpacingPt = 0.5 }) { StyleId = "InheritedToggle" }, new ModelRun("RIGHT", basis) } });
        return document;
    }
    private static void AssertExport(TextDocument document, string effect, bool reset)
    {
        var before = Snapshot(document); using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(input);
            var run = xml.Descendants(W + "r").Single(item => item.Element(W + "t")?.Value == "TAIL"); var properties = run.Element(W + "rPr")!;
            properties.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("InheritedToggle");
            var tag = effect switch { "bold" => "b", "italic" => "i", "underline" => "u", "strike" => "strike", "all-caps" => "caps", "small-caps" => "smallCaps", "hidden" => "vanish", "double-strike" => "dstrike", _ => "vertAlign" };
            var authored = properties.Element(W + tag);
            if (!reset) authored.Should().BeNull();
            else
            {
                authored.Should().NotBeNull(); var value = authored!.Attribute(W + "val")!.Value;
                if (effect is "superscript" or "subscript") value.Should().Be("baseline");
                else if (effect == "underline") value.Should().Be("none");
                else value.Should().BeOneOf("0", "false", "off");
            }
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = (Paragraph)fresh.Blocks[1]; var selected = paragraph.Runs.Single(run => run.Text == "TAIL");
        selected.StyleId.Should().Be("InheritedToggle"); Enabled(selected.Formatting, effect).Should().BeFalse();
        Enabled(DocumentRunFormattingResolver.Resolve(fresh, paragraph, selected), effect).Should().Be(!reset);
        Enabled(fresh.Styles["InheritedToggle"].Run, effect).Should().BeTrue(); paragraph.PlainText.Should().Be("LEFTTAILRIGHT");
        ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP"); Snapshot(document).Should().Be(before);
    }
    private static void Toggle(DocumentView view, string effect)
    {
        switch (effect)
        {
            case "bold": view.ToggleBold(); break; case "italic": view.ToggleItalic(); break;
            case "underline": view.ToggleUnderline(); break; case "strike": view.ToggleStrikethrough(); break;
            case "all-caps": view.ToggleAllCaps(); break; case "small-caps": view.ToggleSmallCaps(); break;
            case "hidden": view.ToggleHidden(); break; case "double-strike": view.ToggleDoubleStrikethrough(); break;
            case "superscript": view.ToggleSuperscript(); break; case "subscript": view.ToggleSubscript(); break;
            default: throw new ArgumentOutOfRangeException(nameof(effect));
        }
    }
    private static bool Enabled(RunFormatting format, string effect) => effect switch
    {
        "bold" => format.Bold, "italic" => format.Italic, "underline" => format.Underline, "strike" => format.Strikethrough,
        "all-caps" => format.AllCaps, "small-caps" => format.SmallCaps, "hidden" => format.Hidden, "double-strike" => format.DoubleStrikethrough,
        "superscript" => format.VerticalAlign == VerticalAlign.Superscript, "subscript" => format.VerticalAlign == VerticalAlign.Subscript,
        _ => throw new ArgumentOutOfRangeException(nameof(effect)),
    };
    private static RunToggleOverrides Mask(string effect) => effect switch
    {
        "bold" => RunToggleOverrides.Bold, "italic" => RunToggleOverrides.Italic, "underline" => RunToggleOverrides.Underline,
        "strike" => RunToggleOverrides.Strikethrough, "all-caps" => RunToggleOverrides.AllCaps, "small-caps" => RunToggleOverrides.SmallCaps,
        "hidden" => RunToggleOverrides.Hidden, "double-strike" => RunToggleOverrides.DoubleStrikethrough,
        _ => throw new ArgumentOutOfRangeException(nameof(effect)),
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
}
