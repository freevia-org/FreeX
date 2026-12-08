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
    public bool IsCurrent => ReferenceEquals(_session.Document, _document)
        && ReferenceEquals(_session.Commands, _commands) && Draft.IsCurrent;
    public static PreparedBodyCompositionTransaction? Prepare(DocumentEditingSession session, int blockIndex,
        StoryParagraphCompositionLedger.TextRange selection)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Commands.GetCommittedState().Availability != DocumentCommittedStateAvailability.Available) return null;
        var draft = PreparedBodyComposition.Create(session.Document, blockIndex, selection);
        return draft is null ? null : new(session, draft);
    }
    public PreparedBodyCompositionCommand? CreateCommand() => IsCurrent ? Draft.CreateCommand() : null;
}
