using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool TryGetCanonicalExternalMutationTarget(out OpenDocumentEditingSession session, out TextDocument document)
    {
        // These are whole-document body-host operations, not writes into a note projection wrapper.
        // Retired native views must not regain access to their former authority through _doc.
        if (TryGetCanonicalPolicyTarget(out session, out document) && ReferenceEquals(document, _doc)) return true;
        return false;
    }

    private bool TryApplyCanonicalHeaderFooterText(bool footer, string text)
    {
        if (!_hasOpenDocumentBinding) return false;
        if (!TryGetCanonicalExternalMutationTarget(out var session, out var document)) return true;
        var slot = footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var store = document.FinalSectionHeadersFooters;
        var current = HeaderFooterDialogPlanner.GetSlot(store, slot);
        var value = HeaderFooterDialogPlanner.BuildPlainTextHeaderFooter(text, current);
        // Null -> null is not a write. A nonnull replacement is a genuine source-owner change;
        // equal visible text must not hide discarded formatting, tables or field metadata.
        if (ReferenceEquals(current, value)) return true;
        ApplyCanonicalExternalMutation(session, () => HeaderFooterDialogPlanner.SetSlot(store, slot, value));
        if (ReferenceEquals(_openDocumentSession, session) && _documentViewLease?.IsCurrent == true) Focus();
        return true;
    }

    private bool TryApplyCanonicalInspectorRemovals(InspectorRemovalChoice choice)
    {
        if (!_hasOpenDocumentBinding) return false;
        ArgumentNullException.ThrowIfNull(choice);
        if (!TryGetCanonicalExternalMutationTarget(out var session, out var document)) return true;
        var decision = _editingSession.Review.PlanInspectorRemovals(choice);
        if (!InspectorRemovalMutationPlanner.HasEffect(document, decision)) return true;
        ApplyCanonicalExternalMutation(session, () => decision.Apply(document));
        return true;
    }

    private void ApplyCanonicalExternalMutation(OpenDocumentEditingSession session, Action mutate)
    {
        try { mutate(); }
        catch (Exception failure)
        {
            try { session.RecordUnprovenExternalMutation(); }
            catch (Exception reportFailure) { RetainExternalFailureDiagnostic(failure, reportFailure, "report"); }
            try { if (session.AttachedViewCount > 0) session.RefreshAttachedViews(); }
            catch (Exception refreshFailure) { RetainExternalFailureDiagnostic(failure, refreshFailure, "refresh"); }
            throw;
        }
        // A successful checkpoint is published before native projection callbacks. Their failure
        // must not be reclassified as an unproven source mutation or replace this source identity.
        PublishCanonicalPolicyMutation(session, protectionChanged: false);
    }

    private static void RetainExternalFailureDiagnostic(Exception original, Exception diagnostic, string stage)
    {
        // Keep the original mutator's exception identity and stack even when reporting/redrawing fails.
        try { original.Data["FreeW.ExternalMutation." + stage] = diagnostic; }
        catch (Exception) { }
    }
}
