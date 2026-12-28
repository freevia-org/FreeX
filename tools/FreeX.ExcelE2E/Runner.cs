using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreeX.ParityCompare.Core;

namespace FreeX.ExcelE2E;

internal sealed record StepLog(int Index, string Step, List<string> ExcelWindows, List<string> FreeXWindows, string? ExcelError, string? FreeXError);

internal sealed class ScenarioResult
{
    public string Name { get; set; } = "";
    public string? Area { get; set; }
    public string Status { get; set; } = "pass"; // pass | diff | error
    public double Seconds { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Notes { get; } = [];
    public List<StepLog> Steps { get; } = [];
    public List<Discrepancy> FileDiffs { get; } = [];
    public List<Discrepancy> DisplayDiffs { get; } = [];
    public List<Discrepancy> DialogDiffs { get; } = [];
    public List<string> KnownGaps { get; set; } = [];
    public double? LiveGridPixelDiffPercent { get; set; }
    public double? ExcelRenderOfFilesPixelDiffPercent { get; set; }
    public string Directory { get; set; } = "";

    public int DiscrepancyCount => FileDiffs.Count + DisplayDiffs.Count + DialogDiffs.Count;
}

internal sealed class Runner(RunOptions options)
{
    private ExcelDriver? _excel;
    private string? _currentDir;
    // Access keys ("Alt+S" -> S) of the controls in the dialog open at a "dialog" shot, by app.
    private readonly Dictionary<string, Dictionary<string, string>> _dialogAccessKeys = new(StringComparer.Ordinal);

    public ExcelDriver Excel => _excel ??= new ExcelDriver();

    public ScenarioResult Run(Scenario scenario)
    {
        var sw = Stopwatch.StartNew();
        var result = new ScenarioResult { Name = scenario.Name, Area = scenario.Area, KnownGaps = scenario.KnownGaps ?? [] };
        var dir = Path.Combine(options.OutputRoot, Sanitize(scenario.Name));
        if (System.IO.Directory.Exists(dir))
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }

        System.IO.Directory.CreateDirectory(dir);
        result.Directory = dir;
        _currentDir = dir;
        _dialogAccessKeys.Clear();
        var seed = Path.Combine(dir, "seed.xlsx");
        var excelFile = Path.Combine(dir, "excel.xlsx");
        var freexFile = Path.Combine(dir, "freex.xlsx");
        scenario.WriteSeed(seed);
        Excel.Resave(seed);
        if (!string.IsNullOrWhiteSpace(scenario.ExcelBuild))
        {
            Excel.BuildSeed(seed, scenario.ExcelBuild);
        }
        File.Copy(seed, excelFile, true);
        File.Copy(seed, freexFile, true);
        var bounds = WindowBounds();

        var excelLogs = new List<(List<string> Windows, string? Error)>();
        var freexLogs = new List<(List<string> Windows, string? Error)>();

        // Excel first (ground truth), then FreeX with the identical input.
        try
        {
            Excel.Open(excelFile, bounds);
            excelLogs = Execute(Excel, scenario.Steps);
            Input.EnsureForeground(Excel);
            Win32.CaptureScreen(Excel.GridBounds(), Path.Combine(dir, "excel-live.png"));
            if (!options.ScreenshotsOnly)
            {
                Excel.Save();
            }
        }
        catch (Exception ex)
        {
            result.Errors.Add("Excel: " + ex.Message);
        }
        finally
        {
            var note = SafeClose(Excel);
            if (note is not null) result.Notes.Add("Excel close: " + note);
        }

        var freex = new FreeXDriver(options.FreeXExe);
        try
        {
            freex.Open(freexFile, bounds);
            result.Notes.AddRange(freex.StartupNotes);
            freexLogs = Execute(freex, scenario.Steps);
            Input.EnsureForeground(freex);
            Win32.CaptureScreen(freex.GridBounds(), Path.Combine(dir, "freex-live.png"));
            if (!options.ScreenshotsOnly)
            {
                if (!freex.Save())
                {
                    // FreeX, like Excel, skips writing a workbook with no unsaved changes. The file on
                    // disk is then still the seed, which is what FreeX holds, so compare that.
                    result.Notes.Add("FreeX had no unsaved changes after the steps; comparing the unchanged seed.");
                }
            }
        }
        catch (Exception ex)
        {
            result.Errors.Add("FreeX: " + ex.Message);
        }
        finally
        {
            var note = SafeClose(freex);
            if (note is not null) result.Notes.Add("FreeX close: " + note);
            freex.Dispose();
        }

        for (var i = 0; i < scenario.Steps.Count; i++)
        {
            var e = i < excelLogs.Count ? excelLogs[i] : (Windows: new List<string>(), Error: "not run");
            var f = i < freexLogs.Count ? freexLogs[i] : (Windows: new List<string>(), Error: "not run");
            result.Steps.Add(new StepLog(i, scenario.Steps[i].ToString(), e.Windows, f.Windows, e.Error, f.Error));
            if ((e.Windows.Count > 0) != (f.Windows.Count > 0))
            {
                result.DialogDiffs.Add(new Discrepancy("window", "(ui)", $"after step {i} ({scenario.Steps[i]})",
                    e.Windows.Count > 0 ? string.Join("; ", e.Windows) : "(none)",
                    f.Windows.Count > 0 ? string.Join("; ", f.Windows) : "(none)"));
            }
        }

        if (_dialogAccessKeys.TryGetValue("Excel", out var excelKeys) &&
            _dialogAccessKeys.TryGetValue("FreeX", out var freexKeys))
        {
            foreach (var (name, key) in excelKeys)
            {
                if (freexKeys.TryGetValue(name, out var freexKey) && !string.Equals(key, freexKey, StringComparison.OrdinalIgnoreCase))
                    result.DialogDiffs.Add(new Discrepancy("accessKey", "(dialog)", name, key, freexKey));
            }
        }

        if (!options.ScreenshotsOnly && result.Errors.Count == 0)
        {
            var ignore = new HashSet<string>(scenario.Ignore ?? [], StringComparer.OrdinalIgnoreCase);
            var es = WorkbookSnapshot.Read(excelFile);
            var fs = WorkbookSnapshot.Read(freexFile);
            File.WriteAllText(Path.Combine(dir, "excel-facts.json"), JsonSerializer.Serialize(es.Facts, Scenario.JsonOptions));
            File.WriteAllText(Path.Combine(dir, "freex-facts.json"), JsonSerializer.Serialize(fs.Facts, Scenario.JsonOptions));
            result.FileDiffs.AddRange(WorkbookSnapshot.Diff(es, fs, ignore));
            if (scenario.ReopenInFreeX)
            {
                CompareReopenedInFreeX(result, dir, excelFile, es, ignore);
            }
            if (!string.IsNullOrWhiteSpace(scenario.ExcelBuild))
            {
                CompareInExcel(result, dir, excelFile, freexFile);
            }
            if (!options.SkipExcelView)
            {
                CompareExcelView(result, dir, excelFile, freexFile, es, fs, bounds);
            }
        }

        CompareLive(result, dir);
        result.Status = result.Errors.Count > 0 ? "error" : result.DiscrepancyCount > 0 ? "diff" : "pass";
        result.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
        File.WriteAllText(Path.Combine(dir, "result.json"), JsonSerializer.Serialize(result, Scenario.JsonOptions));
        return result;
    }

    private static string? SafeClose(IAppDriver app)
    {
        try
        {
            return app.CloseDocument();
        }
        catch (Exception ex)
        {
            return "close threw " + ex.Message;
        }
    }

    private List<(List<string> Windows, string? Error)> Execute(IAppDriver app, List<Step> steps)
    {
        var logs = new List<(List<string>, string?)>();
        foreach (var step in steps)
        {
            string? error = null;
            List<string> windows = [];
            try
            {
                windows = Apply(app, step);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            logs.Add((windows, error));
            if (error is not null)
            {
                break;
            }
        }

        return logs;
    }

    private List<string> Apply(IAppDriver app, Step step)
    {
        if (step.Select is not null)
        {
            // Go To is a modal dialog in both products. Keys typed before its reference box has
            // focus can be lost, so wait for the box, then confirm the active cell moved to the
            // range's first cell; one retry covers a dialog that was slow to take the keys.
            var anchor = NormalizeCell(step.Select.Split(':', ',')[0].Split('!')[^1]);
            var parts = step.Select.Split('!')[^1].Split(':');
            var isRange = parts.Length == 2 && !string.Equals(NormalizeCell(parts[0]), NormalizeCell(parts[1]), StringComparison.OrdinalIgnoreCase);
            for (var attempt = 1; ; attempt++)
            {
                GoTo(app, step.Select);
                if (step.VerifySelection)
                {
                    RequireSelectedCell(app, step.Select);
                    break;
                }

                if (anchor is null || SelectedCellIs(app, anchor, isRange) || attempt == 3)
                    break;
            }
        }

        if (step.KeyTips is not null)
        {
            var tokens = step.KeyTips.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i].ToLowerInvariant();
                if (i == 0)
                {
                    Input.Send(app, "%" + Step.EscapeSendKeys(token[..1]), asKeys: true);
                    token = token[1..];
                }

                foreach (var ch in token)
                {
                    Input.Send(app, Step.EscapeSendKeys(ch.ToString()), asKeys: true);
                }
            }

            Thread.Sleep(300);
        }

        if (step.Type is not null)
        {
            Input.Send(app, Step.EscapeSendKeys(step.Type));
        }

        if (step.RequireSelection is not null)
            RequireSelectedCell(app, step.RequireSelection);

        if (step.WaitForWindow is not null)
        {
            Win32.WaitUntil(() => HasForegroundWindow(app, step.WaitForWindow), TimeSpan.FromSeconds(5), 50);
            if (!HasForegroundWindow(app, step.WaitForWindow))
                throw new InvalidOperationException($"Expected foreground '{step.WaitForWindow}' dialog before sending input.");
        }

        var keys = app.Name == "Excel" && step.ExcelKeys is not null ? step.ExcelKeys : step.Keys;
        if (keys is not null)
        {
            Input.Send(app, keys);
        }

        if (step.WaitForWindow is not null)
        {
            Win32.WaitUntil(() => !HasWindow(app, step.WaitForWindow), TimeSpan.FromSeconds(5), 50);
            if (HasWindow(app, step.WaitForWindow))
                throw new InvalidOperationException($"'{step.WaitForWindow}' dialog did not close after input.");
        }

        if (step.Wait is { } wait)
        {
            Thread.Sleep(wait);
        }

        var windows = OpenWindows(app);
        if (step.Shot is not null && _currentDir is not null)
        {
            Win32.CaptureScreen(Win32.GetBounds(app.MainWindow), Path.Combine(_currentDir, $"{app.Name.ToLowerInvariant()}-{step.Shot}.png"));
            File.AppendAllText(Path.Combine(_currentDir, "focus.log"), $"{app.Name} {step.Shot}: {DescribeFocus()}{Environment.NewLine}");
            if (string.Equals(step.Shot, "dialog", StringComparison.OrdinalIgnoreCase) && !_dialogAccessKeys.ContainsKey(app.Name))
            {
                var accessKeys = DialogAccessKeys(app);
                if (accessKeys.Count > 0)
                {
                    _dialogAccessKeys[app.Name] = accessKeys;
                    File.WriteAllLines(
                        Path.Combine(_currentDir, $"{app.Name.ToLowerInvariant()}-dialog-keys.txt"),
                        accessKeys.Select(k => k.Key + "\t" + k.Value));
                }
            }
        }

        switch (step.Dialog?.ToLowerInvariant())
        {
            case "accept":
                Input.Send(app, "{ENTER}");
                Thread.Sleep(300);
                break;
            case "cancel":
            case "settle":
                // Close whatever the step opened (dialog, menu, gallery or key-tip layer).
                for (var i = 0; i < 4 && (i == 0 || OpenWindows(app).Count > 0 || HasPopups(app)); i++)
                {
                    Input.Send(app, "{ESC}");
                }

                break;
        }

        return windows;
    }

    private static bool HasWindow(IAppDriver app, string title) =>
        Win32.VisibleTopWindows(app.ProcessId).Any(w =>
            w.Handle != app.MainWindow && !w.IsPopup && string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase));

    private static bool HasForegroundWindow(IAppDriver app, string title) =>
        Win32.VisibleTopWindows(app.ProcessId).Any(w =>
            w.Handle != app.MainWindow && !w.IsPopup &&
            string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase) && Win32.IsForegroundWindow(w.Handle));

    private void GoTo(IAppDriver app, string reference)
    {
        Input.Send(app, "^g");
        Win32.WaitUntil(() => OpenWindows(app).Count > 0, TimeSpan.FromSeconds(5), 50);
        if (OpenWindows(app).Count == 0)
        {
            throw new InvalidOperationException("Go To dialog did not open for Ctrl+G");
        }

        Win32.WaitUntil(() => FocusIsTextInput(app), TimeSpan.FromSeconds(2), 50);
        Thread.Sleep(150);
        Input.Send(app, Step.EscapeSendKeys(reference));
        Input.Send(app, "{ENTER}");
        Win32.WaitUntil(() => OpenWindows(app).Count == 0, TimeSpan.FromSeconds(5), 50);
        if (OpenWindows(app).Count != 0)
            throw new InvalidOperationException("Go To dialog did not close after selecting " + reference);

        // FreeX applies the Go To selection after its dialog has closed; give it a moment so the
        // next key tip does not act on the previous selection.
        Thread.Sleep(250);
    }

    private static bool FocusIsTextInput(IAppDriver app)
    {
        try
        {
            var focused = System.Windows.Automation.AutomationElement.FocusedElement;
            if (focused is null || focused.Current.ProcessId != app.ProcessId)
                return false;
            var type = focused.Current.ControlType;
            return type == System.Windows.Automation.ControlType.Edit || type == System.Windows.Automation.ControlType.ComboBox;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool SelectedCellIs(IAppDriver app, string expected, bool isRange)
    {
        var matched = false;
        Win32.WaitUntil(() =>
        {
            try
            {
                // Drivers report null for a multi-cell selection, which is what a range Go To makes;
                // a single cell left selected after a range Go To means the reference was lost.
                var observed = app.ReadSelectedCell();
                matched = isRange
                    ? observed is null
                    : string.Equals(NormalizeCell(observed), expected, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                matched = false;
            }

            return matched;
        }, TimeSpan.FromSeconds(2), 100);
        return matched;
    }

    private static void RequireSelectedCell(IAppDriver app, string address)
    {
        var expected = NormalizeCell(address)
            ?? throw new InvalidOperationException($"Selection guard requires a single cell, received '{address}'.");
        string? observed = null;
        string? error = null;
        var matched = false;
        Win32.WaitUntil(() =>
        {
            try
            {
                observed = app.ReadSelectedCell();
                error = null;
                matched = string.Equals(NormalizeCell(observed), expected, StringComparison.OrdinalIgnoreCase);
                return matched;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }, TimeSpan.FromSeconds(5), 100);

        if (!matched)
            throw new InvalidOperationException(
                $"{app.Name} selection guard expected {expected}, observed '{observed ?? "(unavailable)"}'" +
                (error is null ? "." : $": {error}"));
    }

    private static string? NormalizeCell(string? address)
    {
        if (address is null)
            return null;

        var match = Regex.Match(address, @"^\$?([A-Za-z]{1,3})\$?([1-9][0-9]*)$", RegexOptions.CultureInvariant);
        return match.Success ? (match.Groups[1].Value + match.Groups[2].Value).ToUpperInvariant() : null;
    }

    /// <summary>Titled, non-popup top-level windows other than the main window: dialogs and task panes.</summary>
    // Which element has keyboard focus when a step's screenshot is taken: a key that lands on a
    // ribbon button instead of the grid explains many "the next key did nothing" diffs.
    private static string DescribeFocus()
    {
        try
        {
            var focused = System.Windows.Automation.AutomationElement.FocusedElement;
            return focused is null
                ? "(none)"
                : $"{focused.Current.ControlType.ProgrammaticName} '{focused.Current.Name}' id={focused.Current.AutomationId} class={focused.Current.ClassName}";
        }
        catch (Exception ex)
        {
            return "(unavailable: " + ex.Message + ")";
        }
    }

    /// <summary>
    /// The access key of each labelled control in the app's open dialog, keyed by its label with
    /// the mnemonic marker and trailing colon or ellipsis removed, so the two apps' dialogs can
    /// be compared by label.
    /// </summary>
    private static Dictionary<string, string> DialogAccessKeys(IAppDriver app)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dialog = Win32.VisibleTopWindows(app.ProcessId)
                .FirstOrDefault(w => w.Handle != app.MainWindow && !w.IsPopup && w.Title.Length > 0);
            if (dialog is null)
                return keys;

            var root = System.Windows.Automation.AutomationElement.FromHandle(dialog.Handle);
            foreach (System.Windows.Automation.AutomationElement e in root.FindAll(
                         System.Windows.Automation.TreeScope.Descendants,
                         System.Windows.Automation.Condition.TrueCondition))
            {
                var accessKey = e.Current.AccessKey;
                var name = NormalizeDialogLabel(e.Current.Name);
                if (string.IsNullOrEmpty(accessKey) || name.Length == 0)
                    continue;

                var key = accessKey.Split('+', ',', ' ').Last(part => part.Length > 0).Trim().ToUpperInvariant();
                if (key.Length == 0)
                    key = "raw:" + string.Join(" ", accessKey.Select(c => ((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)));
                keys.TryAdd(name, key);
            }
        }
        catch (Exception)
        {
            // A dialog that closes while being read simply has no access keys to compare.
        }

        return keys;
    }

    private static string NormalizeDialogLabel(string name) =>
        name.Replace("_", "", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal)
            .Trim().TrimEnd(':', '.', '…').Trim();

    private static List<string> OpenWindows(IAppDriver app) =>
        Win32.VisibleTopWindows(app.ProcessId)
            .Where(w => w.Handle != app.MainWindow && !w.IsPopup && w.Title.Length > 0)
            .Select(w => DescribeWindow(w))
            .ToList();

    private static string DescribeWindow(TopWindow w)
    {
        try
        {
            var root = System.Windows.Automation.AutomationElement.FromHandle(w.Handle);
            var texts = root.FindAll(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Text))
                .Cast<System.Windows.Automation.AutomationElement>()
                .Select(e => e.Current.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Take(4);
            var body = string.Join(" / ", texts);
            if (body.Length > 240) body = body[..240];
            return body.Length > 0 ? $"{w.Title}: {body}" : w.Title;
        }
        catch
        {
            return w.Title;
        }
    }

    private static bool HasPopups(IAppDriver app) =>
        Win32.VisibleTopWindows(app.ProcessId).Any(w => w.Handle != app.MainWindow && w.IsPopup);

    private void CompareExcelView(ScenarioResult result, string dir, string excelFile, string freexFile,
        WorkbookSnapshot es, WorkbookSnapshot fs, Rectangle bounds)
    {
        try
        {
            var views = new Dictionary<string, Dictionary<string, string>>();
            foreach (var (label, file) in new[] { ("excel", excelFile), ("freex", freexFile) })
            {
                Excel.Open(file, bounds);
                foreach (var sheet in es.SheetNames.Intersect(fs.SheetNames))
                {
                    var (rows, cols) = Extent(es, fs, sheet);
                    foreach (var (k, v) in Excel.ReadDisplayText(sheet, rows, cols))
                    {
                        views.TryAdd(label, new Dictionary<string, string>());
                        views[label][$"{sheet}!{k}"] = v;
                    }
                }

                var first = es.SheetNames.FirstOrDefault();
                if (first is not null)
                {
                    Excel.ActivateSheet(first);
                }

                Thread.Sleep(300);
                Input.EnsureForeground(Excel);
                Win32.CaptureScreen(Excel.GridBounds(), Path.Combine(dir, $"excel-renders-{label}-file.png"));
                SafeClose(Excel);
            }

            var e = views.GetValueOrDefault("excel") ?? [];
            var f = views.GetValueOrDefault("freex") ?? [];
            foreach (var key in e.Keys.Union(f.Keys).Order(StringComparer.Ordinal))
            {
                e.TryGetValue(key, out var ev);
                f.TryGetValue(key, out var fv);
                if (ev != fv)
                {
                    var sep = key.IndexOf('!');
                    result.DisplayDiffs.Add(new Discrepancy("displayText", key[..sep], key[(sep + 1)..], ev ?? "(blank)", fv ?? "(blank)"));
                }
            }

            var a = Path.Combine(dir, "excel-renders-excel-file.png");
            var b = Path.Combine(dir, "excel-renders-freex-file.png");
            if (File.Exists(a) && File.Exists(b))
            {
                result.ExcelRenderOfFilesPixelDiffPercent = Math.Round(ImageDiff.MeanPixelDiffPercentFromFiles(a, b), 3);
                SideBySide(a, b, Path.Combine(dir, "excel-renders-side-by-side.png"), "Excel renders Excel's file", "Excel renders FreeX's file");
            }
        }
        catch (Exception ex)
        {
            result.Notes.Add("Excel view compare failed: " + ex.Message);
        }
    }

    private static (int Rows, int Cols) Extent(WorkbookSnapshot es, WorkbookSnapshot fs, string sheet)
    {
        int rows = 1, cols = 1;
        foreach (var key in es.Facts.Keys.Concat(fs.Facts.Keys))
        {
            var parts = key.Split('|', 3);
            if (parts[1] != sheet || parts[0] is not ("value" or "numFmt" or "formula"))
            {
                continue;
            }

            var addr = parts[2];
            var i = 0;
            while (i < addr.Length && char.IsLetter(addr[i])) i++;
            var col = 0;
            foreach (var ch in addr[..i]) col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            if (int.TryParse(addr[i..], out var row))
            {
                rows = Math.Max(rows, row);
                cols = Math.Max(cols, col);
            }
        }

        return (Math.Min(rows, 200), Math.Min(cols, 40));
    }

    // "Save in Excel, reopen in FreeX": load Excel's file through FreeX's xlsx IO, save it again and
    // compare with what Excel wrote. FreeX's own file is already reopened by Excel in CompareExcelView.
    private static void CompareReopenedInFreeX(ScenarioResult result, string dir, string excelFile, WorkbookSnapshot es, ISet<string> ignore)
    {
        var reopened = Path.Combine(dir, "excel-reopened-by-freex.xlsx");
        try
        {
            var adapter = new FreeX.Core.IO.XlsxFileAdapter();
            FreeX.Core.Model.Workbook workbook;
            using (var input = File.OpenRead(excelFile))
                workbook = adapter.Load(input);
            using (var output = File.Create(reopened))
                adapter.Save(workbook, output);
            var rs = WorkbookSnapshot.Read(reopened);
            File.WriteAllText(Path.Combine(dir, "reopened-facts.json"), JsonSerializer.Serialize(rs.Facts, Scenario.JsonOptions));
            foreach (var d in WorkbookSnapshot.Diff(es, rs, ignore))
                result.FileDiffs.Add(d with { Kind = "reopen " + d.Kind });
        }
        catch (Exception ex)
        {
            result.FileDiffs.Add(new Discrepancy("reopen", "(file)", "load/save", "ok", ex.GetType().Name + ": " + ex.Message));
        }
    }

    // Reads both saved files back through Excel and compares what Excel sees in each: a PivotTable,
    // chart, slicer, rule or print setting that FreeX's save lost or changed shows up here.
    private void CompareInExcel(ScenarioResult result, string dir, string excelFile, string freexFile)
    {
        try
        {
            var e = Excel.Fingerprint(excelFile);
            var f = Excel.Fingerprint(freexFile);
            File.WriteAllLines(Path.Combine(dir, "excel-fingerprint.txt"), e);
            File.WriteAllLines(Path.Combine(dir, "freex-fingerprint.txt"), f);
            var onlyExcel = e.Skip(1).Except(f.Skip(1)).ToList();
            var onlyFreeX = f.Skip(1).Except(e.Skip(1)).ToList();
            if (!f[0].EndsWith("freex.xlsx", StringComparison.OrdinalIgnoreCase))
                result.FileDiffs.Add(new Discrepancy("excel reopen", "(file)", "open", e[0], f[0]));
            var max = Math.Max(onlyExcel.Count, onlyFreeX.Count);
            for (var i = 0; i < max; i++)
            {
                result.FileDiffs.Add(new Discrepancy("excel reopen", "(file)", "",
                    i < onlyExcel.Count ? onlyExcel[i] : "(none)",
                    i < onlyFreeX.Count ? onlyFreeX[i] : "(none)"));
            }
        }
        catch (Exception ex)
        {
            result.FileDiffs.Add(new Discrepancy("excel reopen", "(file)", "open", "ok", ex.GetType().Name + ": " + ex.Message));
        }
    }

    private static void CompareLive(ScenarioResult result, string dir)
    {
        var a = Path.Combine(dir, "excel-live.png");
        var b = Path.Combine(dir, "freex-live.png");
        if (!File.Exists(a) || !File.Exists(b))
        {
            return;
        }

        // Crop both grids to their common top-left size so the comparison is about cell content,
        // not about how many rows/columns each app fits.
        using var ia = (Bitmap)Image.FromFile(a);
        using var ib = (Bitmap)Image.FromFile(b);
        var w = Math.Min(ia.Width, ib.Width);
        var h = Math.Min(ia.Height, ib.Height);
        var ca = Path.Combine(dir, "excel-live-crop.png");
        var cb = Path.Combine(dir, "freex-live-crop.png");
        using (var cropA = ia.Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb)) cropA.Save(ca, ImageFormat.Png);
        using (var cropB = ib.Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb)) cropB.Save(cb, ImageFormat.Png);
        result.LiveGridPixelDiffPercent = Math.Round(ImageDiff.MeanPixelDiffPercentFromFiles(ca, cb), 3);
        SideBySide(ca, cb, Path.Combine(dir, "live-side-by-side.png"), "Excel (live)", "FreeX (live)");
    }

    private static void SideBySide(string left, string right, string output, string leftLabel, string rightLabel)
    {
        using var l = Image.FromFile(left);
        using var r = Image.FromFile(right);
        const int label = 22;
        using var bmp = new Bitmap(l.Width + r.Width + 12, Math.Max(l.Height, r.Height) + label, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        using var font = new Font("Segoe UI", 10);
        g.DrawString(leftLabel, font, Brushes.Black, 4, 2);
        g.DrawString(rightLabel, font, Brushes.Black, l.Width + 16, 2);
        g.DrawImage(l, 0, label, l.Width, l.Height);
        g.DrawImage(r, l.Width + 12, label, r.Width, r.Height);
        bmp.Save(output, ImageFormat.Png);
    }

    private static Rectangle WindowBounds()
    {
        var wa = Win32.WidestWorkArea();
        return new Rectangle(wa.X, wa.Y, Math.Min(2560, wa.Width), Math.Min(1400, wa.Height));
    }

    public static string Sanitize(string name) =>
        string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-'));

    public void Dispose() => _excel?.Dispose();
}
