using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Ledger = FreeW.Core.Model.StoryParagraphCompositionLedger;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private OrdinaryCompositionInvocation? _ordinaryComposition;
    // This scope lives only on the native call stack. It is suspended before every publication;
    // accepted commands/history contain typed model data and the weak state recipient only.
    private sealed class OrdinaryCompositionInvocation(DocumentView owner, DocumentTextInputMethodClient client,
        PreparedBodyCompositionTransaction transaction, TextInputMethodContext context, Ledger.TypingStyle style,
        ExternalMutationInvocation invocation)
    {
        private PreparedBodyComposition? _next = transaction.Draft;
        private BodyCompositionAppliedReceipt? _ownReceipt;
        private TextCaretState? _expectedCaret;
        public bool Accepted { get; private set; }
        public bool CanContinue => _next?.IsCurrent == true && ReferenceEquals(owner._textInputMethodClient, client)
            && client.SameBinding(context) && !owner.HasActivePreedit(client) && owner.IsFocused && owner.IsEffectivelyEnabled && !owner.IsEditingLocked
            && owner.IsExternalMutationInvocationCurrent(invocation, requireUnchangedSource: false) && OwnCaretIsCurrent;
        private bool OwnCaretIsCurrent
        {
            get
            {
                var actual = owner.TryGetTextInputMethodContext(out _, scalarBodySelection: true);
                if (_expectedCaret is not { } expected) return actual == context;
                return actual is { Story: TextInputStory.Body } && ReferenceEquals(actual.Document, context.Document)
                    && ReferenceEquals(actual.Paragraph, context.Paragraph) && actual.BlockIndex == context.BlockIndex
                    && actual.Text == _next!.Current.Text && owner._caret == expected.BodyCaret
                    && (owner._selectionAnchor ?? owner._caret) == (expected.BodyAnchor ?? expected.BodyCaret);
            }
        }
        public void SealCaret(TextCaretState expected) => _expectedCaret = expected;
        public void SealApplied(BodyCompositionAppliedReceipt receipt)
        {
            _ownReceipt = receipt;
            // Prepare from the command-owned after values BEFORE any Changed callback. Never
            // adopt a foreign current paragraph/catalog after the first history record publishes.
            _next = receipt.PrepareContinuation();
        }
        public void Insert(string text)
        {
            if (!CanContinue) return;
            var command = transaction.PrepareOrdinaryInsertion(text, style);
            if (command is not null && owner.CommitBodyComposition(command, context, client, this) && _ownReceipt is not null) Accepted = true;
        }
        public bool Edit(Action<Paragraph> plan, int caretOffset, ListKind? list = null)
        {
            if (!CanContinue || _next is not { } source) return false;
            var detached = source.Current.ToParagraph(); plan(detached); // Planning only; never retained.
            var command = source.CreateLiteralEdit(detached, new(caretOffset, 0));
            if (command is null) return false;
            SourceBoundParagraphFormattingCommand? formatting = list is { } kind
                ? new(context.Document, context.BlockIndex, context.Paragraph!,
                    context.Paragraph!.Formatting with { ListKind = kind, ListLevel = 0 }, context.Paragraph.StyleId)
                : null;
            var accepted = owner.CommitBodyComposition(command, context, client, this, formatting);
            Accepted |= accepted && _ownReceipt is not null; return accepted;
        }
    }
    private bool ApplyOrdinaryCompositionInput(OrdinaryCompositionInvocation invocation, string text)
    {
        if (_ordinaryComposition is not null) return false;
        _ordinaryComposition = invocation;
        try { ApplyOrdinaryTextInput(text); return invocation.Accepted; }
        catch when (invocation.Accepted) { return true; } // Accepted first record is never retried after an observer retires UI.
        finally { if (ReferenceEquals(_ordinaryComposition, invocation)) _ordinaryComposition = null; }
    }
}
