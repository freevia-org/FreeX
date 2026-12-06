using System.Xml.Linq;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Writes &lt;conditionalFormatting&gt; blocks as BIFF12 CONDITIONALFORMATTING records.</summary>
internal static class XlsbConditionalFormatWriter
{
    public static void Write(XlsbRecordWriter writer, XElement conditionalFormatting, XlsbFormulaWorkbook formulas, int sheetIndex, XlsbWarnings warnings)
    {
        warnings.Add("[xlsb]: Conditional formatting is not written to .xlsb files yet, so it was left out.");
    }
}
