using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Invocation-local shape source/policy capture. It grants no permanent permission and
/// contains no provider or UI callback. Accepted command history never retains this preparation.</summary>
public sealed class ShapeCharacterFormattingPreparation
{
    internal readonly DocumentEditingSession Session;
    internal readonly TextDocument Document;
    internal readonly DocumentCommandBus Commands;
    internal readonly ShapeTextSourceTarget Target;
    internal readonly int ParagraphIndex, From, To;
    internal readonly Paragraph Source;
    internal readonly NoteCharacterFormattingPolicy Policy;
    internal readonly ShapeCharacterFormattingCapability Capability;
    internal readonly Run[] Runs;
    internal readonly NoteRunState[] Values;
    internal readonly BookmarkBoundary[] Bookmarks;
    private readonly ParagraphReplayPolicy _paragraphPolicy, _anchorPolicy;
    private readonly NoteRunState _anchor;
    private readonly Paragraph[] _paragraphs;

    internal ShapeCharacterFormattingPreparation(DocumentEditingSession session, TextDocument document,
        DocumentCommandBus commands, ShapeTextSourceTarget target, int paragraphIndex, Paragraph source,
        int from, int to, NoteCharacterFormattingPolicy policy, ShapeCharacterFormattingCapability capability)
    {
        Session = session; Document = document; Commands = commands; Target = target;
        ParagraphIndex = paragraphIndex; Source = source; From = from; To = to;
        Policy = policy; Capability = capability;
        Runs = source.Runs.ToArray(); Values = Runs.Select(run => new NoteRunState(run)).ToArray();
        Bookmarks = source.BookmarkBoundaries.ToArray(); _paragraphPolicy = new(source);
        _anchor = new(target.AnchorRun); _anchorPolicy = new(target.AnchorParagraph);
        _paragraphs = target.Shape.TextParagraphs.ToArray();
    }

    internal static bool ScopeIsAvailable(TextDocument document, ShapeCharacterFormattingCapability capability) =>
        capability != ShapeCharacterFormattingCapability.HeaderFooterUntrackedClear
        || !document.TrackRevisions && document.Protection.Mode == ProtectionMode.None;

    internal static bool AnchorIsEditable(TextDocument document, ShapeTextSourceTarget target) =>
        target.AnchorRun.Control is null || ContentControlInteractionPlanner.CanEditContentControlText(target.AnchorRun,
            RestrictEditingEnforcementPolicy.From(document.Protection, document.MarkedAsFinal));

    internal bool SourceIsCurrent()
    {
        if (!Policy.InitialIsCurrent(Document) || !ScopeIsAvailable(Document, Capability)
            || !AnchorIsEditable(Document, Target)) return false;
        try
        {
            Policy.ValidateAvailability(Document); Target.ValidateSource(Document);
            Target.ValidateParagraph(ParagraphIndex, Source); Target.ValidateAvailability(Source, From, To);
        }
        catch (InvalidOperationException) { return false; }
        return _paragraphs.SequenceEqual(Target.Shape.TextParagraphs, ReferenceEqualityComparer.Instance)
            && _paragraphPolicy.SameValues(new(Source)) && _anchorPolicy.SameValues(new(Target.AnchorParagraph))
            && _anchor.Equals(new NoteRunState(Target.AnchorRun))
            && Runs.SequenceEqual(Source.Runs, ReferenceEqualityComparer.Instance)
            && Values.SequenceEqual(Source.Runs.Select(run => new NoteRunState(run)))
            && Values.All(value => value.IsCurrent) && Bookmarks.SequenceEqual(Source.BookmarkBoundaries)
            && EditShapeTextParagraphCommand.IsLiteralFormattingRange(Source, From, To);
    }
}
