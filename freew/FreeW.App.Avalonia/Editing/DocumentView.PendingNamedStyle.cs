using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Native insertion intent is transient. Neither it nor a view callback is put into source history.
    private sealed record PendingNamedStyleIntent(NamedStyleTarget? Initial, object BindingIdentity,
        DocumentCommandBus Binding, object Owner, TextDocument Projection, TextDocument Canonical,
        Paragraph Paragraph, string StyleId, RunFormatting Formatting,
        NamedStyleInputCatalogSnapshot Catalog, NamedStyleTextInputReceipt? Receipt = null);
    private sealed class PendingNamedStyleInput(PendingNamedStyleIntent intent, int expectedOffset)
    {
        internal PendingNamedStyleIntent Intent { get; } = intent;
        internal int ExpectedOffset { get; } = expectedOffset;
        internal NamedStyleTextInputReceipt? Receipt { get; set; }
    }
    private PendingNamedStyleIntent? _pendingNamedStyle;
    private PendingNamedStyleInput? _pendingNamedStyleInput;

    private void SetPendingNamedStyle(NamedStyleTarget target, NamedStyleCapture capture, FontTarget font,
        string styleId, RunFormatting formatting)
    {
        _pendingNamedStyle = null;
        // This slice admits ordinary body and ordinary live-note literal input only. Existing other
        // font adapters retain their capability; no stale body caret becomes a new insertion owner.
        if (!font.Collapsed || font.CaretParagraph is not { } paragraph || font.Owner is not (FontOwner.Body or FontOwner.Note)
            || _cellCaret is not null || _hfCaret is not null || _shapeCaret is not null || _bodyNestedCaret is not null
            || HasNativeNoteCaret) return;
        var canonical = CommandSourceDocument;
        _pendingNamedStyle = new(target, capture.BindingIdentity, capture.Binding, capture.Owner,
            capture.Document, canonical, paragraph, styleId, formatting, new(canonical));
    }

    private bool PendingNamedStyleBindingCurrent(PendingNamedStyleIntent intent) =>
        ReferenceEquals(intent.BindingIdentity, _caretBindingIdentity) && ReferenceEquals(intent.Binding, _bus)
        && ReferenceEquals(intent.Owner, CommandOwnerIdentity) && ReferenceEquals(intent.Projection, _doc)
        && ReferenceEquals(intent.Canonical, CommandSourceDocument) && !IsEditingLocked
        && (!HasBoundHistory || IsBoundHistoryCurrent);

    private bool PendingNamedStyleCaretCurrent(Paragraph paragraph, int rawOffset)
    {
        if (_hfCaret is not null || _shapeCaret is not null || _cellCaret is not null || _bodyNestedCaret is not null
            || HasNativeNoteCaret || _selectedFloating is not null || _selectedInlineObject is not null) return false;
        if (HasLiveNoteBinding)
            return TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end)
                && start == end && ReferenceEquals(address.Paragraph, paragraph)
                && TryNotePoint(display, start, out var point)
                && NoteLiteralEditPlanner.TryOffset(paragraph, point, out var offset) && offset == rawOffset;
        var range = CurrentBodyTextRange().Normalize();
        return range.IsCollapsed && range.Start.Offset == rawOffset
            && ReferenceEquals(_doc.Blocks.ElementAtOrDefault(range.Start.BlockIndex), paragraph);
    }

    private bool PendingNamedStyleIsCurrent(PendingNamedStyleIntent intent) => PendingNamedStyleBindingCurrent(intent)
        && intent.Catalog.IsCurrent && (intent.Receipt is { } receipt
            ? receipt.IsCurrent && PendingNamedStyleCaretCurrent(receipt.Paragraph, receipt.CaretOffset)
            : intent.Initial is { } initial && IsNamedStyleTargetCurrent(initial));

    private PendingNamedStyleIntent? CurrentPendingNamedStyle()
    {
        if (_pendingNamedStyle is { } intent && PendingNamedStyleIsCurrent(intent)) return intent;
        if (_pendingNamedStyle is not null)
        { _pendingNamedStyle = null; _pendingRunFmt = null; _pendingFontFormatting = null; }
        return null;
    }

    private PendingNamedStyleInput? PreparePendingNamedStyleInput(Paragraph paragraph, int offset, string text)
    {
        var intent = CurrentPendingNamedStyle();
        if (intent is null || string.IsNullOrEmpty(text) || text.IndexOfAny(['\r', '\n']) >= 0
            || !ReferenceEquals(intent.Paragraph, paragraph) || !PendingNamedStyleCaretCurrent(paragraph, offset)) return null;
        return _pendingNamedStyleInput = new(intent, checked(offset + text.Length));
    }

    private void CompletePendingNamedStyleInput()
    {
        if (_pendingNamedStyleInput is not { } input) return;
        var intent = input.Intent;
        if (input.Receipt is not { } receipt || !ReferenceEquals(receipt.Document, intent.Canonical)
            || !ReferenceEquals(receipt.Paragraph, intent.Paragraph) || receipt.CaretOffset != input.ExpectedOffset
            || !PendingNamedStyleBindingCurrent(intent) || !receipt.IsCurrent
            || !PendingNamedStyleCaretCurrent(receipt.Paragraph, receipt.CaretOffset))
        { _pendingNamedStyle = null; return; }
        // This receipt came from the admitted command's Apply. Do not recapture foreign state after
        // Changed: an observer can replace the catalog/source or rebind this view during publication.
        _pendingNamedStyle = intent with { Initial = null, Catalog = receipt.Catalog, Receipt = receipt };
        _pendingRunFmt = intent.Formatting;
    }

    private void UpdatePendingNamedStyleFormatting(RunFormatting formatting)
    {
        if (CurrentPendingNamedStyle() is { } intent) _pendingNamedStyle = intent with { Formatting = formatting };
    }

    private void RetireStalePendingNamedStyle()
    {
        if (_pendingNamedStyle is { } intent && !PendingNamedStyleIsCurrent(intent))
        { _pendingNamedStyle = null; _pendingFontFormatting = null; _pendingRunFmt = null; }
    }
}
