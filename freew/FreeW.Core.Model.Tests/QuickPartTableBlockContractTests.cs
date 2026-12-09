using System.Xml.Linq;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartTableBlockContractTests
{
    [Fact]
    public void CapturedGridAndCellValuesAreIndependentOfSourceAndEveryMaterialization()
    {
        var source = Source(); var original = (Table)source.Blocks[1]; var content = Capture(source);
        var data = content.ExportData(); data.Version.Should().Be(3); data.Paragraphs.Should().BeEmpty(); data.Blocks.Should().HaveCount(3);
        original.ColumnWidthsPt[0] = 300; original.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "CHANGED";
        var first = content.Materialize(); var table = (Table)first.Document.Blocks[1];
        table.ColumnWidthsPt.Should().Equal(96, 144); table.Rows[0].Cells[0].PlainText.Should().Be("A1");
        table.Rows[0].Cells[0].PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Points, 96));
        table.Rows[1].HeightPt.Should().Be(25); table.Rows[1].AllowBreakAcrossPages.Should().BeFalse();
        table.Rows[0].Cells[0].Borders!.Bottom!.ColorHex.Should().Be("#224466");
        first.SelectedMarks[0].Should().NotBeNull(); first.SelectedMarks[1].Should().BeNull(); first.SelectedMarks[2].Should().BeNull();
        table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "DETACHED";
        var second = (Table)content.Materialize().Document.Blocks[1]; second.Rows[0].Cells[0].PlainText.Should().Be("A1");
        second.Rows[0].Cells[0].Should().NotBeSameAs(table.Rows[0].Cells[0]);
    }

    [Theory]
    [InlineData("both")]
    [InlineData("legacy")]
    [InlineData("ragged")]
    public void InvalidStructuralValuesCannotBecomeAnAcceptedPayload(string role)
    {
        var data = Capture(Source()).ExportData(); var blocks = data.Blocks!.ToArray();
        if (role == "both") blocks[1] = blocks[1] with { Paragraph = blocks[0].Paragraph };
        if (role == "legacy") data = data with { Paragraphs = [blocks[0].Paragraph!] };
        if (role == "ragged")
        {
            var table = blocks[1].Table!; var rows = table.Rows.ToArray(); rows[1] = rows[1] with { Cells = [rows[1].Cells[0]] };
            blocks[1] = blocks[1] with { Table = table with { Rows = rows } };
        }
        QuickPartRichContent.TryCreate(data with { Blocks = blocks }, out var content, out var issues).Should().BeFalse();
        content.Should().BeNull(); issues.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("nested")]
    [InlineData("bookmark")]
    public void UnsupportedCellNodesAreRefusedInsteadOfFlattened(string role)
    {
        var source = Source(); var cell = ((Table)source.Blocks[1]).Rows[0].Cells[0];
        if (role == "merge") cell.GridSpan = 2;
        if (role == "nested") cell.NestedTables.Add(Table.Create(1, 1));
        if (role == "bookmark") cell.Paragraphs[0].BookmarkNames.Add("CELL_MARK");
        var result = QuickPartRichCapture.CaptureBlocks(source, Selection(source));
        result.Status.Should().Be(QuickPartRichCaptureStatus.Unsupported); result.Content.Should().BeNull();
        cell.Paragraphs[0].PlainText.Should().Be("A1"); source.Blocks.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionalTableStyleImportsItsDependentBaseOrReusesAnEquivalentWholeClosure(bool equivalent)
    {
        var source = Source(); AddTableStyles(source); var table = (Table)source.Blocks[1];
        table.TableStyleId = "Bands"; table.Formatting = table.Formatting with { HeaderRow = true, FirstColumn = true, BandedRows = true };
        var content = Capture(source); var destination = Document("LEFTdropRIGHT");
        destination.Styles["Base"] = new DocumentStyle(source.Styles["Base"])
        { PreservedTableStyleXml = equivalent ? source.Styles["Base"].PreservedTableStyleXml
            : StyleXml("Base", "<w:tblStylePr w:type=\"band1Horz\"><w:tcPr><w:shd w:fill=\"999999\"/></w:tcPr></w:tblStylePr>") };
        destination.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"]);
        var oldBase = destination.Styles["Base"]; var oldBands = destination.Styles["Bands"];
        var original = destination.Blocks[0]; var bus = new DocumentCommandBus(new Context(destination));
        var command = Prepare(destination, content); bus.Execute(command); command.IsApplied.Should().BeTrue();
        var actual = (Table)destination.Blocks[1]; actual.TableStyleId.Should().NotBeNull();
        if (equivalent) actual.TableStyleId.Should().Be("Bands"); else actual.TableStyleId.Should().NotBe("Bands");
        var imported = destination.Styles[actual.TableStyleId!];
        if (!equivalent) imported.BasedOnStyleId.Should().NotBe("Base");
        var xml = XElement.Parse(imported.PreservedTableStyleXml!); XNamespace w = xml.Name.Namespace;
        ((string?)xml.Attribute(w + "styleId")).Should().Be(actual.TableStyleId);
        ((string?)xml.Element(w + "basedOn")?.Attribute(w + "val")).Should().Be(imported.BasedOnStyleId);
        var resolved = ImportedTableStyle.TryResolve(destination.Styles, actual.TableStyleId)!;
        resolved.ResolveCell(actual.Formatting, 0, 2, 0, 1, 2).FillHex.Should().Be("#112233");
        resolved.ResolveCell(actual.Formatting, 0, 2, 0, 1, 2).Bold.Should().BeTrue();
        resolved.ResolveCell(actual.Formatting, 1, 2, 0, 1, 2).FillHex.Should().Be("#AABBCC");
        resolved.ResolveCell(actual.Formatting, 1, 2, 0, 1, 2).Italic.Should().BeTrue();
        destination.Styles["Base"].Should().BeSameAs(oldBase); destination.Styles["Bands"].Should().BeSameAs(oldBands);
        bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Keys.Should().BeEquivalentTo(new[] { "Base", "Bands" });
        bus.Redo().Should().BeTrue(); destination.Blocks[1].Should().BeSameAs(actual);
        ((Table)content.Materialize().Document.Blocks[1]).TableStyleId.Should().Be("Bands");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplayRefusesChangedCurrentAndDetachedAcceptedTableValues(bool afterUndo)
    {
        var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        var command = Prepare(destination, Capture(Source())); var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command);
        var table = (Table)destination.Blocks[1];
        if (afterUndo)
        {
            bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
            table.Rows[0].HeightPt = 41;
        }
        else table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Points, 77);
        var graph = destination.Blocks.ToArray(); var state = bus.GetCommittedState();
        Action replay = () => { if (afterUndo) bus.Redo(); else bus.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        destination.Blocks.Should().Equal(graph); bus.GetCommittedState().Identity.Should().Be(state.Identity);
        table.Rows[0].Cells[0].PlainText.Should().Be("A1");
    }

    [Fact]
    public void UnknownConditionalThemeFontRefusesBeforeAnyCanonicalResourceOrHistoryWrite()
    {
        var source = Source(); AddTableStyles(source); ((Table)source.Blocks[1]).TableStyleId = "Bands";
        source.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"])
        { PreservedTableStyleXml = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:rPr><w:rFonts w:asciiTheme=\"unknown\"/></w:rPr>") };
        var content = Capture(source); var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var refusal).Should().BeFalse();
        command.Should().BeNull(); refusal.Should().NotBeNull(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Should().BeEmpty();
    }

    [Fact]
    public void ImportedEmbeddedFamilyCannotChangeAnExistingConditionalTableFontUser()
    {
        var source = Source(); ((Table)source.Blocks[1]).TableStyleId = "Incoming";
        source.Styles["Incoming"] = new DocumentStyle { Id = "Incoming", Name = "Incoming", Type = StyleType.Table,
            PreservedTableStyleXml = StyleXml("Incoming", "<w:rPr><w:rFonts w:ascii=\"Conditional Face\"/></w:rPr>") };
        source.EmbeddedFonts.Add(new EmbeddedFont("Conditional Face", [1, 2, 3], null, null, null));
        var content = Capture(source); var destination = Document("LEFTdropRIGHT"); var existing = Table.Create(1, 1);
        existing.TableStyleId = "Existing"; destination.Blocks.Add(existing);
        destination.Styles["Existing"] = new DocumentStyle { Id = "Existing", Name = "Existing", Type = StyleType.Table,
            PreservedTableStyleXml = StyleXml("Existing", "<w:tblStylePr w:type=\"firstRow\"><w:rPr><w:rFonts w:ascii=\"Conditional Face\"/></w:rPr></w:tblStylePr>") };
        var graph = destination.Blocks.ToArray(); var styles = destination.Styles.ToArray();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var refusal).Should().BeFalse();
        command.Should().BeNull(); refusal.Should().NotBeNull(); destination.Blocks.Should().Equal(graph);
        destination.Styles.Should().Equal(styles); destination.EmbeddedFonts.Should().BeEmpty();
        // Anonymous byte-array ownership only; this does not assert a physical font program.
    }

    [Fact]
    public void ImportedConditionalThemeValuesAreAbsoluteWhileStoredSourceAndDestinationThemesStayRaw()
    {
        var source = Source(); AddTableStyles(source); ((Table)source.Blocks[1]).TableStyleId = "Bands";
        source.Theme = source.Theme with { BodyFont = "Source Face", PrimaryColorHex = "#112233" };
        var raw = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:tblStylePr w:type=\"firstRow\"><w:rPr><w:rFonts w:asciiTheme=\"minorHAnsi\"/></w:rPr><w:tcPr><w:shd w:fill=\"FFFFFF\" w:themeFill=\"accent1\"/></w:tcPr></w:tblStylePr>");
        source.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"]) { PreservedTableStyleXml = raw };
        var content = Capture(source); var destination = Document("LEFTdropRIGHT");
        destination.Theme = destination.Theme with { BodyFont = "Destination Face", PrimaryColorHex = "#998877" };
        var theme = destination.Theme; var command = Prepare(destination, content);
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command);
        var table = (Table)destination.Blocks[1]; var xml = XElement.Parse(destination.Styles[table.TableStyleId!].PreservedTableStyleXml!);
        XNamespace w = xml.Name.Namespace;
        ((string?)xml.Descendants(w + "shd").Single().Attribute(w + "fill")).Should().Be("112233");
        xml.Descendants(w + "shd").Single().Attribute(w + "themeFill").Should().BeNull();
        ((string?)xml.Descendants(w + "rFonts").Single().Attribute(w + "ascii")).Should().Be("Source Face");
        xml.Descendants(w + "rFonts").Single().Attribute(w + "asciiTheme").Should().BeNull();
        source.Styles["Bands"].PreservedTableStyleXml.Should().Be(raw);
        content.ExportData().Context.Styles.Single(s => s.Id == "Bands").PreservedTableStyleXml.Should().Be(raw);
        destination.Theme.Should().BeSameAs(theme); bus.Undo().Should().BeTrue(); destination.Theme.Should().BeSameAs(theme);
    }

    [Fact]
    public void UnverifiedWordThemeShadeRemainsLosslessInThePayloadButCannotPublishAnImportedLiteral()
    {
        var source = Source(); AddTableStyles(source); ((Table)source.Blocks[1]).TableStyleId = "Bands";
        source.Theme = source.Theme with { PrimaryColorHex = "#C0504D" };
        var raw = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:tblStylePr w:type=\"firstRow\"><w:tcPr><w:shd w:fill=\"943634\" w:themeFill=\"accent1\" w:themeFillShade=\"BF\"/></w:tcPr></w:tblStylePr>");
        source.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"]) { PreservedTableStyleXml = raw };
        var content = Capture(source);
        content.ExportData().Context.Styles.Single(style => style.Id == "Bands").PreservedTableStyleXml.Should().Be(raw);
        var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        var bus = new DocumentCommandBus(new Context(destination)); var state = bus.GetCommittedState();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var refusal).Should().BeFalse();
        command.Should().BeNull(); refusal.Should().Contain("quantization");
        destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Should().BeEmpty(); destination.EmbeddedFonts.Should().BeEmpty(); bus.GetCommittedState().Should().Be(state);
        source.Styles["Bands"].PreservedTableStyleXml.Should().Be(raw);
    }

    [Fact]
    public void ConflictingLiteralAndThemeFontStayRawButRefuseUnverifiedTableStyleProjection()
    {
        var source = Source(); AddTableStyles(source); ((Table)source.Blocks[1]).TableStyleId = "Bands";
        source.Theme = source.Theme with { BodyFont = "ThemeFace" };
        var raw = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:rPr><w:rFonts w:ascii=\"LiteralFace\" w:asciiTheme=\"minorHAnsi\"/></w:rPr>");
        source.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"])
        { Run = new RunFormatting { FontFamily = "LiteralFace", ThemeFonts = new(Ascii: "minorHAnsi") }, PreservedTableStyleXml = raw };
        ThemeFontTokenResolver.Resolve("minorHAnsi", source).Should().Be("ThemeFace");
        ThemeFontTokenResolver.ApplyForRendering(source.Styles["Bands"].Run, source).FontFamily.Should().Be("LiteralFace");
        var content = Capture(source); var entry = QuickPart.FromRichContent("Dual font table", content);
        var saved = entry.RichContent!.ExportData().Context.Styles.Single(style => style.Id == "Bands");
        saved.PreservedTableStyleXml.Should().Be(raw); saved.Run.FontFamily.Should().Be("LiteralFace");
        saved.Run.ThemeFonts!.Ascii.Should().Be("minorHAnsi");
        var materialized = entry.RichContent.Materialize().Document.Styles["Bands"];
        materialized.PreservedTableStyleXml.Should().Be(raw); materialized.Run.Should().Be(saved.Run);
        var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        var bus = new DocumentCommandBus(new Context(destination)); var state = bus.GetCommittedState();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, entry.RichContent, out var command, out var refusal).Should().BeFalse();
        command.Should().BeNull(); refusal.Should().NotBeNull();
        destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        destination.Styles.Should().BeEmpty(); destination.EmbeddedFonts.Should().BeEmpty(); bus.GetCommittedState().Should().Be(state);
        source.Styles["Bands"].PreservedTableStyleXml.Should().Be(raw);
    }

    [Fact]
    public void EqualLiteralAndThemeFontCanPublishWithoutChangingTheRawCapturedPair()
    {
        var source = Source(); AddTableStyles(source); ((Table)source.Blocks[1]).TableStyleId = "Bands";
        source.Theme = source.Theme with { BodyFont = "Face" };
        var raw = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:rPr><w:rFonts w:ascii=\"Face\" w:asciiTheme=\"minorHAnsi\"/></w:rPr>");
        source.Styles["Bands"] = new DocumentStyle(source.Styles["Bands"])
        { Run = new RunFormatting { FontFamily = "Face", ThemeFonts = new(Ascii: "minorHAnsi") }, PreservedTableStyleXml = raw };
        var content = Capture(source); var destination = Document("LEFTdropRIGHT"); var command = Prepare(destination, content);
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command); command.IsApplied.Should().BeTrue();
        var table = (Table)destination.Blocks[1]; var xml = XElement.Parse(destination.Styles[table.TableStyleId!].PreservedTableStyleXml!);
        XNamespace w = xml.Name.Namespace;
        ((string?)xml.Descendants(w + "rFonts").Single().Attribute(w + "ascii")).Should().Be("Face");
        xml.Descendants(w + "rFonts").Single().Attribute(w + "asciiTheme").Should().BeNull();
        content.ExportData().Context.Styles.Single(style => style.Id == "Bands").PreservedTableStyleXml.Should().Be(raw);
        source.Styles["Bands"].PreservedTableStyleXml.Should().Be(raw);
        bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle();
    }

    [Fact]
    public void WholeTableValueCaptureUsesPhysicalBlockSidesAndOriginalDestinationParagraphEdges()
    {
        var source = Source(); var result = QuickPartRichCapture.CaptureBlocks(source, [new(source.Blocks[1])]);
        result.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document("LEFTdropRIGHT"); var original = destination.Blocks[0];
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, result.Content!, out var command, out var refusal).Should().BeTrue(refusal);
        // No incoming paragraph endpoints were invented: only the original destination is split.
        destination.Blocks[0].Should().BeSameAs(original); destination.Styles.Should().BeEmpty();
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command!);
        destination.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("LEFT");
        ((Paragraph)destination.Blocks[2]).PlainText.Should().Be("RIGHT");
        ((Table)destination.Blocks[1]).Rows[0].Cells[0].PlainText.Should().Be("A1");
        command!.CaretBlockIndex.Should().Be(2); command.CaretOffset.Should().Be(0);
        bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        source.Blocks[1].Should().BeOfType<Table>().Which.Rows[0].Cells[0].PlainText.Should().Be("A1");
    }

    internal static TextDocument Source()
    {
        var document = Document("BEFORE"); var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]);
        table.PreferredWidthPt = 240; table.Rows[1].HeightPt = 25; table.Rows[1].AllowBreakAcrossPages = false;
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
        {
            var cell = table.Rows[row].Cells[column]; cell.PreferredWidth = new(TableCellWidthKind.Points, column == 0 ? 96 : 144);
            cell.Borders = new CellBorders { Bottom = new(BorderLineStyle.Double, "#224466", .75) };
            cell.Paragraphs[0].Runs.Add(new($"{(row == 0 ? "A" : "B")}{column + 1}", new() { Bold = row == 0 }));
        }
        document.Blocks.Add(table); document.Blocks.Add(new Paragraph("AFTER")); return document;
    }
    internal static void AddTableStyles(TextDocument document)
    {
        document.Styles["Base"] = new DocumentStyle { Id = "Base", Name = "Base", Type = StyleType.Table,
            PreservedTableStyleXml = StyleXml("Base", "<w:tblStylePr w:type=\"band1Horz\"><w:tcPr><w:shd w:fill=\"AABBCC\"/></w:tcPr></w:tblStylePr>") };
        document.Styles["Bands"] = new DocumentStyle { Id = "Bands", Name = "Bands", Type = StyleType.Table, BasedOnStyleId = "Base",
            PreservedTableStyleXml = StyleXml("Bands", "<w:basedOn w:val=\"Base\"/><w:tblStylePr w:type=\"firstRow\"><w:rPr><w:b/></w:rPr><w:tcPr><w:shd w:fill=\"112233\"/></w:tcPr></w:tblStylePr><w:tblStylePr w:type=\"firstCol\"><w:rPr><w:i/></w:rPr></w:tblStylePr>") };
    }
    private static string StyleXml(string id, string body) =>
        $"<w:style xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" w:type=\"table\" w:styleId=\"{id}\">{body}</w:style>";
    private static QuickPartBlockSelection[] Selection(TextDocument source) =>
        source.Blocks.Select((block, index) => new QuickPartBlockSelection(block, block is Paragraph p
            ? new(p, 0, p.PlainText.Length, index < source.Blocks.Count - 1) : null)).ToArray();
    private static QuickPartRichContent Capture(TextDocument source)
    { var result = QuickPartRichCapture.CaptureBlocks(source, Selection(source)); result.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return result.Content!; }
    private static QuickPartBodyInsertCommand Prepare(TextDocument document, QuickPartRichContent content)
    {
        QuickPartBodyInsertTarget.TryCapture(document, 0, 4, 0, 8, out var target, out var refusal).Should().BeTrue(refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out refusal).Should().BeTrue(refusal); return command!;
    }
    private static TextDocument Document(string text)
    {
        var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Styles.Clear();
        d.DefaultRun = new RunFormatting { FontFamily = "Face", FontSizePt = 12, LanguageTag = "en-US" };
        d.Blocks.Add(new Paragraph(text)); return d;
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
