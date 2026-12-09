using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Invocation-local preparation for one canonical BODY paragraph. Accepted history only
/// retains its concrete Core command. The preparation never owns an editor or native client.</summary>
public sealed class PreparedBodyCompositionTransaction
{
    private readonly DocumentEditingSession _session;
    private readonly TextDocument _document;
    private readonly DocumentCommandBus _commands;
    private PreparedBodyCompositionTransaction(DocumentEditingSession session, PreparedBodyComposition draft)
    { _session = session; _document = session.Document; _commands = session.Commands; Draft = draft; }
    public PreparedBodyComposition Draft { get; }
    public bool IsCurrent => ReferenceEquals(_session.ReviewPolicyDocument, _document) && ReferenceEquals(_session.Document, _document)
        && ReferenceEquals(_session.Commands, _commands) && Draft.IsCurrent;
    public static PreparedBodyCompositionTransaction? Prepare(DocumentEditingSession session, int blockIndex,
        StoryParagraphCompositionLedger.TextRange selection)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!ReferenceEquals(session.Document, session.ReviewPolicyDocument)
            || session.Commands.GetCommittedState().Availability != DocumentCommittedStateAvailability.Available) return null;
        var draft = PreparedBodyComposition.Create(session.Document, blockIndex, selection);
        return draft is null ? null : new(session, draft);
    }
    public PreparedBodyCompositionCommand? PrepareOrdinaryInsertion(string text,
        StoryParagraphCompositionLedger.TypingStyle style)
    {
        if (!IsCurrent || Draft.Current.Mark is not null || Draft.Current.Version != 0) return null;
        var selection = Draft.Current.Selection;
        var detached = Draft.Current.ToParagraph();
        // This draft already admitted literal source data. Its sole empty text placeholder is
        // not an insertion fragment: the normal prefix/suffix planner would duplicate it.
        // Typing formatting is explicit above; original owners remain in Draft's source witness.
        if (detached.Runs.Count == 1 && detached.Runs[0].Text.Length == 0) detached.Runs.Clear();
        var paragraph = DocumentEditingSession.PlanLiteralBodyReplacement(detached, selection.Start,
            selection.Start + selection.Length, text, style.Formatting,
            new DocumentTextHyperlink(style.HyperlinkUrl, style.HyperlinkAnchor, style.HyperlinkTooltip));
        return Draft.CreateLiteralEdit(paragraph, new(selection.Start + text.Length, 0));
    }
    public PreparedBodyCompositionCommand? CreateCommand() => IsCurrent ? Draft.CreateCommand() : null;
}
