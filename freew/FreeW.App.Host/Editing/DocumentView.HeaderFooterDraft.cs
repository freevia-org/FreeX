using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using WpfRichTextBox = System.Windows.Controls.RichTextBox;
using FreeW.Core.Model;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;

namespace FreeW.App.Host.Editing;

public sealed partial class DocumentView
{
    /// <summary>Read-only child editors own their input; do not apply it to this view's stale selection.</summary>
    internal bool IsInputFromNestedReadOnlyEditor(object? originalSource)
    {
        WpfRichTextBox? sourceEditor = null;
        var node = originalSource as DependencyObject;
        while (node is not null)
        {
            if (ReferenceEquals(node, this))
                return sourceEditor is { IsReadOnly: true };
            if (sourceEditor is null && node is WpfRichTextBox editor)
                sourceEditor = editor;
            // TextElement/ContentElement input sources are not Visuals.
            node = node switch
            {
                FrameworkContentElement content => content.Parent ?? ContentOperations.GetParent(content),
                ContentElement content => ContentOperations.GetParent(content),
                Visual visual => VisualTreeHelper.GetParent(visual) ?? LogicalTreeHelper.GetParent(visual),
                _ => LogicalTreeHelper.GetParent(node)
            };
        }
        return false; // Detached or unrelated editors do not own this view's route.
    }

    /// <summary>Rich ordered-story Enter uses source runs, never a resolved field's display offset.</summary>
    internal bool TrySplitOrderedHeaderFooterParagraph()
    {
        if (HeaderFooterEditDraft.For(_model) is not { } draft) return false;
        // An unsupported cut is consumed rather than allowing native Enter to duplicate opaque owners.
        var native = Selection.IsEmpty ? CaretPosition?.Paragraph : Selection.Start.Paragraph;
        if (native is null || (!Selection.IsEmpty && !ReferenceEquals(native, Selection.End.Paragraph))
            || !TryPrepareNativeFallback(out var restoreReadOnly)) return true;
        try
        {
            var start = Selection.IsEmpty ? CaretPosition : Selection.Start;
            var end = Selection.IsEmpty ? CaretPosition : Selection.End;
            if (start is null || end is null) return true;
            if (!TryHeaderFooterSourceOffset(native.Inlines, start, out var offset)
                || !TryHeaderFooterSourceOffset(native.Inlines, end, out var endOffset)) return true;
            var source = ReadParagraph(native, _model);
            if (endOffset != offset)
            {
                if (StoryParagraphRunEditPlanner.PlanReplace(source, offset, endOffset, []) is not { } deletion) return true;
                deletion.ApplyTo(source);
                offset = deletion.CaretOffset;
            }
            if (StoryParagraphRunEditPlanner.PlanSplit(source, offset) is not { } split) return true;
            BlockCollection? container = native.Parent switch
            {
                FlowDocument flow => flow.Blocks,
                System.Windows.Documents.TableCell cell => cell.Blocks,
                ListItem item => item.Blocks,
                System.Windows.Documents.Section section => section.Blocks,
                _ => null
            };
            if (container is null) return true;
            CommitToModel();
            var before = _model.Blocks.ToList();
            var first = BuildParagraph(split[0], _model);
            var second = BuildParagraph(split[1], _model);
            var origin = (native.Tag as ParagraphTag)?.SourceParagraph;
            draft.Remember(split[0], origin);
            draft.Remember(split[1], origin);
            container.InsertBefore(native, first);
            container.InsertBefore(native, second);
            container.Remove(native);
            CaretPosition = second.ContentStart;
            draft.Changed = true;
            CommitToModel();
            var after = _model.Blocks.ToList();
            // Capture the exact source paragraph read from the second native block before rerendering.
            var sourceIndex = draft.FindOrigin(after, split[1]);
            _commands.Execute(new ReplaceAllBlocksCommand(before, after, "Enter"));
            if (sourceIndex is not null)
            {
                var target = OwnedHeaderFooterParagraphs(Document.Blocks).FirstOrDefault(paragraph =>
                    paragraph.Tag is ParagraphTag tag && ReferenceEquals(tag.SourceParagraph, sourceIndex));
                if (target is not null) CaretPosition = target.ContentStart;
            }
            return true;
        }
        finally
        {
            if (restoreReadOnly) IsReadOnly = true;
        }
    }

    private static IEnumerable<WpfParagraph> OwnedHeaderFooterParagraphs(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            if (block is WpfParagraph paragraph) yield return paragraph;
            else if (block is System.Windows.Documents.Table table)
                foreach (var group in table.RowGroups)
                    foreach (var row in group.Rows)
                        foreach (var cell in row.Cells)
                            foreach (var child in OwnedHeaderFooterParagraphs(cell.Blocks)) yield return child;
            else if (block is System.Windows.Documents.List list)
                foreach (var item in list.ListItems)
                    foreach (var child in OwnedHeaderFooterParagraphs(item.Blocks)) yield return child;
            else if (block is System.Windows.Documents.Section section)
                foreach (var child in OwnedHeaderFooterParagraphs(section.Blocks)) yield return child;
        }
    }

    private static bool TryHeaderFooterSourceOffset(InlineCollection inlines, TextPointer pointer, out int offset)
    {
        offset = 0;
        foreach (var inline in inlines)
        {
            if (pointer.CompareTo(inline.ElementStart) <= 0) return true;
            if (pointer.CompareTo(inline.ElementEnd) >= 0)
            {
                var source = new ModelParagraph();
                ReadInline(source, inline, hyperlinkUrl: null, hyperlinkAnchor: null, preserveFieldCaches: true);
                offset += source.PlainText.Length;
                continue;
            }
            if (inline is Span span)
            {
                if (!TryHeaderFooterSourceOffset(span.Inlines, pointer, out var nested)) return false;
                offset += nested;
                return true;
            }
            if (inline is WpfRun run)
            {
                if (run.Tag is FieldMarker or ComplexFieldMarker)
                {
                    if (pointer.CompareTo(run.ContentStart) <= 0) return true;
                    if (pointer.CompareTo(run.ContentEnd) < 0) return false;
                    var source = new ModelParagraph();
                    ReadInline(source, run, hyperlinkUrl: null, hyperlinkAnchor: null, preserveFieldCaches: true);
                    offset += source.PlainText.Length;
                }
                else offset += new TextRange(run.ContentStart, pointer).Text.Length;
                return true;
            }
            // UI objects and breaks are atomic; only their two source boundaries are representable.
            if (pointer.CompareTo(inline.ContentStart) <= 0) return true;
            if (pointer.CompareTo(inline.ContentEnd) < 0) return false;
            var atomic = new ModelParagraph();
            ReadInline(atomic, inline, hyperlinkUrl: null, hyperlinkAnchor: null, preserveFieldCaches: true);
            offset += atomic.PlainText.Length;
            return true;
        }
        return true;
    }
}
