using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Theme tint values measured from Excel (Interior.ThemeColor + TintAndShade through COM, current Office theme).</summary>
public class ExcelThemeTintParityTests
{
    [Theory]
    [InlineData(WorkbookThemeColorSlot.Accent1, 0.4, 68, 179, 225)]
    [InlineData(WorkbookThemeColorSlot.Accent1, -0.5, 11, 48, 64)]
    [InlineData(WorkbookThemeColorSlot.Accent2, -0.5, 126, 53, 14)]
    [InlineData(WorkbookThemeColorSlot.Accent2, 0.8, 251, 226, 213)]
    [InlineData(WorkbookThemeColorSlot.Accent3, 0.4, 71, 211, 89)]
    [InlineData(WorkbookThemeColorSlot.Accent4, -0.25, 12, 118, 158)]
    [InlineData(WorkbookThemeColorSlot.Accent5, 0.2, 203, 61, 189)]
    [InlineData(WorkbookThemeColorSlot.Accent6, 0.6, 181, 230, 162)]
    [InlineData(WorkbookThemeColorSlot.Dark2, 0.4, 45, 125, 206)]
    [InlineData(WorkbookThemeColorSlot.Light2, -0.25, 173, 173, 173)]
    public void ThemeTint_MatchesExcelIntegerHlsMath(WorkbookThemeColorSlot slot, double tint, int r, int g, int b)
    {
        var color = WorkbookTheme.Office.ResolveColor(slot, tint);

        color.Should().Be(new CellColor((byte)r, (byte)g, (byte)b));
    }

    [Fact]
    public void OfficeTheme_DefaultsMatchCurrentExcelOfficeTheme()
    {
        var theme = WorkbookTheme.Office;

        theme.GetColor(WorkbookThemeColorSlot.Dark2).Should().Be(new CellColor(14, 40, 65));
        theme.GetColor(WorkbookThemeColorSlot.Light2).Should().Be(new CellColor(232, 232, 232));
        theme.GetColor(WorkbookThemeColorSlot.Hyperlink).Should().Be(new CellColor(70, 120, 134));
        theme.GetColor(WorkbookThemeColorSlot.FollowedHyperlink).Should().Be(new CellColor(150, 96, 125));
        theme.MinorFontName.Should().Be("Aptos Narrow");
    }
}
