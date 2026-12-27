namespace FreeW.Core.Model.Tests;

public class DropCapTests
{
    [Fact]
    public void ClearFormatting_RestoresOriginalCapEvenWhenFollowingRunDiffers()
    {
        var first = RunFormatting.Default with { Bold = true, FontSizePt = 16, FontFamily = "Arial" };
        var second = RunFormatting.Default with { Italic = true, FontSizePt = 11 };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("H", first));
        paragraph.Runs.Add(new Run("ello", second));

        DropCap.ApplyDropCap(paragraph, fontFamily: "Georgia");
        DropCap.ApplyDropCap(paragraph, sizePt: 48);
        DropCap.ClearFormatting(paragraph);

        paragraph.Runs[0].Formatting.Should().Be(first);
        paragraph.Runs[1].Formatting.Should().Be(second);
    }

    [Fact]
    public void ApplyDropCap_ChangesOnlyTheCapFont()
    {
        var original = RunFormatting.Default with { FontFamily = "Arial", Italic = true };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Hello", original));

        DropCap.ApplyDropCap(paragraph, fontFamily: " Georgia ");

        paragraph.Runs[0].Formatting.FontFamily.Should().Be("Georgia");
        paragraph.Runs[0].Formatting.Italic.Should().BeTrue();
        paragraph.Runs[1].Formatting.Should().Be(original);
        DropCap.ApplyDropCap(paragraph);
        paragraph.Runs[0].Formatting.FontFamily.Should().Be("Georgia");
    }

    [Fact]
    public void ApplyDropCap_SplitsFirstCharacterIntoEnlargedBoldRun_RestUnchanged()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph("Hello world");
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph);

        paragraph.Runs.Should().HaveCount(2);

        var cap = paragraph.Runs[0];
        cap.Text.Should().Be("H");
        cap.Formatting.Bold.Should().BeTrue();
        cap.Formatting.FontSizePt.Should().Be(DropCap.DefaultSizePt);
        paragraph.DropCap.Should().Be(new DropCapLayoutIntent(
            DropCapPosition.Dropped,
            DropCap.DefaultLineSpan,
            DropCap.DefaultSizePt,
            DropCap.DefaultDistanceFromTextPt) { OriginalFormatting = RunFormatting.Default });

        var rest = paragraph.Runs[1];
        rest.Text.Should().Be("ello world");
        // The remainder keeps the original (default) formatting — neither bold nor enlarged.
        rest.Formatting.Should().Be(RunFormatting.Default);

        // The paragraph's text is preserved end to end.
        paragraph.PlainText.Should().Be("Hello world");
    }

    [Fact]
    public void ApplyDropCap_PreservesRemainderRunFormatting()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var original = new RunFormatting { Italic = true, FontFamily = "Georgia", FontSizePt = 11 };
        paragraph.Runs.Add(new Run("Once", original));
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph, sizePt: 48);

        paragraph.Runs[0].Text.Should().Be("O");
        paragraph.Runs[0].Formatting.Bold.Should().BeTrue();
        paragraph.Runs[0].Formatting.FontSizePt.Should().Be(48);
        // The cap inherits the rest of the source formatting (italic / family) and adds bold + size.
        paragraph.Runs[0].Formatting.Italic.Should().BeTrue();
        paragraph.Runs[0].Formatting.FontFamily.Should().Be("Georgia");

        paragraph.Runs[1].Text.Should().Be("nce");
        paragraph.Runs[1].Formatting.Should().Be(original);
    }

    [Fact]
    public void ApplyDropCap_MultiCharacterRun_PreservesStyleIdOnCapAndRemainder()
    {
        var doc = new TextDocument();
        var run = new Run("Hello world") { StyleId = "Emphasis" };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(run);
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph);

        paragraph.Runs.Should().HaveCount(2);
        paragraph.Runs[0].Text.Should().Be("H");
        paragraph.Runs[0].StyleId.Should().Be("Emphasis",
            "the drop-cap letter must keep the character style the rest of the run carries");
        paragraph.Runs[1].Text.Should().Be("ello world");
        paragraph.Runs[1].StyleId.Should().Be("Emphasis");
    }

    [Fact]
    public void ApplyDropCap_MultiCharacterRun_StillPreservesHyperlinkOnCap()
    {
        // Sibling no-regression check: the hyperlink-preservation behaviour this helper already
        // had (HyperlinkUrl/HyperlinkAnchor copied onto the split-off cap run) must stay intact.
        var doc = new TextDocument();
        var run = new Run("Hello world") { HyperlinkUrl = "https://example.com" };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(run);
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph);

        paragraph.Runs[0].HyperlinkUrl.Should().Be("https://example.com");
        paragraph.Runs[1].HyperlinkUrl.Should().Be("https://example.com");
    }

    [Fact]
    public void ApplyDropCap_InMarginRetainsDistinctLayoutIntent()
    {
        var paragraph = new Paragraph("Margin");

        DropCap.ApplyDropCap(
            paragraph,
            DropCapPosition.InMargin,
            sizePt: 48,
            lineSpan: 4,
            distanceFromTextPt: 9);

        paragraph.Runs[0].Text.Should().Be("M");
        paragraph.Runs[0].Formatting.FontSizePt.Should().Be(48);
        paragraph.DropCap.Should().Be(new DropCapLayoutIntent(
            DropCapPosition.InMargin,
            4,
            48,
            9) { OriginalFormatting = RunFormatting.Default });
    }

    [Fact]
    public void ApplyDropCap_SingleCharacterRun_EnlargesInPlace()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph("A");
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph);

        paragraph.Runs.Should().HaveCount(1);
        paragraph.Runs[0].Text.Should().Be("A");
        paragraph.Runs[0].Formatting.Bold.Should().BeTrue();
        paragraph.Runs[0].Formatting.FontSizePt.Should().Be(DropCap.DefaultSizePt);
        paragraph.DropCap.Should().NotBeNull();
    }

    [Fact]
    public void ApplyDropCap_EmptyParagraph_IsNoOp()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        doc.Blocks.Add(paragraph);

        DropCap.ApplyDropCap(paragraph);

        paragraph.Runs.Should().BeEmpty();
        paragraph.DropCap.Should().BeNull();
    }

    [Fact]
    public void ClearFormatting_PreservesUnrelatedRunFormatting()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Bold ", new RunFormatting { Bold = true, FontSizePt = 18 }));
        paragraph.Runs.Add(new Run("and italic", new RunFormatting { Italic = true, ColorHex = "#FF0000" }));
        paragraph.DropCap = new DropCapLayoutIntent(DropCapPosition.Dropped, 3, 42, 6);
        doc.Blocks.Add(paragraph);

        DropCap.ClearFormatting(paragraph);

        paragraph.PlainText.Should().Be("Bold and italic");
        paragraph.Runs[0].Formatting.Bold.Should().BeFalse();
        paragraph.Runs[1].Formatting.Italic.Should().BeTrue();
        paragraph.Runs[1].Formatting.ColorHex.Should().Be("#FF0000");
        paragraph.DropCap.Should().BeNull();
    }

    [Fact]
    public void ClearFormatting_KeepsRunCountAndText()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("one", new RunFormatting { Underline = true }));
        paragraph.Runs.Add(new Run("two", new RunFormatting { Strikethrough = true }));
        paragraph.Runs.Add(new Run("three", new RunFormatting { AllCaps = true }));
        doc.Blocks.Add(paragraph);

        DropCap.ClearFormatting(paragraph);

        paragraph.Runs.Should().HaveCount(3);
        paragraph.Runs.Select(r => r.Text).Should().Equal("one", "two", "three");
        paragraph.Runs[0].Formatting.Underline.Should().BeTrue();
        paragraph.Runs[1].Formatting.Strikethrough.Should().BeTrue();
        paragraph.Runs[2].Formatting.AllCaps.Should().BeTrue();
    }
}
