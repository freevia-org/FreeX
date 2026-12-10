using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The automatic Date/Time path supplies its already-captured, nonempty display cache.
    // This adapter neither evaluates fields nor grants tracking/structural editing authority.
    private bool InsertHeaderFooterShapeDateTimeField(Run field)
    {
        if (_textGestureActive || field.ComplexField?.Keyword is not ("DATE" or "TIME") || field.Text.Length == 0
            || field.Text.IndexOfAny(['\r', '\n']) >= 0 || !OrdinaryPolicy()) return false;
        var document = _doc; var bus = _bus; var binding = _caretBindingIdentity;
        var caret = _headerFooterShapeCaret; var anchor = _headerFooterShapeAnchor;
        EnsureHeaderFooterShapeLayout();
        if (!SameInvocation() || !HeaderFooterShapeRange(out var start, out var end)
            || start.ParagraphIndex != end.ParagraphIndex || !HeaderFooterShapeCanWrite(start, end)) return false;
        var source = start.Source;
        if (source.SpanningFieldStart is not null || source.SpanningFieldOwner is not null || source.EndsSpanningField
            || source.MarkRevision != RevisionKind.None || source.ParagraphFormatRevision is not null
            || source.Runs.Any(run => StoryParagraphRunEditPlanner.IsAtomic(run) || run.Control is not null
                || run.Revision != RevisionKind.None || run.NestedRevision is not null || run.MoveRevisionId is not null
                || run.FormatRevision is not null)) return false;
        var witness = new StructuralRevisionSourceWitness(source);
        var plan = StoryParagraphRunEditPlanner.PlanReplace(source, start.Offset, end.Offset, [field]);
        if (plan is null || !SameInvocation() || !witness.IsCurrent || !HeaderFooterShapeCanWrite(start, end)) return false;
        var command = EditShapeTextParagraphCommand.ForUntrackedHeaderFooterField(start.Target, start.ParagraphIndex, source, plan);
        try
        {
            return RunTextGesture("Insert Field", () =>
            {
                if (!SameInvocation() || !witness.IsCurrent || !HeaderFooterShapeCanWrite(start, end)) return false;
                bus.Execute(command);
                if (!command.IsApplied) return false;
                // Bound submission reads the author provider. Its reentry cannot retarget this
                // invocation or admit a newly tracked/protected source before the gesture commits.
                if (!SameInvocation() || !start.Target.IsCurrent || _documentViewLease?.IsCurrent != true
                    || !IsSharedDocumentBindingCurrent) throw new HeaderFooterFieldInvocationChangedException();
                SetAcceptedHeaderFooterShapeCaret(start, start.ParagraphIndex, plan.CaretOffset);
                return true;
            });
        }
        catch (HeaderFooterFieldInvocationChangedException) { return false; } // RunTextGesture rolled back the unpublished command.

        bool OrdinaryPolicy() => !IsEditingLocked && !TrackChangesEnabled && !_doc.TrackRevisions
            && _doc.Protection.Mode == ProtectionMode.None && !_doc.MarkedAsFinal;
        bool SameInvocation() => ReferenceEquals(document, _doc) && ReferenceEquals(bus, _bus)
            && ReferenceEquals(binding, _caretBindingIdentity) && ReferenceEquals(caret, _headerFooterShapeCaret)
            && ReferenceEquals(anchor, _headerFooterShapeAnchor) && OrdinaryPolicy();
    }

    private sealed class HeaderFooterFieldInvocationChangedException : Exception { }
}
