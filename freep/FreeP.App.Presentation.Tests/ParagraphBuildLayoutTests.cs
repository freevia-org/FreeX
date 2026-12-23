using Free.Shared.Drawing;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class ParagraphBuildLayoutTests
{
    [Fact]
    public void BuildOverlaysKeepParagraphLayoutAndMaskOnlyOtherParagraphs()
    {
        var shape = new SlideShape
        {
            Fill = new ShapeFill.Solid(new ThemeAwareColor(new SrgbColor(40, 50, 60))),
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { BulletKind = BulletKind.Char, BulletChar = "•",
                    MarginLeftEmu = 40 * 9525, IndentEmu = -24 * 9525,
                    Runs = { new Run { Text = "First", FontSizePt = 24 } } },
                new Paragraph { Runs = { new Run { Text = "Second", FontSizePt = 18 } } },
                new Paragraph { Runs = { new Run { Text = "Third" } } }
            } }
        };
        var overlays = SlideShowAnimationBuildPlanner.CreateParagraphShapes(shape);
        Assert.Equal(3, overlays.Count);
        for (int selected = 0; selected < overlays.Count; selected++)
        {
            var overlay = overlays[selected];
            Assert.Null(overlay.Fill);
            Assert.Null(overlay.Outline);
            Assert.Null(overlay.Effects);
            var paragraphs = overlay.TextBody!.Paragraphs;
            Assert.Equal(3, paragraphs.Count);
            Assert.Equal(40 * 9525, paragraphs[0].MarginLeftEmu);
            for (int index = 0; index < paragraphs.Count; index++)
            {
                var run = paragraphs[index].Runs[0];
                Assert.Equal(shape.TextBody!.Paragraphs[index].Runs[0].Text, run.Text);
                if (index == selected)
                    Assert.Null(run.TextFill);
                else
                {
                    var fill = Assert.IsType<ShapeFill.Solid>(run.TextFill);
                    Assert.Equal((byte)0, fill.Color.Alpha);
                    Assert.Equal((byte)0, paragraphs[index].BulletColor!.Alpha);
                }
            }
        }
        Assert.All(shape.TextBody!.Paragraphs, paragraph => Assert.Null(paragraph.Runs[0].TextFill));
    }
}
