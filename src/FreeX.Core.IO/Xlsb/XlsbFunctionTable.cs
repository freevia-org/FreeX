global using XlsbFunctionInfo = FreeX.Core.Formula.ExcelFunctionInfo;

using FreeX.Core.Formula;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// The built-in function table as BIFF12 formula tokens see it. The data lives in
/// <see cref="ExcelFunctionTable"/> (Core.Formula), which the legacy implicit-intersection
/// rewrite reads too.
/// </summary>
internal static class XlsbFunctionTable
{
    /// <summary>PtgFuncVar index for a call through a name (add-in, VBA or "_xlfn." function).</summary>
    public const int NamedCallIndex = 0x00FF;

    public const string FuturePrefix = "_xlfn.";

    public static bool TryGetByName(string name, out XlsbFunctionInfo info) =>
        ExcelFunctionTable.TryGetByName(name, out info);

    public static bool TryGetByIndex(int index, out XlsbFunctionInfo info) =>
        ExcelFunctionTable.TryGetByIndex(index, out info);
}
