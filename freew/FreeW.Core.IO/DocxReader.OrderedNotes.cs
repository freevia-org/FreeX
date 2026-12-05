using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    private static IReadOnlyList<Block> ReadOrderedNoteBlocks(XElement note, string partPath,
        ZipArchive archive, TextDocument document, IReadOnlyDictionary<string, string> relationships,
        IReadOnlyDictionary<string, string> hyperlinks, IReadOnlyDictionary<int, ListKind> numbering)
    {
        // The ordered block/cell decoder is shared mechanically; every paragraph/table receives
        // the NOTE part's relationship context. No header-slot or preserved-source policy is used.
        var source = new OrderedHeaderFooterSourcePlan();
        PreflightOrderedHeaderFooterContainer(note, partPath, source, tableDepth: 0, isCell: false);
        var context = new OrderedHeaderFooterReadContext(partPath, archive, document, relationships,
            hyperlinks, numbering, new(EmptyStartOverrides, EmptyDefaultStarts), source, ModelPartLocalCharts: true);
        return ReadOrderedHeaderFooterBlocks(note, context, tableDepth: 0).ToArray();
    }
}
