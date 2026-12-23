using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorksheetRichTextRenderingTests
{
    [Theory]
    [InlineData(true, false, CellTextRunVertAlign.Superscript)]
    [InlineData(false, true, CellTextRunVertAlign.Subscript)]
    public void CellScriptsReachWorksheetRunsWithoutRescalingExplicitScripts(
        bool superscript, bool subscript, CellTextRunVertAlign expected)
    {
        var style = new CellStyle { FontSize = 12, Superscript = superscript, Subscript = subscript };
        CellTextRun[] runs =
        [
            new("inherited", true, null, null, null, null, null, null),
            new("explicit", null, true, null, null, null, 24, null, CellTextRunVertAlign.Subscript)
        ];
        var resolved = MainWindow.ResolveWorksheetRichRuns(runs, style, new Workbook(), 2);
        Assert.Equal(expected, resolved[0].VertAlign);
        Assert.True(resolved[0].Bold);
        Assert.Equal(16 * 2 * 0.583, resolved[0].RenderedFontSize, 6);
        Assert.Equal(CellTextRunVertAlign.Subscript, resolved[1].VertAlign);
        Assert.True(resolved[1].Italic);
        Assert.Equal(32 * 2 * 0.67, resolved[1].RenderedFontSize, 6);
        var inlines = new global::Avalonia.Controls.Documents.InlineCollection();
        CellRichTextInlinesBuilder.Build(resolved, inlines, _ => global::Avalonia.Media.Brushes.Black);
        var first = Assert.IsType<global::Avalonia.Controls.Documents.Run>(inlines[0]);
        Assert.Equal(expected == CellTextRunVertAlign.Superscript
            ? global::Avalonia.Media.BaselineAlignment.Superscript : global::Avalonia.Media.BaselineAlignment.Subscript,
            first.BaselineAlignment);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void RunsUseWorksheetDipsZoomAndWorkbookColors(double zoom)
    {
        var accent = new CellColor(12, 34, 56);
        var indexed = new CellColor(78, 90, 123);
        var workbook = new Workbook
        {
            Theme = WorkbookTheme.Office.WithColor(WorkbookThemeColorSlot.Accent1, accent)
        };
        workbook.IndexedColors.SetColor(4, indexed);
        var style = new CellStyle
        {
            FontSize = 12,
            FontThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1)
        };
        CellTextRun[] runs =
        [
            new("inherited", null, null, null, null, null, null, null),
            new("indexed", true, null, null, null, null, 18, CellRunColor.FromIndexed(11)),
            new("theme", null, true, null, null, null, 12, CellRunColor.FromTheme(4),
                CellTextRunVertAlign.Superscript)
        ];

        var resolved = MainWindow.ResolveWorksheetRichRuns(runs, style, workbook, zoom);
        Assert.Equal(accent, resolved[0].FontColor);
        Assert.Equal(indexed, resolved[1].FontColor);
        Assert.Equal(accent, resolved[2].FontColor);
        Assert.Equal(16 * zoom, resolved[0].RenderedFontSize, 6);
        Assert.Equal(24 * zoom, resolved[1].RenderedFontSize, 6);
        Assert.True(resolved[2].RenderedFontSize < resolved[0].RenderedFontSize);
    }

    [Fact]
    public void FormattedTextRunsRenderLiteralsAndKeepCharacterFormatting()
    {
        var style = new CellStyle { NumberFormat = @"0;0;0;""ID: ""@" };
        CellTextRun[] runs =
        [
            new("A", true, null, null, null, null, null, null),
            new("B", null, true, null, null, null, null, null)
        ];
        var resolved = MainWindow.ResolveWorksheetRichRuns(runs, style, new Workbook(), 1, "ID: AB");
        var inlines = new global::Avalonia.Controls.Documents.InlineCollection();
        CellRichTextInlinesBuilder.Build(resolved, inlines, _ => global::Avalonia.Media.Brushes.Black);
        var rendered = inlines.Cast<global::Avalonia.Controls.Documents.Run>().ToArray();
        Assert.Equal("ID: AB", string.Concat(rendered.Select(run => run.Text)));
        Assert.Equal(global::Avalonia.Media.FontWeight.Bold, rendered[1].FontWeight);
        Assert.Equal(global::Avalonia.Media.FontStyle.Italic, rendered[2].FontStyle);
    }
}
