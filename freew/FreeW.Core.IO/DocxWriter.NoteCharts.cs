using FreeW.Core.Model;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    // Chart files/workbooks share the package name space, while relationship IDs belong to
    // the footnotes/endnotes part. Use the same canonical paragraph/text-box walk as note images.
    private static List<ChartPart> CollectNoteCharts(IEnumerable<Paragraph> paragraphs,
        IReadOnlyList<ImagePart> images, IReadOnlyList<PartLocalPreservedDrawingPart> preserved,
        IReadOnlyDictionary<string, string> hyperlinks, HashSet<string> usedPartNames)
    {
        var reserved = images.Select(image => image.RelationshipId)
            .Concat(images.Select(image => image.NativeArtisticSourceRelationshipId).OfType<string>())
            .Concat(images.Select(image => image.LinkRelationshipId).OfType<string>())
            .Concat(preserved.Select(drawing => drawing.RelationshipId)).Concat(hyperlinks.Values)
            .ToHashSet(StringComparer.Ordinal);
        var parts = new List<ChartPart>();
        var drawingSeed = images.Count == 0 ? 0u : images.Max(image => image.DrawingId);
        var relationshipIndex = 0;
        foreach (var paragraph in EnumerateHyperlinkParagraphs(paragraphs))
            foreach (var run in paragraph.Runs)
                if (run.Chart is { } chart)
                {
                    string relationship;
                    do { relationship = $"rIdChart{++relationshipIndex}"; } while (!reserved.Add(relationship));
                    parts.Add(new ChartPart(chart, relationship, NextAvailableChartFileName(usedPartNames),
                        checked(drawingSeed + (uint)parts.Count + 1),
                        NextAvailablePartFileName(usedPartNames, "word/embeddings", "Microsoft_Excel_Worksheet", "xlsx"),
                        "rId1"));
                }
        return parts;
    }

    private static Dictionary<Run, ChartPart> BuildNoteChartsByRun(IEnumerable<Paragraph> paragraphs,
        IReadOnlyList<ChartPart> charts)
    {
        var result = new Dictionary<Run, ChartPart>();
        var index = 0;
        foreach (var paragraph in EnumerateHyperlinkParagraphs(paragraphs))
            foreach (var run in paragraph.Runs)
                if (run.Chart is not null) result[run] = charts[index++];
        if (index != charts.Count) throw new InvalidOperationException("The note chart resource plan changed before serialization.");
        return result;
    }

    private static IdAllocator NoteDrawingIds(IEnumerable<Paragraph> paragraphs,
        IReadOnlyList<ImagePart> images, IReadOnlyList<ChartPart> charts) =>
        new(checked((int)images.Select(image => image.DrawingId).Concat(charts.Select(chart => chart.DrawingId))
                .DefaultIfEmpty().Max()), reservedRevisionIds: ReservedMoveRevisionIds(paragraphs));
}
