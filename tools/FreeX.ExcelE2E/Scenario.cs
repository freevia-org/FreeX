using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClosedXML.Excel;

namespace FreeX.ExcelE2E;

/// <summary>
/// One side-by-side scenario: a seed workbook plus app-neutral input steps that are replayed
/// identically in Excel and FreeX. Steps are keyboard-only on purpose so both products receive the
/// same route (shortcut, key tip or typed text); selection uses Go To (Ctrl+G), which both support.
/// </summary>
internal sealed class Scenario
{
    public string Name { get; set; } = "";
    public string? Area { get; set; }
    public string? Description { get; set; }

    /// <summary>Sheet name to { A1-address: value }. A string starting with '=' is a formula.</summary>
    public Dictionary<string, Dictionary<string, JsonElement>>? Seed { get; set; }

    /// <summary>"table" seeds the shared Item/Qty/Price/Total table (A1:D5) when <see cref="Seed"/> is absent.</summary>
    public string? SeedPreset { get; set; }

    /// <summary>Optional seed column widths: sheet to { "B": 20 }.</summary>
    public Dictionary<string, Dictionary<string, double>>? SeedColumnWidths { get; set; }

    public List<Step> Steps { get; set; } = [];

    /// <summary>Snapshot fact kinds to skip for this scenario (for example "colWidth").</summary>
    public List<string>? Ignore { get; set; }

    /// <summary>Known, accepted gaps: listed so a run reports them as "known" instead of new.</summary>
    public List<string>? KnownGaps { get; set; }

    /// <summary>Also load Excel's saved file through FreeX's xlsx IO, save it again and compare that
    /// with Excel's file ("save in Excel, reopen in FreeX"). Differences are reported as "reopen ..." file diffs.</summary>
    public bool ReopenInFreeX { get; set; }

    /// <summary>Excel-authored seed: builders from <see cref="ExcelAuthoredSeeds"/> joined by '+'
    /// (for example "sales+pivot"), run through Excel on the seed before either app opens it. Both
    /// saved files are then also read back through Excel and compared ("excel reopen" diffs).</summary>
    public string? ExcelBuild { get; set; }

    [JsonIgnore] public string SourcePath { get; set; } = "";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static List<Scenario> Load(string path)
    {
        var files = Directory.Exists(path)
            ? Directory.GetFiles(path, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            : [path];
        var list = new List<Scenario>();
        foreach (var file in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var items = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : [doc.RootElement];
            foreach (var item in items)
            {
                var s = item.Deserialize<Scenario>(JsonOptions) ?? throw new InvalidDataException(file);
                s.SourcePath = file;
                list.Add(s);
            }
        }

        return list;
    }

    public void WriteSeed(string path)
    {
        using var wb = new XLWorkbook();
        var seed = Seed is { Count: > 0 } ? Seed
            : SeedPreset == "table" ? Sweep.TableSeed()
            : new Dictionary<string, Dictionary<string, JsonElement>> { ["Sheet1"] = [] };
        foreach (var (sheetName, cells) in seed)
        {
            var ws = wb.AddWorksheet(sheetName);
            foreach (var (address, value) in cells)
            {
                var cell = ws.Cell(address);
                switch (value.ValueKind)
                {
                    case JsonValueKind.Number:
                        cell.Value = value.GetDouble();
                        break;
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        cell.Value = value.GetBoolean();
                        break;
                    case JsonValueKind.String:
                        var text = value.GetString() ?? "";
                        if (text.StartsWith('=') && text.Length > 1)
                        {
                            cell.FormulaA1 = text[1..];
                        }
                        else
                        {
                            cell.Value = text;
                        }

                        break;
                    case JsonValueKind.Object:
                        ApplyCellObject(cell, value);
                        break;
                }
            }

            if (SeedColumnWidths?.TryGetValue(sheetName, out var widths) == true)
            {
                foreach (var (col, width) in widths)
                {
                    ws.Column(col).Width = width;
                }
            }
        }

        wb.SaveAs(path);
    }

    private static void ApplyCellObject(IXLCell cell, JsonElement obj)
    {
        if (obj.TryGetProperty("v", out var v))
        {
            if (v.ValueKind == JsonValueKind.Number) cell.Value = v.GetDouble();
            else if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) cell.Value = v.GetBoolean();
            else if (v.ValueKind == JsonValueKind.String)
            {
                var text = v.GetString() ?? "";
                if (text.StartsWith('=') && text.Length > 1) cell.FormulaA1 = text[1..];
                else cell.Value = text;
            }
        }

        if (obj.TryGetProperty("fmt", out var fmt)) cell.Style.NumberFormat.Format = fmt.GetString();
        if (obj.TryGetProperty("bold", out var bold)) cell.Style.Font.Bold = bold.GetBoolean();
        if (obj.TryGetProperty("italic", out var italic)) cell.Style.Font.Italic = italic.GetBoolean();
        if (obj.TryGetProperty("fill", out var fill)) cell.Style.Fill.BackgroundColor = XLColor.FromHtml(fill.GetString()!);
        if (obj.TryGetProperty("color", out var color)) cell.Style.Font.FontColor = XLColor.FromHtml(color.GetString()!);
    }
}

internal sealed class Step
{
    /// <summary>Range to select through Go To (Ctrl+G, address, Enter).</summary>
    public string? Select { get; set; }

    /// <summary>Wait until the selected single cell is confirmed by the application.</summary>
    public bool VerifySelection { get; set; }

    /// <summary>Fail before sending input unless this single cell is still selected.</summary>
    public string? RequireSelection { get; set; }

    /// <summary>Wait for this exact dialog title before sending input.</summary>
    public string? WaitForWindow { get; set; }

    /// <summary>Raw System.Windows.Forms.SendKeys syntax, for example "^b" or "{F2}".</summary>
    public string? Keys { get; set; }

    /// <summary>Keys sent to Excel instead of <see cref="Keys"/>, where the two apps reach the same control differently
    /// (for example a classic Excel dialog whose first control is a combo box that swallows Enter).</summary>
    public string? ExcelKeys { get; set; }

    /// <summary>Literal text; SendKeys metacharacters are escaped. Use with keys "{ENTER}" to commit.</summary>
    public string? Type { get; set; }

    /// <summary>Key-tip route, space separated: "H 1" sends Alt+H then 1; "H B A" walks a menu.</summary>
    public string? KeyTips { get; set; }

    /// <summary>"accept" (Enter), "cancel" (Escape) or "expect" (assert a dialog is open and record it).</summary>
    public string? Dialog { get; set; }

    public int? Wait { get; set; }

    /// <summary>Captures the app window after this step as &lt;app&gt;-&lt;shot&gt;.png (for diagnosing a route).</summary>
    public string? Shot { get; set; }

    public string? Note { get; set; }

    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Select is not null) sb.Append($"select {Select}");
        if (VerifySelection) sb.Append(" (verify selection)");
        if (RequireSelection is not null) sb.Append($" require selection {RequireSelection}");
        if (WaitForWindow is not null) sb.Append($" wait for window {WaitForWindow}");
        if (Keys is not null) sb.Append($"keys {Keys}");
        if (ExcelKeys is not null) sb.Append($" (Excel: {ExcelKeys})");
        if (Type is not null) sb.Append($"type \"{Type}\"");
        if (KeyTips is not null) sb.Append($"keytips {KeyTips}");
        if (Dialog is not null) sb.Append($"dialog {Dialog}");
        if (Wait is not null) sb.Append($"wait {Wait}");
        return sb.ToString();
    }

    public static string EscapeSendKeys(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            sb.Append(ch switch
            {
                '+' or '^' or '%' or '~' or '(' or ')' or '[' or ']' => $"{{{ch}}}",
                '{' => "{{}",
                '}' => "{}}",
                '\n' => "{ENTER}",
                '\t' => "{TAB}",
                _ => ch.ToString()
            });
        }

        return sb.ToString();
    }
}
