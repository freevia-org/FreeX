using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellCharacterFormattingTests
{
    [Fact]
    public async Task ConditionalBoldSelection_TogglesOffAndSurvivesUndoRedo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Styles["Conditional"] = new DocumentStyle
            {
                Id = "Conditional", Name = "Conditional", Type = StyleType.Table,
                PreservedTableStyleXml = """
                    <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:tblStylePr w:type="firstRow"><w:rPr><w:b/></w:rPr></w:tblStylePr>
                    </w:style>
                    """
            };
            var table = Table.Create(1, 1);
            table.TableStyleId = "Conditional";
            table.Formatting = table.Formatting with { HeaderRow = true };
            table.Rows[0].Cells[0] = new TableCell("alpha");
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 2000));
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            for (var i = 0; i < 5; i++) view.SimulateKeyForTest(Key.Right, shift: true);
            view.ToggleBold();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.All(paragraph.Runs, run => Assert.True(run.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Bold)));
            view.Undo();
            paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.All(paragraph.Runs, run => Assert.False(run.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Bold)));
            view.Redo();
            paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.All(paragraph.Runs, run => Assert.True(run.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Bold)));
        });
        Assert.True(ran);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CellSelectionFormatsOnlySelectedText(bool proofing)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("alpha beta");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 2000));
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            for (var i = 0; i < 5; i++) view.SimulateKeyForTest(Key.Right, shift: true);
            if (proofing) view.SetProofingLanguage("fr-FR"); else view.ToggleBold();
            var formats = paragraph.Runs.SelectMany(r => r.Text.Select(_ => r.Formatting)).ToArray();
            Assert.All(formats.Take(5), f => Assert.True(proofing ? f.LanguageTag == "fr-FR" : f.Bold));
            Assert.All(formats.Skip(5), f => Assert.False(proofing ? f.LanguageTag == "fr-FR" : f.Bold));
            view.Undo();
            Assert.All(paragraph.Runs, r => Assert.False(proofing ? r.Formatting.LanguageTag == "fr-FR" : r.Formatting.Bold));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task CollapsedCellFormattingAppliesToTypedText()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("ab");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.PlaceCaretInCell(0, 0, 0, 0, 1);
            view.ToggleBold();
            view.InsertText("X");
            Assert.Equal("aXb", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, r => r.Text.Contains('X') && r.Formatting.Bold);
        });
        Assert.True(ran);
    }
}
