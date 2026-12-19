using FreeX.Core.Calc;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class DrawingClipboardTextLayoutTests
{
    [Fact]
    public void TextBoxProjection_RetainsAuthoredFormattingAndRotation()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet");
        var textBox = new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Text = "First\nSecond",
            TextFontSizePoints = 22,
            TextBold = true,
            TextItalic = true,
            RotationDegrees = 90,
            TextHAlign = DrawingShapeTextHAlign.Right
        };
        var bounds = ViewportService.CreateTextBoxDrawingBounds(textBox, workbook.Theme, 0, 0, 88, 48);
        bounds.Text.Should().Be(textBox.Text);
        bounds.RotationDegrees.Should().Be(90);
        bounds.TextBoxStyle!.FontSizePoints.Should().Be(22);
        bounds.TextBoxStyle.Bold.Should().BeTrue();
        bounds.TextBoxStyle.Italic.Should().BeTrue();
        bounds.TextBoxStyle.HorizontalAlignment.Should().Be(DrawingShapeTextHAlign.Right);
    }
}
