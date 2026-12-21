using System;
using System.Collections.Generic;
using System.Linq;

using Free.Shared.AppServices;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Editing;

public sealed record WorkbookClipboardSnapshot(
    GridRange SourceRange,
    IReadOnlyList<(CellAddress Source, Cell Cell)> Cells,
    IReadOnlyList<(CellAddress Source, PictureCellSnapshot Snapshot)> PictureCells,
    string Text,
    bool IsCut,
    IReadOnlyList<GridRange>? SourceAreas = null,
    string? Marker = null,
    // external-refs-F1: the live source Sheet captured at COPY time, independent of which
    // workbook eventually receives the paste -- the same way Cells above are already independent
    // Cell clones. This session is a DI-wide singleton shared by every open window (R143), so a
    // paste that lands in a DIFFERENT window's Workbook than the one that was copied from cannot
    // resolve SourceRange's SheetId against the destination Workbook (it belongs to the source
    // window's own, independently GUID'd Workbook). Without this, PasteCommandFactory's
    // `workbook.GetSheet(sourceRange.Start.Sheet)` lookup always misses for a cross-window paste,
    // silently dropping the source range's hyperlinks/hyperlink metadata (and everything else
    // gated on that lookup). Null for any caller that doesn't supply it, which keeps every
    // pre-existing snapshot construction (including in tests) behaving exactly as before.
    Sheet? SourceSheet = null,
    // freex-cell-styles-F1: the live source Workbook captured at COPY time, mirroring SourceSheet
    // immediately above for the identical reason -- but for StyleId instead of SheetId. A pasted
    // Cell's StyleId (see Cells above) is a raw index into the SOURCE workbook's own private style
    // table; PasteCommandFactory needs the SOURCE workbook itself (not just its Sheet) to resolve
    // that index back to an actual CellStyle so it can be re-registered into the DESTINATION
    // workbook's style table instead of being trusted as an index into it. Without this, a
    // cross-window paste (copy in one open FreeX window, paste in another -- this session is a
    // DI-wide singleton shared by every window, see the class doc comment above) silently renders
    // the pasted cell with whatever unrelated CellStyle happens to occupy that same numeric slot in
    // the destination workbook's own, independently-built style table. Null for any caller that
    // doesn't supply it, which keeps every pre-existing snapshot construction (including in tests)
    // behaving exactly as before.
    Workbook? SourceWorkbook = null);

public readonly record struct WorkbookClipboardReadObservation(
    bool Available,
    string? Text,
    string? Marker,
    bool ReadFailed);

public sealed record WorkbookClipboardPasteResolution(
    ClipboardPastePlan Plan,
    WorkbookClipboardSnapshot? Snapshot);


/// <summary>
/// Builds the detached rich-content sheet that a clipboard snapshot carries as its
/// <see cref="WorkbookClipboardSnapshot.SourceSheet"/>.
///
/// r179: the copy path used to store the LIVE source <see cref="Sheet"/>, and
/// <c>PasteCommandFactory</c> reads rich text, hyperlinks, hyperlink metadata and phonetic guides
/// off it at PASTE time. So editing the source cell between Ctrl+C and Ctrl+V changed what got
/// pasted: change or remove the source cell's hyperlink after copying and the paste carried the NEW
/// one, or none at all. The cell VALUES were already captured as independent clones -- only this
/// rich-content side channel stayed live.
///
/// The copy is restricted to the copied range, so copying one cell of a large sheet does not
/// duplicate every hyperlink on it. Entries stay keyed by their original source
/// <see cref="CellAddress"/>, which is exactly how the paste factory looks them up.
/// </summary>
public static class ClipboardRichContentSnapshot
{
    public static Sheet Capture(Sheet source, GridRange range, IReadOnlyList<GridRange>? areas = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var snapshot = new Sheet(source.Id, source.Name);
        bool InCopiedArea(CellAddress address) =>
            areas is { Count: > 0 } ? areas.Any(area => area.Contains(address)) : range.Contains(address);
        bool IntersectsCopiedArea(GridRange candidate) =>
            areas is { Count: > 0 } ? areas.Any(area => area.Overlaps(candidate)) : range.Overlaps(candidate);

        foreach (var region in source.MergedRegions)
        {
            if (IntersectsCopiedArea(region))
                snapshot.AddMergedRegion(region);
        }

        foreach (var validation in source.DataValidations)
        {
            if (IntersectsCopiedArea(validation.AppliesTo) || validation.AdditionalRanges.Any(IntersectsCopiedArea))
                snapshot.DataValidations.Add(validation.Clone());
        }

        foreach (var rule in source.ConditionalFormats)
        {
            if (!rule.AllRanges.Any(IntersectsCopiedArea))
                continue;

            var clone = rule.Clone();
            clone.AdditionalRanges = rule.AdditionalRanges?.ToArray();
            snapshot.ConditionalFormats.Add(clone);
        }

        foreach (var (address, comment) in source.Comments)
        {
            if (!InCopiedArea(address))
                continue;

            snapshot.Comments[address] = comment;
            if (source.CommentAuthors.TryGetValue(address, out var author))
                snapshot.CommentAuthors[address] = author;
            if (source.ShownComments.Contains(address))
                snapshot.ShownComments.Add(address);
        }

        foreach (var (address, comment) in source.ThreadedComments)
        {
            if (InCopiedArea(address))
                snapshot.ThreadedComments[address] = ThreadedCommentCloner.Clone(comment, ThreadedCommentIdPolicy.Preserve);
        }

        foreach (var (address, runs) in source.RichTextRuns)
        {
            if (InCopiedArea(address))
                snapshot.RichTextRuns[address] = runs;
        }

        foreach (var (address, target) in source.Hyperlinks)
        {
            if (InCopiedArea(address))
                snapshot.Hyperlinks[address] = target;
        }

        foreach (var (address, metadata) in source.HyperlinkMetadata)
        {
            if (InCopiedArea(address))
                snapshot.HyperlinkMetadata[address] = metadata;
        }

        foreach (var (address, guide) in source.CellPhoneticGuides)
        {
            if (InCopiedArea(address))
                snapshot.CellPhoneticGuides[address] = guide;
        }

        return snapshot;
    }
}

/// <summary>
/// Owns the renderer-neutral lifetime and source-selection policy for a copied workbook range.
/// Native clipboard reads/writes and marquee realization remain in the host shells.
/// </summary>
public sealed class WorkbookClipboardSession
{
    public const string MarkerFormatName = "FreeX.InternalClipboard";

    public static PlatformClipboardFormat MarkerFormat { get; } = new(
        MarkerFormatName,
        PlatformClipboardDataKind.Text,
        PlatformClipboardFormatScope.Application);

    public static PlatformClipboardReadRequest PasteReadRequest { get; } = new(
        IncludeText: true,
        CustomFormats: [MarkerFormat]);

    public WorkbookClipboardSnapshot? Content { get; private set; }

    public bool HasContent => Content is not null;

    /// <summary>
    /// R143-remediation (clip-2-regression): opaque token identifying whoever last <see
    /// cref="Capture"/>d the current <see cref="Content"/>. Set alongside <see cref="Content"/>
    /// and cleared alongside it, so it is always meaningful only while <see cref="HasContent"/>
    /// is true. This session became a DI-wide singleton shared by every open window in the
    /// process (see App.xaml.cs), so a caller that wants to clear this session as a side effect
    /// of a purely LOCAL, no-clipboard-intent gesture (Escape, Delete, Backspace, committing an
    /// unrelated cell edit) must first check <see cref="IsOwnedBy"/>/use <see
    /// cref="ClearIfOwnedBy"/> instead of the unconditional <see cref="Clear"/> -- otherwise that
    /// gesture in window B silently destroys content window A copied and is still showing
    /// marching ants around. A genuine new Copy (in any window) is a real "the clipboard changed"
    /// event and should keep overwriting <see cref="Content"/>/<see cref="Owner"/> unconditionally
    /// via <see cref="Capture"/>, exactly like the real OS clipboard.
    /// </summary>
    public object? Owner { get; private set; }

    /// <summary>True when this session currently has content AND it was captured by <paramref name="owner"/>.</summary>
    public bool IsOwnedBy(object? owner) =>
        Content is not null && owner is not null && ReferenceEquals(Owner, owner);

    /// <summary>
    /// Clears <see cref="Content"/>/<see cref="Owner"/> only if <paramref name="owner"/> is the
    /// one who captured the current content -- a no-op (and safe to call unconditionally) for a
    /// window that never owned it, including one that owns nothing right now. See <see
    /// cref="Owner"/> for why this exists.
    /// </summary>
    public void ClearIfOwnedBy(object? owner)
    {
        if (IsOwnedBy(owner))
            Clear();
    }

    public WorkbookClipboardSnapshot Capture(WorkbookClipboardSnapshot snapshot, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(snapshot.Cells);
        ArgumentNullException.ThrowIfNull(snapshot.PictureCells);
        ArgumentNullException.ThrowIfNull(snapshot.Text);

        var marker = string.IsNullOrWhiteSpace(snapshot.Marker)
            ? CreateMarker()
            : snapshot.Marker;
        Content = new WorkbookClipboardSnapshot(
            snapshot.SourceRange,
            snapshot.Cells.ToArray(),
            snapshot.PictureCells.ToArray(),
            snapshot.Text,
            snapshot.IsCut,
            snapshot.SourceAreas?.ToArray(),
            marker,
            snapshot.SourceSheet,
            snapshot.SourceWorkbook);
        Owner = owner;
        return Content;
    }

    public void Clear()
    {
        Content = null;
        Owner = null;
    }

    public WorkbookClipboardPasteResolution ResolvePaste(WorkbookClipboardReadObservation observation)
    {
        var snapshot = Content;
        if (snapshot is null)
        {
            return new WorkbookClipboardPasteResolution(
                ClipboardPastePlanner.PlanPaste(null, observation.Text, observation.ReadFailed),
                null);
        }

        if (snapshot.Marker is not null &&
            string.Equals(snapshot.Marker, observation.Marker, StringComparison.Ordinal))
        {
            return new WorkbookClipboardPasteResolution(
                ClipboardPastePlan.UseInternalClipboard,
                snapshot);
        }

        // A different application marker identifies a different copy even when its text
        // happens to match. Missing markers retain the text fallback for platforms that
        // cannot preserve application clipboard formats.
        var plan = !observation.ReadFailed && observation.Marker is not null
            ? ClipboardPastePlan.UseExternalClipboardText
            : ClipboardPastePlanner.PlanPaste(
                snapshot.Text,
                observation.Text,
                observation.ReadFailed);
        if (plan == ClipboardPastePlan.UseExternalClipboardText)
            Clear();

        return new WorkbookClipboardPasteResolution(
            plan,
            plan == ClipboardPastePlan.UseInternalClipboard ? snapshot : null);
    }

    public void CompletePaste(WorkbookClipboardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.IsCut && Content == snapshot)
            Clear();
    }

    public static bool ShouldPreferExternalImage(string? clipboardText) =>
        string.IsNullOrWhiteSpace(clipboardText);

    public static string CreateMarker() => Guid.NewGuid().ToString("N");

    public static PlatformClipboardContent AttachMarker(
        PlatformClipboardContent content,
        string? marker)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(marker))
            return content;

        var customData = content.CustomData
            .Where(item => item.Format != MarkerFormat)
            .Append(PlatformClipboardData.FromText(
                MarkerFormatName,
                marker,
                PlatformClipboardFormatScope.Application))
            .ToArray();
        return new PlatformClipboardContent(
            content.Text,
            content.FilePaths,
            content.Image,
            customData);
    }

    public static WorkbookClipboardReadObservation Observe(
        PlatformClipboardReadResult<PlatformClipboardContent> result)
    {
        var content = result.Value;
        return result.Status switch
        {
            PlatformClipboardReadStatus.Success => new WorkbookClipboardReadObservation(
                Available: true,
                content?.Text,
                content?.GetText(MarkerFormatName, PlatformClipboardFormatScope.Application),
                ReadFailed: false),
            PlatformClipboardReadStatus.Empty => new WorkbookClipboardReadObservation(
                Available: true,
                Text: null,
                Marker: null,
                ReadFailed: false),
            PlatformClipboardReadStatus.Unavailable => new WorkbookClipboardReadObservation(
                Available: false,
                Text: null,
                Marker: null,
                ReadFailed: false),
            _ => new WorkbookClipboardReadObservation(
                Available: true,
                Text: null,
                Marker: null,
                ReadFailed: true),
        };
    }
}
