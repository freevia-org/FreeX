using System.Globalization;
using System.Xml.Linq;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetPageBreakIdReader
{
    public static bool TryReadSupportedId(XElement breakElement, uint maxBreakId, out uint id)
    {
        id = 0;
        return uint.TryParse(
                breakElement.Attribute("id")?.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out id) &&
            IsSupported(id, maxBreakId);
    }

    public static bool IsSupported(uint id, uint maxBreakId) =>
        id >= 1 && id <= maxBreakId;

    // A brk id is the zero-based index of the first row (column) after the break: Excel writes
    // id="5" for a break above row 6. The model (Sheet.RowPageBreaks, the Breaks menu, pagination)
    // stores that first row after the break one-based, so a break moves between them by one.
    public static uint ToModel(uint id) => id + 1;

    public static uint ToId(uint modelBreak) => modelBreak - 1;

    // A model break that maps to a supported id (after the first row or column).
    public static bool IsSupportedModelBreak(uint modelBreak, uint maxModelBreak) =>
        modelBreak >= 2 && modelBreak <= maxModelBreak;
}
