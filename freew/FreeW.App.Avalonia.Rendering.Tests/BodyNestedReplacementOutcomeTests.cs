using System.Text.Json;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedReplacementOutcomeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task AppliedLastOccurrenceIsReportedEvenWhenTheFollowingSearchFindsNothing() => InView((view, document, source) =>
    {
        view.FindNext("TARGET").Should().BeTrue();
        var session = new FindReplaceDialogSession(new AvaloniaFindReplaceCommandHost(view));
        session.SetInput("TARGET", "changed", false, false, false);
        var state = session.ReplaceNext();
        source.PlainText.Should().Be("changed"); state.LastReplaceExecution.Should().NotBeNull();
        state.LastReplaceExecution!.Value.Edit.Should().Be(FindReplaceEditDisposition.Applied);
        state.LastReplaceExecution.Value.NextMatchFound.Should().BeFalse();
        state.StatusText.Should().Be("Replaced 1 occurrence."); view.CanUndo.Should().BeTrue();
        view.Undo(); source.PlainText.Should().Be("TARGET"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
    });

    [Fact]
    public Task RefusedEditIsReportedEvenWhenTheFollowingSearchFindsAnotherMatch() => InView((view, document, source) =>
    {
        view.FindNext("TARGET").Should().BeTrue(); view.SetMarkedAsFinal(true);
        var before = Snapshot(document);
        var session = new FindReplaceDialogSession(new AvaloniaFindReplaceCommandHost(view));
        session.SetInput("TARGET", "changed", false, false, false);
        var state = session.ReplaceNext();
        state.LastReplaceExecution.Should().NotBeNull(); state.LastReplaceExecution!.Value.Refused.Should().BeTrue();
        state.LastReplaceExecution.Value.Applied.Should().BeFalse(); state.LastReplaceExecution.Value.NextMatchFound.Should().BeTrue();
        state.StatusText.Should().Be("No replacements made."); source.PlainText.Should().Be("TARGET");
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task IdenticalLiteralReplacementIsAnExplicitNoopAndPreservesAcceptedRedo() => InView((view, document, source) =>
    {
        view.FindNext("TARGET").Should().BeTrue();
        view.ReplaceNextDetailed(new("TARGET", "changed", new())).Applied.Should().BeTrue();
        view.Undo(); view.CanRedo.Should().BeTrue(); source.PlainText.Should().Be("TARGET"); var before = Snapshot(document);
        var result = view.ReplaceNextDetailed(new("TARGET", "TARGET", new()));
        result.Edit.Should().Be(FindReplaceEditDisposition.Unchanged); result.NextMatchFound.Should().BeTrue();
        result.Applied.Should().BeFalse(); result.Refused.Should().BeFalse();
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); source.PlainText.Should().Be("changed"); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task ParagraphStyleOnlyReplacementKeepsAuthoredDirectFormattingAndOneOwnerHistory() => InView((view, document, source) =>
    {
        document.Styles["BeforeStyle"] = new DocumentStyle { Id = "BeforeStyle", Name = "Before style" };
        document.Styles["AfterStyle"] = new DocumentStyle { Id = "AfterStyle", Name = "After style", Run = RunFormatting.Default with { Bold = true } };
        source.StyleId = "BeforeStyle";
        source.Formatting = source.Formatting with { SpaceBeforePt = 7, SpaceBeforeIsSet = true, SpaceAfterPt = 17, SpaceAfterIsSet = true };
        var direct = source.Formatting; var wrapper = source.BlockContentControl;
        view.LoadDocument(document); view.Measure(new global::Avalonia.Size(816, 1200));
        view.Arrange(new global::Avalonia.Rect(0, 0, 816, 1200));
        view.FindNext("TARGET").Should().BeTrue(); var before = Snapshot(document);
        var result = view.ReplaceNextDetailed(new("TARGET", "", new(), ReplaceFormat: new FindFormat { ParagraphStyleId = "AfterStyle" }));
        result.Applied.Should().BeTrue(); source.StyleId.Should().Be("AfterStyle"); source.Formatting.Should().Be(direct);
        source.BlockContentControl.Should().BeSameAs(wrapper); source.PlainText.Should().Be("TARGET"); var after = Snapshot(document);
        view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(document).Should().Be(before);
        source.StyleId.Should().Be("BeforeStyle"); source.Formatting.Should().Be(direct); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); Snapshot(document).Should().Be(after); source.Formatting.Should().Be(direct); view.CanRedo.Should().BeFalse();
    });

    private static Task InView(Action<DocumentView, TextDocument, Paragraph> test) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var source = new Paragraph("TARGET");
        source.BlockContentControl = new(BlockContentControlKind.Group, Tag: "source-owner");
        var child = Table.Create(1, 1); child.AutoFit = AutoFitMode.Fixed; child.ColumnWidthsPt.Clear(); child.ColumnWidthsPt.Add(180);
        child.Rows[0].Cells[0].Paragraphs.Clear(); child.Rows[0].Cells[0].Paragraphs.Add(source);
        var root = Table.Create(1, 1); root.AutoFit = AutoFitMode.Fixed; root.ColumnWidthsPt.Clear(); root.ColumnWidthsPt.Add(360);
        var cell = root.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([new Paragraph("BEFORE"), new Paragraph("AFTER")]);
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); test(view, document, source);
    }, CancellationToken.None);
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new { blocks = document.Blocks.Cast<object>().ToArray(), document.MarkedAsFinal });
}
