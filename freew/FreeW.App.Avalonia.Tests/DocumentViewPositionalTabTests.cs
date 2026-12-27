using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPositionalTabTests
{
    [Theory]
    [InlineData(PositionalTabAlignment.Center, PositionalTabRelativeTo.Margin, 432)]
    [InlineData(PositionalTabAlignment.Right, PositionalTabRelativeTo.Margin, 744)]
    [InlineData(PositionalTabAlignment.Center, PositionalTabRelativeTo.Indent, 408)]
    [InlineData(PositionalTabAlignment.Right, PositionalTabRelativeTo.Indent, 648)]
    public async Task BodyPositionsTextAndLeaderAgainstReference(PositionalTabAlignment alignment,
        PositionalTabRelativeTo reference, double anchor)
    {
        IReadOnlyList<(char Ch, double X, double W)>? glyphs = null;
        IReadOnlyList<(double X1, double X2, double Y, double LineHeight, TabLeader Leader)>? leaders = null;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph
            {
                Formatting = new ParagraphFormatting
                {
                    IndentLeftPt = 36, IndentRightPt = 72,
                    TabStops = [new TabStop(120, TabStopAlignment.Left)]
                }
            };
            paragraph.Runs.Add(new Run("A"));
            paragraph.Runs.Add(new Run("\t") { PositionalTab = new(alignment, reference, TabLeader.Dots) });
            paragraph.Runs.Add(new Run("Value"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            glyphs = view.GetBodyTabPlaced(0);
            leaders = view.TabLeaderSpans;
        });
        Assert.True(ran);
        var following = glyphs!.SkipWhile(g => g.Ch != '\t').Skip(1).ToArray();
        Assert.Equal("Value", new string(following.Select(g => g.Ch).ToArray()));
        var start = following.First().X;
        var end = following.Last().X + following.Last().W;
        var actual = alignment switch
        {
            PositionalTabAlignment.Center => (start + end) / 2,
            PositionalTabAlignment.Right => end,
            _ => start
        };
        Assert.InRange(Math.Abs(actual - anchor), 0, 2);
        var leader = Assert.Single(leaders!);
        Assert.Equal(TabLeader.Dots, leader.Leader);
        Assert.InRange(Math.Abs(leader.X2 - start), 0, 2);
        Assert.True(leader.X2 > leader.X1);
    }
}
