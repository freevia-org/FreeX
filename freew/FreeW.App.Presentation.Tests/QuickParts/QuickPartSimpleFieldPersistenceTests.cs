using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartSimpleFieldPersistenceTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(RunFieldKind.Date, "AUTHORED_DATE_CACHE", true, false)]
    [InlineData(RunFieldKind.Time, "AUTHORED_TIME_CACHE", false, true)]
    [InlineData(RunFieldKind.PageNumber, "AUTHORED_PAGE_CACHE", true, true)]
    [InlineData(RunFieldKind.Date, "", true, true)]
    public void StoredWholeFieldKeepsItsTypedSourceThroughCanonicalInsertionHistoryAndFreshDocx(
        RunFieldKind kind, string cache, bool locked, bool codeVisible)
    {
        using var temporary = new TestTemporaryDirectory("freew-quickpart-fields-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var source = Document(); var raw = new RunFormatting { Italic = true, ColorHex = "#734126" };
        var field = new Run(cache, raw)
            { FieldKind = kind, FieldLocked = locked, FieldCodeVisible = codeVisible, StyleId = "FieldStyle" };
        var sourceParagraph = new Paragraph { Runs = { field } }; source.Blocks.Add(sourceParagraph);
        // Establish model/IO roles independently before exercising the unsupported capture capability.
        AssertDocx(source, kind, cache, locked, "FieldStyle");
        var library = QuickPartLibrary.LoadFromPath(path);
        var literalSource = Document(); var literalParagraph = new Paragraph("LITERAL"); literalSource.Blocks.Add(literalParagraph);
        var literal = QuickPartRichCapture.Capture(literalSource, [new(literalParagraph, 0, 7, false)]);
        literal.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        library.TrySaveEntry(QuickPart.FromRichContent("Literal", literal.Content!)).Should().BeTrue();
        QuickPartLibrary.LoadFromPath(path).Get("Literal")!.RichContent.Should().NotBeNull();
        var beforeSource = Snapshot(source); var selectedMark = cache.Length == 0;
        var captured = QuickPartRichCapture.Capture(source, [new(sourceParagraph, 0, cache.Length, selectedMark)]);
        Snapshot(source).Should().Be(beforeSource);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured, "capture must preserve the whole field node, not flatten its cache");
        captured.Content.Should().NotBeNull(); captured.Issues.Should().BeEmpty();
        library.TrySaveEntry(QuickPart.FromRichContent("Field", captured.Content!, "AutoText", "Fields")).Should().BeTrue();
        using (var json = JsonDocument.Parse(File.ReadAllText(path)))
        {
            var entries = json.RootElement.EnumerateArray().ToArray();
            var literalWire = entries.Single(entry => entry.GetProperty("Name").GetString() == "Literal").GetProperty("RichContent");
            literalWire.GetProperty("Kind").GetString().Should().Be("LiteralParagraphFragment");
            literalWire.GetProperty("Data").GetProperty("Version").GetInt32().Should().Be(1);
            var fieldWire = entries.Single(entry => entry.GetProperty("Name").GetString() == "Field").GetProperty("RichContent");
            // Version1 readers must not interpret a field-bearing payload as literal text.
            fieldWire.GetProperty("Data").GetProperty("Version").GetInt32().Should().Be(2);
        }
        field.Text = "CHANGED_AFTER_CAPTURE"; field.FieldKind = RunFieldKind.None;
        field.FieldLocked = !locked; field.FieldCodeVisible = !codeVisible;
        var freshLibrary = QuickPartLibrary.LoadFromPath(path);
        var entry = freshLibrary.GetEntry(new("Field", "AutoText", "Fields")); entry.Should().NotBeNull();
        entry!.Availability.Should().Be(QuickPartEntryAvailability.RichFragment); entry.CanInsert.Should().BeTrue();
        var picker = new QuickPartInsertSession(freshLibrary, supportsRichContent: true);
        picker.SelectIndex(picker.Current.Names.ToList().IndexOf("Field")).CanInsert.Should().BeTrue();
        var action = picker.AcceptSelection(); action.Should().NotBeNull(); action!.RichContent.Should().NotBeNull();
        var saved = action.RichContent!.Materialize(); var savedParagraph = (Paragraph)saved.Document.Blocks.Single();
        AssertRaw(savedParagraph.Runs.Single(), kind, cache, locked, codeVisible, "FieldStyle");
        saved.SelectedMarks[0].Should().Be(selectedMark ? new QuickPartSelectedMarkData(null) : null);

        var destination = Document(); var original = new Paragraph("LEFTdropRIGHT"); destination.Blocks.Add(original);
        var destinationStyle = new DocumentStyle(destination.Styles["FieldStyle"]) { Run = new() { Bold = true } };
        destination.Styles["FieldStyle"] = destinationStyle;
        var before = Snapshot(destination); using var open = new OpenDocumentEditingSession(destination);
        var view = new DocumentEditingSession(); using var lease = open.AttachBodyView(view);
        var initial = open.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>(); using var observe = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var invocation = view.CaptureQuickPartBodyInsertion(new(new(0, 4), new(0, 8))); invocation.Should().NotBeNull();
        var prepared = view.PrepareQuickPartBodyInsertion(invocation!, action.RichContent, out var refusal);
        prepared.Should().NotBeNull(refusal); Snapshot(destination).Should().Be(before); transitions.Should().BeEmpty();
        var vetoCalls = 0;
        view.TryCommitQuickPartBodyInsertion(prepared!, () => { vetoCalls++; return true; }, out var result).Should().BeTrue();
        vetoCalls.Should().Be(1);
        destination.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText).Should().Equal(
            selectedMark ? new[] { "LEFT", "RIGHT" } : new[] { "LEFT" + cache + "RIGHT" });
        var accepted = (Paragraph)destination.Blocks[0]; var inserted = accepted.Runs.Single(run => run.FieldKind != RunFieldKind.None);
        inserted.StyleId.Should().NotBeNull().And.NotBe("FieldStyle");
        var insertedId = inserted.StyleId!; AssertRaw(inserted, kind, cache, locked, codeVisible, insertedId);
        RunStyleCascade.Resolve(destination, accepted, inserted).Underline.Should().BeTrue();
        RunStyleCascade.Resolve(destination, accepted, inserted).Bold.Should().BeFalse();
        destination.Styles["FieldStyle"].Should().BeSameAs(destinationStyle);
        result.Caret.Should().Be(selectedMark ? new DocumentTextPosition(1, 0) : new DocumentTextPosition(0, 4 + cache.Length));
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(destination); var acceptedState = open.GetCommittedState();
        AssertDocx(destination, kind, cache, locked, insertedId);
        view.Commands.Undo().Should().BeTrue(); Snapshot(destination).Should().Be(before);
        destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Should().ContainSingle().Which.Value.Should().BeSameAs(destinationStyle);
        open.GetCommittedState().Identity.Should().Be(initial.Identity);
        view.Commands.Redo().Should().BeTrue(); Snapshot(destination).Should().Be(after);
        destination.Blocks[0].Should().BeSameAs(accepted); open.GetCommittedState().Identity.Should().Be(acceptedState.Identity);
        AssertRaw(accepted.Runs.Single(run => run.FieldKind != RunFieldKind.None), kind, cache, locked, codeVisible, insertedId);
        AssertDocx(destination, kind, cache, locked, insertedId); vetoCalls.Should().Be(1);
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
        AssertRaw(((Paragraph)action.RichContent.Materialize().Document.Blocks.Single()).Runs.Single(),
            kind, cache, locked, codeVisible, "FieldStyle");
    }

    private static void AssertDocx(TextDocument document, RunFieldKind kind, string cache, bool locked, string style)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes);
        using (var zip = new ZipArchive(new MemoryStream(bytes.ToArray()), ZipArchiveMode.Read))
        {
            using var stream = zip.GetEntry("word/document.xml")!.Open();
            var field = XDocument.Load(stream).Descendants(W + "fldSimple").Should().ContainSingle().Which;
            field.Attribute(W + "instr")!.Value.Trim().Should().Be(kind switch
                { RunFieldKind.Date => "DATE", RunFieldKind.Time => "TIME", _ => "PAGE" });
            var lockValue = (string?)field.Attribute(W + "fldLock");
            (lockValue is "1" or "true" or "on").Should().Be(locked);
            var run = field.Elements(W + "r").Should().ContainSingle().Which;
            run.Element(W + "rPr")!.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be(style);
            string.Concat(run.Elements(W + "t").Select(text => text.Value)).Should().Be(cache);
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes);
        var paragraph = fresh.Blocks.OfType<Paragraph>().Single(p => p.Runs.Any(run => run.FieldKind != RunFieldKind.None));
        var freshField = paragraph.Runs.Single(run => run.FieldKind != RunFieldKind.None);
        freshField.Text.Should().Be(cache); freshField.FieldKind.Should().Be(kind); freshField.FieldLocked.Should().Be(locked);
        freshField.StyleId.Should().Be(style); freshField.ComplexField.Should().BeNull();
        freshField.Formatting.Italic.Should().BeTrue(); freshField.Formatting.ColorHex.Should().Be("#734126");
        RunStyleCascade.Resolve(fresh, paragraph, freshField).Underline.Should().BeTrue();
        // FieldCodeVisible is model/library/history presentation state; existing simple-field IO
        // has no roundtrip representation for it. No DOCX code-view persistence is inferred here.
    }
    private static void AssertRaw(Run run, RunFieldKind kind, string cache, bool locked, bool codeVisible, string style)
    {
        run.Text.Should().Be(cache); run.FieldKind.Should().Be(kind); run.FieldLocked.Should().Be(locked);
        run.FieldCodeVisible.Should().Be(codeVisible); run.StyleId.Should().Be(style); run.ComplexField.Should().BeNull();
        run.Formatting.Italic.Should().BeTrue(); run.Formatting.ColorHex.Should().Be("#734126");
    }
    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.Styles["FieldStyle"] = new DocumentStyle { Id = "FieldStyle", Name = "Field style", Type = StyleType.Character,
            Run = new() { Underline = true } };
        return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { Blocks = document.Blocks.Cast<object>().ToArray(), Styles = document.Styles.ToArray() });
}
