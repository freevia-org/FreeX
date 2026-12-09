using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Read-only admission for pending formatting at an exact literal note insertion point.
/// It prepares no edit, materializes no paragraph and grants no selected-range authority.</summary>
public static class NoteCharacterFormattingAdmission
{
    public static bool CanSetInsertionFormatting(NoteParagraphAddress address, NoteTextPoint point)
    {
        ArgumentNullException.ThrowIfNull(address);
        var paragraph = address.Paragraph; var owner = address.Owner;
        if (!address.IsCurrent || point.AfterAtomic || !NoteLiteralEditPlanner.TryOffset(paragraph, point, out _)
            || !RestrictEditingEnforcementPolicy.From(owner.Document.Protection, owner.Document.MarkedAsFinal)
                .Allows(RestrictEditingOperationKind.BodyFormatting)) return false;
        if (point.SourceRun is { } run && (StoryParagraphRunEditPlanner.IsAtomic(run)
            || run.Revision is not (RevisionKind.None or RevisionKind.Inserted) || run.NestedRevision is not null || run.MoveRevisionId is not null
            || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)
            || ContentControlInteractionPlanner.IsContentControlLocked(run.Control))) return false;
        try
        {
            address.ValidateContentLocks();
            NoteGraphOwnership.ValidateCurrent(owner);
            return true;
        }
        catch (NoteStoryIntegrityException) { return false; }
    }
}
