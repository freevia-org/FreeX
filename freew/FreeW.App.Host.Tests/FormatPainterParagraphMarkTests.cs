using FreeW.App.Host.Editing;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace FreeW.App.Host.Tests;

// Windows WPF adapter coverage; these STA cases cannot execute in a macOS runtime.
public sealed class FormatPainterParagraphMarkTests
{
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaptureUsesTheRealParagraphBoundaryNotJustItsText(bool includeMark)
    {
        var document = new TextDocument();
        var sourceFormat = new RunFormatting { Bold = true, Italic = true };
        document.Blocks.Add(new Paragraph { Formatting = Spacing(TextAlignment.Center, 6, 12), MarkFormatting = sourceFormat,
            Runs = { new Run("SOURCE", sourceFormat) } });
        document.Blocks.Add(new Paragraph { Formatting = Spacing(TextAlignment.Right, 3, 5), Runs = { new Run("TARGET") } });
        var view = new DocumentView(); view.LoadModel(document); view.CommitToModel();
        var source = view.Document.Blocks.OfType<WpfParagraph>().First();
        var target = view.Document.Blocks.OfType<WpfParagraph>().Last();
        view.Selection.Select(source.ContentStart, includeMark ? target.ContentStart : source.ContentEnd);
        (view.Selection.End.CompareTo(source.ContentEnd) > 0).Should().Be(includeMark);
        view.ArmFormatPainter().Should().BeTrue();
        view.Selection.Select(target.ContentStart, target.ContentEnd);
        view.ApplyFormatPainterToSelectionForTest().Should().BeTrue();
        var painted = ((Paragraph)view.Model.Blocks[1]).Formatting;
        painted.Alignment.Should().Be(includeMark ? TextAlignment.Center : TextAlignment.Right);
        painted.SpaceBeforePt.Should().Be(includeMark ? 6 : 3); painted.SpaceAfterPt.Should().Be(includeMark ? 12 : 5);
        view.FormatPainterActive.Should().BeFalse();
        view.Undo(); ((Paragraph)view.Model.Blocks[1]).Formatting.Alignment.Should().Be(TextAlignment.Right);
        view.Redo(); ((Paragraph)view.Model.Blocks[1]).Formatting.Alignment.Should().Be(painted.Alignment);
        view.Model.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText).Should().Equal("SOURCE", "TARGET");
    }

    private static ParagraphFormatting Spacing(TextAlignment alignment, double before, double after) => ParagraphFormatting.Default with
        { Alignment = alignment, AlignmentIsSet = true, SpaceBeforePt = before, SpaceBeforeIsSet = true,
            SpaceAfterPt = after, SpaceAfterIsSet = true };
}
