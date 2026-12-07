using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // These are occurrence addresses, not a dictionary keyed by Paragraph: the same paragraph
    // instance can occur in two physical cells. Offsets remain in the native display UTF-16 stream.
    private sealed record SpeechLocation(KeyboardParagraph Address, object[] Owners,
        NoteParagraphAddress? NoteAddress, IReadOnlyList<SpeechRun> Runs);
    private sealed record SpeechRun(Run Source, string RawText, RunFormatting RawFormatting, string? Style,
        RevisionKind Revision, RunDisplayProjection Projection);
    private sealed record SpeechFragment(SpeechRun Run, int SpokenStart, int DisplayStart, int RunDisplayStart, int Length);
    private sealed record SpeechSlice(SpeechLocation Location, int DisplayStart, int DisplayEnd, IReadOnlyList<SpeechFragment> Fragments);
    private sealed record SpeechCaptureMetadata(IReadOnlyList<SpeechSlice> Slices, Func<bool> IsContextCurrent);
    private sealed record SpeechEndpoint(int Location, int Offset);
    internal sealed record ReadAloudUiCapture(ReadAloudScope Scope, object SourceMetadata);

    internal bool TryCaptureReadAloudSource(out ReadAloudUiCapture capture)
    {
        capture = null!;
        if (!Dispatcher.UIThread.CheckAccess() || !IsVisible || !IsEnabled || TopLevel.GetTopLevel(this) is not { } top
            || HasBoundHistory && !IsBoundHistoryCurrent || _shapeCaret is not null || _hfCaret is not null
            || SelectedCellRange is not null || _selectedFloating is not null || _selectedInlineObject is not null
            || CurrentFindNestedCueIsActive()) return false;
        try
        {
            var projectionDocument = _doc;
            var owner = CommandOwnerEditor;
            var ownerDocument = CommandSourceDocument;
            var bindingIdentity = _caretBindingIdentity;
            var generation = _clipboardModelGeneration;
            var review = CurrentReviewDisplayPolicy;
            var viewMode = _viewMode;
            var noteOwner = HasLiveNoteBinding ? CurrentNoteOwner() : null;
            if (HasLiveNoteBinding && noteOwner is null) return false;
            var canonicalRoots = noteOwner?.Roots.ToArray();
            // Legacy note projections copy the root list while retaining paragraph identities.
            // Membership alone cannot detect an owner reorder before that projection refreshes.
            if (canonicalRoots is not null && (canonicalRoots.Length != projectionDocument.Blocks.Count
                || canonicalRoots.Where((root, index) => !ReferenceEquals(root, projectionDocument.Blocks[index])).Any())) return false;
            var flow = BuildKeyboardParagraphs();
            if (flow.Count == 0 || !TrySpeechEndpoints(flow, out var first, out var last, out var selected)) return false;
            var locations = flow.Select(address => new SpeechLocation(address, SpeechOwners(address),
                noteOwner?.ParagraphAddress(address.Model), address.Model.Runs.Select((run, index) =>
                    new SpeechRun(run, run.Text, run.Formatting, run.StyleId, run.Revision,
                        ResolveRunDisplayProjection(address.Model, run, index, address.BlockIndex, address.RowIndex >= 0))).ToArray())).ToArray();
            if (!SpeechEndpointValid(locations[first.Location], first.Offset)
                || !SpeechEndpointValid(locations[last.Location], last.Offset)) return false;
            if (!selected) last = new(locations.Length - 1, KeyboardParagraphText(locations[^1].Address).Length);
            else if (first.Location > last.Location || first.Location == last.Location && first.Offset > last.Offset)
                (first, last) = (last, first);
            var segments = new List<ReadAloudSegment>(); var slices = new List<SpeechSlice>();
            for (var index = first.Location; index <= last.Location; index++)
            {
                var location = locations[index];
                var from = index == first.Location ? first.Offset : 0;
                var to = index == last.Location ? last.Offset : KeyboardParagraphText(location.Address).Length;
                var text = new StringBuilder(); var fragments = new List<SpeechFragment>(); var displayStart = 0;
                foreach (var run in location.Runs)
                {
                    var projection = run.Projection;
                    // Clip before excluding hidden/review text: filtering first changes native offsets.
                    var start = Math.Max(from - displayStart, 0);
                    var end = Math.Min(to - displayStart, projection.DisplayText.Length);
                    if (end > start && !projection.IsHidden && review.RevisionDecision(run.Revision).IsTextVisible)
                    {
                        fragments.Add(new(run, text.Length, displayStart + start, start, end - start));
                        text.Append(projection.DisplayText.AsSpan(start, end - start));
                    }
                    displayStart += projection.DisplayText.Length;
                }
                var spoken = text.ToString();
                if (string.IsNullOrWhiteSpace(spoken)) continue;
                slices.Add(new(location, from, to, Array.AsReadOnly(fragments.ToArray()))); segments.Add(new(segments.Count, spoken));
            }
            var frozenSlices = Array.AsReadOnly(slices.ToArray());
            bool IsContextCurrent()
            {
                // Native Mac completion is UI-dispatched. Other backends must fail closed rather
                // than inspect Avalonia visual properties from an arbitrary engine callback thread.
                if (!Dispatcher.UIThread.CheckAccess()) return false;
                if (!ReferenceEquals(_doc, projectionDocument) || _clipboardModelGeneration != generation
                    || !ReferenceEquals(CommandOwnerEditor, owner) || !ReferenceEquals(CommandSourceDocument, ownerDocument) || !ReferenceEquals(_caretBindingIdentity, bindingIdentity)
                    || HasBoundHistory && !IsBoundHistoryCurrent || !IsVisible || !IsEnabled
                    || !ReferenceEquals(TopLevel.GetTopLevel(this), top)
                    || CurrentReviewDisplayPolicy != review || _viewMode != viewMode) return false;
                try
                {
                    if (canonicalRoots is not null)
                    {
                        var roots = noteOwner!.Roots;
                        if (roots.Count != canonicalRoots.Length
                            || roots.Where((root, index) => !ReferenceEquals(root, canonicalRoots[index])).Any()) return false;
                    }
                    return true;
                }
                catch (InvalidOperationException) { return false; }
            }
            bool IsCurrent()
            {
                if (!IsContextCurrent()) return false;
                try
                {
                    var now = BuildKeyboardParagraphs();
                    if (now.Count != locations.Length) return false;
                    for (var index = 0; index < locations.Length; index++)
                        if (!SpeechLocationCurrent(locations[index], now[index])) return false;
                    return true;
                }
                catch (InvalidOperationException) { return false; }
            }
            if (!IsCurrent()) return false;
            capture = new(new ReadAloudScope(segments, IsCurrent), new SpeechCaptureMetadata(frozenSlices, IsContextCurrent));
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private bool TrySpeechEndpoints(IReadOnlyList<KeyboardParagraph> flow,
        out SpeechEndpoint first, out SpeechEndpoint last, out bool selected)
    {
        first = last = null!; selected = false;
        int Find(Paragraph paragraph, int block, int row = -1, int column = -1, int index = -1,
            BodyNestedParagraph? nested = null) => Enumerable.Range(0, flow.Count).FirstOrDefault(i =>
                ReferenceEquals(flow[i].Model, paragraph) && flow[i].BlockIndex == block && flow[i].RowIndex == row
                && flow[i].GridColumnIndex == column && flow[i].ParagraphIndex == index
                && (nested is null || flow[i].BodyTarget is { } current
                    && ReferenceEquals(current.Table, nested.Table) && ReferenceEquals(current.Cell, nested.Cell)
                    && current.Ancestors.SequenceEqual(nested.Ancestors)), -1);
        if (_bodyNestedCaret is { } nested)
        {
            if (!BodyNestedCurrent(nested.Target) || _bodySelectionWitness is { } witness && !BodySelectionWitnessCurrent(witness)) return false;
            var n = nested.Target; var at = Find(n.Source, n.Block, n.Row, n.Column, n.ParagraphIndex, n);
            if (at < 0) return false; first = last = new(at, nested.Offset);
            if (_bodyNestedAnchor is { } anchor)
            {
                if (!BodyNestedCurrent(anchor.Target)) return false;
                var a = anchor.Target; var start = Find(a.Source, a.Block, a.Row, a.Column, a.ParagraphIndex, a);
                if (start < 0) return false; first = new(start, anchor.Offset);
            }
        }
        else if (_nativeNoteCaret is { } note)
        {
            if (!NativeNoteTargetIsCurrent(note.Target)) return false;
            var n = note.Target; var at = Find(n.Address.Paragraph, n.Block, n.Row, n.Column, n.ParagraphIndex);
            if (at < 0) return false; first = last = new(at, note.Offset);
            if (_nativeNoteAnchor is { } anchor)
            {
                if (!NativeNoteTargetIsCurrent(anchor.Target)) return false;
                var a = anchor.Target; var start = Find(a.Address.Paragraph, a.Block, a.Row, a.Column, a.ParagraphIndex);
                if (start < 0) return false; first = new(start, anchor.Offset);
            }
        }
        else if (_cellCaret is { } cell)
        {
            if (GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx) is not { } paragraph) return false;
            var at = Find(paragraph, cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx);
            if (at < 0) return false; first = last = new(at, cell.Offset);
            if (_cellAnchor is { } anchor)
            {
                if (GetCellParagraph(anchor.TableBlock, anchor.Row, anchor.Col, anchor.ParaIdx) is not { } source) return false;
                var start = Find(source, anchor.TableBlock, anchor.Row, anchor.Col, anchor.ParaIdx);
                if (start < 0) return false; first = new(start, anchor.Offset);
            }
        }
        else
        {
            if (_caret.Block < 0 || _caret.Block >= _doc.Blocks.Count || _doc.Blocks[_caret.Block] is not Paragraph paragraph) return false;
            var at = Find(paragraph, _caret.Block); if (at < 0) return false; first = last = new(at, _caret.Offset);
            if (_selectionAnchor is { } anchor)
            {
                if (anchor.Block < 0 || anchor.Block >= _doc.Blocks.Count || _doc.Blocks[anchor.Block] is not Paragraph source) return false;
                var start = Find(source, anchor.Block); if (start < 0) return false; first = new(start, anchor.Offset);
            }
        }
        selected = first != last; return true;
    }

    private static bool SpeechEndpointValid(SpeechLocation location, int offset)
    {
        var text = string.Concat(location.Runs.Select(run => run.Projection.DisplayText));
        return offset >= 0 && offset <= text.Length && !SplitsDisplaySelectionSurrogate(text, offset);
    }
    private object[] SpeechOwners(KeyboardParagraph address)
    {
        var owners = new List<object> { _doc, _doc.Blocks, _doc.Blocks[address.BlockIndex], address.Model };
        if (address.BodyTarget is { } body) { owners.Add(body.Table); owners.Add(body.Cell); }
        else if (address.NoteTarget is { } note) { owners.Add(note.Table); owners.Add(note.Cell); }
        else if (address.RowIndex >= 0 && _doc.Blocks[address.BlockIndex] is Table table)
        { owners.Add(table.Rows[address.RowIndex]); owners.Add(GetCellModel(address.BlockIndex, address.RowIndex, address.GridColumnIndex)!); }
        return owners.ToArray();
    }
    private bool SpeechLocationCurrent(SpeechLocation before, KeyboardParagraph now)
    {
        var a = before.Address;
        if (!ReferenceEquals(a.Model, now.Model) || a.BlockIndex != now.BlockIndex || a.RowIndex != now.RowIndex
            || a.GridColumnIndex != now.GridColumnIndex || a.ParagraphIndex != now.ParagraphIndex
            || a.BodyTarget is { } body && (!BodyNestedCurrent(body) || now.BodyTarget is not { } currentBody
                || !body.Ancestors.SequenceEqual(currentBody.Ancestors))
            || a.NoteTarget is { } note && !NativeNoteTargetIsCurrent(note)
            || before.NoteAddress is { IsCurrent: false }) return false;
        var owners = SpeechOwners(now);
        if (owners.Length != before.Owners.Length || owners.Where((owner, index) => !ReferenceEquals(owner, before.Owners[index])).Any()
            || a.Model.Runs.Count != before.Runs.Count) return false;
        for (var index = 0; index < before.Runs.Count; index++)
        {
            var old = before.Runs[index]; var run = a.Model.Runs[index];
            if (!ReferenceEquals(old.Source, run) || old.RawText != run.Text || old.RawFormatting != run.Formatting
                || old.Style != run.StyleId || old.Revision != run.Revision) return false;
            var projection = ResolveRunDisplayProjection(a.Model, run, index, a.BlockIndex, a.RowIndex >= 0);
            if (projection.DisplayText != old.Projection.DisplayText || projection.IsHidden != old.Projection.IsHidden
                || projection.Formatting != old.Projection.Formatting || projection.IsAtomic != old.Projection.IsAtomic) return false;
        }
        return true;
    }
}
