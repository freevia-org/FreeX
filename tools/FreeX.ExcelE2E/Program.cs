using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FreeX.ExcelE2E;

internal sealed class RunOptions
{
    public string Scenarios { get; set; } = "";
    public string? SweepSurface { get; set; }
    public string? Tab { get; set; }
    public string? Filter { get; set; }
    public int Skip { get; set; }
    public int Limit { get; set; } = int.MaxValue;
    public string OutputRoot { get; set; } = "";
    public string FreeXExe { get; set; } = "";
    public bool ScreenshotsOnly { get; set; }
    public bool SkipExcelView { get; set; }
    public bool List { get; set; }
}

internal static class Program
{
    private const string Usage = """
        FreeX.ExcelE2E: replay the same keyboard scenario in desktop Excel and the FreeX WPF host, then compare.

          --scenarios <file|dir>   scenario JSON (default: the scenarios folder next to the tool)
          --sweep <surface.jsonl>  generate one scenario per ribbon key-tip route from
                                   docs/testing/freex-command-surface.jsonl (opens, records, Esc-closes)
          --tab <name>             sweep only this ribbon tab (for example Home)
          --filter <regex>         run scenarios whose name matches
          --skip <n> --limit <n>   run a slice (resume long sweeps in chunks)
          --freex <exe>            FreeX.App.Host.exe (default: Release build in this repo)
          --out <dir>              output root (default: artifacts/excel-e2e/<timestamp>, git-ignored)
          --no-excel-view          skip re-opening both saved files in Excel
          --list                   print the scenario names and exit

        The run takes over keyboard focus; leave the desktop alone while it runs.
        """;

    [STAThread]
    private static int Main(string[] args)
    {
        Win32.EnablePerMonitorDpi();
        System.Windows.Forms.Application.EnableVisualStyles();
        var options = Parse(args);
        if (options is null)
        {
            Console.WriteLine(Usage);
            return 2;
        }

        var scenarios = options.SweepSurface is not null
            ? Sweep.FromCommandSurface(options.SweepSurface, options.Tab)
            : Scenario.Load(options.Scenarios);
        if (options.Filter is not null)
        {
            var rx = new Regex(options.Filter, RegexOptions.IgnoreCase);
            scenarios = scenarios.Where(s => rx.IsMatch(s.Name) || rx.IsMatch(s.Area ?? "")).ToList();
        }

        scenarios = scenarios.Skip(options.Skip).Take(options.Limit).ToList();
        if (options.List)
        {
            foreach (var s in scenarios)
            {
                Console.WriteLine($"{s.Name}\t{s.Area}\t{string.Join(" | ", s.Steps)}");
            }

            return 0;
        }

        if (!File.Exists(options.FreeXExe))
        {
            Console.Error.WriteLine($"FreeX host not found: {options.FreeXExe}. Build src/FreeX.App.Host -c Release or pass --freex.");
            return 2;
        }

        Directory.CreateDirectory(options.OutputRoot);
        Console.WriteLine($"Running {scenarios.Count} scenario(s); output {options.OutputRoot}");
        var results = new List<ScenarioResult>();
        var leftovers = StartedProcesses.EndLeftoversFromEarlierRuns();
        if (leftovers > 0)
        {
            Console.WriteLine($"Ended {leftovers} Excel/FreeX process(es) left by an earlier run.");
        }

        var runner = new Runner(options);
        // End everything this run started even when it is stopped (Ctrl+C or closing the console).
        AppDomain.CurrentDomain.ProcessExit += (_, _) => StartedProcesses.EndAll();
        Console.CancelKeyPress += (_, _) => StartedProcesses.EndAll();
        using var guard = Environment.GetEnvironmentVariable("FREEX_E2E_NO_INPUT_GUARD") == "1" ? null : new HumanInputGuard();
        HumanInputGuard.Current = guard;
        var quiet = TimeSpan.FromMinutes(2);
        // Scenarios switch to the US input language; hand the person back the one they had.
        var originalLayout = Win32.ForegroundKeyboardLayout();
        try
        {
            foreach (var scenario in scenarios)
            {
                ScenarioResult result;
                var attempt = 0;
                while (true)
                {
                    // Start only on an idle PC, and redo a scenario a person typed or clicked into.
                    guard?.WaitForQuiet(quiet);
                    attempt++;
                    Console.Write($"  {scenario.Name} ... ");
                    var started = guard?.LastHumanInputTicks ?? 0;
                    result = runner.Run(scenario);
                    if (guard is null || !guard.HumanInputSince(started))
                    {
                        break;
                    }

                    if (attempt >= 20)
                    {
                        result.Notes.Add("The PC was in use during every attempt; this result may be scrambled.");
                        break;
                    }

                    Console.WriteLine("interrupted by keyboard/mouse use; will redo when the PC is idle.");
                }

                results.Add(result);
                Console.WriteLine($"{result.Status} ({result.DiscrepancyCount} diffs, live {result.LiveGridPixelDiffPercent?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-"}%, {result.Seconds}s){(result.Errors.Count > 0 ? " " + string.Join(" / ", result.Errors) : "")}");
                WriteSummary(options.OutputRoot, results);
            }
        }
        finally
        {
            runner.Dispose();
            StartedProcesses.EndAll();
            if (Win32.ForegroundKeyboardLayout() != originalLayout)
                Win32.RequestForegroundKeyboardLayout(originalLayout);
        }

        WriteSummary(options.OutputRoot, results);
        Console.WriteLine($"Summary: {Path.Combine(options.OutputRoot, "summary.md")}");
        return results.Any(r => r.Status == "error") ? 1 : 0;
    }

    private static void WriteSummary(string root, List<ScenarioResult> results)
    {
        File.WriteAllText(Path.Combine(root, "summary.json"), JsonSerializer.Serialize(results, Scenario.JsonOptions));
        var sb = new StringBuilder();
        sb.AppendLine("# Excel vs FreeX side-by-side run");
        sb.AppendLine();
        sb.AppendLine($"{results.Count(r => r.Status == "pass")} pass, {results.Count(r => r.Status == "diff")} with differences, {results.Count(r => r.Status == "error")} errors.");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Status | File | Display | Windows | Live px diff % | Excel-render px diff % |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in results)
        {
            sb.AppendLine($"| {r.Name} | {r.Status} | {r.FileDiffs.Count} | {r.DisplayDiffs.Count} | {r.DialogDiffs.Count} | {r.LiveGridPixelDiffPercent:0.0} | {r.ExcelRenderOfFilesPixelDiffPercent:0.00} |");
        }

        foreach (var r in results.Where(r => r.Status != "pass"))
        {
            sb.AppendLine();
            sb.AppendLine($"## {r.Name}");
            if (r.KnownGaps.Count > 0) sb.AppendLine("Known gaps: " + string.Join("; ", r.KnownGaps));
            foreach (var e in r.Errors) sb.AppendLine($"- ERROR {e}");
            foreach (var d in r.DialogDiffs.Concat(r.FileDiffs).Concat(r.DisplayDiffs).Take(40)) sb.AppendLine($"- {d}");
            if (r.DiscrepancyCount > 40) sb.AppendLine($"- ... {r.DiscrepancyCount - 40} more in result.json");
            foreach (var n in r.Notes) sb.AppendLine($"- note: {n}");
        }

        File.WriteAllText(Path.Combine(root, "summary.md"), sb.ToString());
    }

    private static RunOptions? Parse(string[] args)
    {
        var repo = FindRepoRoot();
        var o = new RunOptions
        {
            Scenarios = Path.Combine(AppContext.BaseDirectory, "scenarios"),
            OutputRoot = Path.Combine(repo ?? Environment.CurrentDirectory, "artifacts", "excel-e2e", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)),
            FreeXExe = repo is null ? "" : Path.Combine(repo, "src", "FreeX.App.Host", "bin", "Release", "net10.0-windows10.0.19041.0", "FreeX.App.Host.exe")
        };
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--scenarios": o.Scenarios = Path.GetFullPath(Next()); break;
                case "--sweep": o.SweepSurface = Path.GetFullPath(Next()); break;
                case "--tab": o.Tab = Next(); break;
                case "--filter": o.Filter = Next(); break;
                case "--skip": o.Skip = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--limit": o.Limit = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--freex": o.FreeXExe = Path.GetFullPath(Next()); break;
                case "--out": o.OutputRoot = Path.GetFullPath(Next()); break;
                case "--screenshots-only": o.ScreenshotsOnly = true; break;
                case "--no-excel-view": o.SkipExcelView = true; break;
                case "--step-delay": Input.StepDelayMs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--list": o.List = true; break;
                case "--freex-settle-ms": FreeXDriver.SettleMs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                default: return null;
            }
        }

        return o;
    }

    private static string? FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "FreeX.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}

/// <summary>Generates one scenario per ribbon key-tip route from the generated command-surface inventory.</summary>
internal static class Sweep
{
    public static List<Scenario> FromCommandSurface(string path, string? tab)
    {
        var list = new List<Scenario>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var controlTips = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            using var d = JsonDocument.Parse(line);
            if (d.RootElement.GetProperty("RecordType").GetString() != "command") continue;
            foreach (var s in d.RootElement.GetProperty("Surfaces").EnumerateArray())
            {
                if (s.GetProperty("Kind").GetString() != "MenuItem" && s.GetProperty("KeyTip").GetString() is { Length: > 0 } t)
                {
                    controlTips.TryAdd($"{s.GetProperty("Tab").GetString()}|{s.GetProperty("Group").GetString()}|{s.GetProperty("Label").GetString()}", t);
                }
            }
        }

        foreach (var line in File.ReadLines(path))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("RecordType").GetString() != "command")
            {
                continue;
            }

            var id = root.GetProperty("CommandId").GetString() ?? "";
            foreach (var surface in root.GetProperty("Surfaces").EnumerateArray())
            {
                var tabName = surface.GetProperty("Tab").GetString();
                if (tab is not null && !string.Equals(tabName, tab, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var route = new List<string>();
                if (surface.GetProperty("TabKeyTip").GetString() is not { Length: > 0 } tabTip)
                {
                    continue;
                }

                route.Add(tabTip);
                var kind = surface.GetProperty("Kind").GetString();
                if (kind == "MenuItem")
                {
                    // A menu item's own surface names its owning control by label; that control's key tip
                    // is on the control's surface record (collected above).
                    controlTips.TryGetValue($"{tabName}|{surface.GetProperty("Group").GetString()}|{surface.GetProperty("Label").GetString()}", out var parentTip);
                    var menuTips = surface.GetProperty("MenuKeyTips").EnumerateArray().Select(t => t.GetString()).ToList();
                    if (parentTip is null || menuTips.Count == 0 || menuTips.Any(t => string.IsNullOrEmpty(t)))
                    {
                        continue;
                    }

                    route.Add(parentTip);
                    route.AddRange(menuTips!);
                }
                else
                {
                    if (surface.GetProperty("KeyTip").GetString() is not { Length: > 0 } tip)
                    {
                        continue;
                    }

                    route.Add(tip);
                }

                var keyTips = string.Join(" ", route);
                if (!seen.Add(keyTips))
                {
                    continue;
                }

                list.Add(new Scenario
                {
                    Name = $"sweep-{tabName}-{surface.GetProperty("Group").GetString()}-{id}",
                    Area = $"{tabName}/{surface.GetProperty("Group").GetString()}",
                    Description = $"{kind} '{surface.GetProperty("Label").GetString()}' via key tips {keyTips}",
                    SeedPreset = "table",
                    Steps =
                    [
                        new Step { Select = "B2:C4" },
                        new Step { KeyTips = keyTips, Wait = 600, Dialog = "settle" },
                        new Step { Select = "A1" }
                    ]
                });
            }
        }

        return list;
    }

    public static Dictionary<string, Dictionary<string, JsonElement>> TableSeed()
    {
        var json = """
            {"Sheet1":{"A1":"Item","B1":"Qty","C1":"Price","D1":"Total",
              "A2":"Pear","B2":3,"C2":1.25,"D2":"=B2*C2",
              "A3":"Apple","B3":12,"C3":0.5,"D3":"=B3*C3",
              "A4":"Fig","B4":7,"C4":2.75,"D4":"=B4*C4",
              "A5":"Total","B5":"=SUM(B2:B4)","D5":"=SUM(D2:D4)"}}
            """;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(json)!;
    }
}
