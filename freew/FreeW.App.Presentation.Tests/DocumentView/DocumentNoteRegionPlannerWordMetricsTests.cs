using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

/// <summary>
/// The footnote band is laid out the way Word sets it: the "footnote text" style's own size and single
/// line (stress008: Times New Roman 10pt, after 0) under a separator line box in the Normal font, and a
/// long note continues in the next pages' bands instead of taking over its reference page.
/// </summary>
public sealed class DocumentNoteRegionPlannerWordMetricsTests
{
    private const double PxPerPoint = 96.0 / 72.0;

    private static TextDocument DocumentWithFootnoteStyle(params string[] noteTexts)
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Calibri", FontSizePt = 11 };
        document.Styles["FootnoteText"] = new DocumentStyle
        {
            Id = "FootnoteText",
            Name = "footnote text",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceAfterPt = 0,
                SpaceAfterIsSet = true,
                LineSpacing = 1,
                LineRule = LineSpacingRule.Multiple,
                LineSpacingIsSet = true,
            },
            Run = new RunFormatting { FontFamily = "Times New Roman", FontSizePt = 10 },
        };
        for (var index = 0; index < noteTexts.Length; index++)
        {
            var footnote = new Footnote(index + 1);
            footnote.Content.Add(new Paragraph(noteTexts[index]) { StyleId = "FootnoteText" });
            document.Footnotes[index + 1] = footnote;
        }
        return document;
    }

    [Fact]
    public void FootnoteRegion_UsesTheFootnoteStyleMetrics()
    {
        var document = DocumentWithFootnoteStyle("Philippe Aries, Geschichte des Todes", "Marianne Mischke, Berlin 1996");

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1, 2], 1, 600);

        plan.TextFontSizePt.Should().Be(10);
        plan.TextFontFamily.Should().Be("Times New Roman");
        plan.RowGapDip.Should().Be(0);
        var line = 10 * PxPerPoint * 1.15;
        plan.Rows.Should().AllSatisfy(row => row.EstimatedHeightDip.Should().BeApproximately(line, 0.01));
        plan.SeparatorHeightDip.Should().BeApproximately(11 * PxPerPoint * 1.22, 0.01);
        plan.EstimatedHeightDip.Should().BeApproximately(plan.SeparatorHeightDip + 2 * line, 0.0001, "the band is not rounded up to whole dips");
    }

    [Fact]
    public void FootnoteRegion_UsesCharacterStyleSizeEvenWhenItMatchesTheDocumentDefault()
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = document.DefaultRun with { FontSizePt = 11 };
        document.Styles["NoteSize"] = new DocumentStyle
        {
            Id = "NoteSize", Name = "Note size", Run = new RunFormatting { FontSizePt = 11 }
        };
        document.Styles["Derived"] = new DocumentStyle
        {
            Id = "Derived", Name = "Derived", BasedOnStyleId = "NoteSize"
        };
        var note = new Footnote(1);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Styled") { StyleId = "Derived" });
        note.Content.Add(paragraph);
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 600);

        plan.TextFontSizePt.Should().Be(11);
        plan.Rows.Single().Layout.FontSizePt.Should().Be(11);
    }

    [Fact]
    public void FootnoteRegion_WithoutAFootnoteStyle_KeepsTheHistoricalEstimate()
    {
        var document = TextDocument.CreateEmpty();
        document.Footnotes[1] = new Footnote(1, "plain note");

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 600);

        plan.TextFontSizePt.Should().Be(DocumentNoteRegionPlanner.NoteTextFontSizePt);
        plan.TextFontFamily.Should().BeNull();
        plan.SeparatorHeightDip.Should().Be(DocumentNoteRegionPlanner.DefaultSeparatorHeightDip);
    }

    [Fact]
    public void FootnoteRegion_UsesParagraphStyleWithoutAnAuthoredFontSize()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["NoteLayout"] = new DocumentStyle
        {
            Id = "NoteLayout",
            Name = "Note layout",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceAfterPt = 6,
                SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact,
                LineHeightPt = 12,
                LineSpacingIsSet = true,
                IndentLeftPt = 18,
                FirstLineIndentPt = -9,
                Alignment = TextAlignment.Justify,
            },
        };
        var note = new Footnote(1);
        note.Content.Add(new Paragraph("A short note") { StyleId = "NoteLayout" });
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 600);

        plan.TextFontSizePt.Should().Be(DocumentNoteRegionPlanner.NoteTextFontSizePt);
        plan.TextFontFamily.Should().BeNull();
        plan.ExactLineHeightDip.Should().BeApproximately(12 * PxPerPoint, 0.01);
        plan.RowGapDip.Should().BeApproximately(6 * PxPerPoint, 0.01);
        plan.TextIndentDip.Should().BeApproximately(18 * PxPerPoint, 0.01);
        plan.HangingDip.Should().BeApproximately(9 * PxPerPoint, 0.01);
        plan.Justified.Should().BeTrue();
        plan.Rows.Single().EstimatedHeightDip.Should().BeApproximately(12 * PxPerPoint, 0.01);
        plan.EstimatedHeightDip.Should().BeApproximately(plan.SeparatorHeightDip + 18 * PxPerPoint, 0.01);
    }

    [Fact]
    public void FootnoteBands_ReserveTheParagraphsRightIndent()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["IndentedNote"] = new DocumentStyle
        {
            Id = "IndentedNote", Name = "Indented note",
            Paragraph = ParagraphFormatting.Default with { IndentRightPt = 15 },
        };
        var note = new Footnote(1);
        note.Content.Add(new Paragraph("aaaa bbbb") { StyleId = "IndentedNote" });
        document.Footnotes[1] = note;

        var region = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 60,
            (_, text) => text.Length * 6);
        region.RightIndentDip.Should().BeApproximately(20, 0.01);
        region.Rows.Single().Layout.RightIndentDip.Should().BeApproximately(20, 0.01);
        region.Rows.Single().EstimatedHeightDip.Should().BeApproximately(30, 0.01);

        var continuation = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            document, [1], 1, 60, 23, 23, measureText: (_, text) => text.Length * 6);
        continuation.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text)
            .Should().Equal("aaaa", "bbbb");
    }

    [Fact]
    public void SequentialBands_ContinueALongNote_OnTheNextPage_InWordOrder()
    {
        var longNote = string.Join(" ", Enumerable.Range(1, 400).Select(i => $"w{i:000}"));
        var document = DocumentWithFootnoteStyle(longNote, "second note");

        var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(
            document,
            [([1], 120.0, 1), ([2], 400.0, 2)],
            600);

        bands.Should().HaveCount(2);
        bands[0].SeparatorKind.Should().Be(DocumentFootnoteSeparatorKind.Initial);
        bands[0].Fragments.Should().ContainSingle().Which.EndsNote.Should().BeFalse();
        bands[0].EstimatedHeightDip.Should().BeLessThanOrEqualTo(120);
        bands[1].SeparatorKind.Should().Be(DocumentFootnoteSeparatorKind.Continuation);
        bands[1].Fragments.Select(fragment => fragment.NoteId).Should().Equal(1, 2);
        bands[1].Fragments[0].Label.Should().BeNull("a continuation repeats no note number");
        var words = string.Join(" ", bands.SelectMany(band => band.Fragments).Where(f => f.NoteId == 1).Select(f => f.Text));
        words.Should().Be(longNote, "every word of the note appears once, in order");
    }

    [Fact]
    public void SequentialBands_DoNotConsumeCombiningMarksAsPageSeparators()
    {
        var document = DocumentWithFootnoteStyle("aa \u0301bbbb");
        var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(
            document, [([1], 0, 1), ([], 0, 2)], 4, (_, text) => text.Length);

        var fragments = bands.SelectMany(band => band.Fragments).ToArray();
        fragments.Select(fragment => fragment.Text).Should().Equal("aa \u0301", "bbbb");
        fragments[0].BoundarySeparator.Should().BeEmpty();
    }

    [Fact]
    public void SequentialBands_KeepNonbreakingSpacesWithTheirWords()
    {
        foreach (var space in new[] { '\u00A0', '\u2007', '\u202F' })
        {
            var document = DocumentWithFootnoteStyle($"aa bb{space}cc");
            var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(
                document,
                [([1], 0, 1), ([], 0, 2)],
                7,
                (_, text) => text.Length);

            bands[0].Fragments.Should().ContainSingle().Which.Text.Should().Be("aa");
            bands[1].Fragments.Should().ContainSingle().Which.Text.Should().Be($"bb{space}cc");
        }
    }

    [Fact]
    public void FootnoteRegion_CarriesTheNoteParagraphsExactPitchHangingIndentAndJustification()
    {
        // stress008's "Fussnote" style: exact 9pt lines, hanging 14.2pt, justified, 10pt text.
        var document = DocumentWithFootnoteStyle("A short note");
        document.Styles["FootnoteText"].Paragraph = ParagraphFormatting.Default with
            {
                SpaceAfterPt = 0,
                SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact,
                LineHeightPt = 9,
                LineSpacingIsSet = true,
                IndentLeftPt = 14.2,
                FirstLineIndentPt = -14.2,
                Alignment = TextAlignment.Justify,
            };

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 600);

        plan.ExactLineHeightDip.Should().BeApproximately(9 * PxPerPoint, 0.01);
        plan.TextIndentDip.Should().BeApproximately(14.2 * PxPerPoint, 0.01);
        plan.HangingDip.Should().BeApproximately(14.2 * PxPerPoint, 0.01);
        plan.Justified.Should().BeTrue();
        plan.Rows.Should().ContainSingle().Which.EstimatedHeightDip.Should().BeApproximately(9 * PxPerPoint, 0.01);
    }

    [Fact]
    public void FootnoteRegion_WithoutIndentOrExactPitch_ReportsAFlushNaturalLayout()
    {
        var document = DocumentWithFootnoteStyle("A short note");

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 600);

        plan.ExactLineHeightDip.Should().Be(0);
        plan.TextIndentDip.Should().Be(0);
        plan.HangingDip.Should().Be(0);
        plan.Justified.Should().BeFalse();
    }

    [Fact]
    public void FootnoteRegion_LaysEachNoteOutByItsOwnParagraphStyle_WhenNotesOfOnePageDiffer()
    {
        // stress008 mixes "footnote text" (10pt, natural single line) with a custom note style (exact 9pt lines).
        var document = DocumentWithFootnoteStyle("Natural note", "Exact note");
        document.Styles["FootnoteExact"] = new DocumentStyle
        {
            Id = "FootnoteExact",
            Name = "Fussnote",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceAfterPt = 0,
                SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact,
                LineHeightPt = 9,
                LineSpacingIsSet = true,
            },
            Run = new RunFormatting { FontFamily = "Times New Roman", FontSizePt = 10 },
        };
        document.Footnotes[2].Content[0].StyleId = "FootnoteExact";

        var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1, 2], 1, 600);

        plan.Rows[0].Layout.ExactLineHeightDip.Should().Be(0);
        plan.Rows[0].EstimatedHeightDip.Should().BeApproximately(10 * PxPerPoint * 1.15, 0.01);
        plan.Rows[1].Layout.ExactLineHeightDip.Should().BeApproximately(9 * PxPerPoint, 0.01);
        plan.Rows[1].EstimatedHeightDip.Should().BeApproximately(9 * PxPerPoint, 0.01);
        plan.EstimatedHeightDip.Should().BeApproximately(
            plan.SeparatorHeightDip + 10 * PxPerPoint * 1.15 + 9 * PxPerPoint, 0.0001);
    }
}
