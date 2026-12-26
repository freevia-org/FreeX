using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Applies destination typography to imported clipboard content without flattening its structure.</summary>
public static class DocumentPasteFormatting
{
    public static void Apply(TextDocument source, IReadOnlyList<Block> imported,
        TextDocument destination, Paragraph paragraph, int offset)
    {
        var position = 0;
        Run? atCaret = null;
        foreach (var run in paragraph.Runs)
        {
            atCaret = run;
            position += run.Text.Length;
            if (position >= Math.Max(0, offset))
                break;
        }
        var target = atCaret is null
            ? DocumentRunFormattingResolver.Resolve(destination, paragraph, RunFormatting.Default)
            : DocumentRunFormattingResolver.Resolve(destination, paragraph, atCaret);
        const TextDocumentStoryTraversalOptions options = TextDocumentStoryTraversalOptions.IncludeNestedTables;
        var originals = TextDocumentStoryTraversal.EnumerateBlockParagraphs(source.Blocks, options).ToArray();
        var copies = TextDocumentStoryTraversal.EnumerateBlockParagraphs(imported, options).ToArray();
        var topLevel = source.Blocks.OfType<Paragraph>().ToHashSet();
        for (var index = 0; index < originals.Length; index++)
        {
            var original = originals[index];
            var copy = copies[index];
            if (topLevel.Contains(original))
            {
                var list = DocumentParagraphFormattingResolver.Resolve(source, original);
                copy.StyleId = paragraph.StyleId;
                copy.Formatting = list.ListKind == ListKind.None ? paragraph.Formatting : paragraph.Formatting with
                {
                    ListKind = list.ListKind, ListLevel = list.ListLevel,
                    ListStartOverride = list.ListStartOverride, ListNumberFormat = list.ListNumberFormat,
                    ListMarkerText = list.ListMarkerText, ListLevelIndentLeftPt = list.ListLevelIndentLeftPt,
                    ListLevelFirstLineIndentPt = list.ListLevelFirstLineIndentPt
                };
            }
            // Cell paragraph geometry and object payloads remain intact. Only text typography changes.
            for (var runIndex = 0; runIndex < original.Runs.Count; runIndex++)
            {
                var sourceRun = original.Runs[runIndex];
                var run = copy.Runs[runIndex];
                run.StyleId = null;
                run.Formatting = MergeFormat(DocumentRunFormattingResolver.Resolve(source, original, sourceRun), target);
                if (sourceRun.Ruby is { } sourceRuby && run.Ruby is { } ruby)
                {
                    MergeFragments(sourceRuby.BaseFragments, ruby.BaseFragments);
                    MergeFragments(sourceRuby.PhoneticFragments, ruby.PhoneticFragments);
                }
            }

            void MergeFragments(IReadOnlyList<RubyTextFragment> from, List<RubyTextFragment> to)
            {
                for (var fragment = 0; fragment < from.Count; fragment++)
                    to[fragment] = from[fragment] with
                    {
                        Formatting = MergeFormat(DocumentRunFormattingResolver.Resolve(
                            source, original, from[fragment].Formatting), target)
                    };
            }
        }
    }

    private static RunFormatting MergeFormat(RunFormatting emphasis, RunFormatting target) => target with
    {
        Bold = emphasis.Bold || target.Bold,
        Italic = emphasis.Italic || target.Italic,
        Underline = emphasis.Underline || target.Underline,
        Strikethrough = emphasis.Strikethrough || target.Strikethrough,
        VerticalAlign = emphasis.VerticalAlign != VerticalAlign.Baseline ? emphasis.VerticalAlign : target.VerticalAlign
    };
}
