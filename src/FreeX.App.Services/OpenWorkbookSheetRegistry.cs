using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Tracks document lifetimes independently of sibling views.</summary>
public static class OpenWorkbookSheetRegistry
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Workbook, int> Workbooks = new(ReferenceEqualityComparer.Instance);

    internal static void Register(Workbook workbook)
    {
        lock (Gate) Workbooks[workbook] = Workbooks.GetValueOrDefault(workbook) + 1;
    }

    internal static void Retire(Workbook workbook)
    {
        lock (Gate)
        {
            if (Workbooks.TryGetValue(workbook, out var count) && count > 1)
                Workbooks[workbook] = count - 1;
            else
                Workbooks.Remove(workbook);
        }
    }

    public static int SheetCount
    {
        get { lock (Gate) return Workbooks.Keys.Sum(workbook => workbook.SheetCount); }
    }

    public static int SheetCountIncluding(Workbook workbook)
    {
        lock (Gate)
            return Workbooks.Keys.Sum(book => book.SheetCount) +
                (Workbooks.ContainsKey(workbook) ? 0 : workbook.SheetCount);
    }
}
