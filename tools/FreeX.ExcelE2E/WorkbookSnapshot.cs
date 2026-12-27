using System.Globalization;
using ClosedXML.Excel;

namespace FreeX.ExcelE2E;

internal sealed record Discrepancy(string Kind, string Sheet, string Where, string Excel, string FreeX)
{
    public override string ToString() => $"[{Kind}] {Sheet}!{Where}: Excel={Excel} | FreeX={FreeX}";
}

/// <summary>
/// App-neutral facts read from a saved .xlsx (via ClosedXML), keyed "kind|sheet|where". Colors are
/// resolved to #RRGGBB through the workbook theme so a theme reference and an equivalent RGB compare
/// equal; only meaning is compared, never XML shape.
/// </summary>
internal sealed class WorkbookSnapshot
{
    public SortedDictionary<string, string> Facts { get; } = new(StringComparer.Ordinal);
    public List<string> SheetNames { get; } = [];
    public string? Error { get; private set; }

    public static WorkbookSnapshot Read(string path)
    {
        var snap = new WorkbookSnapshot();
        try
        {
            using var wb = new XLWorkbook(path);
            snap.Capture(wb);
            snap.CaptureCharts(path);
        }
        catch (Exception ex)
        {
            snap.Error = $"{ex.GetType().Name}: {ex.Message}";
        }

        return snap;
    }

    // A new note starts with "<user name>:" on its own line; the two apps run under different
    // user names, so compare the note body and only check that an author line is there.
    private static string? NormalizeNoteAuthor(string? text) =>
        text is null ? null : System.Text.RegularExpressions.Regex.Replace(
            text.Replace("\r\n", "\n"), @"^[^\n:]{1,80}:\n", "<author>:\n");

    // ClosedXML does not read charts, so take them from the package: for each chart, the ranges
    // its series point at, its plot types and whether it has a legend. Inserting or deleting rows
    // under a chart has to move the ranges the way Excel does. Where a new chart is placed is a
    // layout choice and is not compared.
    private void CaptureCharts(string path)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        System.Xml.Linq.XDocument? Doc(string name) =>
            zip.GetEntry(name) is { } e ? System.Xml.Linq.XDocument.Load(e.Open()) : null;
        static string Resolve(string baseDir, string target)
        {
            if (target.StartsWith('/'))
                return target[1..];
            var parts = new List<string>();
            foreach (var part in (baseDir + "/" + target).Split('/'))
            {
                if (part == "..")
                {
                    if (parts.Count > 0)
                        parts.RemoveAt(parts.Count - 1);
                }
                else if (part is not ("." or ""))
                {
                    parts.Add(part);
                }
            }

            return string.Join('/', parts);
        }

        System.Xml.Linq.XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        System.Xml.Linq.XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        System.Xml.Linq.XNamespace pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
        System.Xml.Linq.XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        System.Xml.Linq.XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var workbook = Doc("xl/workbook.xml");
        var workbookRels = Doc("xl/_rels/workbook.xml.rels");
        if (workbook is null || workbookRels is null)
            return;
        var chartIndex = 0;
        foreach (var sheetEl in workbook.Descendants(main + "sheet"))
        {
            var rid = (string?)sheetEl.Attribute(rel + "id");
            var target = workbookRels.Descendants(pkg + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Id") == rid)?.Attribute("Target")?.Value;
            if (target is null)
                continue;
            var sheetPath = Resolve("xl", target);
            var sheetDir = System.IO.Path.GetDirectoryName(sheetPath)!.Replace('\\', '/');
            var sheetRels = Doc($"{sheetDir}/_rels/{System.IO.Path.GetFileName(sheetPath)}.rels");
            foreach (var drawingRel in sheetRels?.Descendants(pkg + "Relationship").Where(r => ((string?)r.Attribute("Type"))?.EndsWith("/drawing", StringComparison.Ordinal) == true) ?? [])
            {
                var drawingPath = Resolve(sheetDir, drawingRel.Attribute("Target")!.Value);
                var drawingDir = System.IO.Path.GetDirectoryName(drawingPath)!.Replace('\\', '/');
                var drawing = Doc(drawingPath);
                var drawingRels = Doc($"{drawingDir}/_rels/{System.IO.Path.GetFileName(drawingPath)}.rels");
                if (drawing is null)
                    continue;
                foreach (var anchor in drawing.Root!.Elements())
                {
                    var chartRid = anchor.Descendants(c + "chart").FirstOrDefault()?.Attribute(rel + "id")?.Value;
                    if (chartRid is null)
                        continue;
                    var chartTarget = drawingRels?.Descendants(pkg + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Id") == chartRid)?.Attribute("Target")?.Value;
                    var chart = chartTarget is null ? null : Doc(Resolve(drawingDir, chartTarget));
                    var refs = chart?.Descendants(c + "ser").SelectMany(ser => ser.Descendants(c + "f")).Select(f => NormalizeFormula(f.Value)).ToList() ?? [];
                    var plot = chart?.Descendants(c + "plotArea").FirstOrDefault();
                    var types = plot?.Elements().Where(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal)).Select(e => e.Name.LocalName).ToList() ?? [];
                    var legend = chart?.Descendants(c + "legend").Any() == true ? "legend" : "no legend";
                    Add("chart", sheetEl.Attribute("name")!.Value, $"#{chartIndex++}", $"{string.Join("+", types)} {legend} {string.Join(";", refs)}");
                }
            }
        }
    }

    private void Add(string kind, string sheet, string where, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Facts[$"{kind}|{sheet}|{where}"] = value;
        }
    }

    private void Capture(XLWorkbook wb)
    {
        var theme = wb.Theme;
        foreach (var ws in wb.Worksheets)
        {
            var s = ws.Name;
            SheetNames.Add(s);
            Add("sheet", s, "position", ws.Position.ToString(CultureInfo.InvariantCulture));
            Add("sheet", s, "visibility", ws.Visibility == XLWorksheetVisibility.Visible ? null : ws.Visibility.ToString());
            Add("sheet", s, "tabColor", ws.TabColor is { HasValue: true } tc ? Rgb(tc, theme) : null);
            Add("sheet", s, "freeze", ws.SheetView.SplitRow > 0 || ws.SheetView.SplitColumn > 0
                ? $"r{ws.SheetView.SplitRow},c{ws.SheetView.SplitColumn}" : null);
            Add("sheet", s, "autoFilter", ws.AutoFilter.IsEnabled ? ws.AutoFilter.Range?.RangeAddress.ToString() : null);
            Add("sheet", s, "protected", ws.IsProtected ? "yes" : null);
            Add("sheet", s, "gridlines", ws.ShowGridLines ? null : "hidden");
            Add("sheet", s, "zoom", ws.SheetView.ZoomScale is var z && z != 100 && z != 0 ? z.ToString(CultureInfo.InvariantCulture) : null);
            var ps = ws.PageSetup;
            Add("page", s, "orientation", ps.PageOrientation == XLPageOrientation.Landscape ? "landscape" : null);
            Add("page", s, "margins", $"{ps.Margins.Left:0.##},{ps.Margins.Right:0.##},{ps.Margins.Top:0.##},{ps.Margins.Bottom:0.##},{ps.Margins.Header:0.##},{ps.Margins.Footer:0.##}");
            Add("page", s, "printArea", ps.PrintAreas.Any() ? string.Join(",", ps.PrintAreas.Select(a => a.RangeAddress.ToString())) : null);
            Add("page", s, "printGridlines", ps.ShowGridlines ? "yes" : null);
            Add("page", s, "printHeadings", ps.ShowRowAndColumnHeadings ? "yes" : null);
            Add("page", s, "fitTo", ps.PagesWide > 0 || ps.PagesTall > 0 ? $"{ps.PagesWide}x{ps.PagesTall}" : null);
            Add("page", s, "scale", ps.Scale is var sc && sc != 100 && sc != 0 ? sc.ToString(CultureInfo.InvariantCulture) : null);
            Add("page", s, "center", (ps.CenterHorizontally ? "h" : "") + (ps.CenterVertically ? "v" : "") is { Length: > 0 } cv ? cv : null);
            Add("page", s, "paper", ps.PaperSize == XLPaperSize.LetterPaper ? null : ps.PaperSize.ToString());

            foreach (var merged in ws.MergedRanges.Select(m => m.RangeAddress.ToString()).Order(StringComparer.Ordinal))
            {
                Add("merge", s, merged!, "merged");
            }

            foreach (var table in ws.Tables)
            {
                Add("table", s, table.Name, $"{table.RangeAddress} style={table.Theme?.Name} header={table.ShowHeaderRow} total={table.ShowTotalsRow}");
            }

            var cfIndex = 0;
            foreach (var cf in ws.ConditionalFormats)
            {
                Add("condFormat", s, $"#{cfIndex++}", $"{cf.ConditionalFormatType} {string.Join(",", cf.Ranges.Select(r => r.RangeAddress.ToString()))} op={cf.Operator}");
            }

            var dvIndex = 0;
            foreach (var dv in ws.DataValidations)
            {
                Add("validation", s, $"#{dvIndex++}", $"{dv.AllowedValues} {string.Join(",", dv.Ranges.Select(r => r.RangeAddress.ToString()))} {dv.Operator} '{dv.MinValue}' '{dv.MaxValue}'");
            }

            var used = ws.RangeUsed(XLCellsUsedOptions.All);
            var lastRow = Math.Max(used?.LastRow().RowNumber() ?? 1, 1);
            var lastCol = Math.Max(used?.LastColumn().ColumnNumber() ?? 1, 1);

            for (var c = 1; c <= lastCol + 1; c++)
            {
                var col = ws.Column(c);
                Add("colWidth", s, ExcelDriver.ColumnName(c), col.IsHidden ? null : col.Width.ToString("0.0", CultureInfo.InvariantCulture));
                Add("colHidden", s, ExcelDriver.ColumnName(c), col.IsHidden ? "hidden" : null);
                Add("colOutline", s, ExcelDriver.ColumnName(c), col.OutlineLevel > 0 ? col.OutlineLevel.ToString(CultureInfo.InvariantCulture) : null);
            }

            for (var r = 1; r <= lastRow + 1; r++)
            {
                var row = ws.Row(r);
                Add("rowHeight", s, r.ToString(CultureInfo.InvariantCulture), row.IsHidden ? null : row.Height.ToString("0.0", CultureInfo.InvariantCulture));
                Add("rowHidden", s, r.ToString(CultureInfo.InvariantCulture), row.IsHidden ? "hidden" : null);
                Add("rowOutline", s, r.ToString(CultureInfo.InvariantCulture), row.OutlineLevel > 0 ? row.OutlineLevel.ToString(CultureInfo.InvariantCulture) : null);
            }

            foreach (var cell in ws.CellsUsed(XLCellsUsedOptions.All))
            {
                var a = cell.Address.ToStringRelative();
                if (cell.HasFormula)
                {
                    Add("formula", s, a, "=" + NormalizeFormula(cell.FormulaA1));
                    Add("value", s, a, FormatValue(cell.CachedValue));
                }
                else
                {
                    Add("value", s, a, FormatValue(cell.Value));
                }

                var st = cell.Style;
                var nf = st.NumberFormat.Format;
                if (string.IsNullOrEmpty(nf) && st.NumberFormat.NumberFormatId > 0)
                {
                    nf = BuiltInFormat(st.NumberFormat.NumberFormatId);
                }

                Add("numFmt", s, a, nf is null or "" or "General" ? null : NormalizeNumberFormat(nf));
                var f = st.Font;
                Add("font", s, a, Describe(
                    f.Bold ? "bold" : null,
                    f.Italic ? "italic" : null,
                    f.Underline != XLFontUnderlineValues.None ? "u:" + f.Underline : null,
                    f.Strikethrough ? "strike" : null,
                    f.VerticalAlignment != XLFontVerticalTextAlignmentValues.Baseline ? "va:" + f.VerticalAlignment : null,
                    Math.Abs(f.FontSize - 11) > 0.01 ? "size:" + f.FontSize.ToString(CultureInfo.InvariantCulture) : null,
                    f.FontName is not ("Calibri" or "Aptos Narrow") ? "name:" + f.FontName : null,
                    Rgb(f.FontColor, theme) is var fc && fc != "#000000" ? "color:" + fc : null));
                if (st.Fill.PatternType != XLFillPatternValues.None)
                {
                    Add("fill", s, a, st.Fill.PatternType == XLFillPatternValues.Solid
                        ? "solid " + Rgb(st.Fill.BackgroundColor, theme)
                        : $"{st.Fill.PatternType} {Rgb(st.Fill.PatternColor, theme)}/{Rgb(st.Fill.BackgroundColor, theme)}");
                }

                var al = st.Alignment;
                Add("align", s, a, Describe(
                    al.Horizontal != XLAlignmentHorizontalValues.General ? "h:" + al.Horizontal : null,
                    al.Vertical != XLAlignmentVerticalValues.Bottom ? "v:" + al.Vertical : null,
                    al.WrapText ? "wrap" : null,
                    al.Indent > 0 ? "indent:" + al.Indent : null,
                    al.TextRotation != 0 ? "rot:" + al.TextRotation : null,
                    al.ShrinkToFit ? "shrink" : null));
                var b = st.Border;
                Add("border", s, a, Describe(
                    Side("L", b.LeftBorder, b.LeftBorderColor, theme),
                    Side("R", b.RightBorder, b.RightBorderColor, theme),
                    Side("T", b.TopBorder, b.TopBorderColor, theme),
                    Side("B", b.BottomBorder, b.BottomBorderColor, theme),
                    b.DiagonalBorder != XLBorderStyleValues.None ? "diag:" + b.DiagonalBorder : null));
                Add("protection", s, a, Describe(
                    st.Protection.Locked ? null : "unlocked",
                    st.Protection.Hidden ? "hidden" : null));
                if (cell.HasHyperlink)
                {
                    Add("hyperlink", s, a, cell.GetHyperlink().ExternalAddress?.ToString() ?? cell.GetHyperlink().InternalAddress);
                }

                if (cell.HasComment)
                {
                    Add("comment", s, a, NormalizeNoteAuthor(cell.GetComment().Text));
                }
            }
        }

        foreach (var name in wb.DefinedNames)
        {
            Add("name", "(workbook)", name.Name, name.RefersTo);
        }
    }

    private static string? Side(string key, XLBorderStyleValues style, XLColor color, IXLTheme theme) =>
        style == XLBorderStyleValues.None ? null : $"{key}:{style}{(Rgb(color, theme) is var c && c != "#000000" ? " " + c : "")}";

    private static string? Describe(params string?[] parts)
    {
        var joined = string.Join(" ", parts.Where(p => p is not null));
        return joined.Length == 0 ? null : joined;
    }

    public static string NormalizeFormula(string formula) =>
        formula.TrimStart('=').Replace(" ", "", StringComparison.Ordinal).Replace("_xlfn.", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();

    private static string FormatValue(XLCellValue v) => v.Type switch
    {
        XLDataType.Blank => "",
        XLDataType.Boolean => v.GetBoolean() ? "TRUE" : "FALSE",
        XLDataType.Number => "n:" + v.GetNumber().ToString("R", CultureInfo.InvariantCulture),
        XLDataType.DateTime => "n:" + v.GetDateTime().ToOADate().ToString("R", CultureInfo.InvariantCulture),
        XLDataType.TimeSpan => "n:" + v.GetTimeSpan().TotalDays.ToString("R", CultureInfo.InvariantCulture),
        XLDataType.Error => "err:" + v.GetError(),
        _ => "s:" + v.GetText()
    };

    // Quotes around literal text and backslash escapes do not change what a format shows, and Excel
    // writes built-ins 5-8 either by id or as the quoted custom code, so compare without them.
    private static string NormalizeNumberFormat(string format) =>
        format.Replace("[$$-409]", "$", StringComparison.Ordinal).Replace("\"", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal);

    private static string BuiltInFormat(int id) => id switch
    {
        1 => "0", 2 => "0.00", 3 => "#,##0", 4 => "#,##0.00", 9 => "0%", 10 => "0.00%", 11 => "0.00E+00",
        12 => "# ?/?", 13 => "# ??/??", 14 => "m/d/yyyy", 15 => "d-mmm-yy", 16 => "d-mmm", 17 => "mmm-yy",
        18 => "h:mm AM/PM", 19 => "h:mm:ss AM/PM", 20 => "h:mm", 21 => "h:mm:ss", 22 => "m/d/yyyy h:mm",
        37 => "#,##0 ;(#,##0)", 38 => "#,##0 ;[Red](#,##0)", 39 => "#,##0.00;(#,##0.00)", 40 => "#,##0.00;[Red](#,##0.00)",
        5 => "$#,##0_);($#,##0)", 6 => "$#,##0_);[Red]($#,##0)", 7 => "$#,##0.00_);($#,##0.00)", 8 => "$#,##0.00_);[Red]($#,##0.00)",
        41 => "_(* #,##0_);_(* (#,##0);_(* -_);_(@_)", 42 => "_($* #,##0_);_($* (#,##0);_($* -_);_(@_)",
        43 => "_(* #,##0.00_);_(* (#,##0.00);_(* -??_);_(@_)", 44 => "_($* #,##0.00_);_($* (#,##0.00);_($* -??_);_(@_)",
        45 => "mm:ss", 46 => "[h]:mm:ss", 47 => "mmss.0", 48 => "##0.0E+0", 49 => "@",
        _ => $"builtin#{id}"
    };

    public static string Rgb(XLColor color, IXLTheme theme)
    {
        try
        {
            if (color.ColorType == XLColorType.Theme)
            {
                var baseColor = color.ThemeColor switch
                {
                    XLThemeColor.Background1 => theme.Background1,
                    XLThemeColor.Text1 => theme.Text1,
                    XLThemeColor.Background2 => theme.Background2,
                    XLThemeColor.Text2 => theme.Text2,
                    XLThemeColor.Accent1 => theme.Accent1,
                    XLThemeColor.Accent2 => theme.Accent2,
                    XLThemeColor.Accent3 => theme.Accent3,
                    XLThemeColor.Accent4 => theme.Accent4,
                    XLThemeColor.Accent5 => theme.Accent5,
                    XLThemeColor.Accent6 => theme.Accent6,
                    XLThemeColor.Hyperlink => theme.Hyperlink,
                    XLThemeColor.FollowedHyperlink => theme.FollowedHyperlink,
                    _ => XLColor.Black
                };
                var rgb = baseColor.Color;
                return Hex(ApplyTint(rgb, color.ThemeTint));
            }

            if (color.ColorType == XLColorType.Indexed && color.Indexed == 64)
            {
                return "#000000"; // system foreground / automatic
            }

            return Hex(color.Color);
        }
        catch
        {
            return color.ToString();
        }
    }

    private static string Hex(System.Drawing.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Excel's tint: lighten/darken luminance in HLS space (ECMA-376 18.8.19).</summary>
    private static System.Drawing.Color ApplyTint(System.Drawing.Color c, double tint)
    {
        if (Math.Abs(tint) < 1e-9)
        {
            return c;
        }

        RgbToHls(c, out var h, out var l, out var s);
        l = tint < 0 ? l * (1 + tint) : l * (1 - tint) + (1 - (1 - tint));
        return HlsToRgb(h, Math.Clamp(l, 0, 1), s);
    }

    private static void RgbToHls(System.Drawing.Color c, out double h, out double l, out double s)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-12)
        {
            h = s = 0;
            return;
        }

        var d = max - min;
        s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6;
    }

    private static System.Drawing.Color HlsToRgb(double h, double l, double s)
    {
        double r, g, b;
        if (s == 0)
        {
            r = g = b = l;
        }
        else
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            r = Hue(p, q, h + 1.0 / 3);
            g = Hue(p, q, h);
            b = Hue(p, q, h - 1.0 / 3);
        }

        return System.Drawing.Color.FromArgb((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    public static List<Discrepancy> Diff(WorkbookSnapshot excel, WorkbookSnapshot freex, ISet<string> ignoreKinds)
    {
        var list = new List<Discrepancy>();
        if (excel.Error is not null || freex.Error is not null)
        {
            if (excel.Error != freex.Error)
            {
                list.Add(new Discrepancy("load", "(file)", "", excel.Error ?? "ok", freex.Error ?? "ok"));
            }

            return list;
        }

        var keys = new SortedSet<string>(excel.Facts.Keys, StringComparer.Ordinal);
        keys.UnionWith(freex.Facts.Keys);
        foreach (var key in keys)
        {
            var parts = key.Split('|', 3);
            if (ignoreKinds.Contains(parts[0]))
            {
                continue;
            }

            excel.Facts.TryGetValue(key, out var ev);
            freex.Facts.TryGetValue(key, out var fv);
            if (!Equivalent(parts[0], ev, fv))
            {
                list.Add(new Discrepancy(parts[0], parts[1], parts[2], ev ?? "(none)", fv ?? "(none)"));
            }
        }

        return list;
    }

    private static bool Equivalent(string kind, string? a, string? b)
    {
        if (a == b)
        {
            return true;
        }

        // Sizes are emitted per row/column up to each file's own extent; a size present on one side
        // only is the default on the other, which the numeric tolerance below cannot see.
        if (kind is "rowHeight" or "colWidth" && (a is null || b is null))
        {
            var present = double.Parse(a ?? b!, CultureInfo.InvariantCulture);
            return kind == "rowHeight" ? Math.Abs(present - 15) <= 0.6 : Math.Abs(present - 8.43) <= 0.2 || Math.Abs(present - 9.14) <= 0.2;
        }

        switch (kind)
        {
            case "value" when a is not null && b is not null && a.StartsWith("n:") && b.StartsWith("n:"):
                var x = double.Parse(a[2..], CultureInfo.InvariantCulture);
                var y = double.Parse(b[2..], CultureInfo.InvariantCulture);
                return Math.Abs(x - y) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y)));
            case "colWidth" when a is not null && b is not null:
                return Math.Abs(double.Parse(a, CultureInfo.InvariantCulture) - double.Parse(b, CultureInfo.InvariantCulture)) <= 0.15;
            case "rowHeight" when a is not null && b is not null:
                return Math.Abs(double.Parse(a, CultureInfo.InvariantCulture) - double.Parse(b, CultureInfo.InvariantCulture)) <= 0.5;
            default:
                return false;
        }
    }
}
