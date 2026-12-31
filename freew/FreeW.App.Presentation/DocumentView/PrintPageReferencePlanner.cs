using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Display-only recalculation of <c>PAGEREF</c> results for the paged/print render path. The model keeps
/// the cached result Word last wrote (so editing and DOCX round-trip are untouched), but Word itself
/// re-evaluates every PAGEREF -- most visibly the page numbers of a Table of Contents -- against the
/// pagination it just laid out when it prints or exports. FreeW's print pagination knows each top-level
/// block's physical page, so the printed number is derived from it with the same section restarts,
/// formats and chapter prefixes the other generated page references use.
/// </summary>
public static class PrintPageReferencePlanner
{
    public sealed record Source(int Block, int Paragraph, int Run);
    public delegate string Resolver(string instruction, string cached, Source? source = null);
    /// <summary>Prefix of the automation id a print-clone run carries to mark itself as a refreshable PAGEREF.</summary>
    public const string RunMarkerPrefix = "freew-pageref:";

    /// <summary>
    /// Builds the resolver for one laid-out document. <paramref name="zeroBasedPageOfBlock"/> has one entry
    /// per top-level model block (the page index the paginator put its start on; negative = unknown).
    /// The returned function maps a PAGEREF instruction and its cached result to the text to display.
    /// </summary>
    public static Resolver Build(
        TextDocument document,
        IReadOnlyList<int> zeroBasedPageOfBlock,
        int pageCount)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(zeroBasedPageOfBlock);

        var resolution = DocumentReferenceBlockPageResolverPlanner.Build(
            document,
            blockIndex => blockIndex >= 0 && blockIndex < zeroBasedPageOfBlock.Count && zeroBasedPageOfBlock[blockIndex] >= 0
                ? zeroBasedPageOfBlock[blockIndex] + 1
                : null,
            pageCount,
            allowUnobservedFirstPageFallback: false);
        var pageOf = resolution.PageNumberAtBlock;
        var planOf = pageOf is null ? null : PageNumberFormatDialogPlanner.BuildBlockPageReferencePlanResolver(document, pageOf);
        Func<int, string?>? pageTextOf = planOf is null ? null : block => planOf(block)?.Text;
        return (instruction, cached, source) =>
        {
            string? Label(BookmarkPageResolution.Target target)
            {
                if (!ComplexFieldEngine.HasIntegerFieldPicture(instruction))
                    return BookmarkPageResolution.ResolvePageText(document, target, pageOf, pageTextOf);
                if (planOf?.Invoke(target.BlockIndex) is not { } plan) return null;
                var number = plan.LogicalPageNumber;
                if (target.TableRowIndex is { } row && document.Blocks[target.BlockIndex] is Table table)
                    number += BookmarkPageResolution.PageBreaksBeforeTableRow(table, row);
                return ComplexFieldEngine.FormatIntegerFieldValue(number, instruction);
            }

            if (!ComplexFieldEngine.HasSwitch(instruction, 'p'))
            {
                if (ComplexFieldEngine.HasIntegerFieldPicture(instruction))
                    return ComplexFieldEngine.ResolvePageRefDisplayForTarget(document, instruction, cached, Label);
                return ComplexFieldEngine.ResolvePageRefDisplay(document, instruction, cached, pageOf, pageTextOf);
            }
            if (source is null || pageOf is null || source.Block < 0 || source.Block >= document.Blocks.Count)
                return cached;
            var stories = DocumentFieldStories.Enumerate(document).Where(s => s.BodyBlockIndex == source.Block).ToArray();
            if (source.Paragraph < 0 || source.Paragraph >= stories.Length) return cached;
            var origin = stories[source.Paragraph];
            if (source.Run < 0 || source.Run >= origin.Paragraph.Runs.Count) return cached;
            var name = ComplexFieldEngine.Argument(instruction);
            if (BookmarkPageResolution.Find(document, name) is not { BlockIndex: >= 0 } target) return cached;
            var from = Page(source.Block, origin.TableRowIndex);
            var to = Page(target.BlockIndex, target.TableRowIndex);
            if (from is null || to is null) return cached;
            if (from != to)
                return Label(target) is { } label ? "on page " + label : cached;
            return CrossReferences.ResolveField(document,
                new CrossReferenceField(CrossRefFieldKind.Ref, name, CrossRefInsertAs.AboveBelow, false),
                cached, source.Block, sourceRunIndex: source.Run, sourceParagraph: origin.Paragraph);

            int? Page(int block, int? row)
            {
                var page = pageOf(block);
                if (page is > 0 && row is { } index && document.Blocks[block] is Table table)
                    page += BookmarkPageResolution.PageBreaksBeforeTableRow(table, index);
                return page;
            }
        };
    }

    /// <summary>The marker a rendered PAGEREF run carries, or null when the field must keep its cached text.</summary>
    public static string? MarkerFor(ComplexField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Keyword == "PAGEREF" && !field.IsLocked && !field.ShowCode
            ? RunMarkerPrefix + field.Instruction
            : null;
    }

    public static string? MarkerFor(ComplexField field, TextDocument document, Run run, int block)
    {
        var marker = MarkerFor(field);
        if (marker is null || block < 0 || !ComplexFieldEngine.HasSwitch(field.Instruction, 'p')) return marker;
        var paragraphs = DocumentFieldStories.Enumerate(document).Where(s => s.BodyBlockIndex == block).ToArray();
        for (var p = 0; p < paragraphs.Length; p++)
        {
            var index = paragraphs[p].Paragraph.Runs.FindIndex(r => ReferenceEquals(r, run));
            if (index >= 0) return RunMarkerPrefix + $"@{block},{p},{index}:" + field.Instruction;
        }
        return marker;
    }

    /// <summary>The instruction a <see cref="MarkerFor"/> marker carries, or null when it is not one.</summary>
    public static string? InstructionOf(string? marker)
    {
        if (marker is null || !marker.StartsWith(RunMarkerPrefix, StringComparison.Ordinal)) return null;
        var body = marker[RunMarkerPrefix.Length..];
        var colon = body.IndexOf(':');
        return SourceOf(marker) is not null ? body[(colon + 1)..] : body;
    }

    public static Source? SourceOf(string? marker)
    {
        if (marker is null || !marker.StartsWith(RunMarkerPrefix + "@", StringComparison.Ordinal)) return null;
        var body = marker[(RunMarkerPrefix.Length + 1)..];
        var colon = body.IndexOf(':');
        if (colon < 0) return null;
        var parts = body[..colon].Split(',');
        return parts.Length == 3 && int.TryParse(parts[0], out var b) && int.TryParse(parts[1], out var p)
            && int.TryParse(parts[2], out var r) ? new Source(b, p, r) : null;
    }
}
