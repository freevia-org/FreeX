using System.Text.Json;
using Avalonia.Headless;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyFindFieldProjectionTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task ForwardLiteralFindUsesDisplaySelectionAndRawRichRanges() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var paragraph = new Paragraph(); paragraph.Runs.Clear();
        var field = new Run("cached-source", DocumentEmbeddedFontTests.Formatting()) { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field); paragraph.Runs.Add(new Run("TOKEN gap TOKEN END", DocumentEmbeddedFontTests.Formatting())); document.Blocks.Add(paragraph);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var before = JsonSerializer.Serialize(document);
        foreach (var rawStart in new[] { 13, 23, 13 })
        {
            view.FindNext("TOKEN").Should().BeTrue();
            view.SelectedText.Should().Be("TOKEN");
            var ranges = view.GetSelectionRichSnapshot().Ranges;
            ranges.Should().ContainSingle(); ranges[0].Paragraph.Should().BeSameAs(paragraph);
            ranges[0].StartOffset.Should().Be(rawStart); ranges[0].EndOffset.Should().Be(rawStart + 5);
            paragraph.Runs[0].Should().BeSameAs(field); field.Text.Should().Be("cached-source");
            JsonSerializer.Serialize(document).Should().Be(before); view.CanUndo.Should().BeFalse();
        }
    }, CancellationToken.None);

    [Fact]
    public Task DirectionAndQueryChangesResumeAtTheLiteralSourceBoundaryBesideAField() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var paragraph = new Paragraph(); paragraph.Runs.Clear();
        var field = new Run("cached-source", DocumentEmbeddedFontTests.Formatting()) { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field); paragraph.Runs.Add(new Run("FIRST gap LAST END", DocumentEmbeddedFontTests.Formatting())); document.Blocks.Add(paragraph);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); var before = JsonSerializer.Serialize(document);
        view.FindNext("END").Should().BeTrue();
        view.FindPrevious("LAST").Should().BeTrue(); view.SelectedText.Should().Be("LAST");
        view.FindPrevious("FIRST").Should().BeTrue(); view.SelectedText.Should().Be("FIRST");
        view.GetSelectionRichSnapshot().Ranges[0].StartOffset.Should().Be(13);
        view.FindNext("LAST").Should().BeTrue(); view.SelectedText.Should().Be("LAST");
        view.GetSelectionRichSnapshot().Ranges[0].StartOffset.Should().Be(23);
        paragraph.Runs[0].Should().BeSameAs(field); field.Text.Should().Be("cached-source");
        JsonSerializer.Serialize(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);
}
