using Free.Shared.AppServices;
using Free.Shared.Shell;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Backstage;

public static class BackstagePaneSurfacePlanner
{
    public const string WindowAutomationId = "FreeWBackstageWindow";

    public static BackstagePaneComposerProfile ComposerProfile { get; } = new()
    {
        Metrics = BackstageVisualContract.Pane,
        PaneSpacing = 0,
        UseLinkActionRows = true,
        UseTextBlockActionContent = true,
        WrapPanesInScrollViewer = true,
    };

    public static BackstageHomePaneVisualMetrics HomePaneVisualMetrics { get; } =
        new(
            PaneMaxWidth: 720,
            HeadingFontSize: 26,
            HeadingBottomMargin: new(0, 0, 0, 18),
            DescriptionFontSize: 12,
            DescriptionBottomMargin: new(0, 0, 0, 16),
            SectionHeaderFontSize: 15,
            SectionHeaderMargin: new(0, 16, 0, 6),
            ActionFontSize: 14,
            DescriptionTextFontSize: 11,
            ActionRowMargin: new(0, 0, 0, 10),
            ActionDescriptionMargin: new(0, 2, 0, 0));

    public static BackstageAccountPaneVisualMetrics AccountPaneVisualMetrics { get; } =
        new(
            PaneMaxWidth: 640,
            HeadingFontSize: 26,
            HeadingBottomMargin: new(0, 0, 0, 18),
            DescriptionFontSize: 12,
            DescriptionBottomMargin: new(0, 0, 0, 16),
            SectionHeaderFontSize: 15,
            SectionHeaderMargin: new(0, 16, 0, 6),
            FieldLabelColumnWidth: 120,
            FieldFontSize: 12,
            FieldRowMargin: new(0, 2, 0, 2),
            OptionsFontSize: 13,
            OptionsMargin: new(0, 18, 0, 0));

    public static BackstageOpenPaneVisualMetrics OpenPaneVisualMetrics { get; } =
        new(
            PaneMaxWidth: 720,
            HeadingFontSize: 26,
            HeadingBottomMargin: new(0, 0, 0, 18),
            DescriptionFontSize: 12,
            DescriptionBottomMargin: new(0, 0, 0, 16),
            SearchWidth: 520,
            SearchMinWidth: 360,
            SearchHeight: 30,
            SearchMargin: new(0, 0, 0, 12),
            SearchPadding: new(8, 3, 8, 3),
            TabsWidth: 640,
            TabsMinHeight: 63,
            TabsMargin: new(0, 0, 0, 14),
            SectionHeaderFontSize: 15,
            SectionHeaderMargin: new(0, 16, 0, 6),
            ActionFontSize: 13,
            ActionDescriptionFontSize: 11,
            ActionRowMargin: new(0, 0, 0, 10),
            DescriptionMargin: new(0, 2, 0, 0),
            EmptyStateMargin: new(0, 8, 0, 12),
            AvaloniaTabContentWidth: 638,
            AvaloniaTabControlHeight: 24,
            AvaloniaTabHeight: 22,
            AvaloniaTabFontSize: 12,
            AvaloniaTabContentPadding: new(4, 3, 0, 0),
            AvaloniaActionHeight: 17);

    private const string OpenSearchAutomationName = "Search recent documents";
    private const string OpenSearchAutomationId = "OpenSearchBox";
    private const string OpenDocumentsTabLabel = "Documents";
    private const string OpenFoldersTabLabel = "Folders";
    private const string OpenEmptyDocumentsText = "No recent documents match this search.";
    private const string OpenEmptyFoldersText = "No recent folders match this search.";
    private const string OpenPlacesHeading = "Places";
    private const string OpenRecoveryHeading = "Recovery";
    private const string SaveAsFileNameHeading = "File name";
    private const string SaveAsTypeHeading = "Save as type";
    private const string SaveAsButtonLabel = "Save";
    private const string SaveAsFileNameAutomationId = "SaveAsSuggestedFileName";
    private const string SaveAsTypeAutomationId = "SaveAsSelectedExtension";

    public static BackstagePrintPaneSurfaceSpec BuildPrintPane(
        string displayName,
        PageSettings page,
        Action? print,
        Action? printPreview,
        BackstageDirectPrintCapability? directPrintCapability = null)
    {
        var effectiveDirectPrintCapability = directPrintCapability
            ?? (print is null
                ? BackstageDirectPrintCapability.Deferred()
                : BackstageDirectPrintCapability.NativeDialogAvailable(
                    "Direct native print is backed by the current host callback."));
        var plan = BackstagePrintPanePlanner.Build(displayName, page, effectiveDirectPrintCapability);

        return new BackstagePrintPaneSurfaceSpec(
            BackstageViewTextResources.Print.Title,
            plan.Description,
            plan.Fields,
            plan.Groups.Select(group => new BackstageSurfaceActionGroup(
                group.Heading,
                group.Actions.Select(action => new BackstageSurfaceActionRow(
                    action.Label,
                    action.Description,
                    "PrintAction_" + action.Kind,
                    ResolvePrintAction(action.Kind, print, printPreview))).ToArray())).ToArray(),
            plan.Evidence,
            effectiveDirectPrintCapability.DeferredNote);
    }

    public static BackstageInfoPaneSurfaceSpec BuildInfoPane(
        IEnumerable<BackstageFieldRow> documentFields,
        Action? markAsFinal,
        Action? restrictEditing,
        Action? inspectDocument,
        Action? checkAccessibility,
        TextDocument? document = null,
        Func<string, string?>? getText = null,
        Action? encryptWithPassword = null)
    {
        ArgumentNullException.ThrowIfNull(documentFields);

        return new BackstageInfoPaneSurfaceSpec(
            BackstageViewTextResources.Info.Title,
            BackstageViewTextResources.Info.Description,
            documentFields.ToArray(),
            BackstageInfoSafetyPanePlanner.Build(document, getText)
                .Select(group => new BackstageSurfaceActionGroup(
                    group.Heading,
                    group.Actions
                        // Offered only by hosts that can prompt for the password.
                        .Where(action => action.Kind != BackstageInfoSafetyActionKind.EncryptWithPassword
                            || encryptWithPassword is not null)
                        .Select(action => new BackstageSurfaceActionRow(
                        action.Label,
                        action.Description,
                        "InfoAction_" + action.Kind,
                        ResolveInfoAction(
                            action.Kind,
                            markAsFinal,
                            restrictEditing,
                            inspectDocument,
                            checkAccessibility,
                            encryptWithPassword))).ToArray()))
                .ToArray());
    }

    public static BackstageAccountPaneSurfaceSpec BuildAccountPane(
        SisterBackstageAccountPaneContext context,
        Action? openOptions)
    {
        var plan = SisterBackstageAccountPanePlanner.Build(context);

        return new BackstageAccountPaneSurfaceSpec(
            plan.Heading,
            plan.Description,
            plan.Groups,
            AccountPaneVisualMetrics,
            new BackstageSurfaceActionRow(
                plan.OptionsText,
                string.Empty,
                "AccountOptionsButton",
                openOptions));
    }

    public static BackstageHomePaneSurfaceSpec BuildHomePane(
        IEnumerable<RecentFileEntry> recentEntries,
        Action newDocument,
        Action<string> openRecent,
        Action browse,
        Action openMore)
    {
        return new BackstageHomePaneSurfaceSpec(
            BackstageViewTextResources.Home.Title,
            BackstageViewTextResources.Home.Description,
            HomePaneVisualMetrics,
            BackstageHomePanePlanner.Build(recentEntries, newDocument, openRecent, browse, openMore));
    }

    public static BackstageActionPaneSurfaceSpec BuildOpenActionPane(
        IEnumerable<RecentFileEntry> recentEntries,
        Action<string> openRecent,
        Action browse,
        Action recoverUnsaved)
    {
        return new BackstageActionPaneSurfaceSpec(
            BackstageViewTextResources.Open.Title,
            BackstageViewTextResources.Open.Description,
            BackstageOpenPanePlanner.Build(recentEntries, openRecent, browse, recoverUnsaved));
    }

    public static BackstageOpenPaneSurfaceSpec BuildOpenPane(
        IEnumerable<RecentFileEntry> recentEntries,
        string? filter,
        Action<string> openRecent,
        Action<string> openFolder,
        Action browse,
        Action recoverUnsaved)
    {
        return new BackstageOpenPaneSurfaceSpec(
            BackstageViewTextResources.Open.Title,
            BackstageViewTextResources.Open.Description,
            new BackstageOpenPaneSearchSurface(
                OpenSearchAutomationName,
                OpenSearchAutomationId),
            new BackstageOpenPaneTabSurface(
                OpenDocumentsTabLabel,
                OpenFoldersTabLabel,
                OpenEmptyDocumentsText,
                OpenEmptyFoldersText,
                OpenPlacesHeading,
                OpenRecoveryHeading),
            BackstageOpenPanePlanner.BuildPlan(
                recentEntries,
                filter,
                openRecent,
                openFolder,
                browse,
                recoverUnsaved));
    }

    public static BackstageSaveAsPaneSurfaceSpec BuildSaveAsPane(
        IEnumerable<FileFormatDescriptor> formats,
        string displayName,
        string? currentPath,
        Action saveAs,
        Action<string> saveAsExtension) =>
        BuildSaveAsPane(
            formats,
            displayName,
            currentPath,
            saveAs,
            (extension, _) => saveAsExtension(extension));

    public static BackstageSaveAsPaneSurfaceSpec BuildSaveAsPane(
        IEnumerable<FileFormatDescriptor> formats,
        string displayName,
        string? currentPath,
        Action saveAs,
        Action<string, int> saveAsFormat)
    {
        ArgumentNullException.ThrowIfNull(formats);
        ArgumentNullException.ThrowIfNull(saveAs);
        ArgumentNullException.ThrowIfNull(saveAsFormat);

        var formatList = formats.ToArray();
        var groups = new List<BackstageActionGroup>
        {
            new("Places",
            [
                new("This PC", "Save to local folders and connected drives.", saveAs),
                new("Browse", "Open the Windows save dialog.", saveAs),
            ]),
        };
        groups.AddRange(BackstageSaveAsFileTypePlanner.Build(formatList, saveAsFormat));

        return new BackstageSaveAsPaneSurfaceSpec(
            BackstageViewTextResources.SaveAs.Title,
            BackstageViewTextResources.SaveAs.Description,
            new BackstageSaveAsInlineSurface(
                SaveAsFileNameHeading,
                SaveAsTypeHeading,
                SaveAsButtonLabel,
                SaveAsFileNameAutomationId,
                SaveAsTypeAutomationId),
            BackstageSaveAsFileTypePlanner.BuildInlinePlan(formatList, displayName, currentPath),
            groups);
    }

    public static BackstageActionPaneSurfaceSpec BuildSharePane(
        string? currentPath,
        Func<string, bool> fileExists,
        Action saveAs,
        Action<string> openContainingFolder,
        Action saveCopy,
        Action exportPdf,
        Action? shareDocument = null)
    {
        return new BackstageActionPaneSurfaceSpec(
            BackstageViewTextResources.Share.Title,
            BackstageViewTextResources.Share.Description,
            BackstageSharePanePlanner.Build(
                currentPath,
                fileExists,
                saveAs,
                openContainingFolder,
                saveCopy,
                exportPdf,
                shareDocument));
    }

    public static BackstageActionPaneSurfaceSpec BuildExportPane(
        IEnumerable<FileFormatDescriptor> formats,
        Action exportPdf,
        Action? exportXps,
        Action<string> saveAsExtension,
        BackstageExportPaneSurfaceText? text = null) =>
        BuildExportPane(
            formats,
            exportPdf,
            exportXps,
            (extension, _) => saveAsExtension(extension),
            text);

    public static BackstageActionPaneSurfaceSpec BuildExportPane(
        IEnumerable<FileFormatDescriptor> formats,
        Action exportPdf,
        Action? exportXps,
        Action<string, int> saveAsFormat,
        BackstageExportPaneSurfaceText? text = null)
    {
        ArgumentNullException.ThrowIfNull(formats);
        ArgumentNullException.ThrowIfNull(exportPdf);
        ArgumentNullException.ThrowIfNull(saveAsFormat);

        text ??= BackstageExportPaneSurfaceText.FreeW;
        var fixedLayoutCapabilities = DocumentFormatCapabilityPlanner
            .BuildFixedLayoutExportRows(DocumentFormatCapabilityPlanner.BuildFixedLayoutExportFormats(exportXps is not null));
        var fixedLayoutRows = BackstageExportPanePlanner.BuildFixedLayoutActions(
            fixedLayoutCapabilities,
            exportPdf,
            exportXps,
            text);

        return new BackstageActionPaneSurfaceSpec(
            text.Title,
            text.Description,
            [
                new(text.FixedLayoutGroupHeading, fixedLayoutRows),
                BackstageExportFileTypePlanner.BuildChangeFileTypeGroup(formats.ToArray(), saveAsFormat),
            ]);
    }

    private static Action? ResolvePrintAction(
        BackstagePrintActionKind kind,
        Action? print,
        Action? printPreview) =>
        kind switch
        {
            BackstagePrintActionKind.Print => print,
            BackstagePrintActionKind.PrintPreview => printPreview,
            _ => null
        };

    private static Action? ResolveInfoAction(
        BackstageInfoSafetyActionKind kind,
        Action? markAsFinal,
        Action? restrictEditing,
        Action? inspectDocument,
        Action? checkAccessibility,
        Action? encryptWithPassword) =>
        kind switch
        {
            BackstageInfoSafetyActionKind.MarkAsFinal => markAsFinal,
            BackstageInfoSafetyActionKind.RestrictEditing => restrictEditing,
            BackstageInfoSafetyActionKind.InspectDocument => inspectDocument,
            BackstageInfoSafetyActionKind.CheckAccessibility => checkAccessibility,
            BackstageInfoSafetyActionKind.EncryptWithPassword => encryptWithPassword,
            _ => null
        };
}

public sealed record BackstageActionPaneSurfaceSpec(
    string Title,
    string Description,
    IReadOnlyList<BackstageActionGroup> Groups)
{
    public BackstageActionPaneSpec ToPaneSpec() => new(Title, Description, Groups);
}

public sealed record BackstageHomePaneSurfaceSpec(
    string Title,
    string Description,
    BackstageHomePaneVisualMetrics VisualMetrics,
    IReadOnlyList<BackstageActionGroup> Groups);

public sealed record BackstagePrintPaneSurfaceSpec(
    string Title,
    string Description,
    IReadOnlyList<BackstageFieldRow> Fields,
    IReadOnlyList<BackstageSurfaceActionGroup> Groups,
    IReadOnlyList<BackstagePrintEvidenceRow> Evidence,
    string? DeferredNote);

public sealed record BackstageInfoPaneSurfaceSpec(
    string Title,
    string Description,
    IReadOnlyList<BackstageFieldRow> DocumentFields,
    IReadOnlyList<BackstageSurfaceActionGroup> SafetyGroups);

public sealed record BackstageAccountPaneSurfaceSpec(
    string Title,
    string Description,
    IReadOnlyList<SisterBackstageAccountFieldGroup> Groups,
    BackstageAccountPaneVisualMetrics VisualMetrics,
    BackstageSurfaceActionRow OptionsAction)
{
    public BackstageAccountPaneSpec ToPaneSpec() => new(
        Title,
        Description,
        Groups,
        OptionsAction.Label,
        OptionsAction.Invoke)
    {
        OptionsAutomationId = OptionsAction.AutomationId,
    };
}

public sealed record BackstageSurfaceActionGroup(
    string Heading,
    IReadOnlyList<BackstageSurfaceActionRow> Actions);

public sealed record BackstageSurfaceActionRow(
    string Label,
    string Description,
    string AutomationId,
    Action? Invoke)
{
    public bool IsEnabled => Invoke is not null;
}

public sealed record BackstageOpenPaneSurfaceSpec(
    string Title,
    string Description,
    BackstageOpenPaneSearchSurface Search,
    BackstageOpenPaneTabSurface Tabs,
    BackstageOpenPanePlan Plan);

public sealed record BackstageOpenPaneSearchSurface(
    string AutomationName,
    string AutomationId);

public sealed record BackstageOpenPaneTabSurface(
    string DocumentsTabLabel,
    string FoldersTabLabel,
    string EmptyDocumentsText,
    string EmptyFoldersText,
    string PlacesHeading,
    string RecoveryHeading);

public readonly record struct BackstageOpenPaneVisualMetrics(
    double PaneMaxWidth,
    double HeadingFontSize,
    BackstageThickness HeadingBottomMargin,
    double DescriptionFontSize,
    BackstageThickness DescriptionBottomMargin,
    double SearchWidth,
    double SearchMinWidth,
    double SearchHeight,
    BackstageThickness SearchMargin,
    BackstageThickness SearchPadding,
    double TabsWidth,
    double TabsMinHeight,
    BackstageThickness TabsMargin,
    double SectionHeaderFontSize,
    BackstageThickness SectionHeaderMargin,
    double ActionFontSize,
    double ActionDescriptionFontSize,
    BackstageThickness ActionRowMargin,
    BackstageThickness DescriptionMargin,
    BackstageThickness EmptyStateMargin,
    double AvaloniaTabContentWidth,
    double AvaloniaTabControlHeight,
    double AvaloniaTabHeight,
    double AvaloniaTabFontSize,
    BackstageThickness AvaloniaTabContentPadding,
    double AvaloniaActionHeight);

public readonly record struct BackstageHomePaneVisualMetrics(
    double PaneMaxWidth,
    double HeadingFontSize,
    BackstageThickness HeadingBottomMargin,
    double DescriptionFontSize,
    BackstageThickness DescriptionBottomMargin,
    double SectionHeaderFontSize,
    BackstageThickness SectionHeaderMargin,
    double ActionFontSize,
    double DescriptionTextFontSize,
    BackstageThickness ActionRowMargin,
    BackstageThickness ActionDescriptionMargin);

public readonly record struct BackstageAccountPaneVisualMetrics(
    double PaneMaxWidth,
    double HeadingFontSize,
    BackstageThickness HeadingBottomMargin,
    double DescriptionFontSize,
    BackstageThickness DescriptionBottomMargin,
    double SectionHeaderFontSize,
    BackstageThickness SectionHeaderMargin,
    double FieldLabelColumnWidth,
    double FieldFontSize,
    BackstageThickness FieldRowMargin,
    double OptionsFontSize,
    BackstageThickness OptionsMargin);

public readonly record struct BackstageThickness(double Left, double Top, double Right, double Bottom)
{
    public BackstageThickness(double horizontal, double vertical)
        : this(horizontal, vertical, horizontal, vertical)
    {
    }
}

public sealed record BackstageSaveAsPaneSurfaceSpec(
    string Title,
    string Description,
    BackstageSaveAsInlineSurface Inline,
    BackstageSaveAsInlinePlan InlinePlan,
    IReadOnlyList<BackstageActionGroup> Groups);

public sealed record BackstageSaveAsInlineSurface(
    string FileNameHeading,
    string SaveAsTypeHeading,
    string SaveButtonLabel,
    string FileNameAutomationId,
    string FileTypeAutomationId);

public sealed record BackstageExportPaneSurfaceText(
    string Title,
    string Description,
    string FixedLayoutGroupHeading,
    string PdfActionLabel,
    string PdfActionDescription,
    string? XpsActionLabel = null,
    string? XpsActionDescription = null,
    string PdfOnlyActionLabel = BackstageViewTextResources.CreatePdfLabel)
{
    public static BackstageExportPaneSurfaceText FreeW { get; } =
        FromDescriptor(FreeWBackstagePaneTextCatalog.Descriptor.Export);

    public static BackstageExportPaneSurfaceText FromDescriptor(
        SisterBackstageExportPaneTextDescriptor descriptor,
        Func<string, string?>? getText = null,
        string pdfOnlyActionLabel = BackstageViewTextResources.CreatePdfLabel)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return new BackstageExportPaneSurfaceText(
            descriptor.Heading.Resolve(getText),
            descriptor.Description.Resolve(getText),
            descriptor.FixedLayoutGroupHeading.Resolve(getText),
            descriptor.PdfActionLabel.Resolve(getText),
            descriptor.PdfActionDescription.Resolve(getText),
            descriptor.XpsActionLabel?.Resolve(getText),
            descriptor.XpsActionDescription?.Resolve(getText),
            pdfOnlyActionLabel);
    }
}
