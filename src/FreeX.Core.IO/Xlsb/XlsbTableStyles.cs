namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// The custom table style records of an .xlsb styles part: BrtBeginTableStyle (0x01FE: flags,
/// element count, name), BrtTableStyleElement (0x0200: TSEType, stripe size, dxf index) and
/// BrtEndTableStyle (0x01FF), checked against a styles.bin Excel wrote for a style with a header
/// row, total row and a two-row stripe, all of them pivot="0" table="0" (flags 0).
/// </summary>
internal static class XlsbTableStyles
{
    public const int IsPivotFlag = 0x2;
    public const int IsTableFlag = 0x4;

    // TSEType values 0x00-0x1B, in the order of the spreadsheetML element types.
    private static readonly string[] ElementNames =
    [
        "wholeTable", "headerRow", "totalRow", "firstColumn", "lastColumn",
        "firstRowStripe", "secondRowStripe", "firstColumnStripe", "secondColumnStripe",
        "firstHeaderCell", "lastHeaderCell", "firstTotalCell", "lastTotalCell",
        "firstSubtotalColumn", "secondSubtotalColumn", "thirdSubtotalColumn",
        "firstSubtotalRow", "secondSubtotalRow", "thirdSubtotalRow", "blankRow",
        "firstColumnSubheading", "secondColumnSubheading", "thirdColumnSubheading",
        "firstRowSubheading", "secondRowSubheading", "thirdRowSubheading",
        "pageFieldLabels", "pageFieldValues",
    ];

    public static string? ElementName(int type) =>
        type >= 0 && type < ElementNames.Length ? ElementNames[type] : null;

    public static int ElementType(string? name) => name is null ? -1 : Array.IndexOf(ElementNames, name);

    public static bool HasStripeSize(int type) => type is >= 5 and <= 8;
}
