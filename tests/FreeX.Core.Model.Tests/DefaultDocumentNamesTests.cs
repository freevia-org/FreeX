using System.Globalization;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DefaultDocumentNamesTests
{
    [Theory]
    [InlineData("en-US", "Book", "Sheet")]
    [InlineData("en-GB", "Book", "Sheet")]
    [InlineData("de-DE", "Mappe", "Tabelle")]
    [InlineData("de-CH", "Mappe", "Tabelle")]
    [InlineData("fr-FR", "Classeur", "Feuil")]
    [InlineData("fr-CA", "Classeur", "Feuil")]
    [InlineData("es-MX", "Libro", "Hoja")]
    [InlineData("it-IT", "Cartel", "Foglio")]
    [InlineData("pt-PT", "Livro", "Folha")]
    [InlineData("pt-BR", "Pasta", "Planilha")]
    [InlineData("nl-BE", "Map", "Blad")]
    [InlineData("pl-PL", "Zeszyt", "Arkusz")]
    [InlineData("hu-HU", "Munkafüzet", "Munka")]
    [InlineData("sr-Latn-RS", "Knjiga", "List")]
    [InlineData("sr-Cyrl-RS", "Књига", "Лист")]
    [InlineData("ja-JP", "Book", "Sheet")]
    public void GetPrefixes_MatchesLocalizedExcel(string culture, string workbook, string sheet)
    {
        DefaultDocumentNames.GetPrefixes(CultureInfo.GetCultureInfo(culture))
            .Should().Be((workbook, sheet));
    }

    [Fact]
    public void Names_FollowCurrentUiCulture()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");

            DefaultDocumentNames.Workbook(1).Should().Be("Mappe1");
            DefaultDocumentNames.Sheet(2).Should().Be("Tabelle2");
            DefaultDocumentNames.FirstAvailableSheetName(name => name != "Tabelle1").Should().Be("Tabelle2");
            DefaultDocumentNames.IsDefaultSheetName("Tabelle12").Should().BeTrue();
            DefaultDocumentNames.IsDefaultSheetName("Sheet3").Should().BeTrue();
            DefaultDocumentNames.IsDefaultSheetName("Tabelle").Should().BeFalse();
            DefaultDocumentNames.IsDefaultSheetName("Budget").Should().BeFalse();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
