using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// TableStyleMedium9 draws from the workbook's accent 1: with the Office 2007 theme Excel paints its
/// first band B9CDE5 (accent tint 0.6), the next DCE6F1 (tint 0.8), with thin white lines.
/// </summary>
public sealed class TableStyleMedium9BandingTests
{
    [Fact]
    public void Medium9_UsesTheWorkbookAccent_LikeExcel()
    {
        var theme = WorkbookTheme.Office with
        {
            Colors = new Dictionary<WorkbookThemeColorSlot, CellColor>
            {
                [WorkbookThemeColorSlot.Accent1] = new(0x4F, 0x81, 0xBD),
            },
        };

        var banding = StructuredTableStyleBandingResolver.Resolve("TableStyleMedium9", theme);

        banding.HeaderFill.Should().Be(new CellColor(0x4F, 0x81, 0xBD));
        banding.OddRowFill.Should().Be(new CellColor(0xB9, 0xCD, 0xE5));
        banding.EvenRowFill.Should().Be(new CellColor(0xDC, 0xE6, 0xF2));
        banding.HeaderFontColor.Should().Be(CellColor.White);
        banding.Border.Should().Be(CellColor.White);
    }
}
