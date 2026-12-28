using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedProofingLanguageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProofingTargetsNestedTextAndUndoes(bool select)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "alpha beta";
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(text);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == text && s.Offset == (select ? 0 : 2));
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            if (select)
                for (var i = 0; i < 5; i++) view.SimulateKeyForTest(Key.Right, shift: true);

            view.SetProofingLanguage("fr-FR");
            var languages = paragraph.Runs.SelectMany(r => r.Text.Select(_ => r.Formatting.LanguageTag)).ToArray();
            Assert.All(languages.Take(5), language => Assert.Equal("fr-FR", language));
            Assert.All(languages.Skip(5), language => Assert.Null(language));
            view.Undo();
            Assert.All(paragraph.Runs, run => Assert.Null(run.Formatting.LanguageTag));
        });
        Assert.True(ran);
    }
}
