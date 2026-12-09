using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Ledger = FreeW.Core.Model.StoryParagraphCompositionLedger;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static long _nextCompositionLease;
    private PreparedBodyCompositionTransaction? PrepareBodyComposition(TextInputMethodContext context)
    {
        if (!IsBodyPreeditContext(context) || !IsFocused || !IsEffectivelyEnabled || IsEditingLocked
            || _pendingNamedStyle is not null || !ReferenceEquals(_editingSession.Document, context.Document)
            || CaptureExternalMutationInvocation() is null) return null;
        return PreparedBodyCompositionTransaction.Prepare(_editingSession, context.BlockIndex,
            new(Math.Min(context.Selection.Start, context.Selection.End), Math.Abs(context.Selection.End - context.Selection.Start)));
    }
    private void RetirePreeditForModelChange()
    {
        // The authority may notify its Changed observers before the bound renderer. A new draft
        // begun by such an observer already owns the accepted checkpoint; this later notification
        // must not erase it. No legacy or stale draft gets this exception.
        if (_textInputMethodClient is BodyCompositionTextInputMethodClient client
            && client.HasCurrentDraftForModelNotification) return;
        RetireActivePreedit();
    }

    private Ledger.TypingStyle CompositionTypingStyle(TextInputMethodContext context)
    {
        var start = Math.Min(context.Selection.Start, context.Selection.End); var paragraph = context.Paragraph!;
        var link = ActiveLink(paragraph, start);
        return new(PendingFontFormattingForCurrentCaret(paragraph, start) ?? ActiveFormatting(paragraph, start),
            HyperlinkUrl: link?.Url, HyperlinkAnchor: link?.Anchor, HyperlinkTooltip: link?.Tooltip);
    }

    // Only an eligible BODY client advertises the optional protocol. A fresh unsupported story keeps
    // its legacy normal-input client. Once this interface is claimed, refusal never means RawText.
    private sealed class BodyCompositionTextInputMethodClient : DocumentTextInputMethodClient, ITextCompositionClient
    {
        private readonly DocumentView _owner;
        private CompositionState? _state;
        // Current-lease retry state is separate from completed receipts. A reentrant observer can
        // begin a NEW mark/lease while the old accepted call is still returning its acknowledgement.
        private readonly Queue<(TextCompositionRequest Request, TextCompositionResult Result)> _accepted = new();
        private sealed record CompositionState(long Lease, PreparedBodyCompositionTransaction Transaction,
            Ledger.TypingStyle Style, TextInputMethodContext Context, ExternalMutationInvocation Invocation)
        {
            public long LastOperation;
            public TextCompositionRequest? LastRequest;
            public TextCompositionResult? LastResult;
        }
        private TextCompositionResult Remember(CompositionState state, TextCompositionRequest request, TextCompositionResult result)
        {
            state.LastOperation = request.OperationId; state.LastRequest = request; state.LastResult = result;
            if (result.Effect == TextCompositionEffect.Committed)
            {
                _accepted.Enqueue((request, result with { Snapshot = null }));
                // Older evicted requests still fail closed on their stale lease/revision; they
                // never reapply. Retain a bounded recent ACK window, without model/UI references.
                while (_accepted.Count > 8) _accepted.Dequeue();
            }
            return result;
        }
        internal BodyCompositionTextInputMethodClient(DocumentView owner, TextInputMethodContext context)
            : base(owner, context, true) { _owner = owner; }
        public void ClearComposition() => _state = null;
        public bool HasCurrentDraftForModelNotification => _state is { } state
            && Preedit is { HasDraft: true } projection && ReferenceEquals(projection, _owner._bodyPreedit)
            && Current(state) && projection.IsCurrent(_owner);
        private bool Current(CompositionState state) => ReferenceEquals(_owner._textInputMethodClient, this)
            && HasContext && SameBinding(state.Context) && _owner.IsFocused && _owner.IsEffectivelyEnabled
            && !_owner.IsEditingLocked && state.Transaction.IsCurrent
            && _owner.IsExternalMutationInvocationCurrent(state.Invocation)
            && _owner.TryGetTextInputMethodContext(out _) == state.Context
            && _owner.CompositionTypingStyle(state.Context) == state.Style;
        public TextCompositionSnapshot? GetCompositionSnapshot()
        {
            if (!Dispatcher.UIThread.CheckAccess()) return null;
            if (_state is { } existing)
            {
                if (Current(existing)) return Snapshot(existing);
                _owner.ClearClientPreedit(this); return null;
            }
            if (!ReferenceEquals(_owner._textInputMethodClient, this) || Context is not { } context
                || !SameBinding(context) || _owner.PrepareBodyComposition(context) is not { } transaction
                || _owner.CaptureExternalMutationInvocation() is not { } invocation) return null;
            var style = _owner.CompositionTypingStyle(context);
            var lease = System.Threading.Interlocked.Increment(ref _nextCompositionLease);
            if (lease <= 0) return null;
            var state = new CompositionState(lease, transaction, style, context, invocation);
            // A surrounding-text query does not clone a drawing document. Only the first marked
            // operation needs that surface; ordinary same-client committed updates stay lightweight.
            if (!Current(state)) return null;
            _state = state;
            return Snapshot(state);
        }
        private static TextCompositionSnapshot Snapshot(CompositionState state)
        {
            var value = state.Transaction.Draft.Current;
            return new(state.Lease, value.Version, value.Text, Range(value.Selection), value.Mark is { } mark ? Range(mark) : null);
        }
        private static TextCompositionRange Range(Ledger.TextRange range) => new(range.Start, range.Length);
        private static Ledger.TextRange? Range(TextCompositionRange? range) => range is { } value ? new(value.Start, value.Length) : null;
        public TextCompositionResult ApplyComposition(TextCompositionRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!Dispatcher.UIThread.CheckAccess()) return new(TextCompositionStatus.Refused, TextCompositionEffect.NoChange, request.OperationId, null);
            // Retry is idempotent even if the successful command's Changed observer detached this client.
            foreach (var accepted in _accepted)
                if (accepted.Request == request) return accepted.Result;
            if (_state is { } retry && retry.LastRequest == request && retry.LastResult is { } cached)
                return cached with { Snapshot = Current(retry) ? cached.Snapshot : null };
            TextCompositionResult Refused() => new(TextCompositionStatus.Refused, TextCompositionEffect.NoChange, request.OperationId, null);
            if (request.OperationId <= 0 || !Enum.IsDefined(request.Kind) || _state is not { } state
                || request.LeaseId != state.Lease || request.OperationId <= state.LastOperation
                || request.ExpectedRevision != state.Transaction.Draft.Current.Version || !Current(state)) return Refused();
            var draft = state.Transaction.Draft;
            if (request.Kind == TextCompositionOperation.Insert && request.ReplacementRange is null
                && draft.Current.Mark is null && draft.Current.Version == 0)
            {
                if (request.Text is null || !IsTextInputMethodLiteralText(request.Text)) return Refused();
                if (request.Text.Length == 0)
                {
                    return Remember(state, request, new(TextCompositionStatus.Handled, TextCompositionEffect.NoChange, request.OperationId, Snapshot(state)));
                }
                var ordinary = new OrdinaryCompositionInvocation(_owner, this, state.Transaction, state.Context, state.Style, state.Invocation);
                var committed = _owner.ApplyOrdinaryCompositionInput(ordinary, request.Text);
                return Remember(state, request, new(committed ? TextCompositionStatus.Handled : TextCompositionStatus.Refused,
                    committed ? TextCompositionEffect.Committed : TextCompositionEffect.NoChange, request.OperationId, null));
            }
            Ledger.Result result;
            switch (request.Kind)
            {
                case TextCompositionOperation.SetMarked:
                    if (request.SelectionInMarkedText is not { } selected) return Refused();
                    result = draft.SetMarked(request.ExpectedRevision, request.Text, new(selected.Start, selected.Length), state.Style, Range(request.ReplacementRange));
                    break;
                case TextCompositionOperation.Insert:
                    result = draft.Insert(request.ExpectedRevision, request.Text, state.Style, Range(request.ReplacementRange)); break;
                case TextCompositionOperation.Accept:
                    result = draft.Accept(request.ExpectedRevision); break;
                case TextCompositionOperation.Cancel:
                    result = draft.Cancel(request.ExpectedRevision); break;
                default: return Refused();
            }
            if (result.Status is Ledger.OperationStatus.Refused or Ledger.OperationStatus.Stale) return Refused();
            var snapshot = Snapshot(state); var effect = TextCompositionEffect.NoChange;
            if (result.Status == Ledger.OperationStatus.Updated)
            {
                // Provider/font snapshot work can run callbacks; the prepared authority/style was
                // captured first and must still match afterward, before publishing any visual draft.
                if (Preedit is not { } projection || !projection.IsCurrent(_owner))
                {
                    _owner.ClearClientPreedit(this);
                    projection = _owner.PrepareBodyPreedit(this, state.Context);
                    if (projection is null || !Current(state)) { projection?.Dispose(); return Refused(); }
                    Preedit = projection; _state = state;
                }
                projection.SetVirtual(result.State); _owner._bodyPreedit = projection;
                _owner.InvalidateMeasure(); _owner.InvalidateVisual(); NotifyPreeditCursorChanged(); effect = TextCompositionEffect.Draft;
            }
            else if (result.Status == Ledger.OperationStatus.Canceled)
            { _owner.ClearClientPreedit(this); _owner.InvalidateMeasure(); _owner.InvalidateVisual(); effect = TextCompositionEffect.Canceled; }
            else if (result.Status == Ledger.OperationStatus.Accepted)
            {
                var command = state.Transaction.CreateCommand();
                if (command is null) { _owner.ClearClientPreedit(this); return Refused(); }
                var committed = _owner.CommitBodyComposition(command, state.Context, this);
                effect = committed ? TextCompositionEffect.Committed : TextCompositionEffect.NoChange;
                // Publication may have rebound/closed this view or made another accepted source edit.
                // Its own command receipt still proves acceptance; only query data is retired.
                if (!ReferenceEquals(_owner._textInputMethodClient, this) || !SameBinding(state.Context)
                    || command.Receipt?.IsCurrent != true) snapshot = null;
            }
            if (effect == TextCompositionEffect.Draft && !Current(state)) snapshot = null;
            return Remember(state, request, new(TextCompositionStatus.Handled, effect, request.OperationId, snapshot));
        }
        private DocumentView? GeometrySurface(long lease, long revision, out CompositionState? state)
        {
            state = _state;
            if (!Dispatcher.UIThread.CheckAccess() || state is null || state.Lease != lease || state.Transaction.Draft.Current.Version != revision || !Current(state)) return null;
            if (Preedit is { HasDraft: true } projection)
            { _owner.LayoutBodyPreedit(projection, _owner.Bounds.Size); return projection.IsCurrent(_owner) ? projection.Surface : null; }
            return _owner;
        }
        public TextCompositionGeometry? GetCompositionGeometry(long leaseId, long revision, TextCompositionRange range)
        {
            var surface = GeometrySurface(leaseId, revision, out var state);
            if (surface is null || state is null || !range.Fits(state.Transaction.Draft.Current.Text)) return null;
            var geometry = surface.BodyCompositionGeometry(state.Context.BlockIndex, range);
            return Current(state) && geometry is not null && geometry.ActualRange.Fits(state.Transaction.Draft.Current.Text)
                && double.IsFinite(geometry.Rect.X) && double.IsFinite(geometry.Rect.Y)
                && double.IsFinite(geometry.Rect.Width) && double.IsFinite(geometry.Rect.Height)
                && geometry.Rect.Width > 0 && geometry.Rect.Height > 0 ? geometry : null;
        }
        public int? GetCompositionIndex(long leaseId, long revision, Point point)
        {
            var surface = GeometrySurface(leaseId, revision, out var state);
            if (surface is null || state is null || !double.IsFinite(point.X) || !double.IsFinite(point.Y)) return null;
            var hit = surface.BodyCompositionIndex(state.Context.BlockIndex, point);
            return Current(state) && hit is { } index && index >= 0 && index <= state.Transaction.Draft.Current.Text.Length
                && new TextCompositionRange(index, 0).Fits(state.Transaction.Draft.Current.Text) ? index : null;
        }
    }

    private static void RestoreCompositionCaret(DocumentView view, TextCaretState state) => view.RestoreTextCaretState(state);
    private bool CommitBodyComposition(PreparedBodyCompositionCommand command, TextInputMethodContext context, DocumentTextInputMethodClient origin,
        OrdinaryCompositionInvocation? ordinary = null, SourceBoundParagraphFormattingCommand? paragraphFormatting = null)
    {
        var bus = _bus; var before = CaptureTextCaretState(); var recipient = _textStateRecipient;
        var originalProjection = origin.Preedit;
        _textGestureLayoutWidth = _laidOutWidth > 0 && double.IsFinite(_laidOutWidth)
            ? _laidOutWidth
            : Bounds.Width > 0 && double.IsFinite(Bounds.Width) ? Bounds.Width : FallbackWidth;
        using var scope = bus.BeginCommandScope(() =>
        {
            // Same model-cache flush as RunTextGesture, before deferred notifications publish.
            RebindHeaderFooterCaretOwner();
            ClearBitmapCache();
            InvalidateLayoutAndVisual();
            _bodyCaretAffinity = null; _pendingBodyHitAffinity = null;
        });
        _textGestureActive = true;
        try
        {
            bus.Execute(command);
            if (command.Receipt is not { } receipt) { scope.Commit(command.Label); return false; }
            ordinary?.SealApplied(receipt);
            if (paragraphFormatting is not null) bus.Execute(paragraphFormatting);
            if (ReferenceEquals(_doc, receipt.Document) && ReferenceEquals(_caretBindingIdentity, before.BindingIdentity))
            {
                ClearPendingFontFormatting(); _caret = new(context.BlockIndex, command.CaretOffset + command.SelectionLength);
                _selectionAnchor = new(context.BlockIndex, command.CaretOffset); InvalidateLayoutAndVisual();
            }
            var after = ReferenceEquals(_caretBindingIdentity, before.BindingIdentity) ? CaptureTextCaretState() : before;
            ordinary?.SealCaret(after); // Expected own result, captured before publication, not foreign UI recapture.
            _textGestureActive = false;
            if (ordinary is not null) _ordinaryComposition = null; // No stale interception during observers.
            scope.Commit(command.Label, accepted => recipient is not null
                ? StateRestoringDocumentCommand<TextCaretState>.FromAppliedWithRecipient(accepted, before, after, recipient, EstimateTextCaretStateBytes(before, after))
                : StateRestoringDocumentCommand<TextCaretState>.FromAppliedWithWeakRecipient(accepted, before, after, this, RestoreCompositionCaret, EstimateTextCaretStateBytes(before, after)));
            CaretMoved?.Invoke();
            return true;
        }
        catch when (scope.IsCommitted) { return true; } // Observer failure is not a new refusal/retry.
        finally
        {
            _textGestureActive = false;
            if (!scope.IsCompleted) scope.Rollback();
            // Clear only the originating client's detached drawing owner. A Changed observer may
            // have installed a new client/composition, which this completed gesture does not own.
            if (originalProjection is not null && ReferenceEquals(origin.Preedit, originalProjection)) ClearClientPreedit(origin);
            if (ordinary is not null && ordinary.CanContinue && _ordinaryComposition is null) _ordinaryComposition = ordinary;
        }
    }

    private TextCompositionGeometry? BodyCompositionGeometry(int block, TextCompositionRange range)
    {
        if (_laidOutWidth < 0)
            Relayout(_textGestureActive ? _textGestureLayoutWidth
                : Bounds.Width > 0 && double.IsFinite(Bounds.Width) ? Bounds.Width : FallbackWidth);
        foreach (var item in _bodyTextLines.Where(item => item.Block == block))
        {
            var first = item.Line.FirstTextSourceIndex; var end = first + item.Line.Length;
            if (range.Start < first || range.Start >= end && !(range.Length == 0 && range.Start == end)) continue;
            var origin = BodyTextOrigin(item);
            if (range.Length == 0)
            {
                var x = item.Line.GetDistanceFromCharacterHit(new(range.Start, 0));
                return new(range, new Rect(origin.X + x, origin.Y, 1.5, item.Line.Height));
            }
            var last = Math.Min(range.End, end);
            var bounds = item.Line.GetTextBounds(range.Start, last - range.Start);
            if (bounds.Count == 0) return null;
            var fragment = bounds[0];
            if (fragment.TextRunBounds.Count == 0) return null;
            var actualStart = fragment.TextRunBounds.Min(value => value.TextSourceCharacterIndex);
            var actualEnd = fragment.TextRunBounds.Max(value => value.TextSourceCharacterIndex + value.Length);
            if (actualStart < 0 || actualEnd <= actualStart || _doc.Blocks.ElementAtOrDefault(block) is not Paragraph paragraph
                || actualEnd > paragraph.PlainText.Length) return null;
            // Return the first actual shaped fragment, including any cluster expansion reported
            // by the formatter. Do not join disjoint bidi boxes or report the whole wrapped range.
            return new(new(actualStart, actualEnd - actualStart), fragment.Rectangle.Translate(new Vector(origin.X, origin.Y)));
        }
        // Conventional literal lines are laid out as source-indexed glyph cells. Return the first
        // actual line fragment, never a body ordinal/cue or an invented whole-range caret rectangle.
        var glyphs = _placed.Where(glyph => glyph.Block == block && glyph.ShapedText is null && (range.Length == 0 || !glyph.Sentinel)).ToArray();
        var firstGlyph = glyphs.Where(value => value.Offset == range.Start).Select(value => (PlacedChar?)value).FirstOrDefault();
        if (firstGlyph is not { } glyph) return null;
        if (range.Length == 0) return new(range, new Rect(glyph.X, glyph.Y, 1.5, glyph.LineHeight));
        var page = RenderedPageIndexForPoint(glyph.X, glyph.Y); var column = ColumnIndexForRenderedX(glyph.X, page);
        var line = glyphs.Where(value => value.Offset >= range.Start && value.Offset < range.End && value.Y == glyph.Y
            && RenderedPageIndexForPoint(value.X, value.Y) == page && ColumnIndexForRenderedX(value.X, page) == column).ToArray();
        if (line.Length == 0) return null;
        return new(new(range.Start, line[^1].Offset + 1 - range.Start), new Rect(line.Min(value => value.X), glyph.Y,
            line.Max(value => value.X + value.W) - line.Min(value => value.X), glyph.LineHeight));
    }
    private int? BodyCompositionIndex(int block, Point point)
    {
        if (_laidOutWidth < 0)
            Relayout(_textGestureActive ? _textGestureLayoutWidth
                : Bounds.Width > 0 && double.IsFinite(Bounds.Width) ? Bounds.Width : FallbackWidth);
        // A blank paragraph has a real caret/sentinel but no text character to hit. Its only
        // surrounding-text index is zero, and only the actual owned caret rectangle admits it.
        if (_doc.Blocks.ElementAtOrDefault(block) is Paragraph { PlainText.Length: 0 })
        {
            var geometry = BodyCompositionGeometry(block, new(0, 0));
            return geometry is not null && geometry.Rect.Contains(point) ? 0 : null;
        }
        foreach (var item in _bodyTextLines.Where(item => item.Block == block))
        {
            var origin = BodyTextOrigin(item); var page = RenderedPageIndexForPoint(origin.X, origin.Y);
            if (_surfacePlan.UsesProjectedPageFlow && RenderedPageIndexForPoint(point.X, point.Y) != page) continue;
            if (ColumnIndexForRenderedX(point.X, page) != ColumnIndexForRenderedX(origin.X, page)) continue;
            if (point.Y < origin.Y || point.Y > origin.Y + item.Line.Height) continue;
            var hit = item.Line.GetCharacterHitFromDistance(point.X - origin.X);
            return hit.FirstCharacterIndex + hit.TrailingLength;
        }
        var pointPage = RenderedPageIndexForPoint(point.X, point.Y); var pointColumn = ColumnIndexForRenderedX(point.X, pointPage);
        var glyphs = _placed.Where(glyph => glyph.Block == block && glyph.ShapedText is null && !glyph.Sentinel
            && point.Y >= glyph.Y && point.Y <= glyph.Y + glyph.LineHeight
            && RenderedPageIndexForPoint(glyph.X, glyph.Y) == pointPage && ColumnIndexForRenderedX(glyph.X, pointPage) == pointColumn).ToArray();
        if (glyphs.Length == 0) return null;
        var closest = glyphs.MinBy(glyph => Math.Abs(point.X - glyph.X - glyph.W / 2))!;
        return closest.Offset + (point.X > closest.X + closest.W / 2 ? 1 : 0);
    }
}
