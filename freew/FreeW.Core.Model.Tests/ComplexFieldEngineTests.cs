namespace FreeW.Core.Model.Tests;

/// <summary>
/// Unit coverage for <see cref="ComplexFieldEngine"/> — the model-side F9 / Update-Field recomputation of
/// the reference/numbering complex fields FreeW models: <c>REF</c>/<c>PAGEREF</c> (cross-reference to a
/// bookmark) and <c>SEQ</c> (running sequence numbering, the basis of "Figure 1"/"Table 2").
/// </summary>
public class ComplexFieldEngineTests
{
    [Fact]
    public void RefRelativeNumber_UsesSourceAndTargetParagraphsWithinTheSameTable()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        Paragraph Item(int level) => new("item")
        {
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = level }
        };
        doc.Blocks.Add(Item(0));
        var source = Item(1);
        var field = Run.ComplexFieldRun("REF target \\r \\p", "cached");
        source.Runs.Add(field);
        var target = Item(1);
        target.BookmarkNames.Add("target");
        var cell = new TableCell();
        cell.Paragraphs.Add(source);
        cell.Paragraphs.Add(target);
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        doc.Blocks.Add(table);

        ComplexFieldEngine.Recompute(doc, 1, field, source, source.Runs.Count - 1).Should().Be("2 below");
    }

    [Fact]
    public void RefRelativeNumber_UsesSharedOutlineContextAndPreservesUnsupportedResults()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        Paragraph Item(int level) => new("item")
        {
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = level }
        };
        doc.Blocks.Add(Item(0));
        var source = Item(1);
        source.Runs.Add(Run.ComplexFieldRun("REF target \\r \\p", "cached"));
        doc.Blocks.Add(source);
        var target = Item(1);
        target.BookmarkNames.Add("target");
        doc.Blocks.Add(target);
        ComplexFieldEngine.Recompute(doc, 1, source.Runs.Count - 1).Should().Be("2 below");

        doc.MultiLevelList.SetNumberFormat(0, ListNumberFormat.UpperRoman);
        source.Runs[^1].Text = "cached";
        ComplexFieldEngine.Recompute(doc, 1, source.Runs.Count - 1).Should().Be("cached");
    }

    [Theory]
    [InlineData(1, "Ordinal", "1st")]
    [InlineData(12, "Ordinal", "12th")]
    [InlineData(23, "ORDINAL", "23RD")]
    [InlineData(0, "CardText", "Zero")]
    [InlineData(125, "CardText", "One hundred twenty-five")]
    [InlineData(42, "cardtext", "forty-two")]
    [InlineData(21, "OrdText", "Twenty-first")]
    [InlineData(1000, "ORDTEXT", "ONE THOUSANDTH")]
    [InlineData(-12, "ordtext", "minus twelfth")]
    public void IntegerPictures_FormatEnglishNumbers(int value, string picture, string expected)
    {
        ComplexFieldEngine.FormatIntegerFieldValue(value, " SEQ Figure \\* " + picture + " ")
            .Should().Be(expected);
    }

    [Fact]
    public void WithLock_PreservesFieldStorageFormAndDirtyState()
    {
        var simple = new ComplexField(
            " DOCPROPERTY Title ",
            SimpleField: new SimpleFieldMetadata(IsLocked: false, IsDirty: true));
        var sequence = new ComplexField(
            " REF mark ",
            Sequence: new ComplexFieldSequenceMetadata(IsLocked: false, IsDirty: true));
        var sequenceWithoutMetadata = new ComplexField(" PAGE ");

        simple.WithLock(true).SimpleField
            .Should().Be(new SimpleFieldMetadata(IsLocked: true, IsDirty: true));
        simple.WithLock(true).WithLock(false).SimpleField
            .Should().Be(new SimpleFieldMetadata(IsLocked: false, IsDirty: true));
        sequence.WithLock(true).Sequence
            .Should().Be(new ComplexFieldSequenceMetadata(IsLocked: true, IsDirty: true));
        sequence.WithLock(true).WithLock(false).Sequence
            .Should().Be(new ComplexFieldSequenceMetadata(IsLocked: false, IsDirty: true));
        sequenceWithoutMetadata.WithLock(true).Sequence
            .Should().Be(new ComplexFieldSequenceMetadata(IsLocked: true, IsDirty: false));
        sequenceWithoutMetadata.WithLock(false).Sequence.Should().BeNull();
    }

    // Adds a paragraph whose single run is a complex field with the given instruction + cached result,
    // returning the paragraph so the caller can also set e.g. a bookmark on it.
    private static Paragraph AddField(
        TextDocument doc,
        string instruction,
        string cached = "",
        string? languageTag = null)
    {
        var p = new Paragraph();
        p.Runs.Add(Run.ComplexFieldRun(
            instruction,
            cached,
            formatting: languageTag is null
                ? null
                : new RunFormatting { LanguageTag = languageTag }));
        doc.Blocks.Add(p);
        return p;
    }

    [Fact]
    public void CanRecompute_ReferenceNumberCitationStyleRefConditionalAndDocumentDataFields()
    {
        new ComplexField(" =2+2 ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" REF mark ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" PAGEREF mark ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" SEQ Figure ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" CITATION Ada1843 ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" STYLEREF 1 ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" IF 1 = 1 \"yes\" \"no\" ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" DOCPROPERTY Title ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" DOCVARIABLE Channel ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" CREATEDATE ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" SAVEDATE ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" LASTSAVEDBY ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" TEMPLATE ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" NUMWORDS ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" NUMCHARS ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" REVNUM ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" EDITTIME ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" PRINTDATE ").Let(ComplexFieldEngine.CanRecompute).Should().BeTrue();
        new ComplexField(" PAGE ").Let(ComplexFieldEngine.CanRecompute).Should().BeFalse();
        new ComplexField(" SECTION ").Let(ComplexFieldEngine.CanRecompute).Should().BeFalse();
        new ComplexField(" SECTIONPAGES ").Let(ComplexFieldEngine.CanRecompute).Should().BeFalse();
        new ComplexField(" DATE ").Let(ComplexFieldEngine.CanRecompute).Should().BeFalse();
    }

    [Theory]
    [InlineData(" =2*(3+4) ", "14")]
    [InlineData(" =2*(3+4) \\# \"0.00\" ", "14.00")]
    [InlineData(" =1234.5 \\# \"#,##0.00\" \\* MERGEFORMAT ", "1,234.50")]
    [InlineData(" =2 +* 3 ", "!Syntax Error")]
    public void Formula_EvaluatesLiteralArithmeticAndNumberPictures(string instruction, string expected)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be(expected);
    }

    [Fact]
    public void Formula_RecomputesNestedNumericFieldBeforeArithmetic()
    {
        var doc = new TextDocument();
        doc.Properties.Title = "21";
        var run = AddField(doc, " =stale*2 \\# \"0.00\" ", cached: "stale").Runs.Single();
        run.ComplexField = run.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(
                    new ComplexField(" DOCPROPERTY Title "),
                    "stale",
                    NestedComplexFieldPlacement.Instruction,
                    Offset: 2,
                    Length: 5)
            ]
        };

        ComplexFieldEngine.Recompute(doc, 0, run).Should().Be("42.00");
        run.ComplexField!.Instruction.Should().Be(" =21*2 \\# \"0.00\" ");
    }

    [Theory]
    [InlineData(3, " SECTION ", "3")]
    [InlineData(4, " SECTION \\* ROMAN ", "IV")]
    [InlineData(4, " SECTION \\* roman ", "iv")]
    [InlineData(27, " SECTIONPAGES \\* ALPHABETIC ", "AA")]
    [InlineData(27, " SECTIONPAGES \\* alphabetic ", "aa")]
    [InlineData(42, " PAGE \\# \"000000\" ", "000042")]
    [InlineData(1234, " NUMPAGES \\# \"#,##0.00\" ", "1,234.00")]
    [InlineData(7, " SECTION \\# \"0.0%\" ", "7.0%")]
    [InlineData(7, " PAGE \\# \"00\" ", "07")]
    [InlineData(42, " PAGE \\# \"0000\" ", "0042")]
    [InlineData(1234, " NUMPAGES \\# \"#,##0.0\" ", "1,234.0")]
    [InlineData(7, " SECTION \\# \"000.0##\" ", "007.0")]
    [InlineData(7, " SECTION \\# \"0.#0\" ", "7")]
    public void FormatIntegerFieldValue_UsesSupportedWordNumericPictures(
        int value,
        string instruction,
        string expected)
    {
        ComplexFieldEngine.FormatIntegerFieldValue(value, instruction).Should().Be(expected);
    }

    [Fact]
    public void DocProperty_ResolvesBuiltInAndCustomValuesWithGeneralFormats()
    {
        var custom = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties");
        var variant = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes");
        var doc = new TextDocument();
        doc.Properties.Title = "quarterly report";
        doc.Preserved.OriginalCustomProperties = new System.Xml.Linq.XElement(
            custom + "Properties",
            new System.Xml.Linq.XElement(
                custom + "property",
                new System.Xml.Linq.XAttribute("name", "Release Channel"),
                new System.Xml.Linq.XElement(variant + "lpwstr", "preview ring")));
        AddField(doc, " DOCPROPERTY Title \\* FirstCap ", cached: "stale title");
        AddField(doc, " DOCPROPERTY \"release channel\" \\* Caps ", cached: "stale channel");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("Quarterly report");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Preview Ring");
    }

    [Fact]
    public void ExtendedPropertyFields_ResolveCompanyManagerAndTemplateFromPreservedPackageState()
    {
        var word = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/wordprocessingml/2006/main");
        var relationships = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        var doc = new TextDocument();
        doc.Preserved.OriginalSettings = new System.Xml.Linq.XElement(
            word + "settings",
            new System.Xml.Linq.XElement(
                word + "attachedTemplate",
                new System.Xml.Linq.XAttribute(relationships + "id", "rIdTemplate")));
        doc.Preserved.Parts.Add(new PreservedPart(
            "/docProps/app.xml",
            System.Text.Encoding.UTF8.GetBytes(
                """
                <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
                  <Company>contoso research</Company>
                  <Manager>Ada Lovelace</Manager>
                  <Template>Proposal.dotx</Template>
                </Properties>
                """)));
        doc.Preserved.Parts.Add(new PreservedPart(
            "/word/_rels/settings.xml.rels",
            System.Text.Encoding.UTF8.GetBytes(
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rIdTemplate" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate" Target="file:///C:/Templates/Contoso%20Proposal.dotx" TargetMode="External"/>
                </Relationships>
                """)));
        AddField(doc, " DOCPROPERTY Company \\* Caps ", cached: "stale company");
        AddField(doc, " DOCPROPERTY \"manager\" \\* Upper ", cached: "stale manager");
        AddField(doc, " DOCPROPERTY Template ", cached: "stale property template");
        AddField(doc, " TEMPLATE \\* Upper ", cached: "stale template");
        AddField(doc, " TEMPLATE \\p \\* Upper ", cached: @"C:\Templates\Stale.dotx");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("Contoso Research");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("ADA LOVELACE");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("Proposal.dotx");
        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("PROPOSAL.DOTX");
        ComplexFieldEngine.Recompute(doc, 4, 0).Should().Be(@"C:\TEMPLATES\CONTOSO PROPOSAL.DOTX");
    }

    [Theory]
    [InlineData("<Relationships>", @"C:\Templates\Cached.dotx")]
    [InlineData("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"other\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate\" Target=\"file:///C:/Templates/Other.dotx\" TargetMode=\"External\"/></Relationships>", @"C:\Templates\Cached.dotx")]
    public void TemplatePath_WithMalformedOrUnmatchedRelationship_KeepsCachedResult(
        string relationshipXml,
        string expected)
    {
        var word = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/wordprocessingml/2006/main");
        var relationships = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        var doc = new TextDocument();
        doc.Preserved.OriginalSettings = new System.Xml.Linq.XElement(
            word + "settings",
            new System.Xml.Linq.XElement(
                word + "attachedTemplate",
                new System.Xml.Linq.XAttribute(relationships + "id", "rIdTemplate")));
        doc.Preserved.Parts.Add(new PreservedPart(
            "/word/_rels/settings.xml.rels",
            System.Text.Encoding.UTF8.GetBytes(relationshipXml)));
        AddField(doc, " TEMPLATE \\p ", cached: @"C:\Templates\Cached.dotx");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be(expected);
    }

    [Fact]
    public void DocProperty_WithMalformedExtendedProperties_KeepsCachedResult()
    {
        var doc = new TextDocument();
        doc.Preserved.Parts.Add(new PreservedPart(
            "/docProps/app.xml",
            System.Text.Encoding.UTF8.GetBytes("<Properties><Company>broken")));
        AddField(doc, " DOCPROPERTY Company ", cached: "last company");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last company");
    }

    [Fact]
    public void DocumentStatisticFields_ApplyWordNumberPictures()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Hello world."));
        AddField(doc, " NUMWORDS \\* Ordinal ", cached: "stale");
        AddField(doc, " NUMCHARS \\# 0000 ", cached: "stale");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("4th");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("0021");
    }

    [Fact]
    public void DocumentStatisticFields_UsePreUpdateStoryCountsAndCharactersWithoutSpaces()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Hello world."));
        AddField(doc, " NUMCHARS ", cached: "stale");
        AddField(doc, " NUMWORDS ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("21");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("4");

        ((Paragraph)doc.Blocks[1]).Runs[0].Text = "21";
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("18");
    }

    [Fact]
    public void RevisionNumber_UsesPreservedCorePropertyAndKeepsCacheWhenUnavailable()
    {
        var core = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
        var doc = new TextDocument();
        doc.Preserved.OriginalCoreProperties = new System.Xml.Linq.XElement(
            core + "coreProperties",
            new System.Xml.Linq.XElement(core + "revision", "12"));
        AddField(doc, " REVNUM \\* ROMAN ", cached: "stale");
        AddField(doc, " REVNUM ", cached: "last revision");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("XII");

        doc.Preserved.OriginalCoreProperties = null;
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("last revision");
    }

    [Fact]
    public void DocPropertyRevisionNumber_UsesTheSamePreservedCoreProperty()
    {
        var core = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
        var doc = new TextDocument();
        doc.Preserved.OriginalCoreProperties = new System.Xml.Linq.XElement(
            core + "coreProperties",
            new System.Xml.Linq.XElement(core + "revision", "12"));
        AddField(doc, " DOCPROPERTY \"Revision Number\" ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("12");
    }

    [Fact]
    public void EditTime_UsesPreservedExtendedPropertyMinutesAndKeepsCacheWhenUnavailable()
    {
        var doc = new TextDocument();
        doc.Preserved.Parts.Add(new PreservedPart(
            Free.Shared.Opc.OpcPackageProperties.ExtendedPropertiesPartName,
            System.Text.Encoding.UTF8.GetBytes(
                """
                <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
                  <TotalTime>135</TotalTime>
                </Properties>
                """)));
        AddField(doc, " EDITTIME \\* roman ", cached: "stale");
        AddField(doc, " EDITTIME ", cached: "last edit time");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("cxxxv");

        doc.Preserved.Parts.Clear();
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("last edit time");
    }

    [Fact]
    public void PrintDate_UsesPreservedCoreTimestampAndKeepsCacheWhenUnavailable()
    {
        var core = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
        var doc = new TextDocument();
        doc.Preserved.OriginalCoreProperties = new System.Xml.Linq.XElement(
            core + "coreProperties",
            new System.Xml.Linq.XElement(core + "lastPrinted", "2026-08-07T14:05:00Z"));
        AddField(doc, " PRINTDATE \\@ \"yyyy-MM-dd HH:mm\" ", cached: "stale");
        AddField(doc, " PRINTDATE ", cached: "last printed date");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be(
            new DateTimeOffset(2026, 8, 7, 14, 5, 0, TimeSpan.Zero)
                .LocalDateTime.ToString("yyyy-MM-dd HH:mm"));

        doc.Preserved.OriginalCoreProperties = null;
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("last printed date");
    }

    [Fact]
    public void DocVariable_ResolvesPreservedSettingsCaseInsensitively()
    {
        var word = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/wordprocessingml/2006/main");
        var doc = new TextDocument();
        doc.Preserved.OriginalSettings = new System.Xml.Linq.XElement(
            word + "settings",
            new System.Xml.Linq.XElement(
                word + "docVars",
                new System.Xml.Linq.XElement(
                    word + "docVar",
                    new System.Xml.Linq.XAttribute(word + "name", "Release Channel"),
                    new System.Xml.Linq.XAttribute(word + "val", "preview ring"))));
        AddField(doc, " DOCVARIABLE \"release channel\" \\* Upper ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("PREVIEW RING");
    }

    [Theory]
    [InlineData(" DOCPROPERTY Missing ")]
    [InlineData(" DOCVARIABLE Missing ")]
    [InlineData(" DOCVARIABLE ")]
    public void MissingOrMalformedDocumentDataField_KeepsCachedResult(string instruction)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "last result");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last result");
    }

    [Fact]
    public void DocumentMetadataFields_ResolveDatesAndLastSavedByWithAuthoredFormats()
    {
        var moment = new DateTime(2026, 8, 6, 14, 5, 0);
        var localOffset = TimeZoneInfo.Local.GetUtcOffset(moment);
        var doc = new TextDocument();
        doc.Properties.Created = new DateTimeOffset(moment, localOffset);
        doc.Properties.Modified = new DateTimeOffset(moment.AddDays(2), localOffset);
        doc.Properties.LastModifiedBy = "Ada Lovelace";
        AddField(doc, " CREATEDATE \\@ \"MMMM d, yyyy\" ", "stale", languageTag: "en-US");
        AddField(doc, " SAVEDATE \\@ \"yyyy-MM-dd HH:mm\" ", "stale", languageTag: "en-US");
        AddField(doc, " LASTSAVEDBY \\* Upper ", "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("August 6, 2026");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("2026-08-08 14:05");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("ADA LOVELACE");
    }

    // Word stores a run's language on the run only when it diverges from what the run would otherwise
    // inherit — the common case is the language living solely on the paragraph's style or the document
    // default. CREATEDATE/SAVEDATE/PRINTDATE must resolve through that same cascade instead of falling
    // straight to the host process culture whenever the run itself carries no direct w:lang.
    [Fact]
    public void CreateDateField_WithNoDirectRunLanguage_ResolvesCultureFromParagraphStyle()
    {
        var doc = new TextDocument();
        doc.Styles["Journal"] = new DocumentStyle
        {
            Id = "Journal",
            Name = "Journal",
            Run = new RunFormatting { LanguageTag = "fr-FR" },
        };
        doc.Properties.Created = new DateTimeOffset(new DateTime(2026, 1, 5), TimeSpan.Zero);
        var paragraph = AddField(doc, " CREATEDATE \\@ \"d MMMM yyyy\" ", "stale");
        paragraph.StyleId = "Journal";

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("5 janvier 2026");
    }

    [Fact]
    public void CreateDateField_InNestedTable_InheritsOwningParagraphLanguage()
    {
        var doc = new TextDocument();
        doc.Styles["Journal"] = new DocumentStyle
        {
            Id = "Journal", Name = "Journal",
            Run = new RunFormatting { LanguageTag = "fr-FR" }
        };
        doc.Properties.Created = new DateTimeOffset(new DateTime(2026, 1, 5), TimeSpan.Zero);
        var outer = Table.Create(1, 1);
        var inner = Table.Create(1, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(inner);
        var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
        paragraph.StyleId = "Journal";
        var field = Run.ComplexFieldRun(" CREATEDATE \\@ \"d MMMM yyyy\" ", "stale");
        paragraph.Runs.Add(field);
        doc.Blocks.Add(outer);

        ComplexFieldEngine.Recompute(doc, 0, field).Should().Be("5 janvier 2026");
    }

    [Fact]
    public void CreateDateField_WithStaleKnownPosition_FallsBackToAttachedParagraph()
    {
        var doc = new TextDocument();
        doc.Styles["Journal"] = new DocumentStyle
        {
            Id = "Journal",
            Name = "Journal",
            Run = new RunFormatting { LanguageTag = "fr-FR" },
        };
        doc.Properties.Created = new DateTimeOffset(new DateTime(2026, 1, 5), TimeSpan.Zero);
        var paragraph = AddField(doc, " CREATEDATE \\@ \"d MMMM yyyy\" ", "stale");
        paragraph.StyleId = "Journal";
        var run = paragraph.Runs[0];
        var staleParagraph = new Paragraph("no longer owns the field");

        ComplexFieldEngine.Recompute(doc, 0, run, staleParagraph, 0)
            .Should().Be("5 janvier 2026");
    }

    [Fact]
    public void CreateDateField_WithNoDirectRunOrStyleLanguage_ResolvesCultureFromDocumentDefault()
    {
        var doc = new TextDocument();
        doc.DefaultRun = doc.DefaultRun with { LanguageTag = "fr-FR" };
        doc.Properties.Created = new DateTimeOffset(new DateTime(2026, 1, 5), TimeSpan.Zero);
        AddField(doc, " CREATEDATE \\@ \"d MMMM yyyy\" ", "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("5 janvier 2026");
    }

    // Sibling/no-regression coverage: a run's own direct w:lang still wins over both the paragraph
    // style's language and the document default, exactly as before this fix.
    [Fact]
    public void CreateDateField_WithDirectRunLanguage_StillWinsOverStyleAndDocumentDefault()
    {
        var doc = new TextDocument();
        doc.DefaultRun = doc.DefaultRun with { LanguageTag = "es-ES" };
        doc.Styles["Journal"] = new DocumentStyle
        {
            Id = "Journal",
            Name = "Journal",
            Run = new RunFormatting { LanguageTag = "de-DE" },
        };
        doc.Properties.Created = new DateTimeOffset(new DateTime(2026, 1, 5), TimeSpan.Zero);
        var paragraph = AddField(doc, " CREATEDATE \\@ \"d MMMM yyyy\" ", "stale", languageTag: "fr-FR");
        paragraph.StyleId = "Journal";

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("5 janvier 2026");
    }

    [Theory]
    [InlineData(" CREATEDATE ")]
    [InlineData(" SAVEDATE ")]
    [InlineData(" LASTSAVEDBY ")]
    public void MissingDocumentMetadataField_KeepsCachedResult(string instruction)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "last result");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last result");
    }

    [Theory]
    [InlineData(" IF 100 >= 100 \"Thanks\" \"Minimum\" ", "Thanks")]
    [InlineData(" IF 99>=100 \"Thanks\" \"Minimum\" ", "Minimum")]
    [InlineData(" IF \"Tokyo\" = \"tokyo\" \"Local customer\" \"Other customer\" ", "Local customer")]
    [InlineData(" IF \"Kyiv\" <> \"Tokyo\" \"Other\" \"Local\" ", "Other")]
    [InlineData(" IF \"AB-123\" = \"ab-*\" \"Matched\" \"No\" ", "Matched")]
    [InlineData(" IF \"A7C\" = \"A?C\" \"Matched\" \"No\" ", "Matched")]
    [InlineData(" IF 10 > 2 \"Numeric\" \"Lexical\" ", "Numeric")]
    [InlineData(" IF 1 <> 1 \"Yes\" ", "")]
    [InlineData(" IF 1 = 1 \"Yes\" \"No\" \\* MERGEFORMAT ", "Yes")]
    [InlineData(" IF 1 <> 1 \"Yes\" \\* CHARFORMAT ", "")]
    public void If_EvaluatesSupportedLiteralComparisons(string instruction, string expected)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be(expected);
    }

    [Fact]
    public void If_ResolvesUnquotedBookmarkOperand()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("125") { BookmarkName = "order" });
        AddField(doc, " IF order >= 100 \"Thanks\" \"Minimum\" ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Thanks");
    }

    [Fact]
    public void If_RecomputesNestedDocPropertyBeforeEvaluatingOuterInstruction()
    {
        var doc = new TextDocument();
        doc.Properties.Title = "Parity";
        var instruction = " IF stale = \"Parity\" \"yes\" \"no\" ";
        var run = AddField(doc, instruction, cached: "no").Runs.Single();
        run.ComplexField = run.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(
                    new ComplexField(" DOCPROPERTY Title "),
                    "stale",
                    NestedComplexFieldPlacement.Instruction,
                    Offset: 4,
                    Length: 5)
            ]
        };

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("yes");

        run.ComplexField!.Instruction.Should().Be(" IF Parity = \"Parity\" \"yes\" \"no\" ");
        run.ComplexField.NestedFields.Should().ContainSingle()
            .Which.CachedResult.Should().Be("Parity");
    }

    [Fact]
    public void If_PreservesLockedNestedFieldCachedResult()
    {
        var doc = new TextDocument();
        doc.Properties.Title = "Parity";
        var run = AddField(doc, " IF stale = \"Parity\" \"yes\" \"no\" ", cached: "yes").Runs.Single();
        run.ComplexField = run.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(
                    new ComplexField(
                        " DOCPROPERTY Title ",
                        Sequence: new ComplexFieldSequenceMetadata(IsLocked: true)),
                    "stale",
                    NestedComplexFieldPlacement.Instruction,
                    Offset: 4,
                    Length: 5)
            ]
        };

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("no");
        run.ComplexField!.Instruction.Should().Contain("stale");
        run.ComplexField.NestedFields.Should().ContainSingle()
            .Which.CachedResult.Should().Be("stale");
    }

    [Theory]
    [InlineData(" DOCPROPERTY Title ", true)]
    [InlineData(" IF 1 = 1 \"yes\" \"no\" ", true)]
    [InlineData(" REF target ", false)]
    [InlineData(" SEQ Figure ", false)]
    public void LockedFields_KeepCachedResultAndMetadataOnDirectRecompute(string instruction, bool simple)
    {
        var doc = new TextDocument();
        doc.Properties.Title = "Updated";
        doc.Blocks.Add(new Paragraph("Target") { BookmarkName = "target" });
        var run = AddField(doc, instruction, cached: "cached").Runs.Single();
        var field = run.ComplexField!;
        field = simple
            ? field with { SimpleField = new SimpleFieldMetadata(IsLocked: true) }
            : field with { Sequence = new ComplexFieldSequenceMetadata(IsLocked: true) };
        run.ComplexField = field;

        ComplexFieldEngine.CanRecompute(field).Should().BeFalse();
        ComplexFieldEngine.Recompute(doc, 1, run).Should().Be("cached");
        run.Text.Should().Be("cached");
        run.ComplexField.Should().BeSameAs(field);
    }

    [Fact]
    public void UnsupportedOuterField_StillRefreshesNestedPageRefInCachedResult()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Target") { BookmarkName = "target" });
        var run = Run.ComplexFieldRun(
            " TOC ",
            "Page 3",
            nestedFields:
            [
                new NestedComplexField(
                    new ComplexField(" PAGEREF target "),
                    "3",
                    NestedComplexFieldPlacement.Result,
                    Offset: 5,
                    Length: 1)
            ]);
        doc.Blocks.Add(new Paragraph { Runs = { run } });

        ComplexFieldEngine.CanRecompute(run.ComplexField!).Should().BeTrue();
        ComplexFieldEngine.Recompute(doc, 1, run, _ => 7).Should().Be("Page 7");
        run.ComplexField!.NestedFields.Should().ContainSingle()
            .Which.CachedResult.Should().Be("7");
    }

    [Theory]
    [InlineData(" IF { REF order } >= 100 \"Thanks\" \"Minimum\" ")]
    [InlineData(" IF 1 = 1 \"unterminated ")]
    [InlineData(" IF 1 BETWEEN 2 \"yes\" \"no\" ")]
    [InlineData(" IF 1 = 1 \"yes\" \"no\" trailing ")]
    [InlineData(" IF 1 = 1 \"yes\" \"no\" \\* Upper ")]
    public void If_UnsupportedOrMalformedExpression_KeepsCachedResult(string instruction)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "last result");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last result");
    }

    [Theory]
    [InlineData(" REF mark ", "mark")]
    [InlineData(" PAGEREF mark \\h ", "mark")]
    [InlineData(" SEQ Figure \\* ARABIC ", "Figure")]
    [InlineData(" REF \"My Mark\" ", "My Mark")]
    [InlineData(" CITATION \"Doe 2024\" ", "Doe 2024")]
    [InlineData(" CITATION \"Doe \\\"AI\\\" 2024\" \\l 1033 ", "Doe \"AI\" 2024")]
    [InlineData(" STYLEREF \"Heading 1\" ", "Heading 1")]
    public void Argument_ExtractsFirstNonSwitchToken(string instruction, string expected)
    {
        ComplexFieldEngine.Argument(instruction).Should().Be(expected);
    }

    [Fact]
    public void SwitchValues_ReturnsRepeatedGeneralFormatsInInstructionOrder()
    {
        ComplexFieldEngine.SwitchValues(
                " MERGEFIELD Name \\* MERGEFORMAT \\* Upper \\b \"[\" ",
                '*')
            .Should().Equal("MERGEFORMAT", "Upper");
    }

    [Fact]
    public void Ref_ResolvesToBookmarkedParagraphText()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Chapter One — Origins") { BookmarkName = "ch1" }); // 0: target
        var field = AddField(doc, " REF ch1 ", cached: "stale");                          // 1: REF field

        ComplexFieldEngine.Recompute(doc, blockIndex: 1, runIndex: 0)
            .Should().Be("Chapter One — Origins");
    }

    [Fact]
    public void Ref_AfterTargetTextChanges_RecomputesToNewText()
    {
        var doc = new TextDocument();
        var target = new Paragraph("Original heading") { BookmarkName = "h" };
        doc.Blocks.Add(target);                                  // 0
        AddField(doc, " REF h ", cached: "Original heading");    // 1

        // Edit the bookmarked target, then re-run F9: the field must follow the new text.
        target.Runs.Clear();
        target.Runs.Add(new Run("Renamed heading"));

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Renamed heading");
    }

    [Fact]
    public void Ref_UnknownBookmark_KeepsCachedText()
    {
        var doc = new TextDocument();
        AddField(doc, " REF ghost ", cached: "last value"); // 0: dangling reference

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last value");
    }

    [Fact]
    public void Ref_ResolvesToBookmarkedParagraphText_InsideATableCell()
    {
        var doc = new TextDocument();
        var table = Table.Create(1, 1);                                     // 0: the target table
        var targetCellParagraph = table.Rows[0].Cells[0].Paragraphs[0];
        targetCellParagraph.Runs.Add(new Run("Cell Heading"));
        targetCellParagraph.BookmarkName = "ch1";
        doc.Blocks.Add(table);
        AddField(doc, " REF ch1 ", cached: "stale");                        // 1: REF field

        ComplexFieldEngine.Recompute(doc, blockIndex: 1, runIndex: 0)
            .Should().Be("Cell Heading");
    }

    [Fact]
    public void If_ResolvesUnquotedBookmarkOperand_InsideATableCell()
    {
        // Uses "=" against the bookmarked value, not ">=": an *unresolved* operand falls back to the
        // literal bookmark-name token ("order"), which the fallback string comparison in
        // MergeRuleEvaluator would otherwise happen to satisfy for ">= 100" purely by ordinal luck
        // ('o' > '1') — that would make the assertion pass even without the fix. "=" against "125" only
        // passes when the operand is genuinely resolved to the cell paragraph's "125" text.
        var doc = new TextDocument();
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("125"));
        table.Rows[0].Cells[0].Paragraphs[0].BookmarkName = "order";
        doc.Blocks.Add(table);                                            // 0
        AddField(doc, " IF order = 125 \"Thanks\" \"Minimum\" ", cached: "stale"); // 1

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Thanks");
    }

    [Fact]
    public void PageRef_UsesPageResolver_ForTargetBlock()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Appendix A") { BookmarkName = "appx" }); // 0: target on page 7
        AddField(doc, " PAGEREF appx \\h ", cached: "1");                       // 1: PAGEREF field

        var result = ComplexFieldEngine.Recompute(doc, 1, 0, pageOf: block => block == 0 ? 7 : null);
        result.Should().Be("7");

        ComplexFieldEngine.Recompute(
                doc,
                1,
                0,
                pageOf: block => block == 0 ? 7 : null,
                pageTextOf: block => block == 0 ? "vii" : null)
            .Should().Be("vii");
    }

    [Fact]
    public void PageRef_RelativePosition_UsesObservedPagesAndPreservesUnknownResults()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Earlier") { BookmarkName = "early" });
        AddField(doc, " PAGEREF early \\p ", cached: "cached");
        AddField(doc, " PAGEREF late \\p ", cached: "cached");
        doc.Blocks.Add(new Paragraph("Later") { BookmarkName = "late" });

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("cached");
        ComplexFieldEngine.Recompute(doc, 1, 0, pageOf: _ => 2).Should().Be("above");
        ComplexFieldEngine.Recompute(doc, 2, 0, pageOf: _ => 2).Should().Be("below");
        ComplexFieldEngine.Recompute(doc, 2, 0, pageOf: b => b == 3 ? 5 : 2,
            pageTextOf: b => b == 3 ? "v" : null).Should().Be("on page v");
    }

    [Fact]
    public void PageRef_NoResolver_FallsBackToPageOne()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Target") { BookmarkName = "t" });
        AddField(doc, " PAGEREF t ", cached: "9");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
    }

    // freew-fields-toc F2: a NOTEREF imported in Word's complex fldChar/instrText form (a generic
    // Run.ComplexField, unlike the fldSimple form which DocxReader already routes into a
    // Run.CrossReference) must still refresh on Update Fields when the footnotes elsewhere in the
    // document are renumbered -- not stay permanently pinned to its originally-cached number.
    [Fact]
    public void NoteRef_ComplexForm_RecomputesToCurrentNoteNumberAfterRenumbering()
    {
        var doc = new TextDocument();
        var refParagraph = new Paragraph();
        refParagraph.Runs.Add(new Run("Text"));
        refParagraph.Runs.Add(Run.FootnoteReference(1));
        refParagraph.BookmarkNames.Add("_RefNote1");
        refParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 1, "_RefNote1"));
        refParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(refParagraph);                                          // 0: the bookmarked note ref
        var field = AddField(doc, " NOTEREF _RefNote1 \\h ", cached: "1");     // 1: complex-form NOTEREF
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.CanRecompute(field.Runs[0].ComplexField!).Should().BeTrue();
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");

        // Insert a new footnote earlier in the body -- the user gesture from the finding. Footnote 1 is
        // still the SAME note (same id, same bookmark) but its reading-order display number is now 2nd.
        var earlierParagraph = new Paragraph { Runs = { new Run("early "), Run.FootnoteReference(2) } };
        doc.Blocks.Insert(0, earlierParagraph);
        doc.Footnotes[2] = new Footnote(2, "new earlier note");

        // blockIndex shifts by 1 for both paragraphs after the insert at index 0.
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("2");
    }

    // Sibling no-regression: the legacy numeric-operand NOTEREF form (no bookmark, just the raw note id --
    // still readable per DocxReader/CrossReferences) must keep resolving via the same complex-field path,
    // and an unresolvable target must keep falling back to the cached text like every other Resolve* here.
    [Fact]
    public void NoteRef_ComplexForm_LegacyNumericIdResolves_AndDanglingTargetKeepsCachedText()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph { Runs = { Run.FootnoteReference(5) } }); // 0
        AddField(doc, " NOTEREF 5 ", cached: "stale");                          // 1: legacy numeric NOTEREF
        AddField(doc, " NOTEREF 999 ", cached: "last value");                   // 2: dangling NOTEREF
        doc.Footnotes[5] = new Footnote(5, "note text");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("last value");
    }

    // r173 remediation. The complex-form NOTEREF fix above passed CrossRefInsertAs.Text
    // unconditionally, ignoring the field's own \p switch (Insert > Cross-reference > Footnote >
    // Insert reference to: Above/below). That was worse than the inert field it replaced: while
    // NOTEREF did not recompute at all, its cached "1 above" stayed intact; once it did, the first
    // Update Fields rewrote it to a bare "1" and the above/below word was gone for good. The
    // sibling REF path three methods away had honoured \p all along.
    [Fact]
    public void NoteRef_ComplexForm_WithAboveBelowSwitch_KeepsTheAboveBelowWord()
    {
        var doc = new TextDocument();
        var noteParagraph = new Paragraph();
        noteParagraph.Runs.Add(new Run("Text"));
        noteParagraph.Runs.Add(Run.FootnoteReference(1));
        noteParagraph.BookmarkNames.Add("_RefNote1");
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 1, "_RefNote1"));
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(noteParagraph);                                              // 0: the target
        var field = AddField(doc, " NOTEREF _RefNote1 \\p \\h ", cached: "1 above"); // 1: the field
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.CanRecompute(field.Runs[0].ComplexField!).Should().BeTrue();

        // What must NOT happen is the regression: a bare note number replacing the direction word.
        // With the switch routed through, the field either resolves to the direction word or keeps
        // its cached text -- both preserve what the user asked for. Resolving it as plain Text did
        // neither: it overwrote "1 above" with "1", permanently.
        var recomputed = ComplexFieldEngine.Recompute(doc, 1, 0);
        recomputed.Should().NotBe(
            "1",
            "a NOTEREF carrying the above/below switch must never be rewritten to the bare note " +
            "number -- that silently discards the word the user inserted");
        recomputed.Should().BeOneOf(
            ["above", "1 above"],
            "either the direction word is resolved, or the cached text survives untouched");
    }

    // Sibling no-regression: without \p the field must still resolve to the note NUMBER, so the fix
    // above cannot have turned every NOTEREF into a direction word.
    [Fact]
    public void NoteRef_ComplexForm_WithoutAboveBelowSwitch_StillResolvesToTheNoteNumber()
    {
        var doc = new TextDocument();
        var noteParagraph = new Paragraph();
        noteParagraph.Runs.Add(new Run("Text"));
        noteParagraph.Runs.Add(Run.FootnoteReference(1));
        noteParagraph.BookmarkNames.Add("_RefNote1");
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 1, "_RefNote1"));
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(noteParagraph);
        AddField(doc, " NOTEREF _RefNote1 \\h ", cached: "1");
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
    }

    // r174 remediation. ResolveNoteRef passed CrossReferences.ResolveField without a sourceRunIndex, so
    // CrossReferences' within-block above/below tie-break (used whenever the field and its bookmarked
    // note reference share the same top-level block index -- the same paragraph, or two cells of the
    // same table) could never see the field's own run position: "targetRun > sourceRun" can never be
    // true against a null sourceRun, so the answer silently defaulted to "above" regardless of which of
    // the two actually comes first. Here the field is run 0 and the bookmarked footnote reference is run
    // 2 of the SAME paragraph, so the note is textually below the field -- the correct word is "below".
    // The cached seed is a value that could never be mistaken for either a genuine "above" or "below"
    // resolution, so a false pass (cached text surviving unresolved) is impossible.
    [Fact]
    public void NoteRef_ComplexForm_WithAboveBelowSwitch_FieldBeforeNoteInSameParagraph_ResolvesBelow()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.ComplexFieldRun(" NOTEREF _RefNote1 \\p \\h ", "WRONG-CACHED-VALUE")); // 0: field
        paragraph.Runs.Add(new Run("see note "));                                                     // 1: filler
        paragraph.Runs.Add(Run.FootnoteReference(1));                                                 // 2: the note
        paragraph.BookmarkNames.Add("_RefNote1");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 2, "_RefNote1"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 3));
        doc.Blocks.Add(paragraph); // 0
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1 below");
    }

    // Sibling no-regression: the field AFTER the note in the same paragraph must still resolve "above"
    // (this direction happened to pass even before the r174 fix, since the tie-break's null-sourceRun
    // default is "above" -- this test guards against a fix that flips it to always say "below" instead).
    [Fact]
    public void NoteRef_ComplexForm_WithAboveBelowSwitch_FieldAfterNoteInSameParagraph_ResolvesAbove()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FootnoteReference(1));                                                 // 0: the note
        paragraph.Runs.Add(new Run(" see above "));                                                   // 1: filler
        paragraph.Runs.Add(Run.ComplexFieldRun(" NOTEREF _RefNote1 \\p \\h ", "WRONG-CACHED-VALUE")); // 2: field
        paragraph.BookmarkNames.Add("_RefNote1");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 0, "_RefNote1"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(paragraph); // 0
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.Recompute(doc, 0, 2).Should().Be("1 above");
    }

    // Round-174 remaining gap #1: a whole top-level table is ONE block index (per CrossReferences' own
    // doc comment), and the run index the r174-partial fix threaded through was paragraph-local -- so two
    // DIFFERENT cells of the same table could never be compared and the answer was always "above" no
    // matter which cell held the note. Here the field sits in row 0's cell and the bookmarked note in row
    // 1's cell (textually AFTER the field), so the correct word is "below".
    [Fact]
    public void NoteRef_ComplexForm_WithAboveBelowSwitch_FieldBeforeNoteInDifferentCellsOfSameTable_ResolvesBelow()
    {
        var doc = new TextDocument();
        var table = Table.Create(2, 1);
        var fieldRun = Run.ComplexFieldRun(" NOTEREF _RefNote1 \\p \\h ", "WRONG-CACHED-VALUE");
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(fieldRun); // row 0: the field

        var noteParagraph = table.Rows[1].Cells[0].Paragraphs[0]; // row 1: the note
        noteParagraph.Runs.Add(Run.FootnoteReference(1));
        noteParagraph.BookmarkNames.Add("_RefNote1");
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 0, "_RefNote1"));
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(table); // 0
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.Recompute(doc, 0, fieldRun).Should().Be("1 below");
    }

    // Sibling, opposite arrangement: the note is in row 0's cell (textually BEFORE the field in row 1's
    // cell), so the correct word is "above" -- this direction happened to read correctly even under the
    // bug (its null-tie-break default is "above"), so it guards against a fix that always says "below".
    [Fact]
    public void NoteRef_ComplexForm_WithAboveBelowSwitch_FieldAfterNoteInDifferentCellsOfSameTable_ResolvesAbove()
    {
        var doc = new TextDocument();
        var table = Table.Create(2, 1);
        var noteParagraph = table.Rows[0].Cells[0].Paragraphs[0]; // row 0: the note
        noteParagraph.Runs.Add(Run.FootnoteReference(1));
        noteParagraph.BookmarkNames.Add("_RefNote1");
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 0, "_RefNote1"));
        noteParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 1));

        var fieldRun = Run.ComplexFieldRun(" NOTEREF _RefNote1 \\p \\h ", "WRONG-CACHED-VALUE");
        table.Rows[1].Cells[0].Paragraphs[0].Runs.Add(fieldRun); // row 1: the field
        doc.Blocks.Add(table); // 0
        doc.Footnotes[1] = new Footnote(1, "note text");

        ComplexFieldEngine.Recompute(doc, 0, fieldRun).Should().Be("1 above");
    }

    // Round-174 remaining gap #2: REF's own above/below path had NO run-index comparison at all (unlike
    // NOTEREF, which at least compared within a single paragraph after the r174-partial fix), so it was
    // wrong for every same-block case regardless of position. Same-paragraph case: field before target.
    [Fact]
    public void Ref_ComplexForm_WithAboveBelowSwitch_FieldBeforeTargetInSameParagraph_ResolvesBelow()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.ComplexFieldRun(" REF _RefTarget \\p ", "WRONG-CACHED-VALUE")); // 0: field
        paragraph.Runs.Add(new Run("see target "));                                            // 1: filler
        paragraph.Runs.Add(new Run("Target"));                                                 // 2: the target
        paragraph.BookmarkNames.Add("_RefTarget");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.Start, 2, "_RefTarget"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.End, 3));
        doc.Blocks.Add(paragraph); // 0

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("below");
    }

    // Sibling, opposite arrangement: field after target in the same paragraph.
    [Fact]
    public void Ref_ComplexForm_WithAboveBelowSwitch_FieldAfterTargetInSameParagraph_ResolvesAbove()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Target"));                                                 // 0: the target
        paragraph.Runs.Add(new Run(" see target above "));                                     // 1: filler
        paragraph.Runs.Add(Run.ComplexFieldRun(" REF _RefTarget \\p ", "WRONG-CACHED-VALUE")); // 2: field
        paragraph.BookmarkNames.Add("_RefTarget");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.Start, 0, "_RefTarget"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(paragraph); // 0

        ComplexFieldEngine.Recompute(doc, 0, 2).Should().Be("above");
    }

    [Theory]
    [InlineData(true, "below")]
    [InlineData(false, "above")]
    public void Ref_AboveBelowInNestedTable_UsesTheOwningParagraph(bool fieldFirst, string expected)
    {
        var doc = new TextDocument();
        var outer = Table.Create(1, 1);
        var inner = Table.Create(1, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(inner);
        var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
        var field = Run.ComplexFieldRun(" REF _NestedTarget \\p ", "stale");
        var text = new Run("Target");
        if (fieldFirst)
        {
            paragraph.Runs.Add(field);
            paragraph.Runs.Add(text);
        }
        else
        {
            paragraph.Runs.Add(text);
            paragraph.Runs.Add(field);
        }
        var start = fieldFirst ? 1 : 0;
        paragraph.BookmarkNames.Add("_NestedTarget");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.Start, start, "_NestedTarget"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.End, start + 1));
        doc.Blocks.Add(outer);

        ComplexFieldEngine.Recompute(doc, 0, field).Should().Be(expected);
    }

    // REF's equivalent of the table gap: field and bookmarked target in two DIFFERENT cells of one table.
    [Fact]
    public void Ref_ComplexForm_WithAboveBelowSwitch_FieldBeforeTargetInDifferentCellsOfSameTable_ResolvesBelow()
    {
        var doc = new TextDocument();
        var table = Table.Create(2, 1);
        var fieldRun = Run.ComplexFieldRun(" REF _RefTarget \\p ", "WRONG-CACHED-VALUE");
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(fieldRun); // row 0: the field

        var targetParagraph = table.Rows[1].Cells[0].Paragraphs[0]; // row 1: the target
        targetParagraph.Runs.Add(new Run("Target"));
        targetParagraph.BookmarkNames.Add("_RefTarget");
        targetParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.Start, 0, "_RefTarget"));
        targetParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(table); // 0

        ComplexFieldEngine.Recompute(doc, 0, fieldRun).Should().Be("below");
    }

    // Sibling, opposite arrangement: the target's cell comes before the field's cell.
    [Fact]
    public void Ref_ComplexForm_WithAboveBelowSwitch_FieldAfterTargetInDifferentCellsOfSameTable_ResolvesAbove()
    {
        var doc = new TextDocument();
        var table = Table.Create(2, 1);
        var targetParagraph = table.Rows[0].Cells[0].Paragraphs[0]; // row 0: the target
        targetParagraph.Runs.Add(new Run("Target"));
        targetParagraph.BookmarkNames.Add("_RefTarget");
        targetParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.Start, 0, "_RefTarget"));
        targetParagraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "b", BookmarkBoundaryKind.End, 1));

        var fieldRun = Run.ComplexFieldRun(" REF _RefTarget \\p ", "WRONG-CACHED-VALUE");
        table.Rows[1].Cells[0].Paragraphs[0].Runs.Add(fieldRun); // row 1: the field
        doc.Blocks.Add(table); // 0

        ComplexFieldEngine.Recompute(doc, 0, fieldRun).Should().Be("above");
    }

    // Builds a 3-row, 1-column table whose row 0 carries bookmark "rowZero" and row 2 carries bookmark
    // "rowTwo", with an authored page-break-before on the row at pageBreakBeforeRowIndex (-1 for none).
    private static Table ThreeRowBookmarkedTable(int pageBreakBeforeRowIndex)
    {
        var table = new Table();
        for (var rowIndex = 0; rowIndex < 3; rowIndex++)
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Cell " + rowIndex));
            if (rowIndex == 0)
                paragraph.BookmarkNames.Add("rowZero");
            else if (rowIndex == 2)
                paragraph.BookmarkNames.Add("rowTwo");
            if (rowIndex == pageBreakBeforeRowIndex)
                paragraph.Formatting = ParagraphFormatting.Default with { PageBreakBefore = true };

            var cell = new TableCell();
            cell.Paragraphs.Add(paragraph);
            var row = new TableRow();
            row.Cells.Add(cell);
            table.Rows.Add(row);
        }

        return table;
    }

    // The core finding: Bookmarks.List reports every row of the same table under one BlockIndex (the
    // table's), so a plain block-indexed pageOf cannot tell rows apart on its own -- it answers "3" for
    // both row 0 and row 2 here. Row 2 carries an authored page break, so ResolvePageRef must layer a
    // same-file row-offset on top of that block answer, giving row 2 its own, later page instead of
    // collapsing onto row 0's.
    [Fact]
    public void PageRef_BookmarkOnTableRowPastAuthoredPageBreak_ResolvesItsOwnPage()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(ThreeRowBookmarkedTable(pageBreakBeforeRowIndex: 2));      // 0: table
        AddField(doc, " PAGEREF rowZero \\h ", cached: "1");                      // 1: targets row 0
        AddField(doc, " PAGEREF rowTwo \\h ", cached: "1");                       // 2: targets row 2

        // A single host resolver keyed to the table's own top-level block index -- the only kind of
        // resolver the model has ever been given -- returns the same page, 3, for either bookmark.
        int? PageOf(int blockIndex) => blockIndex == 0 ? 3 : null;

        ComplexFieldEngine.Recompute(doc, 1, 0, pageOf: PageOf).Should().Be("3");
        ComplexFieldEngine.Recompute(doc, 2, 0, pageOf: PageOf).Should().Be("4");
    }

    // Sibling no-regression case: without any authored page break inside the table, every row's bookmark
    // must still resolve to the block's own page exactly as before -- the row-offset correction must be a
    // no-op when there is nothing to correct for.
    [Fact]
    public void PageRef_TableRowBookmarks_WithNoAuthoredPageBreak_AllResolveToTheBlocksOwnPage()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(ThreeRowBookmarkedTable(pageBreakBeforeRowIndex: -1));     // 0: table
        AddField(doc, " PAGEREF rowZero \\h ", cached: "1");                      // 1: targets row 0
        AddField(doc, " PAGEREF rowTwo \\h ", cached: "1");                       // 2: targets row 2

        int? PageOf(int blockIndex) => blockIndex == 0 ? 3 : null;

        ComplexFieldEngine.Recompute(doc, 1, 0, pageOf: PageOf).Should().Be("3");
        ComplexFieldEngine.Recompute(doc, 2, 0, pageOf: PageOf).Should().Be("3");
    }

    [Fact]
    public void StyleRef_NumericLevel_ResolvesNearestPrecedingHeading1()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(new Paragraph("Chapter Two   ") { StyleId = "Heading1" });
        AddField(doc, " STYLEREF 1 ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("Chapter Two");
    }

    [Fact]
    public void StyleRef_AfterHeadingTextChanges_RecomputesToNewText()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var heading = new Paragraph("Original heading") { StyleId = "Heading1" };
        doc.Blocks.Add(heading);
        AddField(doc, " STYLEREF 1 ", cached: "Original heading");

        heading.Runs.Clear();
        heading.Runs.Add(new Run("Renamed heading"));

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Renamed heading");
    }

    [Fact]
    public void StyleRef_NoPrecedingMatch_ResolvesFirstFollowingHeading()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        AddField(doc, " STYLEREF 1 ", cached: "stale");
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(new Paragraph("Next chapter   ") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Later chapter") { StyleId = "Heading1" });

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("Next chapter");
    }

    [Fact]
    public void StyleRef_PrecedingMatch_RemainsAuthoritativeOverFollowingHeading()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Previous chapter") { StyleId = "Heading1" });
        AddField(doc, " STYLEREF 1 ", cached: "stale");
        doc.Blocks.Add(new Paragraph("Next chapter") { StyleId = "Heading1" });

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Previous chapter");
    }

    [Theory]
    [InlineData(" STYLEREF Heading1 ")]
    [InlineData(" STYLEREF \"Heading 1\" ")]
    public void StyleRef_StyleIdOrQuotedStyleName_ResolvesHeading(string instruction)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Named heading") { StyleId = "Heading1" });
        AddField(doc, instruction, cached: "stale");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Named heading");
    }

    [Fact]
    public void StyleRef_NoMatchingHeading_KeepsCachedText()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Body"));
        AddField(doc, " STYLEREF 1 ", cached: "last value");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("last value");
    }

    [Fact]
    public void StyleRef_NoArgument_KeepsCachedText()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        AddField(doc, " STYLEREF ", cached: "last value");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("last value");
    }

    [Fact]
    public void StyleRef_EmptyMatchingHeading_KeepsCachedText()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Earlier heading") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph { StyleId = "Heading1" });
        AddField(doc, " STYLEREF 1 ", cached: "last value");

        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("last value");
    }

    // Word's Insert Caption > Numbering > "Include chapter number" writes exactly this instruction
    // (" STYLEREF 1 \n }-{ SEQ Figure ... "), expecting the chapter's outline NUMBER ("2"), not its text.
    [Fact]
    public void StyleRef_NSwitch_ResolvesHeadingOutlineNumberInsteadOfText()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One Introduction") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(new Paragraph("Chapter Two Setup") { StyleId = "Heading1" });
        AddField(doc, " STYLEREF 1 \\n ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("2");
    }

    // The current-level switch differs from the full-context switch on a nested heading.
    [Theory]
    [InlineData("n", "1")]
    [InlineData("w", "1.1")]
    public void StyleRef_NumberSwitch_ResolvesRequestedOutlineContext(string numberSwitch, string expected)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Section Alpha") { StyleId = "Heading2" });
        AddField(doc, $" STYLEREF 2 \\{numberSwitch} ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be(expected);
    }

    [Theory]
    [InlineData("n", "III")]
    [InlineData("w", "4.III")]
    public void StyleRef_NumberSwitch_UsesAuthoredListFormatsAndRestarts(string numberSwitch, string expected)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.MultiLevelList.SetNumberFormat(1, ListNumberFormat.UpperRoman);
        doc.MultiLevelList.SetLevelText(1, "%2.");
        doc.Blocks.Add(new Paragraph("Chapter")
        {
            StyleId = "Heading1",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = 0, ListStartOverride = 4 }
        });
        doc.Blocks.Add(new Paragraph("Section")
        {
            StyleId = "Heading2",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = 1, ListStartOverride = 3 }
        });
        AddField(doc, $" STYLEREF 2 \\{numberSwitch} ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be(expected);
    }

    [Fact]
    public void StyleRef_RSwitch_UsesRelativeHeadingContext()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("First section") { StyleId = "Heading2" });
        var field = Run.ComplexFieldRun(@" STYLEREF 2 \r ", "cached");
        var second = new Paragraph { StyleId = "Heading2" };
        second.Runs.Add(field);
        doc.Blocks.Add(second);

        ComplexFieldEngine.Recompute(doc, 2, field).Should().Be("1");
    }

    // Sibling: without the \n switch, STYLEREF must still resolve the matched paragraph's TEXT (the
    // pre-existing, unaffected behavior) rather than accidentally switching to a number.
    [Fact]
    public void StyleRef_WithoutNSwitch_StillResolvesHeadingTextNotNumber()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One Introduction") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(new Paragraph("Chapter Two Setup") { StyleId = "Heading1" });
        AddField(doc, " STYLEREF 1 ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("Chapter Two Setup");
    }

    // Sibling: \n on a matched paragraph that carries no outline number (a non-heading style) must fall
    // back to the paragraph's text rather than silently producing an empty result.
    [Fact]
    public void StyleRef_NSwitch_FallsBackToTextWhenParagraphHasNoOutlineNumber()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Pulled quote") { StyleId = "Quote" });
        AddField(doc, " STYLEREF Quote \\n ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("Pulled quote");
    }

    [Fact]
    public void Seq_NumbersRunningCountPerName()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?"); // 0 → 1
        AddField(doc, " SEQ Table ", cached: "?");  // 1 → 1 (independent name)
        AddField(doc, " SEQ Figure ", cached: "?"); // 2 → 2
        AddField(doc, " SEQ Figure ", cached: "?"); // 3 → 3

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("3");
    }

    [Fact]
    public void Seq_MissingIdentifierKeepsImportedCachedResult()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ \\h ", cached: "last result");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("last result");
    }

    [Fact]
    public void Seq_InsertingEarlierField_RenumbersLaterFields()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?"); // 0 → 1
        AddField(doc, " SEQ Figure ", cached: "?"); // 1 → 2

        // A figure is added between them: the originally-second field becomes the third.
        var inserted = new Paragraph();
        inserted.Runs.Add(Run.ComplexFieldRun(" SEQ Figure ", "?"));
        doc.Blocks.Insert(1, inserted);              // now 0,1 are figures, old "1" is at index 2

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("3");
    }

    [Fact]
    public void Seq_ResetSwitch_RestartsCounter()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?");        // 0 → 1
        AddField(doc, " SEQ Figure ", cached: "?");        // 1 → 2
        AddField(doc, " SEQ Figure \\r 1 ", cached: "?");  // 2 → reset to 1
        AddField(doc, " SEQ Figure ", cached: "?");        // 3 → 2

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("2");
    }

    [Fact]
    public void Seq_RepeatSwitch_RepeatsCurrentValueWithoutAdvancing()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?");       // 0 → 1
        AddField(doc, " SEQ Figure \\c ", cached: "?");   // 1 → 1 (repeat, no advance)
        AddField(doc, " SEQ Figure ", cached: "?");       // 2 → 2

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("2");
    }

    [Fact]
    public void Seq_NextSwitchAdvancesAndDisplaysTheNumber()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?");
        AddField(doc, " SEQ Figure \\n ", cached: "?");
        AddField(doc, " SEQ Figure ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("3");
    }

    [Fact]
    public void Seq_HiddenSwitchIsIgnoredWhenNumericPictureIsPresent()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure \\r 4 \\h ", cached: "stale");
        AddField(doc, " SEQ Table \\r 4 \\h \\* ROMAN ", cached: "stale");
        AddField(doc, " SEQ Equation \\r 4 \\h \\* Arabic ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().BeEmpty();
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("IV");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("4");
    }

    [Fact]
    public void Seq_RestartsAfterMatchingOrHigherHeadingLevel()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");
        doc.Blocks.Add(new Paragraph("Section") { StyleId = "Heading2" });
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");
        doc.Blocks.Add(new Paragraph("Chapter Two") { StyleId = "Heading1" });
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 4, 0).Should().Be("3");
        ComplexFieldEngine.Recompute(doc, 6, 0).Should().Be("1");
    }

    [Fact]
    public void Seq_RestartResolvesInheritedOutlineLevel()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Styles["ImportedChapter"] = new DocumentStyle
        {
            Id = "ImportedChapter",
            Name = "Imported Chapter",
            BasedOnStyleId = "Heading1"
        };
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");
        doc.Blocks.Add(new Paragraph("Chapter") { StyleId = "ImportedChapter" });
        AddField(doc, " SEQ Figure \\s 1 ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("1");
    }

    [Fact]
    public void Seq_CountsFieldsInsideNestedBodyTablesInSerializedStoryOrder()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?");
        var nestedRun = Run.ComplexFieldRun(" SEQ Figure ", "?");
        var tableRun = Run.ComplexFieldRun(" SEQ Figure ", "?");
        var table = new Table();
        var row = new TableRow();
        var cell = new TableCell();
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(nestedRun);
        cell.NestedTables.Add(nested);
        cell.Paragraphs.Add(new Paragraph { Runs = { tableRun } });
        row.Cells.Add(cell);
        table.Rows.Add(row);
        doc.Blocks.Add(table);
        AddField(doc, " SEQ Figure ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 1, nestedRun).Should().Be("2");
        ComplexFieldEngine.Recompute(doc, 1, tableRun).Should().Be("3");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("4");
    }

    [Fact]
    public void Formula_NestedSeqReferenceCountsRealPrecedingOccurrences()
    {
        // Word's documented technique for arithmetic on a running caption counter: a SEQ reference nested
        // inside another field's instruction, e.g. "{ ={SEQ Figure}+1 }". Two real Figure captions precede
        // it, so the nested SEQ must read 2 (not the synthetic-run fallback of 1), making the outer formula
        // 2+1 = 3.
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?"); // real 1st Figure caption -> 1
        AddField(doc, " SEQ Figure ", cached: "?"); // real 2nd Figure caption -> 2
        var run = AddField(doc, " =0+1 ", cached: "stale").Runs.Single();
        run.ComplexField = run.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(
                    new ComplexField(" SEQ Figure "),
                    "0",
                    NestedComplexFieldPlacement.Instruction,
                    Offset: 2,
                    Length: 1)
            ]
        };

        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("3");

        run.ComplexField!.NestedFields.Should().ContainSingle()
            .Which.CachedResult.Should().Be("2");
    }

    [Fact]
    public void Seq_NestedReferenceDoesNotConsumeARealSequenceSlot()
    {
        // Adjacent-case guard for the fix above: a SEQ field nested inside another field's instruction must
        // not itself count as an occurrence of the sequence, so a real SEQ field appearing after it still
        // reports the next real ordinal rather than being skipped or double-counted.
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure ", cached: "?"); // real 1st Figure caption -> 1
        var run = AddField(doc, " =0+1 ", cached: "stale").Runs.Single();
        run.ComplexField = run.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(
                    new ComplexField(" SEQ Figure "),
                    "0",
                    NestedComplexFieldPlacement.Instruction,
                    Offset: 2,
                    Length: 1)
            ]
        };
        AddField(doc, " SEQ Figure ", cached: "?"); // real 2nd Figure caption

        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("2");   // nested SEQ = 1, +1 = 2
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("2");   // still the 2nd real occurrence
    }

    [Theory]
    [InlineData("ROMAN", 14, "XIV")]
    [InlineData("roman", 14, "xiv")]
    [InlineData("ALPHABETIC", 27, "AA")]
    [InlineData("alphabetic", 27, "aa")]
    [InlineData("ARABIC", 27, "27")]
    public void Seq_ResultPictureMatchesWord(string picture, int reset, string expected)
    {
        var doc = new TextDocument();
        AddField(doc, $" SEQ Figure \\r {reset} \\* {picture} ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be(expected);
    }

    [Fact]
    public void Seq_ResultPictureFormatsRunningAndRepeatedValues()
    {
        var doc = new TextDocument();
        AddField(doc, " SEQ Figure \\* roman ", cached: "?");
        AddField(doc, " SEQ Figure \\* alphabetic ", cached: "?");
        AddField(doc, " SEQ Figure \\c \\* ALPHABETIC ", cached: "?");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("i");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("b");
        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("B");
    }

    [Theory]
    [InlineData(" SEQ Figure \\r 14 \\* MERGEFORMAT \\* ROMAN ")]
    [InlineData(" SEQ Figure \\r 14 \\* ROMAN \\* MERGEFORMAT ")]
    public void Seq_RecognizesNumericPictureAcrossMultipleFormatSwitches(string instruction)
    {
        var doc = new TextDocument();
        AddField(doc, instruction, cached: "?");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("XIV");
    }

    [Fact]
    public void Recompute_NonReferenceField_ReturnsCachedTextUnchanged()
    {
        var doc = new TextDocument();
        AddField(doc, " MERGEFIELD FirstName ", cached: "John");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("John");
    }

    [Fact]
    public void Citation_ResolvesTaggedSourceUsingCurrentStyle()
    {
        var doc = new TextDocument { BibliographyStyle = CitationStyle.Apa };
        doc.Sources.Add(new Source { Tag = "Doe2024", Author = "Jane Q. Doe", Title = "A Work", Year = "2024" });
        AddField(doc, " CITATION Doe2024 ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("(Doe, 2024)");
    }

    [Fact]
    public void Citation_ResolvesQuotedTaggedSourceWithEscapedQuotes()
    {
        var doc = new TextDocument { BibliographyStyle = CitationStyle.Apa };
        doc.Sources.Add(new Source
        {
            Tag = "Doe \"AI\" 2024",
            Author = "Jane Q. Doe",
            Title = "Quoted Tags",
            Year = "2024"
        });
        AddField(doc, " CITATION \"Doe \\\"AI\\\" 2024\" ", cached: "stale");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("(Doe, 2024)");
    }

    [Fact]
    public void Citation_NumericStyleRenumbersAfterSourceOrderChanges()
    {
        var ada = new Source { Tag = "Ada1843", Author = "Ada Lovelace", Title = "Notes", Year = "1843" };
        var turing = new Source { Tag = "Tur1936", Author = "Alan Turing", Title = "Computable Numbers", Year = "1936" };
        var doc = new TextDocument { BibliographyStyle = CitationStyle.Ieee };
        doc.Sources.Add(ada);
        doc.Sources.Add(turing);
        AddField(doc, " CITATION Tur1936 ", cached: "[2]");

        doc.Sources.Clear();
        doc.Sources.Add(turing);
        doc.Sources.Add(ada);

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("[1]");
    }

    [Fact]
    public void Citation_MissingSourceKeepsCachedText()
    {
        var doc = new TextDocument { BibliographyStyle = CitationStyle.Vancouver };
        AddField(doc, " CITATION Ghost1900 ", cached: "[4]");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("[4]");
    }
}

// Small fluent helper so the CanRecompute assertions read top-to-bottom without temporaries.
internal static class LetExtensions
{
    public static TResult Let<T, TResult>(this T value, Func<T, TResult> f) => f(value);
}
