using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    private const string StructuralDateProperties = """
        <w:alias w:val="Date"/><w:id w:val="42"/>
        <w:placeholder><w:docPart w:val="Placeholder"/></w:placeholder>
        <w:dataBinding w:prefixMappings="xmlns:cover='urn:example:cover'" w:xpath="/cover:Properties/cover:PublishDate" w:storeItemID="{11111111-1111-1111-1111-111111111111}"/>
        <w:date w:fullDate="2008-08-20T00:00:00Z"><w:dateFormat w:val="MMMM d, yyyy"/><w:lid w:val="en-US"/><w:storeMappedDataAs w:val="dateTime"/><w:calendar w:val="gregorian"/></w:date>
        """;

    [Fact]
    public void StructuralCellDateAndIndependentInlineTitleKeepTheirOwnMetadataAndCachedText()
    {
        const string title = "<w:p><w:sdt><w:sdtPr><w:rPr><w:b/></w:rPr><w:alias w:val=\"Title\"/><w:id w:val=\"43\"/><w:text/></w:sdtPr><w:sdtContent><w:r><w:t>Cached title</w:t></w:r></w:sdtContent></w:sdt></w:p>";
        using var input = SourcePackage(StructuralTable(StructuralRow(
            StructuralSdt(StructuralDateProperties, StructuralCell(P("August 20, 2008"))) + StructuralCell(title))) + P("", "Header"));
        var document = ReadOrdered(input);
        var story = document.Header!;
        var row = ((Table)story.OrderedBlocks![0]).Rows.Single();
        var control = row.Cells[0].CellContentControl!;
        AssertStructuralDate(control.Properties);
        row.RowContentControl.Should().BeNull();
        row.Cells[1].CellContentControl.Should().BeNull();
        row.Cells[0].Paragraphs[0].Runs.Should().OnlyContain(run => run.Control == null);
        row.Cells[1].Paragraphs[0].Runs.Single().Control!.Alias.Should().Be("Title");
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("August 20, 2008", "Cached title", "");
        story.Paragraphs[0].Should().BeSameAs(row.Cells[0].Paragraphs[0]);
        story.Paragraphs[1].Should().BeSameAs(row.Cells[1].Paragraphs[0]);
        story.Paragraphs[2].StyleId.Should().Be("Header");

        var reopened = OrderedRoundTrip(document);
        var twice = OrderedRoundTrip(reopened);
        foreach (var copy in new[] { reopened, twice })
        {
            var copiedRow = ((Table)copy.Header!.OrderedBlocks![0]).Rows.Single();
            AssertStructuralDate(copiedRow.Cells[0].CellContentControl!.Properties);
            copiedRow.Cells[0].Paragraphs[0].PlainText.Should().Be("August 20, 2008");
            copiedRow.Cells[1].Paragraphs[0].Runs.Single().Control!.Alias.Should().Be("Title");
            copiedRow.Cells[0].CellContentControl.Should().NotBeSameAs(control);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralGroupsRemainOneEnvelopePerReferenceAtTheCorrectXmlLevel(bool rows)
    {
        var repeated = rows ? StructuralRow(StructuralCell(P("one"))) + StructuralRow(StructuralCell(P("two")))
            : StructuralCell(P("one")) + StructuralCell(P("two"));
        var separated = rows ? StructuralRow(StructuralCell(P("three"))) : StructuralCell(P("three"));
        var contents = StructuralSdt("<w:richText/><w:tag w:val=\"same\"/>", repeated)
            + StructuralSdt("<w:richText/><w:tag w:val=\"same\"/>", separated);
        using var input = SourcePackage(StructuralTable(rows ? contents : StructuralRow(contents)));
        var document = ReadOrdered(input);
        var table = (Table)document.Header!.OrderedBlocks![0];
        var controls = rows ? table.Rows.Select(row => row.RowContentControl).ToArray()
            : table.Rows[0].Cells.Select(cell => cell.CellContentControl).ToArray();
        controls[0].Should().NotBeNull();
        controls[0].Should().BeSameAs(controls[1]);
        controls[2].Should().NotBeSameAs(controls[0]);
        controls[2]!.Properties.Should().BeEquivalentTo(controls[0]!.Properties);
        using var output = new MemoryStream(); DocxWriter.Write(document, output);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        using var source = zip.GetEntry("word/header1.xml")!.Open();
        var xml = XDocument.Load(source);
        var parent = rows ? xml.Root!.Element(W + "tbl")! : xml.Root!.Element(W + "tbl")!.Element(W + "tr")!;
        parent.Elements(W + "sdt").Should().HaveCount(2);
        parent.Elements(W + "sdt").First().Element(W + "sdtContent")!.Elements(rows ? W + "tr" : W + "tc").Should().HaveCount(2);
        var restored = (Table)OrderedRoundTrip(OrderedRoundTrip(document)).Header!.OrderedBlocks![0];
        var restoredControls = rows ? restored.Rows.Select(row => row.RowContentControl).ToArray()
            : restored.Rows[0].Cells.Select(cell => cell.CellContentControl).ToArray();
        restoredControls[0].Should().BeSameAs(restoredControls[1]);
        restoredControls[2].Should().NotBeSameAs(restoredControls[0]);
    }

    [Theory]
    [InlineData("Header")]
    [InlineData("Footer")]
    [InlineData("EvenHeader")]
    [InlineData("EvenFooter")]
    [InlineData("FirstHeader")]
    [InlineData("FirstFooter")]
    public void NewInMemoryStructuralControlsAreWrittenInEveryOrderedSlot(string slot)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Cached date");
        table.Rows[0].RowContentControl = new TableContentControl(new ContentControl(ContentControlKind.Group, Tag: "row"));
        table.Rows[0].Cells[0].CellContentControl = new TableContentControl(StructuralDate());
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table, new Paragraph() });
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Body"));
        SetStructuralSlot(document.FinalSectionHeadersFooters, slot, story);
        using var output = new MemoryStream(); DocxWriter.Write(document, output);
        using (var package = WordprocessingDocument.Open(new MemoryStream(output.ToArray()), false))
            new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package)
                .Where(error => error.ErrorType == ValidationErrorType.Schema)
                .Select(error => error.Description).Should().BeEmpty();
        output.Position = 0;
        var restored = GetStructuralSlot(ReadOrdered(output).FinalSectionHeadersFooters, slot)!;
        var restoredTable = (Table)restored.OrderedBlocks![0];
        restoredTable.Rows[0].RowContentControl!.Properties.Tag.Should().Be("row");
        AssertStructuralDate(restoredTable.Rows[0].Cells[0].CellContentControl!.Properties);
        restored.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("Cached date", "");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewStructuralControlsOutsideOrderedStoriesAreRefusedBeforeStreamAccess(bool legacyHeader)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].CellContentControl = new TableContentControl(StructuralDate());
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Body"));
        if (legacyHeader)
        {
            document.Header = new HeaderFooter { Table = table };
            document.Header.Paragraphs.AddRange(table.Rows[0].Cells[0].Paragraphs);
        }
        else document.Blocks.Add(table);
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<NotSupportedException>();
        target.Operations.Should().BeEmpty();
        target.StoredBytes.Should().Equal(1, 2, 3, 4, 5);
        target.StoredPosition.Should().Be(3);
    }

    [Fact]
    public void StructuralPayloadThatTheKindCannotWriteIsRefusedBeforeStreamAccess()
    {
        var table = Table.Create(1, 1);
        table.Rows[0].RowContentControl = new TableContentControl(new ContentControl(ContentControlKind.RichText,
            DateMetadata: new ContentControlDateMetadata(FullDate: "2008-08-20T00:00:00Z")));
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks(new Block[] { table }) };
        document.Blocks.Add(new Paragraph("Body"));
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<NotSupportedException>(); target.Operations.Should().BeEmpty();
    }

    [Fact]
    public void LegacyBodyCellSdtStillKeepsCachedTextWithoutActivatingStructuralImport()
    {
        using var input = SourcePackage(P("Header"), bodyContent: StructuralTable(StructuralRow(
            StructuralSdt(StructuralDateProperties, StructuralCell(P("Cached body date"))))));
        var document = DocxReader.Read(input);
        var cell = document.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single();
        cell.CellContentControl.Should().BeNull(); cell.Paragraphs.Single().PlainText.Should().Be("Cached body date");
        document.Header!.HasOrderedBlocks.Should().BeFalse();
    }

    [Fact]
    public void StructuralControlsAcrossLevelsKeepNestedAliasesAndProduceSchemaValidXml()
    {
        var nested = StructuralTable(StructuralSdt("<w:group/>", StructuralRow(
            StructuralSdt(StructuralDateProperties, StructuralCell(P("Nested cached date"))))));
        var first = StructuralRow(StructuralSdt("<w:text w:multiLine=\"1\"/>", StructuralCell(P("before") + nested + P("after"))));
        var second = StructuralRow(StructuralCell(P("second")));
        using var input = SourcePackage(StructuralTable(StructuralSdt("<w:richText/>", first + second)));
        var document = ReadOrdered(input);
        foreach (var copy in new[] { document, OrderedRoundTrip(document), OrderedRoundTrip(OrderedRoundTrip(document)) })
        {
            var story = copy.Header!;
            var outer = (Table)story.OrderedBlocks![0];
            outer.Rows[0].RowContentControl.Should().BeSameAs(outer.Rows[1].RowContentControl);
            outer.Rows[0].RowContentControl!.Properties.Kind.Should().Be(ContentControlKind.RichText);
            var cell = outer.Rows[0].Cells[0];
            cell.CellContentControl!.Properties.Kind.Should().Be(ContentControlKind.PlainText);
            cell.CellContentControl.Properties.PlainTextMultiLine.Should().BeTrue();
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            var innerRow = cell.NestedTables.Single().Rows.Single();
            innerRow.RowContentControl!.Properties.Kind.Should().Be(ContentControlKind.Group);
            AssertStructuralDate(innerRow.Cells[0].CellContentControl!.Properties);
            story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before", "Nested cached date", "after", "second");
            story.Paragraphs[1].Should().BeSameAs(innerRow.Cells[0].Paragraphs[0]);
            AssertStructuralSchema(copy);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("<w:picture/>")]
    [InlineData("<w:date/>")]
    [InlineData("<w:date><w:dateFormat w:val=\"\"/></w:date>")]
    [InlineData("<w:date><w:dateFormat w:val=\"known\"/><w:unsupported/></w:date>")]
    [InlineData("<w:date w:unknown=\"no\"><w:dateFormat w:val=\"known\"/></w:date>")]
    [InlineData("<w:date><w:dateFormat w:val=\"known\"/><w:calendar w:val=\"gregorian\"/><w:calendar w:val=\"gregorian\"/></w:date>")]
    [InlineData("<w:richText/><w:rPr><w:b/></w:rPr>")]
    [InlineData("<w:richText/><w:alias w:val=\"\"/>")]
    [InlineData("<w:richText/><w:lock w:val=\"unrepresented\"/>")]
    [InlineData("<w:richText/><w:showingPlcHdr w:val=\"0\"/>")]
    [InlineData("<w:text w:multiLine=\"unrepresented\"/>")]
    [InlineData("<w:richText/><w:text/>")]
    public void StructuralControlUnrepresentedPropertiesRemainTypedImportRefusals(string properties)
    {
        var controlledCell = StructuralSdt(properties, StructuralCell(P("cached")));
        using var input = SourcePackage(StructuralTable(StructuralRow(controlledCell)));
        var source = input.ToArray();
        Action read = () => ReadOrdered(input);
        var error = read.Should().Throw<OrderedHeaderFooterUnsupportedException>().Which;
        error.PartPath.Should().Be("word/header1.xml");
        error.XmlPath.Should().StartWith("/hdr[1]/tbl[1]/tr[1]/sdt[1]");
        input.ToArray().Should().Equal(source);
    }

    [Theory]
    [InlineData("<w:sdt><w:sdtPr><w:group/></w:sdtPr><w:sdtContent/></w:sdt>")]
    [InlineData("<w:sdt><w:sdtPr><w:group/></w:sdtPr><w:sdtContent><w:sdt><w:sdtPr><w:group/></w:sdtPr><w:sdtContent><w:tc><w:p/></w:tc></w:sdtContent></w:sdt></w:sdtContent></w:sdt>")]
    [InlineData("<w:sdt><w:sdtPr><w:group/></w:sdtPr><w:sdtContent><w:tc><w:p/></w:tc><w:p/></w:sdtContent></w:sdt>")]
    [InlineData("<w:sdt><w:sdtPr><w:group/></w:sdtPr><w:sdtEndPr><w:rPr/></w:sdtEndPr><w:sdtContent><w:tc><w:p/></w:tc></w:sdtContent></w:sdt>")]
    [InlineData("<w:customXml><w:tc><w:p/></w:tc></w:customXml>")]
    public void StructuralControlUnrepresentedEnvelopeRemainsTypedImportRefusal(string envelope)
    {
        using var input = SourcePackage(StructuralTable(StructuralRow(envelope)));
        Action read = () => ReadOrdered(input);
        var error = read.Should().Throw<OrderedHeaderFooterUnsupportedException>().Which;
        error.PartPath.Should().Be("word/header1.xml"); error.XmlPath.Should().StartWith("/hdr[1]/tbl[1]/tr[1]/");
    }

    [Fact]
    public void StructuralControlCannotBeReusedAcrossDistinctOrderedOwnersBeforeStreamAccess()
    {
        var control = new TableContentControl(new ContentControl(ContentControlKind.Group));
        var first = Table.Create(1, 1); first.Rows[0].RowContentControl = control;
        var second = Table.Create(1, 1); second.Rows[0].RowContentControl = control;
        var document = new TextDocument
        {
            Header = HeaderFooter.FromOrderedBlocks(new Block[] { first }),
            Footer = HeaderFooter.FromOrderedBlocks(new Block[] { second }),
        };
        document.Blocks.Add(new Paragraph("Body"));
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<HeaderFooterIntegrityException>(); target.Operations.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedStructuralContextCannotCreateOrTruncateDestinationPath(bool legacyHeader)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].CellContentControl = new TableContentControl(StructuralDate());
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Body"));
        if (legacyHeader) document.Header = new HeaderFooter { Table = table };
        else document.Blocks.Add(table);
        var folder = Path.Combine(Path.GetTempPath(), "freew-structural-controls-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var existing = Path.Combine(folder, "existing.docx"); var absent = Path.Combine(folder, "absent.docx");
            byte[] sentinel = [1, 3, 5, 7]; File.WriteAllBytes(existing, sentinel);
            Action overwrite = () => DocxWriter.Write(document, existing);
            overwrite.Should().Throw<NotSupportedException>(); File.ReadAllBytes(existing).Should().Equal(sentinel);
            Action create = () => DocxWriter.Write(document, absent);
            create.Should().Throw<NotSupportedException>(); File.Exists(absent).Should().BeFalse();
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void AssertStructuralSchema(TextDocument document)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        using var package = WordprocessingDocument.Open(stream, isEditable: false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package)
            .Where(error => error.ErrorType == ValidationErrorType.Schema)
            .Select(error => error.Description + " @ " + error.Path?.XPath).Should().BeEmpty();
    }

    [Fact]
    public void SharedOrderedStoryWithStructuralGroupsRemainsValidInAllSlotsAndNonfinalSection()
    {
        var table = Table.Create(1, 1);
        table.Rows[0].RowContentControl = new TableContentControl(new ContentControl(ContentControlKind.Group));
        table.Rows[0].Cells[0].CellContentControl = new TableContentControl(StructuralDate());
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Cached");
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Body"));
        var slots = document.FinalSectionHeadersFooters;
        slots.Header = slots.Footer = slots.EvenHeader = slots.EvenFooter = slots.FirstHeader = slots.FirstFooter = story;
        var section = new Section(new PageSettings(), SectionBreakKind.NextPage);
        section.HeadersFooters.EvenFooter = story;
        document.Blocks.Add(new Paragraph("Section end") { SectionBreak = section });
        document.Blocks.Add(new Paragraph("Final section"));
        var restored = OrderedRoundTrip(document);
        var restoredSlots = restored.FinalSectionHeadersFooters;
        foreach (var copy in new[] { restoredSlots.Header, restoredSlots.Footer, restoredSlots.EvenHeader,
            restoredSlots.EvenFooter, restoredSlots.FirstHeader, restoredSlots.FirstFooter,
            restored.Blocks.OfType<Paragraph>().Single(paragraph => paragraph.SectionBreak != null).SectionBreak!.HeadersFooters.EvenFooter })
        {
            var copiedTable = (Table)copy!.OrderedBlocks![0];
            copiedTable.Rows[0].RowContentControl!.Properties.Kind.Should().Be(ContentControlKind.Group);
            AssertStructuralDate(copiedTable.Rows[0].Cells[0].CellContentControl!.Properties);
            copiedTable.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("Cached");
        }
        AssertStructuralSchema(restored);
    }

    [Fact]
    public void StructuralGroupsPreservePhysicalCellSpansAndVerticalMergeMetadata()
    {
        var table = Table.Create(2, 2);
        var rows = new TableContentControl(new ContentControl(ContentControlKind.Group));
        for (var index = 0; index < table.Rows.Count; index++)
        {
            var row = table.Rows[index]; row.RowContentControl = rows;
            var control = new TableContentControl(StructuralDate() with { WordMetadata = StructuralDate().WordMetadata! with { Id = (42 + index).ToString() } });
            foreach (var cell in row.Cells) cell.CellContentControl = control;
            row.Cells[0].GridSpan = 2;
            row.Cells[0].VerticalMerge = index == 0 ? VerticalMergeState.Restart : VerticalMergeState.Continue;
            row.Cells[0].Paragraphs[0] = new Paragraph("First cell " + index);
            row.Cells[1].Paragraphs[0] = new Paragraph("Second cell " + index);
        }
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks(new Block[] { table }) };
        document.Blocks.Add(new Paragraph("Body"));
        var restored = (Table)OrderedRoundTrip(OrderedRoundTrip(document)).Header!.OrderedBlocks![0];
        restored.Rows.Should().HaveCount(2);
        restored.Rows[0].RowContentControl.Should().BeSameAs(restored.Rows[1].RowContentControl);
        for (var index = 0; index < restored.Rows.Count; index++)
        {
            var row = restored.Rows[index]; row.Cells.Should().HaveCount(2);
            row.Cells[0].CellContentControl.Should().BeSameAs(row.Cells[1].CellContentControl);
            row.Cells[0].GridSpan.Should().Be(2);
            row.Cells[0].VerticalMerge.Should().Be(index == 0 ? VerticalMergeState.Restart : VerticalMergeState.Continue);
            row.Cells[0].Paragraphs[0].PlainText.Should().Be("First cell " + index);
            row.Cells[1].Paragraphs[0].PlainText.Should().Be("Second cell " + index);
        }
        AssertStructuralSchema(document);
    }

    [Theory]
    [InlineData("date-plain-multiline")]
    [InlineData("group-docpart")]
    [InlineData("plain-checkbox")]
    [InlineData("plain-list")]
    [InlineData("empty-date-format")]
    public void StructuralKindCannotSilentlyDiscardIncompatiblePayload(string kind)
    {
        var payload = kind switch
        {
            "date-plain-multiline" => StructuralDate() with { PlainTextMultiLine = false },
            "group-docpart" => new ContentControl(ContentControlKind.Group, DocPartGallery: "Unrepresented"),
            "plain-checkbox" => new ContentControl(ContentControlKind.PlainText, CheckBoxMetadata: new ContentControlCheckBoxMetadata()),
            "plain-list" => new ContentControl(ContentControlKind.PlainText, ListItems: [new ContentControlListItem("One", "1")]),
            "empty-date-format" => StructuralDate() with { DateFormat = "" },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].CellContentControl = new TableContentControl(payload);
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks(new Block[] { table }) };
        document.Blocks.Add(new Paragraph("Body"));
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<NotSupportedException>(); target.Operations.Should().BeEmpty();
    }

    private static string StructuralTable(string rows) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol/></w:tblGrid>" + rows + "</w:tbl>";
    private static string StructuralRow(string cells) => "<w:tr>" + cells + "</w:tr>";
    private static string StructuralCell(string content) => "<w:tc>" + content + "</w:tc>";
    private static string StructuralSdt(string properties, string content) => "<w:sdt><w:sdtPr>" + properties + "</w:sdtPr><w:sdtContent>" + content + "</w:sdtContent></w:sdt>";
    private static ContentControl StructuralDate() => new(ContentControlKind.DatePicker, Alias: "Date", DateFormat: "MMMM d, yyyy",
        WordMetadata: new ContentControlWordMetadata(Id: "42", PlaceholderDocPart: "Placeholder",
            DataBinding: new ContentControlDataBinding("{11111111-1111-1111-1111-111111111111}", "/cover:Properties/cover:PublishDate", "xmlns:cover='urn:example:cover'")),
        DateMetadata: new ContentControlDateMetadata("2008-08-20T00:00:00Z", "gregorian", "en-US", "dateTime"));
    private static void AssertStructuralDate(ContentControl properties) => properties.Should().BeEquivalentTo(StructuralDate());
    private static void SetStructuralSlot(SectionHeadersFooters slots, string slot, HeaderFooter story)
    {
        switch (slot)
        {
            case "Header": slots.Header = story; break;
            case "Footer": slots.Footer = story; break;
            case "EvenHeader": slots.EvenHeader = story; break;
            case "EvenFooter": slots.EvenFooter = story; break;
            case "FirstHeader": slots.FirstHeader = story; break;
            case "FirstFooter": slots.FirstFooter = story; break;
        }
    }
    private static HeaderFooter? GetStructuralSlot(SectionHeadersFooters slots, string slot) => slot switch
    {
        "Header" => slots.Header, "Footer" => slots.Footer, "EvenHeader" => slots.EvenHeader,
        "EvenFooter" => slots.EvenFooter, "FirstHeader" => slots.FirstHeader, "FirstFooter" => slots.FirstFooter,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };
}
