namespace FreeW.Core.IO;

/// <summary>
/// Exact native Word percentage and hatch patterns expressible by RTF paragraph shading controls.
/// The four abbreviated native names denote fractional percentages, not their integer suffixes.
/// Unmapped RTF percentages do not authorize invented native ST_Shd tokens.
/// </summary>
internal static class RtfParagraphShading
{
    // https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/3f7d0bde-4e59-4395-a6d6-a1242c577e3f
    private static readonly IReadOnlyDictionary<string, int> Amounts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["clear"] = 0, ["solid"] = 10000,
        ["pct5"] = 500, ["pct10"] = 1000, ["pct12"] = 1250, ["pct15"] = 1500,
        ["pct20"] = 2000, ["pct25"] = 2500, ["pct30"] = 3000, ["pct35"] = 3500,
        ["pct37"] = 3750, ["pct40"] = 4000, ["pct45"] = 4500, ["pct50"] = 5000,
        ["pct55"] = 5500, ["pct60"] = 6000, ["pct62"] = 6250, ["pct65"] = 6500,
        ["pct70"] = 7000, ["pct75"] = 7500, ["pct80"] = 8000, ["pct85"] = 8500,
        ["pct87"] = 8750, ["pct90"] = 9000, ["pct95"] = 9500,
    };
    private static readonly IReadOnlyDictionary<int, string> Tokens = Amounts.ToDictionary(pair => pair.Value, pair => pair.Key);

    // Ipat's dark/thin and ForeDiag/BackDiag definitions establish this crosswalk. In particular,
    // ForeDiag maps to reverseDiagStripe (backslash direction), not diagStripe (slash direction).
    private static readonly IReadOnlyDictionary<string, string> Hatches = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["horzStripe"] = "bgdkhoriz", ["vertStripe"] = "bgdkvert",
        ["reverseDiagStripe"] = "bgdkfdiag", ["diagStripe"] = "bgdkbdiag",
        ["horzCross"] = "bgdkcross", ["diagCross"] = "bgdkdcross",
        ["thinHorzStripe"] = "bghoriz", ["thinVertStripe"] = "bgvert",
        ["thinReverseDiagStripe"] = "bgfdiag", ["thinDiagStripe"] = "bgbdiag",
        ["thinHorzCross"] = "bgcross", ["thinDiagCross"] = "bgdcross",
    };
    private static readonly IReadOnlyDictionary<string, string> HatchTokens = Hatches.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static bool TryGetAmount(string? token, out int amount) => Amounts.TryGetValue(token ?? "clear", out amount);
    public static bool TryGetToken(int amount, out string token) => Tokens.TryGetValue(amount, out token!);
    public static bool TryGetHatchControl(string? token, out string control) => Hatches.TryGetValue(token ?? "", out control!);
    public static bool TryGetHatchToken(string control, out string token) => HatchTokens.TryGetValue(control, out token!);
}
