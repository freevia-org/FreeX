using System.Text.RegularExpressions;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The <c>xsd:boolean</c> lexical space (<c>1</c>/<c>true</c>/<c>0</c>/<c>false</c>) is parsed once, by
/// <c>OoxmlBooleanLexical</c>. These files were migrated off hand-written <c>is "1" or "true"</c> literals and
/// private <c>ReadNullableBool</c> copies; this contract fails if the literal pattern returns in them.
/// </summary>
public sealed class OoxmlBooleanLexicalAdoptionContractTests
{
    private static readonly string[] MigratedFiles =
    [
        "freep/FreeP.Core.IO/PptxPackageReader.cs",
        "freep/FreeP.Core.IO/PptxChartReader.cs",
        "freew/FreeW.Core.Model/RunTextEffectsCodec.cs",
        "src/FreeX.Core.IO/XlsxChartDataLabelReader.cs",
        "src/FreeX.Core.IO/XlsxChartTrendlineErrorBarReader.cs",
        "src/FreeX.Core.IO/XlsxNamedCellStyleCodec.cs",
    ];

    [Fact]
    public void MigratedFilesDoNotReintroduceHandWrittenBooleanLiterals()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var literal = new Regex(
            @"is\s+""1""\s+or\s+""true""|==\s*""1""\s*\|\|\s*\w+\s*==\s*""true""|""1""\s+or\s+""true""\s*=>|ReadNullableBool\s*\(string",
            RegexOptions.CultureInvariant);

        var offenders = MigratedFiles
            .Where(relative => literal.IsMatch(File.ReadAllText(Path.Combine(root, relative))))
            .ToList();

        offenders.Should().BeEmpty(
            "OOXML boolean attributes are parsed through Free.Shared.Opc.OoxmlBooleanLexical (IsTrue/TryParse)");
    }

    [Fact]
    public void MigratedFilesUseTheSharedLexical()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");

        foreach (var relative in MigratedFiles)
            File.ReadAllText(Path.Combine(root, relative)).Should().Contain("OoxmlBooleanLexical.", relative);
    }
}
