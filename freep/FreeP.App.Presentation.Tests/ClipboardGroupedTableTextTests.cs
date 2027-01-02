using FreeP.App.Compositor;
using Free.Shared.Drawing;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class ClipboardGroupedTableTextTests
{
    [Fact]
    public void ExtractText_WalksNestedGroupsAndQuotesTableCells()
    {
        static TextBody Body(string text) => new()
        {
            Paragraphs = { new Paragraph { Runs = { new Run { Text = text } } } }
        };

        var table = new TableShape
        {
            Rows = { new TableRow { Cells =
            {
                new TableCell { TextBody = Body("A\tB") },
                new TableCell { TextBody = Body("hidden"), HMerge = true },
                new TableCell { TextBody = Body("say \"hi\"") }
            } } }
        };
        var group = new SlideShape { Kind = SlideShapeKind.Group };
        var nested = new SlideShape { Kind = SlideShapeKind.Group };
        nested.Children.Add(new SlideShape { Kind = SlideShapeKind.Table, Table = table });
        group.Children.Add(new SlideShape { TextBody = Body("Heading") });
        group.Children.Add(nested);

        Assert.Equal("Heading" + Environment.NewLine + Environment.NewLine +
            "\"A\tB\"\t\t\"say \"\"hi\"\"\"", PresentationClipboardContentFactory.ExtractText([group]));
    }
}
