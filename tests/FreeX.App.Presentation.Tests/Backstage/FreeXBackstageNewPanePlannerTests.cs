using FluentAssertions;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Presentation.Tests.Backstage;

public sealed class FreeXBackstageNewPanePlannerTests
{
    [Fact]
    public void Build_DescribesExcelsNewPage()
    {
        var plan = FreeXBackstageNewPanePlanner.Build();

        plan.TitleKey.Should().Be("Common_New");
        plan.BlankWorkbookLabelKey.Should().Be("MainWindow_Text_BlankWorkbook");
        plan.BlankWorkbookAutomationId.Should().Be("BackstageNewBlankWorkbookButton");
        plan.PersonalTemplatesSectionKey.Should().Be("Backstage_New_PersonalTemplates");
        plan.NoPersonalTemplatesKey.Should().Be("Backstage_New_NoPersonalTemplates");
    }

    [Fact]
    public void ResolvePersonalTemplateFolders_UsesExcelsWindowsLocations()
    {
        var folders = FreeXBackstageNewPanePlanner.ResolvePersonalTemplateFolders(
            isWindows: true,
            isMacOS: false,
            documentsFolder: "docs",
            applicationDataFolder: "appdata",
            userProfileFolder: "home");

        folders.Should().Equal(
            Path.Combine("docs", "Custom Office Templates"),
            Path.Combine("appdata", "Microsoft", "Templates"));
    }

    [Fact]
    public void ResolvePersonalTemplateFolders_UsesOfficeGroupContainerOnMac_AndSkipsMissingRoots()
    {
        FreeXBackstageNewPanePlanner.ResolvePersonalTemplateFolders(
                isWindows: false,
                isMacOS: true,
                documentsFolder: null,
                applicationDataFolder: null,
                userProfileFolder: "home")
            .Should().Equal(Path.Combine("home", "Library", "Group Containers", "UBF8T346G9.Office", "User Content", "Templates"));

        FreeXBackstageNewPanePlanner.ResolvePersonalTemplateFolders(false, false, "", null, "home")
            .Should().Equal(Path.Combine("home", "Templates"));
    }

    [Fact]
    public void BuildPersonalTemplates_ListsOnlyTemplates_SortedByName_WithoutLockFilesOrDuplicates()
    {
        var a = Path.Combine("one", "Zeta budget.xltx");
        var b = Path.Combine("one", "alpha invoice.xltm");
        var c = Path.Combine("two", "Legacy.xlt");
        var files = new Dictionary<string, string[]>
        {
            ["one"] = [a, b, Path.Combine("one", "notes.xlsx"), Path.Combine("one", "~$Zeta budget.xltx")],
            ["two"] = [c, a],
        };

        var templates = FreeXBackstageNewPanePlanner.BuildPersonalTemplates(
            ["one", "two", "missing"],
            folder => files.TryGetValue(folder, out var list) ? list : throw new DirectoryNotFoundException());

        templates.Select(template => template.Name)
            .Should().Equal("alpha invoice", "Legacy", "Zeta budget");
        templates.Select(template => template.Path).Should().Equal(b, c, a);
        templates.Should().OnlyContain(template =>
            template.AutomationId == FreeXBackstageNewPanePlanner.TemplateAutomationId);
    }

    [Fact]
    public void BuildPersonalTemplates_IgnoresUnreadableFolders()
    {
        FreeXBackstageNewPanePlanner.BuildPersonalTemplates(
                ["locked"],
                _ => throw new UnauthorizedAccessException())
            .Should().BeEmpty();
    }

    [Fact]
    public void BuildPersonalTemplates_ReadsTemplatesFromDisk()
    {
        var folder = Path.Combine(Path.GetTempPath(), "freex-new-pane-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "Report.xltx"), string.Empty);
            File.WriteAllText(Path.Combine(folder, "Book.xlsx"), string.Empty);

            var templates = FreeXBackstageNewPanePlanner.BuildPersonalTemplates(
                [folder],
                Directory.EnumerateFiles);

            templates.Should().ContainSingle().Which.Name.Should().Be("Report");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
