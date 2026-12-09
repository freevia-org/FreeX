using System.Globalization;
using FluentAssertions;
using FreeX.App.Avalonia.Ribbon;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// The shared declarative ribbon is authored in English; only tab headers used to be localized, so
/// every group, button and menu stayed English in every UI language (seen on macOS in German).
/// </summary>
public sealed class RibbonDefinitionLocalizationTests
{
    [Fact]
    public void GermanUiCulture_LocalizesGroupsLabelsAndMenus()
    {
        var home = BuildHomeTab("de-DE");

        home.Header.Should().Be("Start");
        home.Groups.Select(group => group.Header).Should().Contain(["Zwischenablage", "Schriftart", "Ausrichtung", "Zahl"]);
        home.Groups.SelectMany(group => group.Controls).Select(control => control.Label)
            .Should().Contain(["Einfügen", "Ausschneiden", "Kopieren", "Dezimalstelle hinzufügen"]);
    }

    [Fact]
    public void EnglishUiCulture_KeepsDefinitionText()
    {
        var home = BuildHomeTab("en-US");

        home.Groups.Select(group => group.Header).Should().Contain(["Clipboard", "Font", "Alignment", "Number"]);
        home.Groups.SelectMany(group => group.Controls).Select(control => control.Label)
            .Should().Contain(["Paste", "Cut", "Copy", "Increase Decimal"]);
    }

    private static Free.Shared.Ribbon.RibbonTab BuildHomeTab(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            return AvaloniaRibbonComposition.BuildDefinition().Tabs.Single(tab => tab.Id == "HomeTab");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
