using System.Text.Json;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartSimpleFieldVersionTests
{
    [Fact]
    public void LiteralVersionOneAndTheThreeValueRunConstructorRemainCompatible()
    {
        var (text, formatting, style) = new QuickPartRunData("LITERAL", RunFormatting.Default, null);
        text.Should().Be("LITERAL"); formatting.Should().Be(RunFormatting.Default); style.Should().BeNull();
        var data = Literal().ExportData(); data.Version.Should().Be(1);
        JsonSerializer.Serialize(data).Should().NotContain("\"SimpleField\"");
        QuickPartRichContent.TryCreate(data, out var copy, out var issues).Should().BeTrue(); issues.Should().BeEmpty();
        ((Paragraph)copy!.Materialize().Document.Blocks.Single()).PlainText.Should().Be("X");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReferenceEndpointsDistinguishBothSidesOfAnExistingEmptyField(bool after)
    {
        var document = Document(); var field = new Run("") { FieldKind = RunFieldKind.Date, FieldLocked = true, FieldCodeVisible = true };
        var original = new Paragraph { Runs = { new("L"), field, new("R") } }; document.Blocks.Add(original);
        QuickPartBodyInsertTarget.TryCapture(document, 0, 1, 0, 1, out _, out _).Should().BeFalse();
        var point = new StoryParagraphRangePoint(field, 1, 0, after);
        QuickPartBodyInsertTarget.TryCapture(document, 0, point, 0, point, out var target, out var refusal).Should().BeTrue(refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, Literal(), out var command, out refusal).Should().BeTrue(refusal);
        var bus = new DocumentCommandBus(new Context(document)); var initial = bus.GetCommittedState(); bus.Execute(command!);
        var actual = (Paragraph)document.Blocks[0]; actual.Runs.Should().HaveCount(4);
        actual.Runs.Select(run => run.Text).Should().Equal(after ? new[] { "L", "", "X", "R" } : new[] { "L", "X", "", "R" });
        var atomic = actual.Runs.Single(run => run.FieldKind == RunFieldKind.Date);
        atomic.FieldLocked.Should().BeTrue(); atomic.FieldCodeVisible.Should().BeTrue();
        var caret = command!.CaretPoint; caret.Should().NotBeNull(); caret!.Value.SourceRun.Should().BeSameAs(actual.Runs[after ? 2 : 1]);
        caret!.Value.SourceRun!.Text.Should().Be("X"); caret!.Value.Offset.Should().Be(1); caret!.Value.AfterAtomic.Should().BeFalse();
        bus.Undo().Should().BeTrue(); document.Blocks[0].Should().BeSameAs(original); original.Runs[1].Should().BeSameAs(field);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity); bus.Redo().Should().BeTrue(); document.Blocks[0].Should().BeSameAs(actual);
    }

    [Fact]
    public void EmptyUnmarkedIncomingFieldIsAnActualNodeEditWithAnExactAfterCaret()
    {
        var source = Document(); var field = new Run("") { FieldKind = RunFieldKind.Date };
        var p = new Paragraph { Runs = { field } }; source.Blocks.Add(p);
        var capture = QuickPartRichCapture.Capture(source, [new(p, 0, 0, false)
            { SourceStart = new(field, 0, 0), SourceEnd = new(field, 0, 0, true) }]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document(); var original = new Paragraph("LR"); destination.Blocks.Add(original);
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 1, 0, 1, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, capture.Content!, out var command, out var refusal).Should().BeTrue(refusal);
        var bus = new DocumentCommandBus(new Context(destination)); var initial = bus.GetCommittedState(); bus.Execute(command!);
        command!.IsApplied.Should().BeTrue(); bus.CanUndo.Should().BeTrue(); bus.GetCommittedState().Identity.Should().NotBe(initial.Identity);
        var actual = (Paragraph)destination.Blocks[0]; actual.PlainText.Should().Be("LR"); actual.Runs.Should().HaveCount(3);
        var inserted = actual.Runs[1]; inserted.FieldKind.Should().Be(RunFieldKind.Date); inserted.Text.Should().BeEmpty();
        command.CaretPoint!.Value.SourceRun.Should().BeSameAs(inserted); command.CaretPoint!.Value.AfterAtomic.Should().BeTrue();
        command.CaretPoint!.Value.RunIndex.Should().Be(1); command.CaretPoint!.Value.Offset.Should().Be(0);
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(actual); source.Blocks[0].Should().BeSameAs(p);
        p.Runs.Single().Should().BeSameAs(field); field.Text.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1, RunFieldKind.Date)]
    [InlineData(2, RunFieldKind.None)]
    [InlineData(2, (RunFieldKind)999)]
    public void LiteralVersionOrInvalidFieldDescriptorsCannotClaimAtomicContent(int version, RunFieldKind kind)
    {
        var template = Literal().ExportData(); var data = template with { Version = version,
            Paragraphs = [template.Paragraphs[0] with { Runs = [new QuickPartRunData("CACHE", RunFormatting.Default, null)
                { SimpleField = new(kind, true, true) }] }] };
        QuickPartRichContent.TryCreate(data, out var content, out var issues).Should().BeFalse();
        content.Should().BeNull(); issues.Should().Contain(issue => issue.Code == "SimpleFieldData");
    }

    [Fact]
    public void UnknownComplexAndMixedAtomicNodesRemainUnsupportedWithoutFlattening()
    {
        foreach (var role in new[] { "unknown", "complex", "mixed", "nested" })
        {
            var source = Document(); var run = new Run("CACHE") { FieldKind = RunFieldKind.Date };
            if (role == "unknown") run.FieldKind = (RunFieldKind)999;
            if (role == "complex") run.ComplexField = new("DATE \\@ yyyy");
            if (role == "mixed") run.FootnoteId = 7;
            if (role == "nested") run.NestedRevision = new(RevisionKind.Inserted, "Author", null);
            var p = new Paragraph { Runs = { run } }; source.Blocks.Add(p); var before = JsonSerializer.Serialize(p);
            var capture = QuickPartRichCapture.Capture(source, [new(p, 0, 5, false)]);
            capture.Status.Should().Be(QuickPartRichCaptureStatus.Unsupported, role); capture.Content.Should().BeNull();
            capture.Issues.Should().NotBeEmpty(); JsonSerializer.Serialize(p).Should().Be(before);
        }
    }

    [Fact]
    public void EqualRunReplacementCannotBorrowAReferenceEndpoint()
    {
        var source = Document(); var old = new Run("CACHE") { FieldKind = RunFieldKind.Date };
        var p = new Paragraph { Runs = { old } }; source.Blocks.Add(p);
        var selection = new QuickPartParagraphSelection(p, 0, 5, false)
            { SourceStart = new(old, 0, 0), SourceEnd = new(old, 0, 5, true) };
        var replacement = RevisionEditPlanner.CloneRunWithText(old, old.Text); p.Runs[0] = replacement;
        QuickPartRichCapture.Capture(source, [selection]).Status.Should().Be(QuickPartRichCaptureStatus.InvalidSelection);
        p.Runs.Single().Should().BeSameAs(replacement); replacement.Text.Should().Be("CACHE"); replacement.FieldKind.Should().Be(RunFieldKind.Date);
    }

    private static QuickPartRichContent Literal()
    {
        var source = Document(); var p = new Paragraph("X"); source.Blocks.Add(p);
        var capture = QuickPartRichCapture.Capture(source, [new(p, 0, 1, false)]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return capture.Content!;
    }
    private static TextDocument Document() { var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Styles.Clear(); return d; }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
