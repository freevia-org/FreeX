using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class LineSpacingSourceNeutralityTests
{
    [Fact]
    public void SourceOnlyContextDoesNotChangeSemanticFormattingOrHash()
    {
        var plain = ParagraphFormatting.Default;
        var sourced = plain with { InheritedLineSpacing = InheritedLineSpacingSource.Capture(plain) };
        sourced.Should().Be(plain);
        sourced.GetHashCode().Should().Be(plain.GetHashCode());
        (sourced with { LineSpacing = 2 }).Should().NotBe(plain);
    }

    [Fact]
    public void SourceOnlyContextDoesNotMakeTheFormattingCommandEffective()
    {
        var document = new TextDocument(); var paragraph = new Paragraph("unchanged"); document.Blocks.Add(paragraph);
        var sourced = paragraph.Formatting with { InheritedLineSpacing = InheritedLineSpacingSource.Capture(paragraph.Formatting) };
        new SetParagraphFormattingCommand(0, sourced).HasEffect(new Context(document)).Should().BeFalse();
    }

    [Fact]
    public void SourceOnlyContextDoesNotCreateATrackedFormattingRevision()
    {
        var document = new TextDocument { TrackRevisions = true };
        var paragraph = new Paragraph("unchanged"); document.Blocks.Add(paragraph);
        var sourced = paragraph.Formatting with { InheritedLineSpacing = InheritedLineSpacingSource.Capture(paragraph.Formatting) };
        var command = new SetParagraphFormattingCommand(0, sourced);
        command.Apply(new Context(document));
        paragraph.ParagraphFormatRevision.Should().BeNull();
        command.Revert(new Context(document));
        paragraph.Formatting.Should().Be(ParagraphFormatting.Default);
    }

    [Fact]
    public void SourceContextDoesNotAddAuthoredMarkupOrComparisonRevisions()
    {
        var plain = new TextDocument(); plain.Blocks.Add(new Paragraph("same text"));
        var sourced = new TextDocument(); var paragraph = new Paragraph("same text"); sourced.Blocks.Add(paragraph);
        paragraph.Formatting = paragraph.Formatting with { InheritedLineSpacing = InheritedLineSpacingSource.Capture(paragraph.Formatting) };
        byte[] Save(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
        Save(sourced).Should().Equal(Save(plain));
        TrackChanges.HasRevisions(DocumentCompare.Compare(plain, sourced, "Reference")).Should().BeFalse();
        System.ComponentModel.TypeDescriptor.GetProperties(paragraph.Formatting)[nameof(ParagraphFormatting.InheritedLineSpacing)]!
            .IsBrowsable.Should().BeFalse();
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
