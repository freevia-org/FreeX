using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class EndnoteRegionStyleTests
{
    [Fact]
    public void EndnotesUseTheirOwnParagraphAndCharacterStyles()
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Calibri", FontSizePt = 11 };
        document.Styles["EndnoteText"] = new DocumentStyle
        {
            Id = "EndnoteText",
            Name = "endnote text",
            Run = new RunFormatting { FontFamily = "Times New Roman", FontSizePt = 12 },
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceAfterIsSet = true,
                SpaceAfterPt = 3,
                LineRule = LineSpacingRule.Exact,
                LineHeightPt = 10,
                LineSpacingIsSet = true,
                IndentLeftPt = 15,
                FirstLineIndentPt = -15,
                Alignment = TextAlignment.Justify
            }
        };
        document.Styles["Large"] = new DocumentStyle
        {
            Id = "Large", Name = "Large", Run = new RunFormatting { FontSizePt = 18 }
        };
        var first = new Endnote(1);
        first.Content.Add(new Paragraph("First note") { StyleId = "EndnoteText" });
        var second = new Endnote(2);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Second note") { StyleId = "Large" });
        second.Content.Add(paragraph);
        document.Endnotes[1] = first;
        document.Endnotes[2] = second;

        var plan = DocumentNoteRegionPlanner.BuildEndnoteRegion(document, [1, 2], 3, 600, true);

        plan.Heading.Should().Be("Endnotes");
        plan.TextFontSizePt.Should().Be(12);
        plan.TextFontFamily.Should().Be("Times New Roman");
        plan.ExactLineHeightDip.Should().BeApproximately(10 * 96.0 / 72, 0.01);
        plan.HangingDip.Should().BeApproximately(15 * 96.0 / 72, 0.01);
        plan.Justified.Should().BeTrue();
        plan.Rows[0].EstimatedHeightDip.Should().BeApproximately(10 * 96.0 / 72, 0.01);
        plan.Rows[1].Layout.FontSizePt.Should().Be(18);
        plan.Rows[1].Layout.ExactLineHeightDip.Should().Be(0);
    }

    [Fact]
    public void UnstyledEndnotesRetainDefaultMetrics()
    {
        var document = TextDocument.CreateEmpty();
        document.Endnotes[1] = new Endnote(1, "Plain");

        var plan = DocumentNoteRegionPlanner.BuildEndnoteRegion(document, [1], 1, 600, false);

        plan.TextFontSizePt.Should().Be(DocumentNoteRegionPlanner.NoteTextFontSizePt);
        plan.TextFontFamily.Should().BeNull();
        plan.SeparatorHeightDip.Should().Be(DocumentNoteRegionPlanner.DefaultSeparatorHeightDip);
    }
}
