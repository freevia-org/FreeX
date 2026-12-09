using System.Text.Json;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartSimpleFieldContentTests
{
    [Theory]
    [InlineData(RunFieldKind.Date, "AUTHORED_DATE_CACHE", true, false)]
    [InlineData(RunFieldKind.Time, "AUTHORED_TIME_CACHE", false, true)]
    [InlineData(RunFieldKind.PageNumber, "AUTHORED_PAGE_CACHE", true, true)]
    public void WholeFieldOnlySelectionFreezesTheNodeRatherThanItsDisplayedOrCachedText(
        RunFieldKind kind, string cache, bool locked, bool codeVisible)
    {
        var source = Document(); var field = Field(kind, cache, locked, codeVisible);
        var paragraph = new Paragraph { Runs = { new("LEFT"), field, new("RIGHT") } };
        source.Blocks.Add(paragraph); var before = Snapshot(source);
        // Establish the same public capture/context route independently with an ordinary neighbor.
        var literal = QuickPartRichCapture.Capture(source, [new(paragraph, 0, 4, false)]);
        literal.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var captured = QuickPartRichCapture.Capture(source, [new(paragraph, 4, 4 + cache.Length, false)]);
        Snapshot(source).Should().Be(before);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured, "whole supported fields must remain typed nodes");
        captured.Content.Should().NotBeNull(); captured.Issues.Should().BeEmpty();
        var content = captured.Content!; var materialized = content.Materialize();
        var saved = materialized.Document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        var run = saved.Runs.Should().ContainSingle().Which;
        AssertField(run, kind, cache, locked, codeVisible); run.Should().NotBeSameAs(field);
        materialized.SelectedMarks.Should().ContainSingle().Which.Should().BeNull();
        RunStyleCascade.Resolve(materialized.Document, saved, run).Underline.Should().BeTrue();
        field.Text = "CHANGED_AFTER_CAPTURE"; field.FieldKind = RunFieldKind.None;
        field.FieldLocked = !locked; field.FieldCodeVisible = !codeVisible;
        source.Styles["FieldStyle"] = new DocumentStyle(source.Styles["FieldStyle"]) { Run = new() { Bold = true } };
        var another = content.Materialize(); var anotherParagraph = (Paragraph)another.Document.Blocks.Single();
        AssertField(anotherParagraph.Runs.Single(), kind, cache, locked, codeVisible);
        RunStyleCascade.Resolve(another.Document, anotherParagraph, anotherParagraph.Runs[0]).Underline.Should().BeTrue();
        run.Text = "LOCAL_MATERIALIZATION";
        ((Paragraph)content.Materialize().Document.Blocks.Single()).Runs.Single().Text.Should().Be(cache);
    }

    [Fact]
    public void EmptyDateFieldOnlyParagraphHasExplicitWholeParagraphMarkAuthority()
    {
        var source = Document(); var paragraph = new Paragraph { Runs = { Field(RunFieldKind.Date, "", true, true) } };
        source.Blocks.Add(paragraph); var before = Snapshot(source);
        var captured = QuickPartRichCapture.Capture(source, [new(paragraph, 0, 0, true)]);
        Snapshot(source).Should().Be(before);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var materialized = captured.Content!.Materialize();
        AssertField(((Paragraph)materialized.Document.Blocks.Single()).Runs.Single(), RunFieldKind.Date, "", true, true);
        materialized.SelectedMarks.Should().ContainSingle().Which.Should().NotBeNull();
        materialized.SelectedMarks[0]!.Formatting.Should().BeNull();
        // Without a selected mark or node-address endpoint, 0..0 does not identify a field selection.
        QuickPartRichCapture.Capture(source, [new(paragraph, 0, 0, false)]).Status
            .Should().Be(QuickPartRichCaptureStatus.InvalidSelection);
    }

    [Fact]
    public void WholeMixedSelectionKeepsAnEmptyTimeNodeBetweenLiteralNeighbors()
    {
        var source = Document(); var paragraph = new Paragraph
            { Runs = { new("LEFT"), Field(RunFieldKind.Time, "", false, true), new("RIGHT") } };
        source.Blocks.Add(paragraph); var before = Snapshot(source);
        var captured = QuickPartRichCapture.Capture(source, [new(paragraph, 0, 9, false)]);
        Snapshot(source).Should().Be(before); captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var actual = (Paragraph)captured.Content!.Materialize().Document.Blocks.Single();
        actual.Runs.Should().HaveCount(3); actual.Runs[0].Text.Should().Be("LEFT"); actual.Runs[2].Text.Should().Be("RIGHT");
        actual.Runs[0].FieldKind.Should().Be(RunFieldKind.None); actual.Runs[2].FieldKind.Should().Be(RunFieldKind.None);
        AssertField(actual.Runs[1], RunFieldKind.Time, "", false, true);
    }

    [Fact]
    public void PartialCacheEndpointsNeverBecomeLiteralAuthority()
    {
        var source = Document(); var paragraph = new Paragraph
            { Runs = { new("LEFT"), Field(RunFieldKind.PageNumber, "CACHE", false, false), new("RIGHT") } };
        source.Blocks.Add(paragraph); var before = Snapshot(source);
        foreach (var (from, to) in new[] { (5, 8), (4, 8), (5, 9) })
        {
            var result = QuickPartRichCapture.Capture(source, [new(paragraph, from, to, false)]);
            result.Status.Should().NotBe(QuickPartRichCaptureStatus.Captured); result.Content.Should().BeNull();
            result.Issues.Should().NotBeEmpty(); Snapshot(source).Should().Be(before);
        }
        QuickPartBodyInsertTarget.TryCapture(source, 0, 6, 0, 6, out var target, out _).Should().BeFalse();
        target.Should().BeNull(); Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiteralInsertionAtEitherWholeFieldEdgeKeepsTheOriginalAtomicNode(bool afterField)
    {
        var literalSource = Document(); var literalParagraph = new Paragraph("X"); literalSource.Blocks.Add(literalParagraph);
        var captured = QuickPartRichCapture.Capture(literalSource, [new(literalParagraph, 0, 1, false)]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document(); var field = Field(RunFieldKind.Date, "CACHE", true, true);
        var original = new Paragraph { Runs = { new("LEFT"), field, new("RIGHT") } }; destination.Blocks.Add(original);
        var before = Snapshot(destination); var offset = afterField ? 9 : 4;
        var bus = new DocumentCommandBus(new Context(destination)); var initial = bus.GetCommittedState();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, offset, 0, offset, out var target, out var refusal)
            .Should().BeTrue("the endpoint is outside the complete atomic node: {0}", refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, captured.Content!, out var command, out refusal).Should().BeTrue(refusal);
        Snapshot(destination).Should().Be(before); bus.CanUndo.Should().BeFalse();
        bus.Execute(command!); command!.IsApplied.Should().BeTrue();
        var accepted = (Paragraph)destination.Blocks.Single();
        accepted.PlainText.Should().Be(afterField ? "LEFTCACHEXRIGHT" : "LEFTXCACHERIGHT");
        AssertField(accepted.Runs.Single(run => run.FieldKind != RunFieldKind.None), RunFieldKind.Date, "CACHE", true, true);
        accepted.Runs.Count(run => run.FieldKind != RunFieldKind.None).Should().Be(1);
        command.CaretOffset.Should().Be(offset + 1); var state = bus.GetCommittedState();
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        original.Runs[1].Should().BeSameAs(field); Snapshot(destination).Should().Be(before);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity);
        bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(accepted);
        bus.GetCommittedState().Identity.Should().Be(state.Identity); bus.CanRedo.Should().BeFalse();
    }

    private static Run Field(RunFieldKind kind, string cache, bool locked, bool codeVisible) =>
        new(cache, new() { Italic = true, ColorHex = "#734126" })
        { FieldKind = kind, FieldLocked = locked, FieldCodeVisible = codeVisible, StyleId = "FieldStyle" };
    private static void AssertField(Run run, RunFieldKind kind, string cache, bool locked, bool codeVisible)
    {
        run.Text.Should().Be(cache); run.FieldKind.Should().Be(kind); run.FieldLocked.Should().Be(locked);
        run.FieldCodeVisible.Should().Be(codeVisible); run.ComplexField.Should().BeNull(); run.StyleId.Should().Be("FieldStyle");
        run.Formatting.Italic.Should().BeTrue(); run.Formatting.ColorHex.Should().Be("#734126");
        run.Formatting.Underline.Should().BeFalse();
    }
    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.Styles["FieldStyle"] = new DocumentStyle { Id = "FieldStyle", Name = "Field style", Type = StyleType.Character,
            Run = new() { Underline = true } };
        return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { Blocks = document.Blocks.Cast<object>().ToArray(), Styles = document.Styles.ToArray() });
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
