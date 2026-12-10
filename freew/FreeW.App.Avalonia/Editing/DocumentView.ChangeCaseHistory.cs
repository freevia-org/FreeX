using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // This finite route changes printable ASCII letters only. Other case modes, expanded
    // Unicode mappings and structured/annotated stories retain their existing route.
    private bool TryCapitalizeAsciiBodySelection()
    {
        if (IsEditingLocked || TrackChangesEnabled || _doc.Protection.Mode != ProtectionMode.None
            || HasLiveNoteBinding || HasHeaderFooterShapeCaretDomain || _hfCaret is not null
            || _shapeCaret is not null || _cellCaret is not null || _bodyNestedCaret is not null
            || _selectedInlineObject is not null || _selectedFloating is not null
            || _selectedFloatingGroupChild is not null || _selectedFloatingObjects.Count > 0
            || HasBodyBlockSelection || CurrentFindNestedCueIsActive()
            || NormalizedSelection() is not { } selection) return false;
        var commands = new List<SourceBoundParagraphRunEditCommand>();
        var sources = new List<(int Index, Paragraph Source, StructuralRevisionSourceWitness Witness)>();
        for (var index = selection.Start.Block; index <= selection.End.Block; index++)
        {
            if (index < 0 || index >= _doc.Blocks.Count || _doc.Blocks[index] is not Paragraph source
                || !IsEditable(source) || !PlainAsciiCaseParagraph(source)) return false;
            var text = source.PlainText;
            var from = index == selection.Start.Block ? selection.Start.Offset : 0;
            var to = index == selection.End.Block ? selection.End.Offset : text.Length;
            if (from < 0 || to < from || to > text.Length) return false;
            sources.Add((index, source, new(source)));
            var transformed = ChangeCase.Apply(text[from..to], CaseKind.Capitalize);
            if (transformed.Length != to - from) return false;
            if (text.AsSpan(from, to - from).SequenceEqual(transformed.AsSpan())) continue;
            var runs = new List<Run>(); var offset = 0;
            foreach (var run in source.Runs)
            {
                var characters = run.Text.ToCharArray();
                for (var local = 0; local < characters.Length; local++)
                    if (offset + local >= from && offset + local < to)
                        characters[local] = transformed[offset + local - from];
                // Preserve raw rPr/rStyle and run boundaries rather than round-tripping cells.
                runs.Add(RevisionEditPlanner.CloneRunWithText(run, new string(characters)));
                offset += characters.Length;
            }
            var plan = new StoryParagraphRunEditPlan(runs, source.BookmarkBoundaries.ToArray(), from, to, to);
            commands.Add(SourceBoundParagraphRunEditCommand.ForBody(_doc, index, source, plan, "Change Case"));
        }
        if (commands.Count == 0) return true;
        var document = _doc; var bus = _bus; var stamp = CaptureClipboardSelectionStamp();
        if (!MatchesClipboardSelectionStamp(stamp)
            || sources.Any(item => !ReferenceEquals(document.Blocks[item.Index], item.Source) || !item.Witness.IsCurrent)) return true;
        RunTextGesture("Change Case", () =>
        {
            if (!ReferenceEquals(document, _doc) || !ReferenceEquals(bus, _bus)) return;
            foreach (var command in commands) bus.Execute(command);
        });
        return true;
    }

    private static bool PlainAsciiCaseParagraph(Paragraph paragraph) =>
        paragraph.BlockContentControl is null && paragraph.BlockCustomXml is null
        && paragraph.ParagraphFormatRevision is null && paragraph.MarkRevision == RevisionKind.None
        && paragraph.MarkRevisionAuthor is null && paragraph.MarkRevisionDateXml is null
        && paragraph.SpanningFieldStart is null && paragraph.SpanningFieldOwner is null && !paragraph.EndsSpanningField
        && paragraph.BookmarkBoundaries.Count == 0 && paragraph.BookmarkNames.Count == 0
        && paragraph.Runs.All(run => !StoryParagraphRunEditPlanner.IsAtomic(run) && run.Control is null
            && run.CommentId is null && run.Revision == RevisionKind.None && run.FormatRevision is null
            && run.RevisionAuthor is null && run.RevisionDateXml is null
            && run.MoveRevisionId is null && run.NestedRevision is null
            && run.HyperlinkUrl is null && run.HyperlinkAnchor is null && run.HyperlinkTooltip is null
            && run.Text.All(character => character is >= ' ' and <= '~'));
}
