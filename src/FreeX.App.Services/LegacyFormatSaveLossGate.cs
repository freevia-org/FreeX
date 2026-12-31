using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Excel's Compatibility Checker for the Excel 97-2003 format (.xls, .xlt): before a save that
/// loses content is committed, the user is shown what will be lost and can cancel. The list is
/// what the writer reported while writing this very save, so it is exactly what is dropped at that
/// point (as the writer learns to keep validations, conditional formats or drawings, they leave the
/// list by themselves). The user is asked once for each loss: a save of the same workbook to the
/// same format that loses nothing new is not asked again, as Excel does not.
/// </summary>
public static class LegacyFormatSaveLossGate
{
    private static readonly ConditionalWeakTable<Workbook, Dictionary<string, HashSet<string>>> Acknowledged = new();
    private static readonly object Sync = new();

    /// <summary>Whether a save to <paramref name="path"/> is checked: the Excel 97-2003 formats.</summary>
    public static bool Applies(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".xls" or ".xlt";

    /// <summary>The losses of this save the user has not yet agreed to for this workbook and format.</summary>
    public static IReadOnlyList<string> Unacknowledged(Workbook workbook, string path, IReadOnlyList<string> losses)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        lock (Sync)
        {
            return Acknowledged.TryGetValue(workbook, out var byFormat) &&
                   byFormat.TryGetValue(Format(path), out var agreed)
                ? losses.Where(loss => !agreed.Contains(loss)).ToList()
                : losses.ToList();
        }
    }

    /// <summary>Records that the user chose to continue with these losses.</summary>
    public static void Acknowledge(Workbook workbook, string path, IEnumerable<string> losses)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        lock (Sync)
        {
            var byFormat = Acknowledged.GetOrCreateValue(workbook);
            if (!byFormat.TryGetValue(Format(path), out var agreed))
                byFormat[Format(path)] = agreed = new HashSet<string>(StringComparer.Ordinal);
            agreed.UnionWith(losses);
        }
    }

    private static string Format(string path) => Path.GetExtension(path).ToLowerInvariant();
}

/// <summary>The user chose Cancel when shown what an Excel 97-2003 save would lose; nothing was written.</summary>
public sealed class WorkbookSaveDeclinedException()
    : OperationCanceledException("The save was canceled because it would lose content in this format.");
