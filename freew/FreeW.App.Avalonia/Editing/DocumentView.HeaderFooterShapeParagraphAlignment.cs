using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Alignment is deliberately separate from paragraph dialogs, lists, borders and spacing.
    public bool CanAlignParagraphSelection => HasHeaderFooterShapeCaretDomain
        ? HeaderFooterShapeAlignmentTargets().Count > 0 : CanFormatParagraphSelection;

    internal bool HasHeaderFooterShapeAlignmentDomain => HasHeaderFooterShapeCaretDomain;

    private IReadOnlyList<ParagraphFormattingTarget> HeaderFooterShapeAlignmentTargets()
    {
        if (!HasHeaderFooterShapeCaretDomain || IsEditingLocked || _doc.TrackRevisions
            || _doc.Protection.Mode != ProtectionMode.None) return [];
        EnsureHeaderFooterShapeLayout();
        if (!HeaderFooterShapeRange(out var start, out var end)
            || start.ParagraphIndex != end.ParagraphIndex || !HeaderFooterShapeCanWrite(start, end)) return [];
        try
        {
            var target = ParagraphFormattingTarget.ForShape(start.Target, start.ParagraphIndex, start.Source);
            return target.CanFormat ? [target] : [];
        }
        catch (InvalidOperationException) { return []; }
    }

    private sealed record HeaderFooterShapeAlignmentInvocation(TextDocument Document, object Owner,
        DocumentCommandBus Bus, object Selection, ParagraphFormattingTarget Target);

    // Capture before ribbon Focus: focus callbacks cannot authorize a different source/selection.
    internal object? CaptureHeaderFooterShapeAlignment()
    {
        var targets = HeaderFooterShapeAlignmentTargets();
        return targets.Count == 1 ? new HeaderFooterShapeAlignmentInvocation(_doc, CommandOwnerIdentity,
            _bus, CaptureClipboardSelectionStamp(), targets[0]) : null;
    }

    internal bool TryApplyHeaderFooterShapeAlignment(object invocation, TextAlignment alignment)
    {
        if (!Enum.IsDefined(alignment) || invocation is not HeaderFooterShapeAlignmentInvocation captured
            || !ReferenceEquals(captured.Document, _doc) || !ReferenceEquals(captured.Owner, CommandOwnerIdentity)
            || !ReferenceEquals(captured.Bus, _bus) || !MatchesClipboardSelectionStamp(captured.Selection)) return false;
        var current = HeaderFooterShapeAlignmentTargets();
        if (current.Count != 1 || !captured.Target.HasSameOwner(current[0]) || !captured.Target.CanFormat) return false;
        return RunTextGesture("Paragraph Formatting", () => _editingSession.FormatParagraphTargets(
            [captured.Target], formatting => formatting with { Alignment = alignment, AlignmentIsSet = true }));
    }
}
