using FreeP.App.Compositor;
using Free.Shared.Drawing;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Avalonia.Tests;

public sealed class GroupedTableClipboardProjectionTests
{
    [Fact]
    public void ClipboardProjection_PreservesGroupedTableText()
    {
        var table = new TableShape();
        table.Rows.Add(new TableRow { Cells =
        {
            new TableCell { TextBody = new TextBody
            {
                Paragraphs = { new Paragraph { Runs = { new Run { Text = "Left" } } } }
            } },
            new TableCell { TextBody = new TextBody
            {
                Paragraphs = { new Paragraph { Runs = { new Run { Text = "Right" } } } }
            } }
        } });
        var group = new SlideShape { Kind = SlideShapeKind.Group };
        group.Children.Add(new SlideShape { Kind = SlideShapeKind.Table, Table = table });
        var content = new PresentationClipboardContent(Text: PresentationClipboardContentFactory.ExtractText([group]));
        var projected = PresentationClipboardPlatformMapper.ToPlatformContent(content);

        Assert.Equal("Left\tRight", projected.Text);
        Assert.Equal(projected.Text, PresentationClipboardPlatformMapper.FromPlatformContent(projected).Text);
    }
}
