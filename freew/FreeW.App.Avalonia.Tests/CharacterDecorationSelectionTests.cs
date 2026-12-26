using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CharacterDecorationSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task DecorationsRespectNestedCellSelection() => Session.Dispatch(() =>
    {
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0] = new TableCell("ABCDE");
        var outer = Table.Create(1, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(nested);
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var body = new Paragraph("Unrelated body");
        document.Blocks.Add(body);
        document.Blocks.Add(outer);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        var stops = view.NestedCaretStopsForTest.ToArray();
        Assert.True(view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "ABCDE" && s.Offset == 1).Point));
        Assert.True(view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "ABCDE" && s.Offset == 4).Point, true));
        view.SetCharacterShading("#FFF2CC", ShadingPattern.Solid);
        var formats = nested.Rows[0].Cells[0].Paragraphs[0].Runs.SelectMany(r => r.Text.Select(_ => r.Formatting)).ToArray();
        Assert.Equal(5, formats.Length);
        for (var i = 0; i < formats.Length; i++)
            Assert.Equal(i is >= 1 and < 4 ? "#FFF2CC" : null, formats[i].CharacterShadingHex);
        Assert.All(body.Runs, r => Assert.Null(r.Formatting.CharacterShadingHex));
        view.Undo();
        Assert.All(nested.Rows[0].Cells[0].Paragraphs[0].Runs, r => Assert.Null(r.Formatting.CharacterShadingHex));
    }, CancellationToken.None);

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task DecorationsRespectTheActiveStoryAndUndo(string story) => Session.Dispatch(() =>
    {
        var paragraph = new Paragraph { Runs = {
            new Run("ab", RunFormatting.Default with { Bold = true }),
            new Run("cdef", RunFormatting.Default with { Italic = true })
        } };
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var body = new Paragraph("Unrelated body");
        document.Blocks.Add(body);
        if (story == "cell")
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs[0] = paragraph;
            document.Blocks.Add(table);
        }
        else
        {
            var slot = new HeaderFooter { Paragraphs = { paragraph } };
            if (story == "footer") document.Footer = slot; else document.Header = slot;
        }

        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        if (story == "cell") view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 4);
        else
        {
            view.PlaceCaretInHeaderFooter(story == "footer", 0, 1);
            for (var i = 0; i < 3; i++)
            {
                var args = new KeyEventArgs { Key = Key.Right, KeyModifiers = KeyModifiers.Shift, RoutedEvent = DocumentView.KeyDownEvent };
                view.RaiseKeyDownForContextMenuTests(args);
                Assert.True(args.Handled);
            }
        }
        Assert.Equal("bcd", view.SelectedText);
        view.SetCharacterBorder(new ParagraphBorder("#0070C0", 1.5));
        view.SetCharacterShading("#FFF2CC", ShadingPattern.Solid);
        var chars = paragraph.Runs.SelectMany(run => run.Text.Select(_ => run.Formatting)).ToArray();
        Assert.Equal(6, chars.Length);
        for (var i = 0; i < chars.Length; i++)
        {
            Assert.Equal(i is >= 1 and < 4, chars[i].CharacterBorder is not null);
            Assert.Equal(i is >= 1 and < 4 ? "#FFF2CC" : null, chars[i].CharacterShadingHex);
            Assert.Equal(i < 2, chars[i].Bold);
            Assert.Equal(i >= 2, chars[i].Italic);
        }
        Assert.All(body.Runs, run => Assert.Null(run.Formatting.CharacterBorder));
        view.Undo();
        Assert.All(paragraph.Runs, run => Assert.Null(run.Formatting.CharacterShadingHex));
        view.Undo();
        Assert.All(paragraph.Runs, run => Assert.Null(run.Formatting.CharacterBorder));
        Assert.False(view.CanUndo);
    }, CancellationToken.None);
}
