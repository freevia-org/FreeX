using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartTableBlockPersistenceTests
{
    [Fact]
    public void LiteralAndFieldProfilesStayReadableBesideAnIndependentStoredTableProfile()
    {
        using var temp = new TestTemporaryDirectory("freew-table-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        foreach (var (name, field) in new[] { ("Literal", false), ("Field", true) })
        {
            var source = Document("CACHE"); var p = (Paragraph)source.Blocks[0];
            if (field) p.Runs[0].FieldKind = RunFieldKind.Date;
            var capture = QuickPartRichCapture.Capture(source, [new(p, 0, 5, false)]);
            capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
            library.TrySaveEntry(QuickPart.FromRichContent(name, capture.Content!)).Should().BeTrue();
        }
        var tableSource = Source(); var original = (Table)tableSource.Blocks[1];
        library.TrySaveEntry(QuickPart.FromRichContent("Table", Capture(tableSource))).Should().BeTrue();
        using (var json = JsonDocument.Parse(File.ReadAllText(path)))
        {
            var entries = json.RootElement.EnumerateArray().ToArray();
            foreach (var (name, version) in new[] { ("Literal", 1), ("Field", 2), ("Table", 3) })
                entries.Single(e => e.GetProperty("Name").GetString() == name).GetProperty("RichContent")
                    .GetProperty("Data").GetProperty("Version").GetInt32().Should().Be(version);
        }
        original.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "CHANGED_AFTER_SAVE";
        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Get("Literal")!.RichContent!.ExportData().Version.Should().Be(1);
        fresh.Get("Field")!.RichContent!.Materialize().Document.Paragraphs.Single().Runs.Single().FieldKind.Should().Be(RunFieldKind.Date);
        var picker = new QuickPartInsertSession(fresh, supportsRichContent: true);
        picker.SelectIndex(picker.Current.Names.ToList().IndexOf("Table")).CanInsert.Should().BeTrue();
        var action = picker.AcceptSelection(); action.Should().NotBeNull();
        var stored = (Table)action!.RichContent!.Materialize().Document.Blocks[1];
        stored.Rows[0].Cells[0].PlainText.Should().Be("A1"); stored.ColumnWidthsPt.Should().Equal(96, 144);
        var fieldRun = stored.Rows[1].Cells[1].Paragraphs[0].Runs.Single();
        fieldRun.FieldKind.Should().Be(RunFieldKind.Date); fieldRun.FieldLocked.Should().BeTrue();
        fieldRun.FieldCodeVisible.Should().BeTrue(); fieldRun.Text.Should().Be("RAW_DATE_CACHE");
        var incapable = new QuickPartInsertSession(fresh);
        incapable.SelectIndex(incapable.Current.Names.ToList().IndexOf("Table")).CanInsert.Should().BeFalse();
        incapable.AcceptSelection().Should().BeNull();
    }

    [Fact]
    public void FutureBlockVersionRemainsOpaqueAcrossUnrelatedLibraryWrites()
    {
        using var temp = new TestTemporaryDirectory("freew-table-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Future", Capture(Source()))).Should().BeTrue();
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        entries[0]!["RichContent"]!["Data"]!["Version"] = 999; entries[0]!["Extra"] = "UNCHANGED";
        var before = entries[0]!.DeepClone(); File.WriteAllText(path, entries.ToJsonString());
        library = QuickPartLibrary.LoadFromPath(path); library.Get("Future").Should().BeNull();
        library.Entries.Single().CanInsert.Should().BeFalse();
        library.TrySave(new QuickPart("Other", ["TEXT"])).Should().BeTrue(); library.TryRemove("Other").Should().BeTrue();
        JsonNode.DeepEquals(before, JsonNode.Parse(File.ReadAllText(path))!.AsArray().Single()).Should().BeTrue();
    }

    [Theory]
    [InlineData(1, "LiteralParagraphFragment")]
    [InlineData(2, "ParagraphFragment")]
    public void AStructuralDescriptorCannotBeDowngradedIntoAnOldParagraphProfile(int version, string kind)
    {
        using var temp = new TestTemporaryDirectory("freew-table-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Table", Capture(Source()))).Should().BeTrue();
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        entries[0]!["RichContent"]!["Data"]!["Version"] = version; entries[0]!["RichContent"]!["Kind"] = kind;
        File.WriteAllText(path, entries.ToJsonString());
        library = QuickPartLibrary.LoadFromPath(path); library.Get("Table").Should().BeNull();
        library.Entries.Single().CanInsert.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OldProfilesCannotAcquireEvenANullStructuralDescriptor(bool field)
    {
        using var temp = new TestTemporaryDirectory("freew-table-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var source = Document("CACHE"); var paragraph = (Paragraph)source.Blocks[0];
        if (field) paragraph.Runs[0].FieldKind = RunFieldKind.Date;
        var capture = QuickPartRichCapture.Capture(source, [new(paragraph, 0, 5, false)]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Old", capture.Content!)).Should().BeTrue();
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray(); entries[0]!["RichContent"]!["Data"]!["Blocks"] = null;
        File.WriteAllText(path, entries.ToJsonString());
        library = QuickPartLibrary.LoadFromPath(path); library.Get("Old").Should().BeNull();
        library.Entries.Single().CanInsert.Should().BeFalse();
    }

    [Fact]
    public void NamedConditionalTableSurvivesFreshStorageAtomicInsertionHistoryAndNativeDocx()
    {
        using var temp = new TestTemporaryDirectory("freew-table-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var source = Source(); var sourceTable = (Table)source.Blocks[1]; AddTableStyles(source);
        sourceTable.TableStyleId = "Bands"; sourceTable.Formatting = sourceTable.Formatting with
            { HeaderRow = true, FirstColumn = true, BandedRows = true };
        AssertDocx(source, "Bands", "Base", "BEFORE", "AFTER");
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Table", Capture(source))).Should().BeTrue();
        var picker = new QuickPartInsertSession(QuickPartLibrary.LoadFromPath(path), supportsRichContent: true);
        var action = picker.AcceptSelection(); action.Should().NotBeNull(); action!.RichContent.Should().NotBeNull();
        var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        destination.Styles["Base"] = new DocumentStyle(source.Styles["Base"])
        { PreservedTableStyleXml = Style("Base", "<w:tblStylePr w:type=\"band1Horz\"><w:tcPr><w:shd w:fill=\"999999\"/></w:tcPr></w:tblStylePr>") };
        destination.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"]);
        var oldBase = destination.Styles["Base"]; var oldBands = destination.Styles["Bands"];
        using var owner = new OpenDocumentEditingSession(destination); var session = new DocumentEditingSession();
        using var lease = owner.AttachBodyView(session); var initial = owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var invocation = session.CaptureQuickPartBodyInsertion(new(new(0, 4), new(0, 8))); invocation.Should().NotBeNull();
        var prepared = session.PrepareQuickPartBodyInsertion(invocation!, action.RichContent!, out var refusal);
        prepared.Should().NotBeNull(refusal); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        session.TryCommitQuickPartBodyInsertion(prepared!, () => true, out var result).Should().BeTrue();
        var table = (Table)destination.Blocks[1]; var tableId = table.TableStyleId!;
        tableId.Should().NotBe("Bands"); var baseId = destination.Styles[tableId].BasedOnStyleId!; baseId.Should().NotBe("Base");
        result.Caret.Should().Be(new DocumentTextPosition(2, 5));
        AssertDocx(destination, tableId, baseId, "LEFTBEFORE", "AFTERRIGHT");
        destination.Styles["Base"].Should().BeSameAs(oldBase); destination.Styles["Bands"].Should().BeSameAs(oldBands);
        transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        var accepted = owner.GetCommittedState(); faults.Should().BeEmpty();
        session.Commands.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Keys.Should().BeEquivalentTo(new[] { "Base", "Bands" }); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        session.Commands.Redo().Should().BeTrue(); destination.Blocks[1].Should().BeSameAs(table);
        owner.GetCommittedState().Identity.Should().Be(accepted.Identity); AssertDocx(destination, tableId, baseId, "LEFTBEFORE", "AFTERRIGHT");
        transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        sourceTable.TableStyleId.Should().Be("Bands"); source.Styles["Bands"].BasedOnStyleId.Should().Be("Base"); faults.Should().BeEmpty();
    }

    private static void AssertDocx(TextDocument document, string styleId, string baseId, string first, string last)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); fresh.Blocks.Should().HaveCount(3);
        ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be(first); ((Paragraph)fresh.Blocks[2]).PlainText.Should().Be(last);
        var table = (Table)fresh.Blocks[1]; table.TableStyleId.Should().Be(styleId);
        table.ColumnWidthsPt.Should().Equal(96, 144); table.Formatting.HeaderRow.Should().BeTrue();
        table.Formatting.FirstColumn.Should().BeTrue(); table.Formatting.BandedRows.Should().BeTrue();
        fresh.Styles[styleId].BasedOnStyleId.Should().Be(baseId);
        var xml = XElement.Parse(fresh.Styles[styleId].PreservedTableStyleXml!); XNamespace w = xml.Name.Namespace;
        ((string?)xml.Attribute(w + "styleId")).Should().Be(styleId);
        ((string?)xml.Element(w + "basedOn")?.Attribute(w + "val")).Should().Be(baseId);
        var conditional = ImportedTableStyle.TryResolve(fresh.Styles, styleId)!;
        conditional.ResolveCell(table.Formatting, 0, 2, 1, 1, 2).FillHex.Should().Be("#112233");
        conditional.ResolveCell(table.Formatting, 1, 2, 1, 1, 2).FillHex.Should().Be("#AABBCC");
        conditional.ResolveCell(table.Formatting, 1, 2, 0, 1, 2).Italic.Should().BeTrue();
        var field = table.Rows[1].Cells[1].Paragraphs.Single().Runs.Single();
        field.FieldKind.Should().Be(RunFieldKind.Date); field.FieldLocked.Should().BeTrue(); field.Text.Should().Be("RAW_DATE_CACHE");
        // FieldCodeVisible is model/library presentation state; no DOCX serialization claim.
    }
    private static TextDocument Source()
    {
        var document = Document("BEFORE"); var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]);
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
        {
            var p = table.Rows[row].Cells[column].Paragraphs[0];
            p.Formatting = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true };
            p.Runs.Add(new($"{(row == 0 ? "A" : "B")}{column + 1}", new() { Bold = row == 0 }));
        }
        var field = table.Rows[1].Cells[1].Paragraphs[0].Runs[0]; field.Text = "RAW_DATE_CACHE";
        field.FieldKind = RunFieldKind.Date; field.FieldLocked = true; field.FieldCodeVisible = true;
        document.Blocks.Add(table); document.Blocks.Add(new Paragraph("AFTER")); return document;
    }
    private static void AddTableStyles(TextDocument document)
    {
        document.Styles["Base"] = new DocumentStyle { Id = "Base", Name = "Base", Type = StyleType.Table,
            PreservedTableStyleXml = Style("Base", "<w:tblStylePr w:type=\"band1Horz\"><w:tcPr><w:shd w:fill=\"AABBCC\"/></w:tcPr></w:tblStylePr>") };
        document.Styles["Bands"] = new DocumentStyle { Id = "Bands", Name = "Bands", Type = StyleType.Table, BasedOnStyleId = "Base",
            PreservedTableStyleXml = Style("Bands", "<w:basedOn w:val=\"Base\"/><w:tblStylePr w:type=\"firstRow\"><w:rPr><w:b/></w:rPr><w:tcPr><w:shd w:fill=\"112233\"/></w:tcPr></w:tblStylePr><w:tblStylePr w:type=\"firstCol\"><w:rPr><w:i/></w:rPr></w:tblStylePr>") };
    }
    private static string Style(string id, string body) =>
        $"<w:style xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" w:type=\"table\" w:styleId=\"{id}\">{body}</w:style>";
    private static QuickPartRichContent Capture(TextDocument document)
    {
        var selection = document.Blocks.Select((block, index) => new QuickPartBlockSelection(block, block is Paragraph p
            ? new(p, 0, p.PlainText.Length, index < document.Blocks.Count - 1) : null)).ToArray();
        var result = QuickPartRichCapture.CaptureBlocks(document, selection); result.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return result.Content!;
    }
    private static TextDocument Document(string text)
    {
        var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Styles.Clear();
        d.DefaultRun = new RunFormatting { FontFamily = "Face", FontSizePt = 12 }; d.Blocks.Add(new Paragraph(text)); return d;
    }
}
