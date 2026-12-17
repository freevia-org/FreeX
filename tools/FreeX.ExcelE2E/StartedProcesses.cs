using System.Diagnostics;

namespace FreeX.ExcelE2E;

/// <summary>
/// Every Excel and FreeX process the harness starts. They are all ended when the run finishes or
/// fails, and a ledger on disk lets the next run end any that an earlier, killed run left behind.
/// </summary>
internal static class StartedProcesses
{
    private static readonly object Gate = new();
    private static readonly Dictionary<int, DateTime> Live = [];

    private static string LedgerPath
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreeX.ExcelE2E");
            System.IO.Directory.CreateDirectory(dir);
            return Path.Combine(dir, "started-processes.txt");
        }
    }

    public static void Record(int processId)
    {
        if (processId == 0)
            return;

        try
        {
            using var process = Process.GetProcessById(processId);
            var started = process.StartTime.ToUniversalTime();
            lock (Gate)
            {
                if (Live.TryAdd(processId, started))
                {
                    File.AppendAllLines(LedgerPath, [$"{processId}|{started.Ticks}|{process.ProcessName}"]);
                }
            }
        }
        catch
        {
            // Already gone.
        }
    }

    /// <summary>Ends one recorded process if it is still the one the harness started.</summary>
    public static void End(int processId)
    {
        DateTime started;
        lock (Gate)
        {
            if (!Live.Remove(processId, out started))
                return;
        }

        TryKill(processId, started.Ticks, waitMs: 5000);
    }

    /// <summary>Ends every process this run started and clears the ledger.</summary>
    public static void EndAll()
    {
        KeyValuePair<int, DateTime>[] all;
        lock (Gate)
        {
            all = [.. Live];
            Live.Clear();
        }

        foreach (var (pid, started) in all)
        {
            TryKill(pid, started.Ticks, waitMs: 5000);
        }

        try
        {
            File.Delete(LedgerPath);
        }
        catch
        {
        }
    }

    /// <summary>Ends Excel and FreeX processes recorded by an earlier run that did not finish cleanly.</summary>
    public static int EndLeftoversFromEarlierRuns()
    {
        var ended = 0;
        if (!File.Exists(LedgerPath))
            return 0;

        foreach (var line in File.ReadAllLines(LedgerPath))
        {
            var parts = line.Split('|');
            if (parts.Length < 2 || !int.TryParse(parts[0], out var pid) || !long.TryParse(parts[1], out var ticks))
                continue;
            if (TryKill(pid, ticks, waitMs: 5000))
                ended++;
        }

        File.Delete(LedgerPath);
        return ended;
    }

    private static bool TryKill(int processId, long startTicks, int waitMs)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            // A reused process id belongs to someone else: only end the exact process we started.
            if (process.StartTime.ToUniversalTime().Ticks != startTicks || process.HasExited)
                return false;

            process.Kill(entireProcessTree: true);
            process.WaitForExit(waitMs);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
