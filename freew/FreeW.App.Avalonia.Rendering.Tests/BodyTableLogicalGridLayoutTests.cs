using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableLogicalGridLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task EveryLogicalCellPaintsExportsAndHasItsOwnCaret(bool omittedLeadingGridAndSpan, bool fitContents) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        // A legal one-row table needs no extra physical row to establish its logical grid.
        var table = Table.Create(1, 2);
        table.AutoFit = fitContents ? AutoFitMode.Contents : AutoFitMode.Fixed;
        var row = table.Rows.Single();
        row.GridBefore = omittedLeadingGridAndSpan ? 1 : 0;
        row.Cells[0].GridSpan = omittedLeadingGridAndSpan ? 2 : 1;
        table.ColumnWidthsPt.Clear();
        for (var index = 0; index < (omittedLeadingGridAndSpan ? 4 : 2); index++) table.ColumnWidthsPt.Add(80);
        table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
        var formatting = document.DefaultRun with { ColorHex = "#602B80" };
        var paragraphs = new[] { new Paragraph("A"), new Paragraph("Z") };
        for (var index = 0; index < row.Cells.Count; index++)
        {
            paragraphs[index].Runs[0].Formatting = formatting;
            row.Cells[index].Paragraphs.Clear(); row.Cells[index].Paragraphs.Add(paragraphs[index]);
        }
        document.Blocks.Add(table);
        var widths = table.ColumnWidthsPt.ToArray();
        var sourceRuns = paragraphs.Select(paragraph => paragraph.Runs.Single()).ToArray();
        using var view = Paint.Layout(document);
        var painted = Paint.Capture(context => view.Render(context));
        painted.Text.Should().Be("AZ", "the last physical cell is at logical column 3 in the spanned row");
        var first = painted.Runs.Single(run => run.Text == "A");
        var last = painted.Runs.Single(run => run.Text == "Z");
        var expectedDistancePt = fitContents
            ? (last.Baseline.X - first.Baseline.X) / Paint.DipPerPoint
            : omittedLeadingGridAndSpan ? 160 : 80;
        (last.Baseline.X - first.Baseline.X).Should().BeGreaterThan(view.Build("A", formatting).Width,
            "content autofit must still provide distinct non-overlapping physical cells");
        (last.Baseline.X - first.Baseline.X).Should().BeApproximately(expectedDistancePt * Paint.DipPerPoint, 0.01,
            "the first cell consumes its authored logical span");
        if (!fitContents)
            ((first.Baseline.X - painted.Paper!.Value.Left) / Paint.DipPerPoint)
                .Should().BeApproximately(document.Page.MarginLeftPt + (omittedLeadingGridAndSpan ? 80 : 0), 0.01);

        // The shipping public caret route must address both occurrences in the same one-row fixture.
        var firstColumn = omittedLeadingGridAndSpan ? 1 : 0;
        var lastColumn = omittedLeadingGridAndSpan ? 3 : 1;
        view.PlaceCaretInCell(0, 0, firstColumn, 0, 0);
        view.CellCaretInfo!.Value.Col.Should().Be(firstColumn);
        view.CaretLeft.Should().BeApproximately(first.Baseline.X, 0.01);
        view.PlaceCaretInCell(0, 0, lastColumn, 0, 0);
        view.CellCaretInfo!.Value.Col.Should().Be(lastColumn);
        view.CaretLeft.Should().BeApproximately(last.Baseline.X, 0.01);

        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var letters = pdf.GetPage(1).Letters;
        string.Concat(letters.Select(letter => letter.Value)).Should().Be("AZ");
        (letters.Single(letter => letter.Value == "Z").StartBaseLine.X
            - letters.Single(letter => letter.Value == "A").StartBaseLine.X)
            .Should().BeApproximately(expectedDistancePt, 0.01);

        // Layout, navigation, painting and export must not repair or flatten the source model.
        table.Rows.Should().ContainSingle().Which.Should().BeSameAs(row);
        row.Cells.Should().HaveCount(2); row.GridBefore.Should().Be(omittedLeadingGridAndSpan ? 1 : 0);
        row.Cells[0].GridSpan.Should().Be(omittedLeadingGridAndSpan ? 2 : 1);
        table.ColumnWidthsPt.Should().Equal(widths);
        table.AutoFit.Should().Be(fitContents ? AutoFitMode.Contents : AutoFitMode.Fixed);
        for (var index = 0; index < paragraphs.Length; index++)
        {
            row.Cells[index].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraphs[index]);
            paragraphs[index].Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRuns[index]);
            sourceRuns[index].Formatting.Should().Be(formatting);
            sourceRuns[index].Text.Should().Be(index == 0 ? "A" : "Z");
        }
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);
}
