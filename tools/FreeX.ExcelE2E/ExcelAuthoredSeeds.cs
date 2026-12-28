using System.Globalization;
using System.Text;

namespace FreeX.ExcelE2E;

/// <summary>
/// Excel-authored seeds and an Excel-side fingerprint, for the "made in Excel, edited in FreeX,
/// reopened in Excel" workflows. A builder adds features through Excel's own object model (so the
/// file is exactly what Excel writes); the fingerprint reads the saved file back through Excel and
/// lists what Excel sees (PivotTables, charts, slicers, conditional formats, validation, page setup,
/// names, tables, sparklines, notes, shapes), so a feature FreeX drops or changes shows up as a diff.
/// </summary>
internal static class ExcelAuthoredSeeds
{
    public static void Build(dynamic wb, string builder)
    {
        foreach (var name in builder.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                // A builder that leaves a slicer or chart selected (or another sheet active) makes
                // the next builder's Range calls fail, so each starts from Data!A1.
                At("activate");
                if (wb.Worksheets.Count >= 1 && name != "sales")
                {
                    ((dynamic)wb.Worksheets[1]).Activate();
                    ((dynamic)wb.Worksheets[1]).Range("A1").Select();
                }

                Run(wb, name);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Excel seed builder '{name}' failed at '{_at}': {ex.Message}", ex);
            }
        }

        ((dynamic)wb.Worksheets[1]).Activate();
        ((dynamic)wb.Worksheets[1]).Range("A1").Select();
    }

    private static string _at = "";

    private static void At(string step) => _at = step;

    private static void Run(dynamic wb, string name)
    {
        {
            switch (name)
            {
                case "sales": Sales(wb); break;
                case "pivot": Pivot(wb); break;
                case "chart": Chart(wb); break;
                case "slicer": Slicer(wb); break;
                case "conditional": Conditional(wb); break;
                case "validation": Validation(wb); break;
                case "print": Print(wb); break;
                case "sparklines": Sparklines(wb); break;
                case "names": Names(wb); break;
                case "notes": Notes(wb); break;
                case "shapes": Shapes(wb); break;
                case "outline": Outline(wb); break;
                case "protect": Protect(wb); break;
                case "big": Big(wb); break;
                case "summary": Summary(wb); break;
                default: throw new InvalidOperationException($"Unknown Excel seed builder '{name}'.");
            }
        }
    }

    private static dynamic Data(dynamic wb) => wb.Worksheets[1];

    /// <summary>A Sales table (A1:E13): Region, Product, Month, Units, Revenue, as a ListObject "Sales".</summary>
    private static void Sales(dynamic wb)
    {
        var ws = Data(wb);
        ws.Name = "Data";
        string[] regions = ["East", "West", "North"];
        string[] products = ["Apples", "Pears"];
        string[] months = ["Jan", "Feb"];
        var values = new object[13, 5];
        values[0, 0] = "Region"; values[0, 1] = "Product"; values[0, 2] = "Month"; values[0, 3] = "Units"; values[0, 4] = "Revenue";
        var r = 1;
        foreach (var region in regions)
        foreach (var product in products)
        foreach (var month in months)
        {
            if (r > 12) break;
            values[r, 0] = region;
            values[r, 1] = product;
            values[r, 2] = month;
            values[r, 3] = (double)(r * 7 % 23 + 3);
            values[r, 4] = (double)(r * 7 % 23 + 3) * (product == "Apples" ? 2.5 : 3.0);
            r++;
        }

        ws.Range("A1:E13").Value2 = values;
        var lo = ws.ListObjects.Add(1, ws.Range("A1:E13"), Type.Missing, 1);
        lo.Name = "Sales";
        lo.TableStyle = "TableStyleMedium9";
        ws.Range("E2:E13").NumberFormat = "#,##0.00";
    }

    /// <summary>Grows the Sales table to 2,000 data rows (A1:E2001).</summary>
    private static void Big(dynamic wb)
    {
        var ws = Data(wb);
        const int rows = 2000;
        string[] regions = ["East", "West", "North", "South"];
        string[] products = ["Apples", "Pears", "Plums"];
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun"];
        At("values");
        var values = new object[rows - 12, 5];
        for (var i = 0; i < rows - 12; i++)
        {
            var r = i + 13;
            values[i, 0] = regions[r % regions.Length];
            values[i, 1] = products[r / 4 % products.Length];
            values[i, 2] = months[r / 12 % months.Length];
            values[i, 3] = (double)(r * 7 % 23 + 3);
            values[i, 4] = (double)(r * 7 % 23 + 3) * (r % 3 + 2.5);
        }

        ws.Range($"A14:E{rows + 1}").Value2 = values;
        At("resize");
        ws.ListObjects["Sales"].Resize(ws.Range($"A1:E{rows + 1}"));
        ws.Range($"E2:E{rows + 1}").NumberFormat = "#,##0.00";
    }

    /// <summary>A "Summary" sheet whose formulas read the Sales table and the Data sheet.</summary>
    private static void Summary(dynamic wb)
    {
        var ws = wb.Worksheets.Add(Type.Missing, wb.Worksheets[wb.Worksheets.Count]);
        ws.Name = "Summary";
        At("formulas");
        ws.Range("A1").Value2 = "Total revenue";
        ws.Range("B1").Formula = "=SUM(Sales[Revenue])";
        ws.Range("A2").Value2 = "East units";
        ws.Range("B2").Formula = "=SUMIFS(Sales[Units],Sales[Region],\"East\")";
        ws.Range("A3").Value2 = "Row 5 units";
        ws.Range("B3").Formula = "=Data!D5";
        ws.Range("A4").Value2 = "Rows";
        ws.Range("B4").Formula = "=ROWS(Sales)";
        ws.Range("A5").Value2 = "Units D2:D13";
        ws.Range("B5").Formula = "=SUM(Data!D2:D13)";
        ws.Range("A6").Value2 = "Last revenue";
        ws.Range("B6").Formula = "=INDEX(Sales[Revenue],ROWS(Sales))";
        ws.Range("B1:B6").NumberFormat = "#,##0.00";
        ws.Columns("A").ColumnWidth = 16;
        Data(wb).Activate();
    }

    private static void Pivot(dynamic wb)
    {
        var data = Data(wb);
        var ws = wb.Worksheets.Add(Type.Missing, wb.Worksheets[wb.Worksheets.Count]);
        ws.Name = "Pivot";
        var cache = wb.PivotCaches().Create(1, "Sales", 6); // xlDatabase, version 6
        var pt = cache.CreatePivotTable(ws.Range("A3"), "SalesPivot", true, 6);
        pt.PivotFields("Region").Orientation = 1; // xlRowField
        pt.PivotFields("Month").Orientation = 2; // xlColumnField
        pt.PivotFields("Product").Orientation = 3; // xlPageField
        var df = pt.AddDataField(pt.PivotFields("Revenue"), "Sum of Revenue", -4157); // xlSum
        df.NumberFormat = "#,##0";
        pt.AddDataField(pt.PivotFields("Units"), "Avg Units", -4106); // xlAverage
        pt.TableStyle2 = "PivotStyleMedium2";
        data.Activate();
    }

    private static void Chart(dynamic wb)
    {
        var ws = Data(wb);
        var co = ws.ChartObjects().Add(400, 20, 360, 220);
        co.Name = "RevenueChart";
        var chart = co.Chart;
        chart.ChartType = 51; // xlColumnClustered
        chart.SetSourceData(ws.Range("A1:A7,D1:E7"));
        chart.HasTitle = true;
        chart.ChartTitle.Text = "Revenue by region";
        chart.HasLegend = true;
        chart.Legend.Position = -4107; // xlLegendPositionBottom
        chart.SeriesCollection(2).AxisGroup = 2;
        chart.SeriesCollection(2).ChartType = 4; // xlLine
        var co2 = ws.ChartObjects().Add(400, 260, 300, 200);
        co2.Name = "UnitsPie";
        co2.Chart.ChartType = 5; // xlPie
        co2.Chart.SetSourceData(ws.Range("C1:D4"));
        co2.Chart.SeriesCollection(1).HasDataLabels = true;
    }

    private static void Slicer(dynamic wb)
    {
        var ws = Data(wb);
        var cache = wb.SlicerCaches.Add2(ws.ListObjects["Sales"], "Region");
        var slicer = cache.Slicers.Add(ws, Type.Missing, "RegionSlicer", "Region", 20, 420, 140, 160);
        slicer.Style = "SlicerStyleLight2";
        cache.SlicerItems("West").Selected = false;
    }

    private static void Conditional(dynamic wb)
    {
        var ws = Data(wb);
        var fc = ws.Range("D2:D13").FormatConditions.Add(1, 5, "=10"); // xlCellValue, xlGreater
        fc.Interior.Color = 0x9CC7FF; // light orange (BGR)
        fc.Font.Bold = true;
        ws.Range("E2:E13").FormatConditions.AddColorScale(3);
        ws.Range("D2:D13").FormatConditions.AddDatabar();
        var icons = ws.Range("E2:E13").FormatConditions.AddIconSetCondition();
        icons.IconSet = wb.IconSets[5]; // xl3TrafficLights1... (index 5 = 3 traffic lights)
        var expr = ws.Range("A2:E13").FormatConditions.Add(2, Type.Missing, "=$C2=\"Feb\""); // xlExpression
        expr.Font.Italic = true;
        expr.StopIfTrue = false;
        var top = ws.Range("D2:D13").FormatConditions.AddTop10();
        top.TopBottom = 1; top.Rank = 3; top.Font.Color = 0x0000C0;
        var dup = ws.Range("B2:B13").FormatConditions.AddUniqueValues();
        dup.DupeUnique = 1; // xlDuplicate
        dup.Interior.Color = 0xCCFFCC;
    }

    private static void Validation(dynamic wb)
    {
        var ws = Data(wb);
        // Validation on table columns.
        At("var v1");
        var v1 = ws.Range("C2:C13").Validation;
        v1.Delete();
        v1.Add(3, 1, 1, "Jan,Feb,Mar"); // xlValidateList
        v1.InputTitle = "Month"; v1.InputMessage = "Pick a month"; v1.ErrorTitle = "Bad month"; v1.ErrorMessage = "Use Jan, Feb or Mar";
        At("var v2");
        var v2 = ws.Range("D2:D13").Validation;
        v2.Delete();
        v2.Add(1, 2, 1, "0", "100"); // whole, warning, between
        At("var v3");
        var v3 = ws.Range("G2:G6").Validation;
        v3.Delete();
        v3.Add(7, 1, Type.Missing, "=LEN(G2)<=5"); // custom
        v3.IgnoreBlank = false;
        At("var v4");
        var v4 = ws.Range("H2").Validation;
        v4.Delete();
        v4.Add(3, 1, 1, "=$A$2:$A$13");
        v4.InCellDropdown = false;
        At("var v5");
        var v5 = ws.Range("I2").Validation;
        v5.Delete();
        v5.Add(4, 3, 7, "=DATE(2026,1,1)"); // date, information, >=
    }

    private static void Print(dynamic wb)
    {
        var ws = Data(wb);
        var ps = ws.PageSetup;
        wb.Application.PrintCommunication = false;
        ps.Orientation = 2; // landscape
        ps.PaperSize = 9; // A4
        ps.PrintArea = "$A$1:$E$13";
        ps.PrintTitleRows = "$1:$1";
        ps.PrintTitleColumns = "$A:$A";
        ps.Zoom = false;
        ps.FitToPagesWide = 1;
        ps.FitToPagesTall = false;
        ps.LeftMargin = wb.Application.InchesToPoints(0.5);
        ps.RightMargin = wb.Application.InchesToPoints(0.5);
        ps.TopMargin = wb.Application.InchesToPoints(1.0);
        ps.BottomMargin = wb.Application.InchesToPoints(0.75);
        ps.HeaderMargin = wb.Application.InchesToPoints(0.4);
        ps.FooterMargin = wb.Application.InchesToPoints(0.3);
        ps.CenterHeader = "&\"-,Bold\"Sales &D";
        ps.RightFooter = "Page &P of &N";
        ps.LeftFooter = "&F";
        ps.CenterHorizontally = true;
        ps.PrintGridlines = true;
        ps.PrintHeadings = true;
        ps.Order = 2; // over then down
        ps.FirstPageNumber = 3;
        wb.Application.PrintCommunication = true;
        ws.HPageBreaks.Add(ws.Range("A8"));
    }

    private static void Sparklines(dynamic wb)
    {
        var ws = Data(wb);
        ws.Range("F2:F4").SparklineGroups.Add(1, "D2:E4"); // line
        var g = ws.Range("G8").SparklineGroups.Add(2, "D2:D13"); // column
        g.Points.Highpoint.Visible = true;
    }

    private static void Names(dynamic wb)
    {
        var ws = Data(wb);
        wb.Names.Add("TaxRate", "=0.2");
        wb.Names.Add("EastUnits", "=Data!$D$2:$D$5");
        ws.Names.Add("LocalTotal", "=SUM(Data!$E$2:$E$13)");
        var hidden = wb.Names.Add("HiddenName", "=Data!$A$1");
        hidden.Visible = false;
        ws.Range("K1").Formula = "=SUM(EastUnits)*(1+TaxRate)";
        ws.Range("K2").Formula = "=LocalTotal";
    }

    private static void Notes(dynamic wb)
    {
        var ws = Data(wb);
        ws.Range("A1").AddComment("Region of sale");
        var c = ws.Range("E5").AddComment("Checked\nby finance");
        c.Visible = true;
        ws.Hyperlinks.Add(ws.Range("K4"), "https://example.com/report", Type.Missing, "Open report", "Report");
        ws.Hyperlinks.Add(ws.Range("K5"), "", "Data!A10", Type.Missing, "Go to row 10");
    }

    private static void Shapes(dynamic wb)
    {
        var ws = Data(wb);
        var box = ws.Shapes.AddTextbox(1, 420, 300, 160, 50);
        box.Name = "NoteBox";
        box.TextFrame2.TextRange.Text = "Totals exclude returns";
        var rect = ws.Shapes.AddShape(5, 600, 300, 80, 40); // rounded rectangle
        rect.Name = "Badge";
        rect.Fill.ForeColor.RGB = 0x50B000;
        var arrow = ws.Shapes.AddConnector(1, 420, 380, 600, 420);
        arrow.Name = "Arrow1";
        arrow.Line.EndArrowheadStyle = 2;
    }

    private static void Outline(dynamic wb)
    {
        var ws = Data(wb);
        ws.Range("A3:A5").EntireRow.Group();
        ws.Range("A8:A10").EntireRow.Group();
        ws.Range("A8:A10").EntireRow.Hidden = true;
        ws.Range("C1:D1").EntireColumn.Group();
        // (summary-row position is left at Excel's default)
        ws.Columns("B").ColumnWidth = 15;
        ws.Rows(1).RowHeight = 24;
    }

    private static void Protect(dynamic wb)
    {
        var ws = Data(wb);
        ws.Range("D2:D13").Locked = false;
        ws.Protect(Type.Missing, true, true, true, false, true, true, true, false, false, false, false, false, true, true, false);
        wb.Worksheets.Add(Type.Missing, wb.Worksheets[wb.Worksheets.Count]).Name = "Hidden";
        wb.Worksheets["Hidden"].Range("A1").Value2 = "secret";
        wb.Worksheets["Hidden"].Visible = 2; // very hidden
        ws.Activate();
    }

    // ---------------------------------------------------------------- fingerprint

    public static List<string> Fingerprint(dynamic wb)
    {
        var lines = new List<string>();
        void Add(string s) => lines.Add(s);
        string Try(Func<object?> f)
        {
            try { return Fmt(f()); }
            catch (Exception ex) { return "!" + ex.GetType().Name; }
        }

        foreach (dynamic n in wb.Names)
            Add($"name {Try(() => n.Name)} = {Try(() => n.RefersTo)} visible={Try(() => n.Visible)}");
        foreach (dynamic sc in wb.SlicerCaches)
        {
            Add($"slicerCache {Try(() => sc.Name)} source={Try(() => sc.SourceName)} type={Try(() => sc.SourceType)}");
            foreach (dynamic it in sc.SlicerItems)
                Add($"  item {Try(() => it.Name)} selected={Try(() => it.Selected)}");
            foreach (dynamic s in sc.Slicers)
                Add($"  slicer {Try(() => s.Name)} caption={Try(() => s.Caption)} style={Try(() => s.Style)} sheet={Try(() => s.Parent.Name)} pos={Try(() => Math.Round((double)s.Left))},{Try(() => Math.Round((double)s.Top))} size={Try(() => Math.Round((double)s.Width))}x{Try(() => Math.Round((double)s.Height))}");
        }

        foreach (dynamic ws in wb.Worksheets)
        {
            string sh = ws.Name;
            Add($"sheet {sh} visible={Try(() => ws.Visible)} protect={Try(() => ws.ProtectContents)} tab={Try(() => ws.Tab.Color)} summaryRow={Try(() => ws.Outline.SummaryRow)}");
            Add($"{sh} used={Try(() => ws.UsedRange.Address)}");

            foreach (dynamic lo in ws.ListObjects)
            {
                Add($"{sh} table {Try(() => lo.Name)} {Try(() => lo.Range.Address)} style={Try(() => lo.TableStyle.Name)} totals={Try(() => lo.ShowTotals)} header={Try(() => lo.ShowHeaders)} autofilter={Try(() => lo.ShowAutoFilter)}");
                foreach (dynamic col in lo.ListColumns)
                    Add($"  col {Try(() => col.Name)} total={Try(() => col.TotalsCalculation)}");
            }

            foreach (dynamic pt in ws.PivotTables())
            {
                Add($"{sh} pivot {Try(() => pt.Name)} at={Try(() => pt.TableRange2.Address)} source={Try(() => pt.SourceData)} style={Try(() => pt.TableStyle2.Name)} grand={Try(() => pt.RowGrand)}/{Try(() => pt.ColumnGrand)}");
                foreach (dynamic f in pt.RowFields) Add($"  row {Try(() => f.Name)}");
                foreach (dynamic f in pt.ColumnFields) Add($"  col {Try(() => f.Name)}");
                foreach (dynamic f in pt.PageFields) Add($"  page {Try(() => f.Name)} current={Try(() => f.CurrentPage.Name)}");
                foreach (dynamic f in pt.DataFields) Add($"  data {Try(() => f.Name)} fn={Try(() => f.Function)} fmt={Try(() => f.NumberFormat)}");
                Add($"  values {Try(() => JoinRange(pt.TableRange1))}");
            }

            foreach (dynamic co in ws.ChartObjects())
            {
                dynamic c = co.Chart;
                Add($"{sh} chart {Try(() => co.Name)} type={Try(() => c.ChartType)} pos={Try(() => Math.Round((double)co.Left))},{Try(() => Math.Round((double)co.Top))} size={Try(() => Math.Round((double)co.Width))}x{Try(() => Math.Round((double)co.Height))} title={Try(() => c.HasTitle ? c.ChartTitle.Text : "(none)")} legend={Try(() => c.HasLegend ? c.Legend.Position : "(none)")}");
                foreach (dynamic s in c.SeriesCollection())
                    Add($"  series {Try(() => s.Formula)} type={Try(() => s.ChartType)} axis={Try(() => s.AxisGroup)} labels={Try(() => s.HasDataLabels)}");
            }

            foreach (dynamic shp in ws.Shapes)
            {
                Add($"{sh} shape {Try(() => shp.Name)} type={Try(() => shp.Type)} auto={Try(() => shp.AutoShapeType)} pos={Try(() => Math.Round((double)shp.Left))},{Try(() => Math.Round((double)shp.Top))} size={Try(() => Math.Round((double)shp.Width))}x{Try(() => Math.Round((double)shp.Height))} text={Try(() => shp.HasTextFrame != 0 ? shp.TextFrame2.TextRange.Text : "")}");
            }

            dynamic fcs = ws.Cells.FormatConditions;
            int count = fcs.Count;
            for (var i = 1; i <= count; i++)
            {
                dynamic fc = fcs.Item(i);
                int type = fc.Type;
                var detail = type switch
                {
                    1 or 2 => $"op={Try(() => fc.Operator)} f1={Try(() => fc.Formula1)} f2={Try(() => fc.Formula2)} fill={Try(() => fc.Interior.Color)} bold={Try(() => fc.Font.Bold)} italic={Try(() => fc.Font.Italic)} font={Try(() => fc.Font.Color)}",
                    3 => $"criteria={Try(() => fc.ColorScaleCriteria.Count)} c1={Try(() => fc.ColorScaleCriteria(1).FormatColor.Color)} cN={Try(() => fc.ColorScaleCriteria(fc.ColorScaleCriteria.Count).FormatColor.Color)}",
                    4 => $"bar={Try(() => fc.BarColor.Color)} min={Try(() => fc.MinPoint.Type)} max={Try(() => fc.MaxPoint.Type)} gradient={Try(() => fc.BarFillType)}",
                    5 => $"top={Try(() => fc.TopBottom)} rank={Try(() => fc.Rank)} percent={Try(() => fc.Percent)} font={Try(() => fc.Font.Color)}",
                    6 => $"icons={Try(() => fc.IconSet.ID)} reverse={Try(() => fc.ReverseOrder)} only={Try(() => fc.ShowIconOnly)}",
                    8 => $"dupe={Try(() => fc.DupeUnique)} fill={Try(() => fc.Interior.Color)}",
                    _ => ""
                };
                Add($"{sh} cf#{i} type={type} range={Try(() => fc.AppliesTo.Address)} stop={Try(() => fc.StopIfTrue)} pri={Try(() => fc.Priority)} {detail}");
            }

            dynamic? dv = null;
            try { dv = ws.Cells.SpecialCells(-4174); } catch { /* no validation */ }
            if (dv is not null)
            {
                foreach (dynamic area in dv.Areas)
                {
                    dynamic v = area.Cells[1, 1].Validation;
                    Add($"{sh} dv {Try(() => area.Address)} type={Try(() => v.Type)} alert={Try(() => v.AlertStyle)} op={Try(() => v.Operator)} f1={Try(() => v.Formula1)} f2={Try(() => v.Formula2)} blank={Try(() => v.IgnoreBlank)} drop={Try(() => v.InCellDropdown)} in={Try(() => v.InputTitle)}/{Try(() => v.InputMessage)} err={Try(() => v.ErrorTitle)}/{Try(() => v.ErrorMessage)}");
                }
            }

            dynamic ps = ws.PageSetup;
            Add($"{sh} page orient={Try(() => ps.Orientation)} paper={Try(() => ps.PaperSize)} area={Try(() => ps.PrintArea)} titles={Try(() => ps.PrintTitleRows)}|{Try(() => ps.PrintTitleColumns)} zoom={Try(() => ps.Zoom)} fit={Try(() => ps.FitToPagesWide)}x{Try(() => ps.FitToPagesTall)}");
            Add($"{sh} margins L{Try(() => Pts(ps.LeftMargin))} R{Try(() => Pts(ps.RightMargin))} T{Try(() => Pts(ps.TopMargin))} B{Try(() => Pts(ps.BottomMargin))} H{Try(() => Pts(ps.HeaderMargin))} F{Try(() => Pts(ps.FooterMargin))} centerH={Try(() => ps.CenterHorizontally)} centerV={Try(() => ps.CenterVertically)}");
            Add($"{sh} headers {Try(() => ps.LeftHeader)}|{Try(() => ps.CenterHeader)}|{Try(() => ps.RightHeader)} footers {Try(() => ps.LeftFooter)}|{Try(() => ps.CenterFooter)}|{Try(() => ps.RightFooter)}");
            Add($"{sh} printopts grid={Try(() => ps.PrintGridlines)} headings={Try(() => ps.PrintHeadings)} order={Try(() => ps.Order)} first={Try(() => ps.FirstPageNumber)} breaks={Try(() => ws.HPageBreaks.Count)}/{Try(() => ws.VPageBreaks.Count)}");

            try
            {
                dynamic groups = ws.Cells.SparklineGroups;
                int gc = groups.Count;
                for (var i = 1; i <= gc; i++)
                {
                    dynamic g = groups.Item(i);
                    Add($"{sh} sparklines type={Try(() => g.Type)} source={Try(() => g.SourceData)} at={Try(() => g.Location.Address)} high={Try(() => g.Points.Highpoint.Visible)}");
                }
            }
            catch (Exception ex)
            {
                Add($"{sh} sparklines !{ex.GetType().Name}");
            }

            foreach (dynamic cm in ws.Comments)
                Add($"{sh} note {Try(() => cm.Parent.Address)} visible={Try(() => cm.Visible)} text={Try(() => cm.Text())}");
            foreach (dynamic h in ws.Hyperlinks)
                Add($"{sh} link {Try(() => h.Range.Address)} addr={Try(() => h.Address)} sub={Try(() => h.SubAddress)} tip={Try(() => h.ScreenTip)} text={Try(() => h.TextToDisplay)}");

            var hidden = new List<string>();
            var levels = new List<string>();
            for (var r = 1; r <= 14; r++)
            {
                dynamic row = ws.Rows(r);
                if ((bool)row.Hidden) hidden.Add("r" + r);
                if ((int)row.OutlineLevel > 1) levels.Add($"r{r}:{row.OutlineLevel}");
            }

            for (var c = 1; c <= 12; c++)
            {
                dynamic col = ws.Columns(c);
                if ((int)col.OutlineLevel > 1) levels.Add($"c{c}:{col.OutlineLevel}");
            }

            Add($"{sh} outline hidden={string.Join(",", hidden)} levels={string.Join(",", levels)} colB={Try(() => ws.Columns("B").ColumnWidth)} row1={Try(() => ws.Rows(1).RowHeight)}");
            Add($"{sh} locked D2={Try(() => ws.Range("D2").Locked)} A2={Try(() => ws.Range("A2").Locked)}");
        }

        return lines;
    }

    private static string Pts(object v) => Math.Round(Convert.ToDouble(v, CultureInfo.InvariantCulture), 1).ToString(CultureInfo.InvariantCulture);

    private static string JoinRange(dynamic range)
    {
        object v = range.Value2;
        if (v is not object[,] a) return Fmt(v);
        var sb = new StringBuilder();
        for (var r = a.GetLowerBound(0); r <= a.GetUpperBound(0); r++)
        {
            if (sb.Length > 0) sb.Append(" / ");
            for (var c = a.GetLowerBound(1); c <= a.GetUpperBound(1); c++)
            {
                if (c > a.GetLowerBound(1)) sb.Append(';');
                sb.Append(Fmt(a[r, c]));
            }
        }

        return sb.ToString();
    }

    private static string Fmt(object? v) => v switch
    {
        null => "",
        double d => Math.Round(d, 6).ToString(CultureInfo.InvariantCulture),
        string s => s.Replace("\r", "").Replace("\n", "\\n"),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };
}
