using System.Xml.Linq;

namespace FreeW.Core.Model.Tests;

public class QuickPartRichContentTests
{
    [Theory]
    [InlineData("line")]
    [InlineData("paragraph")]
    public void CaptureRefusesInvalidHistoricalSpacingTuplesEvenWhenCurrentRawValuesAreValid(string role)
    {
        var source = Source();
        var badOriginal = ParagraphFormatting.Default with { LineSpacing = double.NaN, SpaceAfterPt = double.NaN };
        var p = new Paragraph("TAIL") { Formatting = ParagraphFormatting.Default with
        {
            InheritedLineSpacing = role == "line" ? InheritedLineSpacingSource.Capture(badOriginal) : default,
            InheritedParagraphSpacing = role == "paragraph" ? InheritedParagraphSpacingSource.Capture(badOriginal, afterNumeric: true) : default
        } };
        source.Blocks.Add(p);
        double.IsFinite(p.Formatting.LineSpacing).Should().BeTrue();
        double.IsFinite(p.Formatting.SpaceAfterPt).Should().BeTrue();
        if (role == "line") double.IsNaN(p.Formatting.InheritedLineSpacing.ExportState().Multiple).Should().BeTrue();
        else double.IsNaN(p.Formatting.InheritedParagraphSpacing.ExportState().AfterPt).Should().BeTrue();

        var result = QuickPartRichCapture.Capture(source, [new(p, 0, 4, false)]);

        result.Status.Should().Be(QuickPartRichCaptureStatus.Unsupported);
        result.Content.Should().BeNull();
        result.Issues.Should().Contain(i => i.Kind == QuickPartRichIssueKind.InvalidData && i.Code == "ParagraphData");
        p.PlainText.Should().Be("TAIL");
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("dtd")]
    [InlineData("id")]
    [InlineData("embed")]
    [InlineData("link")]
    [InlineData("strict")]
    public void CaptureRefusesUnsafeEffectXmlAndUnownedEffectRelationships(string role)
    {
        var effect = role switch
        {
            "malformed" => "<glow>",
            "dtd" => "<!DOCTYPE glow [<!ENTITY value 'text'>]><glow>&value;</glow>",
            "strict" => "<glow xmlns:r=\"http://purl.oclc.org/ooxml/officeDocument/relationships\" r:id=\"rId1\"/>",
            _ => "<glow xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:" + role + "=\"rId1\"/>"
        };
        var source = Source(); var p = new Paragraph("TAIL");
        p.Runs[0].Formatting = new() { TextEffects = new() { Glow = effect } }; source.Blocks.Add(p);

        var result = QuickPartRichCapture.Capture(source, [new(p, 0, 4, false)]);

        result.Status.Should().Be(QuickPartRichCaptureStatus.Unsupported); result.Content.Should().BeNull();
        var xmlFailure = role is "malformed" or "dtd";
        result.Issues.Should().Contain(i => i.Kind == (xmlFailure ? QuickPartRichIssueKind.InvalidData : QuickPartRichIssueKind.MissingResource)
            && i.Code == (xmlFailure ? "TextEffectXml" : "TextEffectRelationship"));
        p.Runs[0].Formatting.TextEffects!.Glow.Should().Be(effect);
    }

    [Fact]
    public void InlineGlowWithoutRelationshipsRemainsRichAndIndependent()
    {
        const string glow = "<w14:glow xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" w14:rad=\"63500\"><w14:srgbClr w14:val=\"123456\"/></w14:glow>";
        var source = Source(); var p = new Paragraph("TAIL");
        p.Runs[0].Formatting = new() { TextEffects = new() { Glow = glow } }; source.Blocks.Add(p);
        var content = Capture(source, p, false);
        p.Runs[0].Formatting = RunFormatting.Default;
        ((Paragraph)content.Materialize().Document.Blocks[0]).Runs[0].Formatting.TextEffects!.Glow.Should().Be(glow);
        content.ExportData().Paragraphs[0].Runs[0].Formatting.TextEffects!.Glow.Should().Be(glow);
    }

    [Fact]
    public void SourceAnnotationStateCodecsRoundTripOriginalTuplesIncludingEmptyCaptures()
    {
        var original = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 23.5,
            LineSpacing = 1.23, SpaceBeforePt = 4.5, SpaceAfterPt = 9, BeforeAutoSpacing = true };
        var current = original with { LineHeightPt = 31, SpaceBeforePt = 2, SpaceAfterPt = 3, BeforeAutoSpacing = false };
        var line = InheritedLineSpacingSource.Capture(original);
        var spacing = InheritedParagraphSpacingSource.Capture(original, beforeNumeric: true, afterNumeric: true, beforeAutomatic: true);
        var lineState = System.Text.Json.JsonSerializer.Deserialize<InheritedLineSpacingState>(System.Text.Json.JsonSerializer.Serialize(line.ExportState()));
        var spacingState = System.Text.Json.JsonSerializer.Deserialize<InheritedParagraphSpacingState>(System.Text.Json.JsonSerializer.Serialize(spacing.ExportState()));
        lineState.Should().Be(new InheritedLineSpacingState(LineSpacingRule.Exact, 1.23, 23.5));
        spacingState.Should().Be(new InheritedParagraphSpacingState(4.5, 9, true, false, true, true, true, false));
        var restoredLine = InheritedLineSpacingSource.RestoreState(lineState);
        var restoredSpacing = InheritedParagraphSpacingSource.RestoreState(spacingState);
        restoredLine.HasValue.Should().BeTrue(); restoredLine.Matches(original).Should().BeTrue(); restoredLine.Matches(current).Should().BeFalse();
        restoredSpacing.HasValue.Should().BeTrue(); restoredSpacing.MatchesBefore(original).Should().BeTrue(); restoredSpacing.MatchesAfter(original).Should().BeTrue();
        restoredSpacing.MatchesBefore(current).Should().BeFalse(); restoredSpacing.MatchesAfter(current).Should().BeFalse();
        restoredSpacing.BeforeNumericWasAuthored.Should().BeTrue(); restoredSpacing.AfterNumericWasAuthored.Should().BeTrue();
        restoredSpacing.BeforeAutomaticWasAuthored.Should().BeTrue(); restoredSpacing.AfterAutomaticWasAuthored.Should().BeFalse();
        var emptyLine = default(InheritedLineSpacingSource).ExportState();
        var emptySpacing = default(InheritedParagraphSpacingSource).ExportState();
        InheritedLineSpacingSource.RestoreState(emptyLine).HasValue.Should().BeFalse();
        InheritedParagraphSpacingSource.RestoreState(emptySpacing).HasValue.Should().BeFalse();
        InheritedLineSpacingSource.RestoreState(emptyLine).ExportState().Should().Be(emptyLine);
        InheritedParagraphSpacingSource.RestoreState(emptySpacing).ExportState().Should().Be(emptySpacing);
        Action invalid = () => InheritedLineSpacingSource.RestoreState(new(LineSpacingRule.Exact, double.NaN, 1));
        invalid.Should().Throw<ArgumentException>();
        Action invalidSpacing = () => InheritedParagraphSpacingSource.RestoreState(new(1, double.PositiveInfinity, false, false, false, false, false, false));
        invalidSpacing.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CaptureRetainsVariableParagraphRunsAndFullRawFormattingWithoutChangingSource()
    {
        var source = Source();
        var first = new Paragraph { StyleId = "BodyStyle", Formatting = ParagraphFormatting.Default with
        { Alignment = TextAlignment.Center, AlignmentIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
            TabStops = new List<TabStop> { new(32, TabStopAlignment.Decimal, TabLeader.Dots) } },
            MarkFormatting = new() { FontSizePt = 24 } };
        first.Runs.AddRange([new("DROP"), new("ab", Detailed()) { StyleId = "CaseStyle" }, new("CD", new() { Bold = true })]);
        var second = new Paragraph(); second.Runs.AddRange([new("e"), new("f", new() { Italic = true }), new("g")]);
        var third = new Paragraph("hTAIL"); source.Blocks.AddRange([first, second, third]);
        var owners = first.Runs.ToArray();

        var result = QuickPartRichCapture.Capture(source, [new(first, 4, 8, true), new(second, 0, 3, true), new(third, 0, 1, false)]);

        result.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var materialized = result.Content!.Materialize();
        var paragraphs = materialized.Document.Blocks.Cast<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal("abCD", "efg", "h");
        paragraphs.Select(p => p.Runs.Count).Should().Equal(2, 3, 1);
        paragraphs[0].Runs[0].Formatting.Should().Be(Detailed());
        paragraphs[0].Runs[0].StyleId.Should().Be("CaseStyle");
        paragraphs[0].StyleId.Should().Be("BodyStyle");
        paragraphs[0].Formatting.Alignment.Should().Be(TextAlignment.Center);
        paragraphs[0].Formatting.AlignmentIsSet.Should().BeTrue();
        paragraphs[0].Formatting.SpaceAfterIsSet.Should().BeTrue();
        paragraphs[0].Formatting.TabStops.Should().Equal(new TabStop(32, TabStopAlignment.Decimal, TabLeader.Dots));
        materialized.SelectedMarks[0]!.Formatting!.FontSizePt.Should().Be(24);
        materialized.SelectedMarks[1].Should().NotBeNull();
        materialized.SelectedMarks[1]!.Formatting.Should().BeNull();
        materialized.SelectedMarks[2].Should().BeNull();
        first.PlainText.Should().Be("DROPabCD"); third.PlainText.Should().Be("hTAIL");
        first.Runs.Should().Equal(owners); first.Runs[1].Formatting.Should().Be(Detailed());
    }

    [Fact]
    public void ExcludedMarkStillRetainsParagraphResolutionContextWithoutGrantingMarkAuthority()
    {
        var source = Source(); var p = new Paragraph("TAIL") { StyleId = "BodyStyle", MarkFormatting = new() { FontSizePt = 42 } };
        source.Blocks.Add(p);
        var value = Capture(source, p, false).Materialize();
        value.Document.Blocks.Cast<Paragraph>().Single().StyleId.Should().Be("BodyStyle");
        value.Document.Styles["BodyStyle"].Run.FontSizePt.Should().Be(17);
        value.SelectedMarks.Single().Should().BeNull();
        value.Document.Blocks.Cast<Paragraph>().Single().MarkFormatting.Should().BeNull();
    }

    [Fact]
    public void SelectedRunlessMarkPreservesAuthoredFormattingAbsence()
    {
        var source = Source(); var p = new Paragraph(); source.Blocks.Add(p);
        var value = Capture(source, p, true).Materialize();
        value.Document.Blocks.Cast<Paragraph>().Single().Runs.Should().BeEmpty();
        value.SelectedMarks.Single().Should().NotBeNull();
        value.SelectedMarks.Single()!.Formatting.Should().BeNull();
    }

    [Fact]
    public void ParagraphSourceAnnotationsRetainTheirOriginalTupleEvenAfterAnUnflaggedEdit()
    {
        var source = Source(); var original = ParagraphFormatting.Default with { LineSpacing = 1.23, SpaceAfterPt = 9 };
        var p = new Paragraph("TAIL") { Formatting = original with
        { InheritedLineSpacing = InheritedLineSpacingSource.Capture(original),
            InheritedParagraphSpacing = InheritedParagraphSpacingSource.Capture(original, afterNumeric: true),
            LineSpacing = 1.47, SpaceAfterPt = 3 } };
        source.Blocks.Add(p);
        var copy = ((Paragraph)Capture(source, p, false).Materialize().Document.Blocks[0]).Formatting;
        copy.InheritedLineSpacing.HasValue.Should().BeTrue();
        copy.InheritedLineSpacing.Matches(copy).Should().BeFalse();
        copy.InheritedLineSpacing.Matches(original).Should().BeTrue();
        copy.InheritedParagraphSpacing.AfterNumericWasAuthored.Should().BeTrue();
        copy.InheritedParagraphSpacing.MatchesAfter(copy).Should().BeFalse();
        copy.InheritedParagraphSpacing.MatchesAfter(original).Should().BeTrue();
    }

    [Fact]
    public void SourceExportsAndMaterializationsCannotMutateSavedFormattingStylesFontsOrTabs()
    {
        var source = Source(); var tabs = new List<TabStop> { new(19) }; var bytes = new byte[] { 1, 2, 3 };
        // These are transport bytes, not a parsed-font or physical-font assertion.
        source.EmbeddedFonts.Add(new("FixtureFont", bytes, [4], [5], [6]));
        var p = new Paragraph { Formatting = ParagraphFormatting.Default with { TabStops = tabs } };
        p.Runs.Add(new("TAIL", new() { FontFamily = "FixtureFont" }) { StyleId = "CaseStyle" }); source.Blocks.Add(p);
        var content = Capture(source, p, false);
        var exported = content.ExportData(); var one = content.Materialize();
        bytes[0] = 90; tabs.Clear(); source.Styles["CaseStyle"].Run = new() { Bold = true }; p.Runs[0].Text = "changed";
        exported.Context.Styles.Single(s => s.Id == "CaseStyle").Run = RunFormatting.Default;
        exported.Context.EmbeddedFonts.Single().Regular![0] = 80;
        one.Document.EmbeddedFonts.Single().Bold![0] = 70;
        one.Document.Styles["CaseStyle"].Run = new() { Italic = true };
        ((Paragraph)one.Document.Blocks[0]).Runs[0].Text = "other";

        var two = content.Materialize(); var saved = (Paragraph)two.Document.Blocks[0];
        saved.PlainText.Should().Be("TAIL"); saved.Formatting.TabStops.Should().Equal(new TabStop(19));
        two.Document.Styles["CaseStyle"].Run.Underline.Should().BeTrue();
        two.Document.EmbeddedFonts.Single().Regular.Should().Equal(1, 2, 3);
        two.Document.EmbeddedFonts.Single().Bold.Should().Equal(4);
        two.Document.EmbeddedFonts.Single().Italic.Should().Equal(5);
        two.Document.EmbeddedFonts.Single().BoldItalic.Should().Equal(6);
        saved.Should().NotBeSameAs(p); saved.Should().NotBeSameAs(one.Document.Blocks[0]);
    }

    [Fact]
    public void TryCreateOwnsIncomingDataAndExportsReadOnlyCollections()
    {
        var source = Source(); var p = new Paragraph("TAIL"); source.Blocks.Add(p);
        var data = Capture(source, p, false).ExportData();
        QuickPartRichContent.TryCreate(data, out var value, out var issues).Should().BeTrue(); issues.Should().BeEmpty();
        data.Context.Styles[0].Run = new() { FontSizePt = 99 };
        value!.Materialize().Document.Styles["BodyStyle"].Run.FontSizePt.Should().Be(17);
        Action mutate = () => ((IList<QuickPartParagraphData>)value.ExportData().Paragraphs).Clear();
        mutate.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void CaptureIncludesNamedStyleClosureAndThemeDefaultsButNotUnrelatedResources()
    {
        var source = Source(); source.Styles.Add("Unused", new() { Id = "Unused", Name = "Unused" });
        source.EmbeddedFonts.Add(new("UnusedFont", [99]));
        source.DefaultRun = new() { FontFamily = "SourceDefault", LanguageTag = "en-GB" };
        source.ThemeScriptFonts = new(MajorEastAsia: "SourceEA", MinorComplexScript: "SourceCS");
        source.UseWordApplicationDefaultRunFormatting = false; source.UseWordApplicationDefaultLineSpacing = false;
        source.CompatibilityMode = 14; source.CompatibilityFlags.Add("custom-compatible-flag");
        source.Preserved.ContentTypeDefaults.Add("bin", "application/octet-stream");
        source.Preserved.DocumentDefaults = new(XElement.Parse("<defaults><retained/></defaults>"), null, XElement.Parse("<paragraph/>"));
        source.Theme = source.Theme with { NativeThemeXml = "<theme xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:embed=\"rId1\"/>", NativeThemePartName = "/word/theme/theme1.xml",
            NativeResources = [new(new PreservedPart("/word/theme/media/value.bin", [11, 12], "application/octet-stream")),
                new(new PreservedPart("/word/theme/_rels/theme1.xml.rels", System.Text.Encoding.UTF8.GetBytes(
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/value.bin\"/></Relationships>")))] };
        var p = new Paragraph(); p.Runs.Add(new("TAIL") { StyleId = "CaseStyle" }); source.Blocks.Add(p);
        var content = Capture(source, p, false);
        source.Preserved.DocumentDefaults.Original!.RemoveNodes(); source.Styles.Clear();

        var doc = content.Materialize().Document;
        doc.Styles.Keys.Should().BeEquivalentTo(new[] { "BodyStyle", "CaseStyle", "BaseChar", "Linked" });
        doc.Styles["CaseStyle"].BasedOnStyleId.Should().Be("BaseChar"); doc.Styles["CaseStyle"].LinkedStyleId.Should().Be("Linked");
        doc.DefaultRun.FontFamily.Should().Be("SourceDefault"); doc.DefaultRun.LanguageTag.Should().Be("en-GB");
        doc.ThemeScriptFonts!.MajorEastAsia.Should().Be("SourceEA");
        doc.ThemeScriptFonts.MinorComplexScript.Should().Be("SourceCS");
        doc.Theme.NativeResources.Single(p => p.PartName.EndsWith("value.bin", StringComparison.Ordinal)).CopyPart().Bytes.Should().Equal(11, 12);
        doc.Preserved.ContentTypeDefaults["bin"].Should().Be("application/octet-stream");
        doc.Preserved.DocumentDefaults!.Original!.Element("retained").Should().NotBeNull();
        doc.UseWordApplicationDefaultRunFormatting.Should().BeFalse(); doc.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        doc.CompatibilityMode.Should().Be(14); doc.CompatibilityFlags.Should().Equal("custom-compatible-flag");
        doc.EmbeddedFonts.Should().BeEmpty();
    }

    [Theory]
    [InlineData("version")]
    [InlineData("runs")]
    [InlineData("style")]
    [InlineData("utf16")]
    [InlineData("number")]
    [InlineData("xml")]
    [InlineData("cycle")]
    [InlineData("theme")]
    public void TryCreateRefusesInvalidPayloadWithoutAnAcceptedContent(string bad)
    {
        var source = Source(); var p = new Paragraph("TAIL"); source.Blocks.Add(p); var data = Capture(source, p, false).ExportData();
        data = bad switch
        {
            "version" => data with { Version = 99 },
            "runs" => data with { Paragraphs = [data.Paragraphs[0] with { Runs = null! }] },
            "style" => data with { Paragraphs = [data.Paragraphs[0] with { StyleId = "Missing" }] },
            "utf16" => data with { Paragraphs = [data.Paragraphs[0] with { Runs = [new("\uD800", RunFormatting.Default, null)] }] },
            "number" => data with { Context = data.Context with { DefaultRun = new() { FontSizePt = double.NaN } } },
            "cycle" => data with { Context = data.Context with { Styles = [new DocumentStyle(data.Context.Styles[0]) { BasedOnStyleId = "BodyStyle" }] } },
            "theme" => data with { Context = data.Context with { Theme = data.Context.Theme with
                { NativeThemeXml = "<theme xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" r:embed=\"missing\"/>" } } },
            _ => data with { Context = data.Context with { DocumentDefaults = new("<broken", null, null) } }
        };
        QuickPartRichContent.TryCreate(data, out var value, out var issues).Should().BeFalse();
        value.Should().BeNull(); issues.Should().NotBeEmpty(); p.PlainText.Should().Be("TAIL");
    }

    [Fact]
    public void SelectedStructuralAndRevisionRolesRefuseRatherThanFlattenTheirText()
    {
        var source = Source(); var p = new Paragraph(); var run = new Run("cached") { ComplexField = new("DATE \\@ yyyy") };
        p.Runs.Add(run); source.Blocks.Add(p);
        var structure = QuickPartRichCapture.Capture(source, [new(p, 0, 6, false)]);
        structure.Status.Should().Be(QuickPartRichCaptureStatus.Unsupported);
        structure.Content.Should().BeNull(); structure.Issues.Should().Contain(i => i.Kind == QuickPartRichIssueKind.UnsupportedStructure);
        run.FieldKind = RunFieldKind.None; run.ComplexField = null;
        run.FormatRevision = new(RunFormatting.Default, "Writer", "2026-01-01T00:00:00Z");
        var revision = QuickPartRichCapture.Capture(source, [new(p, 0, 6, false)]);
        revision.Content.Should().BeNull(); revision.Issues.Should().Contain(i => i.Kind == QuickPartRichIssueKind.UnsupportedRevision);
    }

    [Fact]
    public void UnselectedAtomicSiblingDoesNotPreventLiteralCapture()
    {
        var source = Source(); var p = new Paragraph(); p.Runs.AddRange([new("TAIL"), new("cached") { FieldKind = RunFieldKind.PageNumber }]); source.Blocks.Add(p);
        var value = QuickPartRichCapture.Capture(source, [new(p, 0, 4, false)]);
        value.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        ((Paragraph)value.Content!.Materialize().Document.Blocks[0]).PlainText.Should().Be("TAIL");
        p.Runs[1].FieldKind.Should().Be(RunFieldKind.PageNumber);
    }

    [Fact]
    public void CaptureRejectsForeignOwnersSurrogateHalvesAndInventedMarkSelection()
    {
        var source = Source(); var p = new Paragraph("A\U00010428B"); source.Blocks.Add(p);
        QuickPartRichCapture.Capture(source, [new(new Paragraph(p.PlainText), 0, 4, false)]).Status.Should().Be(QuickPartRichCaptureStatus.InvalidSelection);
        QuickPartRichCapture.Capture(source, [new(p, 0, 2, false)]).Status.Should().Be(QuickPartRichCaptureStatus.InvalidSelection);
        QuickPartRichCapture.Capture(source, [new(p, 0, 1, true)]).Status.Should().Be(QuickPartRichCaptureStatus.InvalidSelection);
        p.PlainText.Should().Be("A\U00010428B");
    }

    [Fact]
    public void RichEntryNeverSilentlyUsesLegacyPlainMaterialization()
    {
        var source = Source(); var p = new Paragraph("TAIL"); p.Runs[0].Formatting = new() { Italic = true }; source.Blocks.Add(p);
        var part = QuickPart.FromRichContent(" rich ", Capture(source, p, false));
        part.Name.Should().Be("rich"); part.ContentKind.Should().Be(QuickPartContentKind.RichFragment); part.Text.Should().Be("TAIL");
        Action implicitPlain = () => part.ToParagraphs(); implicitPlain.Should().Throw<InvalidOperationException>();
        part.ToPlainParagraphs().Single().Runs[0].Formatting.Italic.Should().BeFalse();
        part.RichContent!.Materialize().Document.Blocks.Cast<Paragraph>().Single().Runs[0].Formatting.Italic.Should().BeTrue();
        QuickPart.FromParagraphs("plain", [p]).ToParagraphs().Single().Runs[0].Formatting.Italic.Should().BeFalse();
        Action mutate = () => ((IList<string>)part.Lines)[0] = "changed"; mutate.Should().Throw<NotSupportedException>();
    }

    private static QuickPartRichContent Capture(TextDocument source, Paragraph p, bool mark)
    {
        var result = QuickPartRichCapture.Capture(source, [new(p, 0, p.PlainText.Length, mark)]);
        result.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return result.Content!;
    }
    private static TextDocument Source()
    {
        var source = new TextDocument(); source.Styles.Clear();
        source.Styles.Add("BodyStyle", new() { Id = "BodyStyle", Name = "BodyStyle", Type = StyleType.Paragraph, IsDefault = true, Run = new() { FontSizePt = 17 } });
        source.Styles.Add("CaseStyle", new() { Id = "CaseStyle", Name = "CaseStyle", Type = StyleType.Character,
            BasedOnStyleId = "BaseChar", LinkedStyleId = "Linked", Run = new() { Underline = true } });
        source.Styles.Add("BaseChar", new() { Id = "BaseChar", Name = "BaseChar", Type = StyleType.Character });
        source.Styles.Add("Linked", new() { Id = "Linked", Name = "Linked", Type = StyleType.Paragraph });
        return source;
    }
    private static RunFormatting Detailed() => new()
    {
        ExplicitlyOff = RunToggleOverrides.Italic, Bold = true, Underline = true, FontFamily = "FixtureFont",
        EastAsiaFontFamily = "EastFace", ComplexScriptFontFamily = "ComplexFace", FontSizePt = 13, ComplexScriptFontSizePt = 15,
        ThemeFonts = new(Ascii: "minorHAnsi"), ColorHex = "#123456", ThemeColor = new("accent1", "123456"),
        LanguageTag = "en-GB", EastAsiaLanguageTag = "ja-JP", BidiLanguageTag = "ar-SA", CharacterSpacingExplicitZero = true,
        PositionExplicitZero = true, Ligatures = LigatureMode.NoneExplicit, StylisticSet = 2,
        NumberForm = NumberForm.OldStyle, NumberSpacing = NumberSpacing.Tabular,
        TextEffects = new() { ContextualAlternates = "<w14:cntxtAlts xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" w14:val=\"0\"/>" }
    };
}
