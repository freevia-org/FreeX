using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using FluentAssertions.Execution;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.Editing;

// The source XML supplies the complete previous properties; no future model API or
// FreeW-generated revision metadata supplies the expected previous character-style link.
public sealed class TrackedCharacterStyleReviewSourceTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Style = "CaseUnderline";
    private const string Author = "Fixture reviewer";
    private const string Date = "2026-01-02T03:04:05Z";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentPreviousRunStyleSurvivesPublicWriteAndFreshRead(bool oldStylePresent)
    {
        var input = IndependentInput(oldStylePresent); AssertOriginalInput(input, oldStylePresent);
        var document = Read(input); AssertCurrent(document, oldStylePresent);
        var paragraph = document.Paragraphs.Single(); var run = Target(document);
        var runs = paragraph.Runs.ToArray(); var current = run.Formatting; var revision = run.FormatRevision;
        var catalog = JsonSerializer.Serialize(document.Styles);

        var saved = Write(document);

        using var assertions = new AssertionScope();
        AssertWireRoles(Xml(saved), oldStylePresent);
        var fresh = Read(saved); AssertCurrent(fresh, oldStylePresent);
        Target(fresh).FormatRevision!.PreviousFormatting.Should().Be(revision!.PreviousFormatting);
        paragraph.Runs.Should().Equal(runs); run.Formatting.Should().BeSameAs(current);
        run.FormatRevision.Should().BeSameAs(revision); run.StyleId.Should().Be(CurrentStyle(oldStylePresent));
        JsonSerializer.Serialize(document.Styles).Should().Be(catalog);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanonicalSelectiveRejectRestoresCompletePriorRunPropertiesWithUndoRedo(bool oldStylePresent)
    {
        // This path deliberately does not save before Reject: a roundtrip failure must
        // not hide whether the independently imported revision can actually be resolved.
        var input = IndependentInput(oldStylePresent); AssertOriginalInput(input, oldStylePresent);
        var document = Read(input); AssertCurrent(document, oldStylePresent);
        var paragraph = document.Paragraphs.Single(); var run = Target(document);
        var roots = document.Blocks.ToArray(); var runs = paragraph.Runs.ToArray();
        var current = run.Formatting; var revision = run.FormatRevision!; var previous = revision.PreviousFormatting;
        var prefixFormat = runs[0].Formatting; var suffixFormat = runs[2].Formatting;
        var paragraphFormat = paragraph.Formatting; var defaultRun = document.DefaultRun;
        var defaultParagraph = document.DefaultParagraph; var styles = document.Styles.ToArray();
        var catalog = JsonSerializer.Serialize(document.Styles);
        using var owner = new OpenDocumentEditingSession(document);
        var view = new DocumentEditingSession(); using var lease = owner.AttachBodyView(view);
        var initial = owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var observation = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var entry = view.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(run);
        var target = view.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        target!.IsCurrent(document).Should().BeTrue();

        view.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
        var accepted = owner.GetCommittedState();
        using var assertions = new AssertionScope();
        AssertResolved(); AssertUnrelatedSource();
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity);
        view.Commands.CanUndo.Should().BeTrue(); view.Commands.CanRedo.Should().BeFalse(); faults.Should().BeEmpty();
        AssertResolvedExport(document, oldStylePresent);

        view.Commands.Undo().Should().BeTrue();
        AssertUnrelatedSource(); paragraph.Runs.Should().Equal(runs);
        run.Formatting.Should().BeSameAs(current); run.StyleId.Should().Be(CurrentStyle(oldStylePresent));
        run.FormatRevision.Should().BeSameAs(revision); AssertCurrent(document, oldStylePresent);
        owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        view.Commands.CanUndo.Should().BeFalse(); view.Commands.CanRedo.Should().BeTrue();

        view.Commands.Redo().Should().BeTrue(); AssertResolved(); AssertUnrelatedSource();
        owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        view.Commands.CanUndo.Should().BeTrue(); view.Commands.CanRedo.Should().BeFalse();
        AssertResolvedExport(document, oldStylePresent);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();

        void AssertResolved()
        {
            Target(document).Should().BeSameAs(run); run.StyleId.Should().Be(PreviousStyle(oldStylePresent));
            run.Formatting.Should().BeSameAs(previous); run.FormatRevision.Should().BeNull();
            run.Formatting.Italic.Should().BeTrue(); run.Formatting.Bold.Should().BeFalse(); run.Formatting.FontSizePt.Should().Be(11);
            DocumentRunFormattingResolver.Resolve(document, paragraph, run).Underline.Should().Be(oldStylePresent);
            view.Review.ListRevisions().Should().BeEmpty();
        }

        void AssertUnrelatedSource()
        {
            owner.Document.Should().BeSameAs(document); view.Document.Should().BeSameAs(document); lease.IsCurrent.Should().BeTrue();
            document.Blocks.Should().Equal(roots); document.Paragraphs.Single().Should().BeSameAs(paragraph);
            paragraph.StyleId.Should().Be("Normal"); paragraph.Formatting.Should().BeSameAs(paragraphFormat);
            paragraph.PlainText.Should().Be("PREFIXTAILSUFFIX"); paragraph.Runs.Should().Equal(runs);
            runs[0].Text.Should().Be("PREFIX"); runs[2].Text.Should().Be("SUFFIX");
            runs[0].StyleId.Should().BeNull(); runs[2].StyleId.Should().BeNull();
            runs[0].Formatting.Should().BeSameAs(prefixFormat); runs[2].Formatting.Should().BeSameAs(suffixFormat);
            document.DefaultRun.Should().BeSameAs(defaultRun); document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
            JsonSerializer.Serialize(document.Styles).Should().Be(catalog);
            document.Styles.Keys.Should().Equal(styles.Select(pair => pair.Key));
            foreach (var pair in styles) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        }
    }

    private static byte[] IndependentInput(bool oldStylePresent)
    {
        var seed = TextDocument.CreateEmpty(); seed.Properties.Clear(); seed.Blocks.Clear(); seed.Styles.Clear();
        var raw = new RunFormatting { FontFamily = "Carlito", FontSizePt = 12, LanguageTag = "en-US", ColorHex = "#602B80" };
        seed.DefaultRun = raw;
        seed.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = raw };
        seed.Styles[Style] = new DocumentStyle
            { Id = Style, Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
        var paragraph = new Paragraph { StyleId = "Normal" };
        paragraph.Runs.Add(new Run("PREFIX", raw)); paragraph.Runs.Add(new Run("TAIL", raw));
        paragraph.Runs.Add(new Run("SUFFIX", raw)); seed.Blocks.Add(paragraph);
        using var buffer = new MemoryStream(); buffer.Write(Write(seed)); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!; XDocument xml;
            using (var stream = entry.Open()) xml = XDocument.Load(stream);
            var run = xml.Descendants(W + "r").Single(element => (string?)element.Element(W + "t") == "TAIL");
            run.Element(W + "rPr")?.Remove();
            var current = Properties(CurrentStyle(oldStylePresent), previous: false);
            current.Add(new XElement(W + "rPrChange", new XAttribute(W + "id", "7"),
                new XAttribute(W + "author", Author), new XAttribute(W + "date", Date),
                Properties(PreviousStyle(oldStylePresent), previous: true)));
            run.AddFirst(current); entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        return buffer.ToArray();
    }

    private static XElement Properties(string? style, bool previous) => new(W + "rPr",
        style is null ? null : new XElement(W + "rStyle", new XAttribute(W + "val", style)),
        new XElement(W + "rFonts", new XAttribute(W + "ascii", "Carlito"), new XAttribute(W + "hAnsi", "Carlito")),
        new XElement(W + "b", previous ? new XAttribute(W + "val", "0") : null),
        new XElement(W + "i", previous ? null : new XAttribute(W + "val", "0")),
        new XElement(W + "color", new XAttribute(W + "val", "602B80")),
        new XElement(W + "sz", new XAttribute(W + "val", previous ? "22" : "26")),
        new XElement(W + "lang", new XAttribute(W + "val", "en-US")));

    private static void AssertOriginalInput(byte[] bytes, bool oldStylePresent)
    {
        using var input = new MemoryStream(bytes, writable: false);
        using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => error.Description).Should().BeEmpty();
        AssertWireRoles(Xml(bytes), oldStylePresent);
    }

    private static void AssertWireRoles(XDocument xml, bool oldStylePresent)
    {
        var target = xml.Descendants(W + "r").Single(element => (string?)element.Element(W + "t") == "TAIL");
        var current = target.Element(W + "rPr")!; var change = current.Element(W + "rPrChange");
        change.Should().NotBeNull(); current.Elements().Last().Name.Should().Be(W + "rPrChange");
        ((string?)current.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be(CurrentStyle(oldStylePresent));
        var previous = change!.Element(W + "rPr")!; previous.Should().NotBeNull();
        ((string?)previous.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be(PreviousStyle(oldStylePresent),
            "a present previous rPr is complete, including an absent previous character-style link");
        ReadToggle(current, "b").Should().BeTrue(); ReadToggle(current, "i").Should().BeFalse();
        ReadToggle(previous, "b").Should().BeFalse(); ReadToggle(previous, "i").Should().BeTrue();
        ((string?)current.Element(W + "sz")?.Attribute(W + "val")).Should().Be("26");
        ((string?)previous.Element(W + "sz")?.Attribute(W + "val")).Should().Be("22");
        ((string?)change.Attribute(W + "author")).Should().Be(Author); ((string?)change.Attribute(W + "date")).Should().Be(Date);
    }

    private static void AssertCurrent(TextDocument document, bool oldStylePresent)
    {
        var paragraph = document.Paragraphs.Single(); var run = Target(document);
        paragraph.PlainText.Should().Be("PREFIXTAILSUFFIX"); paragraph.Runs.Should().HaveCount(3);
        run.StyleId.Should().Be(CurrentStyle(oldStylePresent)); run.Formatting.Bold.Should().BeTrue();
        run.Formatting.Italic.Should().BeFalse(); run.Formatting.Underline.Should().BeFalse(); run.Formatting.FontSizePt.Should().Be(13);
        run.FormatRevision.Should().NotBeNull(); var previous = run.FormatRevision!.PreviousFormatting;
        previous.Bold.Should().BeFalse(); previous.Italic.Should().BeTrue(); previous.Underline.Should().BeFalse();
        previous.FontFamily.Should().Be("Carlito"); previous.FontSizePt.Should().Be(11); previous.LanguageTag.Should().Be("en-US");
        run.FormatRevision.Author.Should().Be(Author); run.FormatRevision.DateXml.Should().Be(Date);
        DocumentRunFormattingResolver.Resolve(document, paragraph, run).Underline.Should().Be(!oldStylePresent);
    }

    private static void AssertResolvedExport(TextDocument document, bool oldStylePresent)
    {
        var saved = Write(document); Xml(saved).Descendants(W + "rPrChange").Should().BeEmpty();
        var fresh = Read(saved); var paragraph = fresh.Paragraphs.Single(); var run = Target(fresh);
        paragraph.PlainText.Should().Be("PREFIXTAILSUFFIX"); run.StyleId.Should().Be(PreviousStyle(oldStylePresent));
        run.Formatting.Italic.Should().BeTrue(); run.Formatting.Bold.Should().BeFalse(); run.Formatting.FontSizePt.Should().Be(11);
        run.FormatRevision.Should().BeNull(); DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Underline.Should().Be(oldStylePresent);
        fresh.Styles[Style].Type.Should().Be(StyleType.Character); fresh.Styles[Style].Run.Underline.Should().BeTrue();
    }

    private static bool ReadToggle(XElement properties, string name) => properties.Element(W + name) is { } toggle
        && (string?)toggle.Attribute(W + "val") is not ("0" or "false" or "off");
    private static string? PreviousStyle(bool oldStylePresent) => oldStylePresent ? Style : null;
    private static string? CurrentStyle(bool oldStylePresent) => oldStylePresent ? null : Style;
    private static Run Target(TextDocument document) => document.Paragraphs.Single().Runs.Single(run => run.Text == "TAIL");
    private static TextDocument Read(byte[] bytes)
    { using var input = new MemoryStream(bytes, writable: false); return DocxReader.Read(input); }
    private static byte[] Write(TextDocument document)
    { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static XDocument Xml(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false); using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        using var entry = zip.GetEntry("word/document.xml")!.Open(); return XDocument.Load(entry);
    }
}
