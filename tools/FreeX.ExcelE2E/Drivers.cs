using System.Diagnostics;
using System.Drawing;
using System.Windows.Automation;
using System.Windows.Forms;
using FreeX.ToolsShared.Wpf;

namespace FreeX.ExcelE2E;

internal interface IAppDriver : IDisposable
{
    string Name { get; }
    int ProcessId { get; }
    IntPtr MainWindow { get; }
    void Open(string path, Rectangle bounds);
    /// <summary>Saves the open workbook; false when the app wrote nothing because nothing changed.</summary>
    bool Save();
    Rectangle GridBounds();
    string? ReadSelectedCell();
    /// <summary>Closes the open document; returns a description of any prompt that had to be dismissed.</summary>
    string? CloseDocument();
}

internal static class Input
{
    public static int StepDelayMs { get; set; } = 350;

    public static TimeSpan ForegroundPatience { get; set; } = TimeSpan.FromMinutes(15);

    public static void Send(IAppDriver app, string sendKeys, bool asKeys = false)
    {
        // A person is using the PC: stop now, the scenario is redone once it is idle.
        if (HumanInputGuard.Current is { } guard && guard.IdleFor < TimeSpan.FromSeconds(10))
        {
            throw new HumanInputInterruptedException();
        }

        EnsureForeground(app);
        KeyInjector.Send(sendKeys, asKeys);
        Thread.Sleep(StepDelayMs);
    }

    public static void EnsureForeground(IAppDriver app)
    {
        EnsureForegroundWindow(app);
        // Keytips, Ctrl+Shift+# and typed text are read through the input language. Someone typing
        // Cyrillic elsewhere switches it for every window, and then Excel misses the keystrokes.
        KeyInjector.EnsureUsInputLanguage();
    }

    private static void EnsureForegroundWindow(IAppDriver app)
    {
        // A dialog owned by the app may legitimately be in front; only refocus when another process is.
        if (Win32.IsForegroundProcess(app.ProcessId))
        {
            return;
        }

        Win32.ForceForeground(app.MainWindow);
        Win32.WaitUntil(() => Win32.IsForegroundProcess(app.ProcessId), TimeSpan.FromSeconds(3), 50);

        // Someone using the PC (a Remote Desktop window, say) keeps the foreground: pause and
        // retry for up to ForegroundPatience instead of failing every later scenario.
        var deadline = DateTime.UtcNow + ForegroundPatience;
        while (!Win32.IsForegroundProcess(app.ProcessId) && DateTime.UtcNow < deadline)
        {
            // A locked PC is not a window stealing the foreground: wait it out without spending patience.
            if (HumanInputGuard.IsWorkstationLocked())
            {
                HumanInputGuard.WaitWhileLocked();
                deadline = DateTime.UtcNow + ForegroundPatience;
                Win32.ForceForeground(app.MainWindow);
                Win32.WaitUntil(() => Win32.IsForegroundProcess(app.ProcessId), TimeSpan.FromSeconds(3), 50);
                continue;
            }

            Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} {app.Name} cannot take the foreground (the PC is in use); retrying in 60 s.");
            Thread.Sleep(TimeSpan.FromSeconds(60));
            Win32.ForceForeground(app.MainWindow);
            Win32.WaitUntil(() => Win32.IsForegroundProcess(app.ProcessId), TimeSpan.FromSeconds(3), 50);
        }

        if (!Win32.IsForegroundProcess(app.ProcessId))
        {
            throw new InvalidOperationException($"{app.Name} could not be brought to the foreground for {ForegroundPatience.TotalMinutes:0} minutes (another window keeps it).");
        }
    }
}

internal sealed class ExcelDriver : IAppDriver
{
    private readonly IDisposable _messageFilter;
    private dynamic? _app;
    private dynamic? _workbook;

    public ExcelDriver()
    {
        _messageFilter = ExcelComAutomation.RegisterExcelBusyMessageFilter();
    }

    public string Name => "Excel";
    public int ProcessId { get; private set; }
    public IntPtr MainWindow { get; private set; }

    private dynamic App
    {
        get
        {
            if (_app is not null)
            {
                try
                {
                    _ = _app.Version;
                    return _app;
                }
                catch (Exception ex) when (ExcelComAutomation.LooksLikeDeadServer(ex))
                {
                    // Excel can stop answering (a cell left in edit mode, a stuck dialog). End that
                    // instance before starting another, so no stray Excel window takes later keys.
                    _app = null;
                    StartedProcesses.End(ProcessId);
                }
            }

            _app = ExcelComAutomation.CreateExcelApplicationWithRetry(
                "Excel.Application is not registered.", "Excel activation returned null.", 3, 2000, "Could not start Excel");
            _app.Visible = true;
            _app.DisplayAlerts = true;
            _app.ScreenUpdating = true;
            ProcessId = ExcelComAutomation.TryGetExcelProcessId(_app) ?? 0;
            StartedProcesses.Record(ProcessId);
            return _app;
        }
    }

    public void Open(string path, Rectangle bounds)
    {
        var app = App;
        _workbook = ExcelComAutomation.WithExcelBusyRetry<object>(() => app.Workbooks.Open(path, 0), "open");
        app.WindowState = -4143; // xlNormal
        MainWindow = new IntPtr((long)app.Hwnd);
        Win32.PlaceWindow(MainWindow, bounds);
        app.ActiveWindow.WindowState = -4137; // xlMaximized inside the Excel frame
        Win32.ForceForeground(MainWindow);
        Thread.Sleep(400);
    }

    /// <summary>
    /// Opens a generated seed in Excel and saves it back, so its formulas carry cached results like
    /// any real Excel file (ClosedXML writes formulas without them).
    /// </summary>
    public void Resave(string path)
    {
        var app = App;
        var wb = ExcelComAutomation.WithExcelBusyRetry<object>(() => app.Workbooks.Open(path, 0), "open seed");
        try
        {
            ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
            {
                ((dynamic)wb).Save();
                return null;
            }, "save seed");
        }
        finally
        {
            ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
            {
                ((dynamic)wb).Close(false);
                return null;
            }, "close seed");
        }
    }

    /// <summary>Runs Excel-side seed builders on the seed file and saves it.</summary>
    public void BuildSeed(string path, string builder)
    {
        var app = App;
        var wb = ExcelComAutomation.WithExcelBusyRetry<object>(() => app.Workbooks.Open(path, 0), "open seed");
        try
        {
            ExcelAuthoredSeeds.Build(wb, builder);
            ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
            {
                ((dynamic)wb).Save();
                return null;
            }, "save built seed");
        }
        finally
        {
            ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
            {
                ((dynamic)wb).Close(false);
                return null;
            }, "close built seed");
        }
    }

    /// <summary>Opens a saved file read-only in Excel and lists what Excel sees in it.</summary>
    public List<string> Fingerprint(string path)
    {
        var app = App;
        app.DisplayAlerts = false;
        object? wb = null;
        try
        {
            wb = ExcelComAutomation.WithExcelBusyRetry<object>(() => app.Workbooks.Open(path, 0, true), "open for fingerprint");
            var lines = ExcelAuthoredSeeds.Fingerprint(wb);
            lines.Insert(0, "opened as " + (string)((dynamic)wb).Name);
            return lines;
        }
        finally
        {
            if (wb is not null)
            {
                ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
                {
                    ((dynamic)wb).Close(false);
                    return null;
                }, "close fingerprint");
                ExcelComAutomation.ReleaseComObject(wb);
            }

            app.DisplayAlerts = true;
        }
    }

    public bool Save()
    {
        var wb = _workbook ?? throw new InvalidOperationException("No workbook");
        ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
        {
            wb.Save();
            return null;
        }, "save");
        return true;
    }

    public Rectangle GridBounds()
    {
        var desk = Win32.FindChildByClass(MainWindow, "EXCEL7");
        return desk == IntPtr.Zero ? Win32.GetBounds(MainWindow) : Win32.GetBounds(desk);
    }

    public string? ReadSelectedCell()
    {
        if (_workbook is null)
            return null;

        // Read the selection in this driver's workbook without changing it.
        // A non-range selection (or a different active workbook) must not authorize deletion.
        dynamic app = App;
        if (!string.Equals((string)app.ActiveWorkbook.FullName, (string)_workbook.FullName, StringComparison.OrdinalIgnoreCase))
            return null;

        dynamic selection = app.Selection;
        if ((double)selection.CountLarge != 1)
            return null;

        return (string)selection.Address;
    }

    public string? CloseDocument()
    {
        if (_workbook is null)
        {
            return null;
        }

        string? note = null;
        try
        {
            var prompts = Win32.VisibleTopWindows(ProcessId).Where(w => w.Handle != MainWindow && !w.IsPopup).ToList();
            if (prompts.Count > 0)
            {
                note = string.Join("; ", prompts.Select(p => $"{p.ClassName} '{p.Title}'"));
                for (var i = 0; i < 3 && Win32.VisibleTopWindows(ProcessId).Any(w => w.Handle != MainWindow && !w.IsPopup); i++)
                {
                    Input.Send(this, "{ESC}");
                }
            }

            // A scenario can end with a cell still in edit mode, where Excel refuses COM calls.
            if (Win32.IsForegroundProcess(ProcessId))
            {
                KeyInjector.Send("{ESC}{ESC}");
                Thread.Sleep(200);
            }

            App.DisplayAlerts = false;
            ExcelComAutomation.WithExcelBusyRetry<object?>(() =>
            {
                _workbook.Close(false);
                return null;
            }, "close");
            App.DisplayAlerts = true;
        }
        catch (Exception ex)
        {
            note = (note is null ? "" : note + "; ") + "close failed: " + ex.Message;
            KillExcel();
        }
        finally
        {
            ExcelComAutomation.ReleaseComObject(_workbook);
            _workbook = null;
        }

        return note;
    }

    /// <summary>Reads Excel's displayed text (Range.Text) for the given range of an open workbook.</summary>
    public Dictionary<string, string> ReadDisplayText(string sheet, int rows, int cols)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ws = _workbook!.Worksheets[sheet];
        for (var r = 1; r <= rows; r++)
        {
            for (var c = 1; c <= cols; c++)
            {
                var text = (string)(ws.Cells[r, c].Text?.ToString() ?? "");
                if (text.Length > 0)
                {
                    result[$"{ColumnName(c)}{r}"] = text;
                }
            }
        }

        return result;
    }

    public void ActivateSheet(string sheet)
    {
        try
        {
            _workbook!.Worksheets[sheet].Activate();
            App.ActiveWindow.ScrollRow = 1;
            App.ActiveWindow.ScrollColumn = 1;
            _workbook.Worksheets[sheet].Range("A1").Select();
        }
        catch
        {
            // Sheet may be hidden; leave the active sheet.
        }
    }

    public static string ColumnName(int col)
    {
        var name = "";
        while (col > 0)
        {
            var m = (col - 1) % 26;
            name = (char)('A' + m) + name;
            col = (col - 1) / 26;
        }

        return name;
    }

    private void KillExcel()
    {
        StartedProcesses.End(ProcessId);
        _app = null;
    }

    public void Dispose()
    {
        try
        {
            CloseDocument();
            if (_app is not null)
            {
                _app.DisplayAlerts = false;
                _app.Quit();
                ExcelComAutomation.ReleaseComObject(_app);
            }
        }
        catch
        {
            KillExcel();
        }

        // Excel ignores Quit while a cell is in edit mode or a dialog is open. A leftover Excel
        // window can then take the foreground in the next scenario and swallow its keys, so make
        // sure the instance this driver started is gone.
        try
        {
            if (ProcessId != 0)
            {
                using var process = Process.GetProcessById(ProcessId);
                process.WaitForExit(15000);
            }
        }
        catch
        {
        }

        StartedProcesses.End(ProcessId);

        _app = null;
        ExcelComAutomation.CollectComReferences();
        _messageFilter.Dispose();
    }
}

internal sealed class FreeXDriver(string exePath) : IAppDriver
{
    private Process? _process;
    private string? _path;

    public string Name => "FreeX";
    public int ProcessId => _process?.Id ?? 0;
    public IntPtr MainWindow { get; private set; }
    public List<string> StartupNotes { get; } = [];

    public void Open(string path, Rectangle bounds)
    {
        _path = path;
        var psi = new ProcessStartInfo(exePath, $"\"{path}\"")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath)!
        };
        psi.Environment["FREEX_CRASH_ANALYTICS"] = "0";
        _process = Process.Start(psi) ?? throw new InvalidOperationException("FreeX did not start");
        StartedProcesses.Record(_process.Id);
        var stem = Path.GetFileNameWithoutExtension(path);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(90))
        {
            if (_process.HasExited)
            {
                throw new InvalidOperationException($"FreeX exited during startup with code {_process.ExitCode}.");
            }

            var windows = Win32.VisibleTopWindows(_process.Id);
            var main = windows.FirstOrDefault(w => !w.IsPopup && w.Title.Contains(stem, StringComparison.OrdinalIgnoreCase));
            if (main is not null)
            {
                MainWindow = main.Handle;
                break;
            }

            // A startup prompt (recovery, consent) in front of the main window: record and dismiss.
            var prompt = windows.FirstOrDefault(w => !w.IsPopup && w.Title.Length > 0 && sw.Elapsed > TimeSpan.FromSeconds(4));
            if (prompt is not null)
            {
                StartupNotes.Add($"startup prompt '{prompt.Title}' dismissed");
                Win32.ForceForeground(prompt.Handle);
                KeyInjector.Send("{ESC}");
                Thread.Sleep(800);
            }

            Thread.Sleep(250);
        }

        if (MainWindow == IntPtr.Zero)
        {
            throw new InvalidOperationException("FreeX main window with the workbook did not appear in 90 s.");
        }

        Win32.PlaceWindow(MainWindow, bounds);
        WaitForWorkbookSheets(path);
        Win32.ForceForeground(MainWindow);
        // Let the first render, layout and ribbon adaptive pass settle.
        Thread.Sleep(SettleMs);
    }

    /// <summary>
    /// The main window shows the file's name before the file has finished opening, over a blank
    /// workbook. Steps sent then act on that blank workbook and are lost when the open replaces it
    /// (a sheet rename went into the blank Sheet1, and the typed name then landed in A1). Wait until
    /// the file's own sheet tabs are shown. Files whose sheets all look like a blank workbook's
    /// (Sheet1, Sheet2...) can't be told apart this way and keep the fixed settle time only.
    /// </summary>
    private void WaitForWorkbookSheets(string path)
    {
        var expected = SheetNames(path)
            .FirstOrDefault(name => !System.Text.RegularExpressions.Regex.IsMatch(name, @"^Sheet\d+$"));
        if (expected is null)
            return;

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                var root = AutomationElement.FromHandle(MainWindow);
                // The sheet tab's own label: a ribbon tab can share the name (Data).
                if (root.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "SheetTabNameText"),
                        new PropertyCondition(AutomationElement.NameProperty, expected))) is not null)
                {
                    return;
                }
            }
            catch (ElementNotAvailableException)
            {
            }

            Thread.Sleep(250);
        }

        StartupNotes.Add($"sheet '{expected}' not shown 30 s after the window appeared");
    }

    private static IReadOnlyList<string> SheetNames(string path)
    {
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            var entry = zip.GetEntry("xl/workbook.xml");
            if (entry is null)
                return [];

            using var stream = entry.Open();
            var doc = System.Xml.Linq.XDocument.Load(stream);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "sheet")
                .Select(e => (string?)e.Attribute("name"))
                .OfType<string>()
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException)
        {
            return [];
        }
    }

    public static int SettleMs { get; set; } = 1500;

    // A real save of these small workbooks finishes in well under a second.
    public static int NoChangeSaveTimeoutSeconds { get; set; } = 10;

    /// <summary>Ctrl+S; returns false when FreeX wrote nothing because the workbook had no changes.</summary>
    public bool Save()
    {
        var before = File.GetLastWriteTimeUtc(_path!);
        Input.Send(this, "^s");
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(NoChangeSaveTimeoutSeconds))
        {
            var now = File.GetLastWriteTimeUtc(_path!);
            if (now > before && FileIsReadable(_path!))
            {
                Thread.Sleep(300);
                return true;
            }

            var prompt = Win32.VisibleTopWindows(ProcessId).FirstOrDefault(w => w.Handle != MainWindow && !w.IsPopup && w.Title.Length > 0);
            if (prompt is not null && sw.Elapsed > TimeSpan.FromSeconds(3))
            {
                throw new InvalidOperationException($"FreeX save showed '{prompt.Title}' instead of saving.");
            }

            Thread.Sleep(200);
        }

        return false;
    }

    public Rectangle GridBounds()
    {
        try
        {
            var root = AutomationElement.FromHandle(MainWindow);
            var grid = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "SheetGrid"));
            if (grid is not null)
            {
                var r = grid.Current.BoundingRectangle;
                return new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            }
        }
        catch
        {
        }

        return Win32.GetBounds(MainWindow);
    }

    public string? ReadSelectedCell()
    {
        var root = AutomationElement.FromHandle(MainWindow);
        var grid = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "SheetGrid"));
        if (grid is null || !grid.TryGetCurrentPattern(SelectionPattern.Pattern, out var pattern))
            return null;

        var selected = ((SelectionPattern)pattern).Current.GetSelection();
        if (selected.Length != 1)
            return null;

        var id = selected[0].Current.AutomationId;
        return id.StartsWith("Cell_", StringComparison.Ordinal) ? id[5..] : null;
    }

    public string? CloseDocument()
    {
        if (_process is null || _process.HasExited)
        {
            return null;
        }

        string? note = null;
        Win32.PostClose(MainWindow);
        if (!_process.WaitForExit(8000))
        {
            var prompts = Win32.VisibleTopWindows(_process.Id).Where(w => w.Handle != MainWindow && !w.IsPopup).ToList();
            note = prompts.Count > 0
                ? "close prompt: " + string.Join("; ", prompts.Select(p => $"'{p.Title}'"))
                : "FreeX did not exit on WM_CLOSE";
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit(5000);
        }

        StartedProcesses.End(_process.Id);
        _process.Dispose();
        _process = null;
        MainWindow = IntPtr.Zero;
        return note;
    }

    private static bool FileIsReadable(string path)
    {
        try
        {
            using var _ = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void Dispose() => CloseDocument();
}
