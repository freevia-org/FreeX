namespace FreeX.App.Presentation.Backstage;

public sealed record FreeXBackstageTemplateEntry(string Name, string Path, string AutomationId);

public sealed record FreeXBackstageNewPanePlan(
    string TitleKey,
    string BlankWorkbookLabelKey,
    string BlankWorkbookTooltipKey,
    string BlankWorkbookAutomationId,
    string PersonalTemplatesSectionKey,
    string PersonalTemplatesListAutomationId,
    string NoPersonalTemplatesKey,
    string EmptyStateAutomationId);

/// <summary>
/// Excel's File &gt; New page: a Blank workbook card followed by the user's own templates. Online
/// template search is out of scope (no external template service), so the page lists the .xltx/.xltm
/// files in the same personal-template folders Excel reads. Opening one creates an untitled workbook
/// from it through the normal open path, as Excel does.
/// </summary>
public static class FreeXBackstageNewPanePlanner
{
    public const string BlankWorkbookAutomationId = "BackstageNewBlankWorkbookButton";
    public const string TemplateAutomationId = "BackstageNewTemplateButton";
    public const int MaximumTemplates = 200;

    private static readonly string[] TemplateExtensions = [".xltx", ".xltm", ".xlt"];

    public static FreeXBackstageNewPanePlan Build() =>
        new(
            TitleKey: "Common_New",
            BlankWorkbookLabelKey: "MainWindow_Text_BlankWorkbook",
            BlankWorkbookTooltipKey: "MainWindow_TooltipTitle_BlankWorkbook",
            BlankWorkbookAutomationId: BlankWorkbookAutomationId,
            PersonalTemplatesSectionKey: "Backstage_New_PersonalTemplates",
            PersonalTemplatesListAutomationId: "BackstageNewPersonalTemplatesList",
            NoPersonalTemplatesKey: "Backstage_New_NoPersonalTemplates",
            EmptyStateAutomationId: "BackstageNewEmptyState");

    /// <summary>
    /// The folders Excel reads personal templates from, most specific first:
    /// Documents\Custom Office Templates (Excel's default personal templates location) and the classic
    /// %APPDATA%\Microsoft\Templates on Windows; the Office group container on macOS; ~/Templates elsewhere.
    /// </summary>
    public static IReadOnlyList<string> ResolvePersonalTemplateFolders(
        bool isWindows,
        bool isMacOS,
        string? documentsFolder,
        string? applicationDataFolder,
        string? userProfileFolder)
    {
        var folders = new List<string>();

        void Add(string? root, params string[] parts)
        {
            if (string.IsNullOrWhiteSpace(root))
                return;

            var path = System.IO.Path.Combine([root, .. parts]);
            if (!folders.Contains(path, StringComparer.OrdinalIgnoreCase))
                folders.Add(path);
        }

        if (isWindows)
        {
            Add(documentsFolder, "Custom Office Templates");
            Add(applicationDataFolder, "Microsoft", "Templates");
        }
        else if (isMacOS)
        {
            Add(userProfileFolder, "Library", "Group Containers", "UBF8T346G9.Office", "User Content", "Templates");
            Add(documentsFolder, "Custom Office Templates");
        }
        else
        {
            Add(userProfileFolder, "Templates");
            Add(documentsFolder, "Custom Office Templates");
        }

        return folders;
    }

    public static IReadOnlyList<string> ResolvePersonalTemplateFolders() =>
        ResolvePersonalTemplateFolders(
            OperatingSystem.IsWindows(),
            OperatingSystem.IsMacOS(),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public static bool IsTemplatePath(string path) =>
        TemplateExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Template files directly inside <paramref name="folders"/>, sorted by name like Excel's Personal
    /// list. Office lock files (~$name) and duplicates are skipped; unreadable folders are ignored.
    /// </summary>
    public static IReadOnlyList<FreeXBackstageTemplateEntry> BuildPersonalTemplates(
        IEnumerable<string> folders,
        Func<string, IEnumerable<string>> enumerateFiles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var templates = new List<FreeXBackstageTemplateEntry>();
        foreach (var folder in folders)
        {
            IEnumerable<string> files;
            try
            {
                files = enumerateFiles(folder).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                continue;
            }

            foreach (var file in files)
            {
                var fileName = System.IO.Path.GetFileName(file);
                if (!IsTemplatePath(file) || fileName.StartsWith("~$", StringComparison.Ordinal) || !seen.Add(file))
                    continue;

                templates.Add(new FreeXBackstageTemplateEntry(
                    System.IO.Path.GetFileNameWithoutExtension(file),
                    file,
                    TemplateAutomationId));
            }
        }

        return templates
            .OrderBy(template => template.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(template => template.Path, StringComparer.OrdinalIgnoreCase)
            .Take(MaximumTemplates)
            .ToArray();
    }

    /// <summary>Reads the personal templates from disk; a missing folder simply contributes nothing.</summary>
    public static IReadOnlyList<FreeXBackstageTemplateEntry> BuildPersonalTemplates() =>
        BuildPersonalTemplates(
            ResolvePersonalTemplateFolders(),
            folder => Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder)
                : []);
}
