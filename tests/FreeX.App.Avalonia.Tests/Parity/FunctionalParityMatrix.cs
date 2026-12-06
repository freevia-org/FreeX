using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests.Parity;

/// <summary>
/// Registration matrix for canonical ribbon ids. WPF ids are supplied from its handler map; Avalonia
/// ids must be supplied from a runtime registry. A Parity row proves registrations, not behavior.
/// </summary>
public static class FunctionalParityMatrix
{
    public enum ParityStatus
    {
        /// <summary>Both shells handle the command.</summary>
        Parity,
        /// <summary>WPF handles it; Avalonia does not (a Linux regression unless allowlisted).</summary>
        AvaloniaMissing,
        /// <summary>Avalonia handles it; WPF does not.</summary>
        WpfMissing,
        /// <summary>Neither shell handles it (a declarative control with no handler in either shell).</summary>
        BothMissing,
    }

    public sealed record Row(
        string CommandId,
        string TabHeader,
        string GroupHeader,
        bool InSharedDefinition,
        bool HasWpfHandler,
        bool HasAvaloniaHandler,
        ParityStatus Status);

    /// <summary>Computes the full matrix over every distinct canonical id in the shared ribbon definition.</summary>
    public static IReadOnlyList<Row> Compute(
        IReadOnlySet<string> wpfHandlerIds,
        IReadOnlySet<string> avaloniaRegisteredIds)
    {
        ArgumentNullException.ThrowIfNull(wpfHandlerIds);
        ArgumentNullException.ThrowIfNull(avaloniaRegisteredIds);

        // First control/menu entry per canonical id supplies the tab/group label (stable, ordered).
        var firstEntry = new Dictionary<string, SurfaceCatalog.RibbonCommandEntry>(StringComparer.Ordinal);
        foreach (var entry in SurfaceCatalog.RibbonCommands)
            firstEntry.TryAdd(entry.CommandId, entry);

        var rows = new List<Row>();
        foreach (var id in SurfaceCatalog.CanonicalCommandIds)
        {
            var hasWpf = wpfHandlerIds.Contains(id);
            var hasAv = avaloniaRegisteredIds.Contains(id);
            var status = (hasWpf, hasAv) switch
            {
                (true, true) => ParityStatus.Parity,
                (true, false) => ParityStatus.AvaloniaMissing,
                (false, true) => ParityStatus.WpfMissing,
                _ => ParityStatus.BothMissing,
            };
            var meta = firstEntry[id];
            rows.Add(new Row(id, meta.TabHeader, meta.GroupHeader, InSharedDefinition: true, hasWpf, hasAv, status));
        }

        return rows;
    }


    private static string NormalizeLegacyWpfHandlerId(string commandId) => commandId switch
    {
        "B4 (JIS)" => FreeXRibbonCommandIds.PageLayoutPaperSizeB4Jis,
        "B5 (JIS)" => FreeXRibbonCommandIds.PageLayoutPaperSizeB5Jis,
        "Copy Diagnostics#CopyDiagnosticsBtn_Click" => FreeXRibbonCommandIds.HelpCopyDiagnostics,
        "Legal Notices#LegalNoticesBtn_Click" => FreeXRibbonCommandIds.HelpLegalNotices,
        _ => commandId,
    };


    /// <summary>Walks up from the test assembly location to the repo root (the dir holding <c>FreeX.slnx</c>).</summary>
    public static string RepoRoot() =>
        TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
}
