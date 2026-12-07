using System.Xml.Linq;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Presentation.Tests.DataAnalysis;

public sealed class DataAnalysisDialogSchemaTests
{
    [Fact]
    public void EveryDialogStringKey_ExistsInNeutralResxWithSameEnglishText()
    {
        var resx = Path.Combine(FindRepoRoot(), "src", "FreeX.App.Localization", "Resources", "Strings.resx");
        var values = XDocument.Load(resx).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? string.Empty, StringComparer.Ordinal);

        foreach (var (key, english) in DataAnalysisDialogSchema.AllStrings().Distinct())
        {
            Assert.True(values.TryGetValue(key, out var actual), $"Missing resx key {key}");
            Assert.Equal(english, actual);
        }
    }

    [Fact]
    public void EveryTool_HasInputAndOutputRows()
    {
        foreach (var tool in DataAnalysisToolCatalog.Tools)
        {
            var controls = DataAnalysisDialogSchema.Build(tool.Kind);
            Assert.NotEmpty(controls);
            Assert.Contains(controls, c => c.Id == DataAnalysisDialogSchema.OutputRange);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FreeX.sln")) && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
