using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// The separate ShellVisualHarness table-cell-spacing lane verifies real Skia and saved PDF
// geometry. These tests exercise the same source cascade without treating dummy-font heights
// as independent evidence of Word font metrics.
public sealed class ImportedTableLineSpacingTests
{
    [Theory]
    [InlineData("01-banded-rows-header")]
    [InlineData("06-merged-cells")]
    public async Task OmittedImportedCellSpacingMatchesTheExplicitWordApplicationRule(string fixture)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var source = Read(fixture);
            source.Preserved.DocumentDefaults.Should().NotBeNull();
            source.Preserved.DocumentDefaults!.HasSourceRoot.Should().BeFalse();
            source.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
            var explicitRule = Read(fixture);
            foreach (var paragraph in CellParagraphs(explicitRule))
                paragraph.Formatting = paragraph.Formatting with
                {
                    LineSpacing = 278d / 240, LineSpacingIsSet = true,
                };

            var sourceFormatting = CellParagraphs(source).Select(p => p.Formatting).ToArray();
            var actual = Layout(source);
            var expected = Layout(explicitRule);
            var block = source.Blocks.FindIndex(b => b is Table);
            var actualGlyphs = actual.GetPlacedForBlock(block);
            var expectedGlyphs = expected.GetPlacedForBlock(block);
            actualGlyphs.Select(g => (g.Ch, g.X, g.W)).Should()
                .Equal(expectedGlyphs.Select(g => (g.Ch, g.X, g.W)));
            actualGlyphs.Select(g => g.LineHeight).Should()
                .Equal(expectedGlyphs.Select(g => g.LineHeight));
            var origin = actualGlyphs[0].Y;
            var expectedOrigin = expectedGlyphs[0].Y;
            actualGlyphs.Select(g => g.Y - origin).Should()
                .Equal(expectedGlyphs.Select(g => g.Y - expectedOrigin));
            actual.TableCellRects.Select(c => (c.Row, c.Col, c.Rect.Width, c.Rect.Height)).Should()
                .Equal(expected.TableCellRects.Select(c => (c.Row, c.Col, c.Rect.Width, c.Rect.Height)));
            CellParagraphs(source).Select(p => p.Formatting).Should().Equal(sourceFormatting);
            CellParagraphs(source).Should().OnlyContain(p => !p.Formatting.LineSpacingIsSet);
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData(LineSpacingRule.Multiple, 1)]
    [InlineData(LineSpacingRule.Multiple, 1.15)]
    [InlineData(LineSpacingRule.Exact, 32)]
    [InlineData(LineSpacingRule.AtLeast, 32)]
    public async Task AuthoredCellRulesAreIndependentOfImportedApplicationDefaults(LineSpacingRule rule, double value)
    {
        (await HeadlessUiThread.Run(() =>
        {
            static DocumentView View(LineSpacingRule rule, double value, bool application)
            {
                var doc = Read("01-banded-rows-header");
                doc.UseWordApplicationDefaultLineSpacing = application;
                foreach (var p in CellParagraphs(doc))
                    p.Formatting = p.Formatting with
                    {
                        LineRule = rule, LineSpacing = rule == LineSpacingRule.Multiple ? value : 1,
                        LineHeightPt = rule == LineSpacingRule.Multiple ? 0 : value, LineSpacingIsSet = true,
                    };
                return Layout(doc);
            }
            var actual = View(rule, value, true);
            var expected = View(rule, value, false);
            actual.TableCellRects.Select(c => c.Rect.Height).Should()
                .Equal(expected.TableCellRects.Select(c => c.Rect.Height));
        })).Should().BeTrue();
    }

    [Fact]
    public async Task UnbackedNativeCellsRetainTheirNaturalSingleLineBand()
    {
        (await HeadlessUiThread.Run(() =>
        {
            static (DocumentView View, int Block) View(bool explicitSingle)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Preserved.DocumentDefaults.Should().BeNull();
                var table = Table.Create(2, 1);
                foreach (var row in table.Rows)
                {
                    var p = row.Cells[0].Paragraphs[0];
                    p.Runs.Add(new Run("Age"));
                    p.Formatting = p.Formatting with { LineSpacing = explicitSingle ? 1 : 1.15, LineSpacingIsSet = explicitSingle };
                }
                doc.Blocks.Add(table);
                return (Layout(doc), 0);
            }
            var actual = View(false).View;
            var expected = View(true).View;
            actual.GetPlacedForBlock(0).Should().Equal(expected.GetPlacedForBlock(0));
            actual.TableCellRects.Should().Equal(expected.TableCellRects);
        })).Should().BeTrue();
    }

    private static TextDocument Read(string fixture)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        using var stream = File.OpenRead(Path.Combine(root, "freew", "FreeW.App.Avalonia.Tests", "Fixtures", "TableLineSpacing", fixture + ".docx"));
        return DocxReader.Read(stream);
    }

    private static IEnumerable<Paragraph> CellParagraphs(TextDocument document) =>
        document.Blocks.OfType<Table>().SelectMany(t => t.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Paragraphs);

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(1000, 3000)); view.Arrange(new Rect(0, 0, 1000, 3000));
        return view;
    }
}
