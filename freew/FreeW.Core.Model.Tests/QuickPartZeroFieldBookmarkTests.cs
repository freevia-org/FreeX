using System.Text.Json;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartZeroFieldBookmarkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InsertionKeepsBookmarksOnTheirPhysicalSidesOfTheRetainedEmptyField(bool after)
    {
        var source = Document(); var literal = new Paragraph("X"); source.Blocks.Add(literal);
        var literalCapture = QuickPartRichCapture.Capture(source, [new(literal, 0, 1, false)]);
        literalCapture.Status.Should().Be(QuickPartRichCaptureStatus.Captured); var content = literalCapture.Content!;
        var destination = Document(); var field = new Run("") { FieldKind = RunFieldKind.Date };
        var p = new Paragraph { Runs = { new("L"), field, new("R") } }; destination.Blocks.Add(p);
        p.BookmarkNames.AddRange(["Field", "Caret"]);
        p.BookmarkBoundaries.AddRange([new("field", BookmarkBoundaryKind.Start, 1, "Field"),
            new("field", BookmarkBoundaryKind.End, 2), new("caret", BookmarkBoundaryKind.Start, after ? 2 : 1, "Caret"),
            new("caret", BookmarkBoundaryKind.End, after ? 2 : 1)]);
        var before = JsonSerializer.Serialize(p); var point = new StoryParagraphRangePoint(field, 1, 0, after);
        QuickPartBodyInsertTarget.TryCapture(destination, 0, point, 0, point, out var target, out var refusal).Should().BeTrue(refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out refusal).Should().BeTrue(refusal);
        JsonSerializer.Serialize(p).Should().Be(before);
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command!);
        var actual = (Paragraph)destination.Blocks[0]; actual.Runs.Select(run => run.Text)
            .Should().Equal(after ? new[] { "L", "", "X", "R" } : new[] { "L", "X", "", "R" });
        var fieldIndex = after ? 1 : 2; var caretBoundary = after ? 3 : 2;
        actual.Runs[fieldIndex].FieldKind.Should().Be(RunFieldKind.Date);
        actual.BookmarkBoundaries.Select(b => (b.PairKey, b.Kind, b.RunIndex)).Should().Equal(
            ("field", BookmarkBoundaryKind.Start, fieldIndex), ("field", BookmarkBoundaryKind.End, fieldIndex + 1),
            ("caret", BookmarkBoundaryKind.Start, caretBoundary), ("caret", BookmarkBoundaryKind.End, caretBoundary));
        actual.BookmarkNames.Should().Equal("Field", "Caret");
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(p); p.Runs[1].Should().BeSameAs(field);
        JsonSerializer.Serialize(p).Should().Be(before); bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(actual);
    }

    [Fact]
    public void CollapsedBookmarkFollowsAnInsertedEmptyNodeRatherThanItsUnchangedRawOffset()
    {
        var source = Document(); var field = new Run("") { FieldKind = RunFieldKind.Date };
        var phrase = new Paragraph { Runs = { field } }; source.Blocks.Add(phrase);
        var captured = QuickPartRichCapture.Capture(source, [new(phrase, 0, 0, false)
            { SourceStart = new(field, 0, 0), SourceEnd = new(field, 0, 0, true) }]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document(); var p = new Paragraph { Runs = { new("L"), new("R") } }; destination.Blocks.Add(p);
        p.BookmarkNames.Add("Caret"); p.BookmarkBoundaries.AddRange([new("caret", BookmarkBoundaryKind.Start, 1, "Caret"),
            new("caret", BookmarkBoundaryKind.End, 1)]); var before = JsonSerializer.Serialize(p);
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 1, 0, 1, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, captured.Content!, out var command, out var refusal).Should().BeTrue(refusal);
        JsonSerializer.Serialize(p).Should().Be(before); var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command!);
        var actual = (Paragraph)destination.Blocks[0]; actual.PlainText.Should().Be("LR"); actual.Runs[1].FieldKind.Should().Be(RunFieldKind.Date);
        actual.BookmarkBoundaries.Select(b => b.RunIndex).Should().Equal(2, 2);
        command!.CaretPoint!.Value.SourceRun.Should().BeSameAs(actual.Runs[1]); command.CaretPoint!.Value.AfterAtomic.Should().BeTrue();
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(p); JsonSerializer.Serialize(p).Should().Be(before);
        bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(actual); source.Blocks[0].Should().BeSameAs(phrase);
    }
    private static TextDocument Document() { var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Styles.Clear(); return d; }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
