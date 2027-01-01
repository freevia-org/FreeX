using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NonBodyClearFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData("header", true)]
    [InlineData("footer", false)]
    [InlineData("cell", true)]
    [InlineData("cell", false)]
    [InlineData("nested", true)]
    [InlineData("nested", false)]
    [InlineData("shape", true)]
    [InlineData("shape", false)]
    public Task ClearFormattingUnlinksOnlyTheActiveStoryAndRestoresOnUndoAndRejection(string story, bool selected) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph { Runs = { new Run("Body") { StyleId = "Strong" } } };
            document.Blocks.Add(body);
            var paragraph = new Paragraph { Runs = { new Run("abcdef") { StyleId = "Emphasis" } } };
            var table = Table.Create(1, 1);
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            switch (story)
            {
                case "header":
                case "footer":
                    var slot = new HeaderFooter { Paragraphs = { paragraph } };
                    if (story == "header") document.Header = slot; else document.Footer = slot;
                    break;
                case "cell":
                    table.Rows[0].Cells[0].Paragraphs[0] = paragraph;
                    document.Blocks.Add(table);
                    break;
                case "nested":
                    var outer = Table.Create(1, 1);
                    table.Rows[0].Cells[0].Paragraphs[0] = paragraph;
                    outer.Rows[0].Cells[0].NestedTables.Add(table);
                    document.Blocks.Add(outer);
                    break;
                case "shape":
                    shape.TextParagraphs.Add(paragraph);
                    document.Blocks.Add(new Paragraph { Runs = { new Run("") { Shape = shape } } });
                    break;
            }
            document.TrackRevisions = true;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 2000));
            if (story is "header" or "footer")
            {
                view.PlaceCaretInHeaderFooter(story == "footer", 0, 1);
                if (selected)
                    for (var i = 0; i < 3; i++)
                    {
                        var args = new KeyEventArgs { Key = Key.Right, KeyModifiers = KeyModifiers.Shift, RoutedEvent = DocumentView.KeyDownEvent };
                        view.RaiseKeyDownForContextMenuTests(args);
                        Assert.True(args.Handled);
                    }
            }
            else if (story == "cell")
                view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, selected ? 4 : 1);
            else if (story == "nested")
            {
                var stops = view.NestedCaretStopsForTest.ToArray();
                Assert.True(view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abcdef" && s.Offset == 1).Point));
                if (selected)
                    Assert.True(view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abcdef" && s.Offset == 4).Point, true));
            }
            else
            {
                view.SelectFloating(1, 0);
                Assert.True(view.EnterSelectedShapeTextEditing());
                if (selected) Assert.True(view.SelectShapeTextRangeForTest(0, 1, 4));
                else view.SetShapeParagraphSelectionForTest(0, 1, 0, 1);
            }

            Paragraph Current() => story switch
            {
                "header" => document.Header!.Paragraphs[0],
                "footer" => document.Footer!.Paragraphs[0],
                "cell" => ((Table)document.Blocks[1]).Rows[0].Cells[0].Paragraphs[0],
                "nested" => ((Table)document.Blocks[1]).Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0],
                _ => ((Paragraph)document.Blocks[1]).Runs[0].Shape!.TextParagraphs[0]
            };

            view.ClearFormatting();
            var cleared = Current();
            var chars = cleared.Runs.SelectMany(run => run.Text.Select(_ => run)).ToArray();
            Assert.Equal(6, chars.Length);
            for (var i = 0; i < chars.Length; i++)
            {
                var affected = !selected || i is >= 1 and < 4;
                Assert.Equal(affected ? null : "Emphasis", chars[i].StyleId);
                if (affected)
                {
                    Assert.True(chars[i].FormatRevision?.HasPreviousStyleId);
                    Assert.Equal("Emphasis", chars[i].FormatRevision?.PreviousStyleId);
                }
            }
            Assert.Equal("Strong", body.Runs[0].StyleId);
            view.Undo();
            Assert.All(Current().Runs, run => Assert.Equal("Emphasis", run.StyleId));
            view.Redo();
            TrackChanges.RejectAll(document);
            Assert.All(Current().Runs, run => Assert.Equal("Emphasis", run.StyleId));
        }, CancellationToken.None);
    [Fact]
    public Task ExistingRevisionRetainsStyleWhenTrackingIsOff() => Session.Dispatch(() =>
    {
        var paragraph = new Paragraph
        {
            Runs = { new Run("header")
            {
                StyleId = "Emphasis",
                FormatRevision = new FormatRevision(RunFormatting.Default, "Reviewer", null)
            } }
        };
        var document = TextDocument.CreateEmpty();
        document.Header = new HeaderFooter { Paragraphs = { paragraph } };
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.PlaceCaretInHeaderFooter(false, 0, 1);
        view.ClearFormatting();
        Assert.Null(paragraph.Runs[0].StyleId);
        Assert.Equal("Emphasis", paragraph.Runs[0].FormatRevision?.PreviousStyleId);
        TrackChanges.RejectAll(document);
        Assert.Equal("Emphasis", paragraph.Runs[0].StyleId);
    }, CancellationToken.None);

    [Fact]
    public Task LockedHeaderIsUnchanged() => Session.Dispatch(() =>
    {
        var paragraph = new Paragraph
        {
            BlockContentControl = BlockContentControl.GroupRegion() with { LockMode = ContentControlLockMode.ContentLocked },
            Runs = { new Run("locked") { StyleId = "Emphasis" } }
        };
        var document = TextDocument.CreateEmpty();
        document.Header = new HeaderFooter { Paragraphs = { paragraph } };
        document.TrackRevisions = true;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.PlaceCaretInHeaderFooter(false, 0, 1);
        view.ClearFormatting();
        Assert.Equal("Emphasis", paragraph.Runs[0].StyleId);
        Assert.Null(paragraph.Runs[0].FormatRevision);
        Assert.False(view.CanUndo);
    }, CancellationToken.None);

}
