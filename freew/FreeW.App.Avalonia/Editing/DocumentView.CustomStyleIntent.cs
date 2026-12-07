using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Transient modal acquisition, never accepted history. Catalog definitions belong to
    /// the canonical document even when the native editor displays a live note projection.</summary>
    internal sealed class CustomStyleIntent(NamedStyleTarget target, StyleCatalogIntent catalog)
    {
        internal NamedStyleTarget Target { get; } = target;
        internal StyleCatalogIntent Catalog { get; set; } = catalog;
        internal TextDocument Document => Catalog.Document;
    }
    internal sealed record CustomStyleResult(CustomStyleIntent Intent, StyleCatalogIntent Catalog, DocumentStyle? Definition);

    internal CustomStyleIntent? CaptureCustomStyleIntent()
    {
        var target = CaptureNamedStyleTarget();
        return target is null ? null : new(target, new StyleCatalogIntent(CommandSourceDocument));
    }
    internal bool IsCustomStyleIntentCurrent(CustomStyleIntent intent) =>
        ReferenceEquals(intent.Document, CommandSourceDocument) && intent.Catalog.IsCurrent && IsNamedStyleTargetCurrent(intent.Target);
    private bool IsCustomStyleOwnerCurrent(CustomStyleIntent intent)
    {
        if (!ReferenceEquals(intent.Target.Owner, this) || intent.Target.Capture is not NamedStyleCapture capture
            || !ReferenceEquals(intent.Document, CommandSourceDocument) || !ReferenceEquals(capture.Document, _doc)
            || !ReferenceEquals(capture.Binding, _bus) || !ReferenceEquals(capture.Owner, CommandOwnerIdentity)
            || !ReferenceEquals(capture.BindingIdentity, _caretBindingIdentity) || IsEditingLocked
            || HasBoundHistory && !IsBoundHistoryCurrent) return false;
        // Own accepted formatting deliberately changes captured payload. Keep physical ownership,
        // without reacquiring a new selection, binding, catalog or equal-data paragraph.
        return capture.Paragraphs.All(item => item.Note?.IsCurrent ?? item.Owner?.IsCurrent ?? false);
    }
    internal bool IsCustomStyleResultCurrent(CustomStyleResult result) =>
        ReferenceEquals(result.Catalog.Document, result.Intent.Document)
        && result.Catalog.IsCurrent && IsCustomStyleOwnerCurrent(result.Intent);
    internal bool CanCreateCustomStyle(CustomStyleIntent intent) => IsCustomStyleIntentCurrent(intent)
        && intent.Target.Capture is NamedStyleCapture { Paragraphs.Length: > 0 } capture
        && (!HasLiveNoteBinding || !TrackChangesEnabled && capture.Paragraphs.All(item => item.Note is not null));

    internal CustomStyleResult? CreateCapturedCustomStyle(CustomStyleIntent intent, StyleDefinitionResult definition)
    {
        if (!CanCreateCustomStyle(intent) || intent.Target.Capture is not NamedStyleCapture capture) return null;
        var catalog = intent.Catalog.PrepareCreate(definition.Name, definition.BasedOnId, definition.Run, definition.Paragraph, definition.NextStyleId);
        IDocumentCommand application;
        if (HasLiveNoteBinding)
        {
            var owner = CurrentNoteInputOwner(); if (owner is null) return null;
            var edits = capture.Paragraphs.Select(item => new NoteParagraphStyleCommand(item.Note!, catalog.StyleId)).ToArray();
            if (edits.Any(edit => !edit.IsAvailable)) return null;
            application = new NoteNewStyleApplicationCommand(owner, catalog, edits);
        }
        else
        {
            if (capture.Paragraphs.Any(item => item.Owner?.CanFormat != true)) return null;
            application = new PreparedNewStyleApplicationCommand(catalog, capture.Paragraphs.Select(item =>
                new SourceBoundParagraphFormattingCommand(item.Owner!, item.Source.Formatting, catalog.StyleId)).ToArray());
        }
        RunTextGesture("New Style", () => _bus.Execute(application));
        return catalog.AcceptedCatalog is { } accepted ? new(intent, accepted, catalog.Definition) : null;
    }
    internal CustomStyleResult? ModifyCapturedCustomStyle(CustomStyleIntent intent, string id, StyleDefinitionResult definition)
    {
        if (!IsCustomStyleIntentCurrent(intent)) return null;
        var command = intent.Catalog.PrepareModify(id, definition.Run, definition.Paragraph, definition.BasedOnId, definition.NextStyleId);
        return command is null ? null : ExecuteCapturedCatalog(intent, command);
    }
    internal CustomStyleResult? DeleteCapturedCustomStyle(CustomStyleIntent intent, string id)
    {
        if (!IsCustomStyleIntentCurrent(intent)) return null;
        var command = intent.Catalog.PrepareDelete(id);
        return command is null ? null : ExecuteCapturedCatalog(intent, command);
    }
    private CustomStyleResult? ExecuteCapturedCatalog(CustomStyleIntent intent, PreparedStyleCatalogCommand command)
    {
        IDocumentCommand admitted = command;
        if (HasLiveNoteBinding)
        {
            var owner = CurrentNoteInputOwner(); if (owner is null) return null;
            admitted = new NotePreparedStyleCatalogCommand(owner, command);
        }
        RunTextGesture(command.Label, () => _bus.Execute(admitted));
        // A no-op needs no new receipt/publication. Never capture the current catalog after a
        // Changed observer; only the command may issue an own-after certificate.
        var accepted = command.AcceptedCatalog ?? intent.Catalog;
        return new(intent, accepted, command.Definition);
    }
}
