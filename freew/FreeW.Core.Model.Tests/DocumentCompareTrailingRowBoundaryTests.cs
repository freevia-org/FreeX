namespace FreeW.Core.Model.Tests;

public sealed class DocumentCompareTrailingRowBoundaryTests
{
    private const string Author = "CompareReview";
    private const string Date = "2026-01-01T00:00:00Z";

    [Theory]
    [InlineData("duplicate")]
    [InlineData("reordered")]
    [InlineData("changed-text")]
    [InlineData("changed-format")]
    [InlineData("horizontal-merge")]
    [InlineData("vertical-merge")]
    [InlineData("nested")]
    [InlineData("control")]
    [InlineData("prior-row")]
    [InlineData("prior-run")]
    [InlineData("prior-mark")]
    [InlineData("style-context")]
    [InlineData("table-format")]
    [InlineData("effect-relationship")]
    [InlineData("malformed-effect")]
    public void AmbiguousOrUnsupportedRowsKeepTheExistingUnmarkedRevisedFallback(string boundary)
    {
        var original = Document("A"); var revised = Document("A", "B");
        var a = Table(original); var b = Table(revised);
        switch (boundary)
        {
            case "duplicate": Run(b, 1).Text = "A"; break;
            case "reordered": original = Document("A", "B"); revised = Document("B", "A", "C"); a = Table(original); b = Table(revised); break;
            case "changed-text": Run(b, 0).Text = "EDITED_A"; break;
            case "changed-format": Run(b, 0).Formatting = new RunFormatting { Italic = true }; break;
            case "horizontal-merge":
                foreach (var table in new[] { a, b })
                { table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([90, 90]); foreach (var row in table.Rows) row.Cells[0].GridSpan = 2; }
                break;
            case "vertical-merge":
                original = Document("A", ""); revised = Document("A", "", "C"); a = Table(original); b = Table(revised);
                foreach (var table in new[] { a, b })
                { table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart; table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue; }
                break;
            case "nested":
                foreach (var table in new[] { a, b })
                { var cell = table.Rows[0].Cells[0]; cell.NestedTables.Add(Table(Document("nested"))); cell.NestedTableParagraphOffsets.Add(0); }
                break;
            case "control":
                foreach (var table in new[] { a, b }) table.Rows[0].RowContentControl = new TableContentControl(new ContentControl(ContentControlKind.RichText));
                break;
            case "prior-row": a.Rows[0].RowRevision = RevisionKind.Inserted; a.Rows[0].RowRevisionAuthor = "EarlierReview"; break;
            case "prior-run": Run(a, 0).Revision = RevisionKind.Inserted; Run(a, 0).RevisionAuthor = "EarlierReview"; break;
            case "prior-mark": a.Rows[0].Cells[0].Paragraphs[0].MarkRevision = RevisionKind.Inserted; break;
            case "style-context":
                DefineStyles(original, bold: true); DefineStyles(revised, bold: false);
                a.Rows[0].Cells[0].Paragraphs[0].StyleId = b.Rows[0].Cells[0].Paragraphs[0].StyleId = "CellP";
                RunStyleCascade.Resolve(original, a.Rows[0].Cells[0].Paragraphs[0], Run(a, 0)).Bold.Should().BeTrue();
                RunStyleCascade.Resolve(revised, b.Rows[0].Cells[0].Paragraphs[0], Run(b, 0)).Bold.Should().BeFalse();
                break;
            case "table-format": a.IndentFromLeftPt = 12; break;
            case "effect-relationship":
                Run(b, 1).Formatting = new RunFormatting { TextEffects = new RunTextEffects
                    { Fill = "<w14:textFill xmlns:w14='http://schemas.microsoft.com/office/word/2010/wordml' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships' r:embed='unowned'/>" } };
                break;
            case "malformed-effect": Run(b, 1).Formatting = new RunFormatting { TextEffects = new RunTextEffects { Glow = "<not-closed" } }; break;
            default: throw new ArgumentOutOfRangeException(nameof(boundary));
        }
        var originalRows = a.Rows.ToArray(); var revisedRows = b.Rows.ToArray();
        var originalText = a.Rows.Select(Text).ToArray(); var revisedText = b.Rows.Select(Text).ToArray();
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        var output = Table(compared);
        output.Rows.Select(Text).Should().Equal(revisedText);
        output.Rows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None,
            "this new alignment policy must not stamp a guessed row correspondence");
        output.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).SelectMany(p => p.Runs)
            .Should().OnlyContain(run => run.Revision == RevisionKind.None);
        a.Rows.Should().Equal(originalRows); b.Rows.Should().Equal(revisedRows);
        a.Rows.Select(Text).Should().Equal(originalText); b.Rows.Select(Text).Should().Equal(revisedText);
        // This is the existing revised-clone fallback, not a promise to merge pending original revisions.
        if (boundary == "prior-row") a.Rows[0].RowRevisionAuthor.Should().Be("EarlierReview");
        if (boundary == "prior-run") Run(a, 0).RevisionAuthor.Should().Be("EarlierReview");
        if (boundary == "nested") output.Rows[0].Cells[0].NestedTables.Single().Should().NotBeSameAs(b.Rows[0].Cells[0].NestedTables.Single());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DisabledInsertionOrDeletionTrackingDoesNotManufactureARowRevision(bool append)
    {
        var original = append ? Document("A") : Document("A", "B");
        var revised = append ? Document("A", "B") : Document("A");
        var settings = new CompareSettings { Insertions = !append, Deletions = append };
        var compared = DocumentCompare.Compare(original, revised, Author, Date, settings);
        Table(compared).Rows.Select(Text).Should().Equal(Table(revised).Rows.Select(Text));
        TrackChanges.HasRevisions(compared).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SeveralUniqueTrailingRowsKeepTheirOrderAndIndependentValues(bool append)
    {
        var original = append ? Document("A") : Document("A", "B", "C");
        var revised = append ? Document("A", "B", "C") : Document("A");
        var compared = DocumentCompare.Compare(original, revised, Author, Date); var rows = Table(compared).Rows;
        rows.Select(Text).Should().Equal("A", "B", "C"); rows[0].RowRevision.Should().Be(RevisionKind.None);
        rows.Skip(1).Should().OnlyContain(row => row.RowRevision == (append ? RevisionKind.Inserted : RevisionKind.Deleted)
            && row.RowRevisionAuthor == Author && row.RowRevisionDateXml == Date);
        Run(Table(append ? revised : original), 2).Text = "SOURCE_EDIT"; Text(rows[2]).Should().Be("C");
    }

    [Fact]
    public void ValueEqualNamedParagraphAndCharacterContextsWithSeparateOwnersStaySupported()
    {
        var original = Document("A", "B"); var revised = Document("A");
        foreach (var document in new[] { original, revised })
        {
            DefineStyles(document, bold: true);
            document.Theme = DocumentTheme.Default with { Name = "SharedTheme",
                NativeThemeXml = "<a:theme xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main' name='SharedTheme'/>",
                NativeThemePartName = "/word/theme/theme1.xml" };
            // Opaque model-copy bytes only: this test does not decode a font or measure glyphs.
            document.EmbeddedFonts.Add(new("SharedFont", [1, 2, 3], [4], [5], [6]));
            document.ThemeScriptFonts = new ThemeScriptFonts(MinorEastAsia: "SharedEastAsia");
            foreach (var row in Table(document).Rows)
            {
                var paragraph = row.Cells[0].Paragraphs[0]; paragraph.StyleId = "CellP";
                paragraph.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceBeforeIsSet = true, TabStops = Array.Empty<TabStop>() };
                var run = paragraph.Runs[0]; run.StyleId = "CellR";
                run.Formatting = new RunFormatting { FontFamily = "SharedFont", TextEffects = new RunTextEffects
                    { Glow = "<w14:glow xmlns:w14='http://schemas.microsoft.com/office/word/2010/wordml' w14:rad='63500'><w14:srgbClr w14:val='112233'/></w14:glow>" } };
            }
        }
        original.Styles["CellP"].Should().NotBeSameAs(revised.Styles["CellP"]);
        original.Styles["CellR"].Should().NotBeSameAs(revised.Styles["CellR"]);
        original.Theme.Should().NotBeSameAs(revised.Theme); original.ThemeScriptFonts.Should().NotBeSameAs(revised.ThemeScriptFonts);
        var compared = DocumentCompare.Compare(original, revised, Author, Date); var rows = Table(compared).Rows;
        rows.Select(Text).Should().Equal("A", "B"); rows[1].RowRevision.Should().Be(RevisionKind.Deleted);
        var copied = rows[1].Cells[0].Paragraphs[0]; copied.StyleId.Should().Be("CellP"); copied.Runs[0].StyleId.Should().Be("CellR");
        RunStyleCascade.Resolve(compared, copied, copied.Runs[0]).Bold.Should().BeTrue();
        RunStyleCascade.Resolve(compared, copied, copied.Runs[0]).Underline.Should().BeTrue();
        copied.Runs[0].Formatting.TextEffects.Should().Be(Run(Table(original), 1).Formatting.TextEffects);
        TrackChanges.RejectAll(compared); Table(compared).Rows.Select(Text).Should().Equal("A", "B");
        copied.Runs[0].Should().NotBeSameAs(Run(Table(original), 1));
        compared.Theme.Should().Be(revised.Theme).And.NotBeSameAs(revised.Theme);
        compared.Theme.NativeThemeXml.Should().Be(original.Theme.NativeThemeXml);
        compared.Theme.NativeThemePartName.Should().Be(original.Theme.NativeThemePartName);
        compared.ThemeScriptFonts.Should().Be(revised.ThemeScriptFonts).And.NotBeSameAs(revised.ThemeScriptFonts);
        var font = compared.EmbeddedFonts.Single(); var sourceFont = revised.EmbeddedFonts.Single();
        font.Regular.Should().Equal(1, 2, 3).And.NotBeSameAs(sourceFont.Regular);
        font.Bold.Should().Equal(4).And.NotBeSameAs(sourceFont.Bold);
        font.Italic.Should().Equal(5).And.NotBeSameAs(sourceFont.Italic);
        font.BoldItalic.Should().Equal(6).And.NotBeSameAs(sourceFont.BoldItalic);
        font.Regular![0] = 99; sourceFont.Regular.Should().Equal(1, 2, 3);
        original.EmbeddedFonts.Single().Regular.Should().Equal(1, 2, 3);
        // Native resource graphs remain closed for NEW row alignment, but a normal unchanged
        // comparison must still carry the revised theme's detached graph in its result shell.
        revised.Theme = revised.Theme with { NativeResources = [new(new PreservedPart("/word/theme/value.bin", [11, 12], "application/octet-stream"))] };
        var unchanged = DocumentCompare.Compare(revised, revised, Author, Date);
        var part = unchanged.Theme.NativeResources.Single();
        part.Should().NotBeSameAs(revised.Theme.NativeResources.Single()); part.CopyPart().Bytes.Should().Equal(11, 12);
        part.CopyPart().Bytes[0] = 90;
        revised.Theme.NativeResources.Single().CopyPart().Bytes.Should().Equal(11, 12);
        unchanged.Theme.NativeThemeXml.Should().Be(revised.Theme.NativeThemeXml);
        unchanged.Theme.NativeThemePartName.Should().Be(revised.Theme.NativeThemePartName);
    }

    private static void DefineStyles(TextDocument document, bool bold)
    {
        document.Styles.Add("CellP", new DocumentStyle { Id = "CellP", Name = "Cell paragraph", Type = StyleType.Paragraph,
            Run = new RunFormatting { Bold = bold }, Paragraph = ParagraphFormatting.Default with { TabStops = Array.Empty<TabStop>() } });
        document.Styles.Add("CellR", new DocumentStyle { Id = "CellR", Name = "Cell character", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } });
    }
    private static TextDocument Document(params string[] values)
    {
        var document = new TextDocument(); var table = global::FreeW.Core.Model.Table.Create(values.Length, 1);
        table.ColumnWidthsPt.Add(180);
        for (var index = 0; index < values.Length; index++) table.Rows[index].Cells[0] = new TableCell(values[index]);
        document.Blocks.Add(table); return document;
    }
    private static Table Table(TextDocument document) => document.Blocks.OfType<Table>().Single();
    private static Run Run(Table table, int row) => table.Rows[row].Cells[0].Paragraphs[0].Runs[0];
    private static string Text(TableRow row) => string.Join("|", row.Cells.Select(cell => string.Join("/", cell.Paragraphs.Select(p => p.PlainText))));
}
