namespace FreeX.Core.Formula;

/// <summary>An Excel built-in function as its formula tokens see it.</summary>
/// <param name="Index">The Ftab index stored in PtgFunc/PtgFuncVar.</param>
/// <param name="Name">The function name as written in formula text.</param>
/// <param name="ReturnClass">R, V or A: the class of the function's result.</param>
/// <param name="ParameterClasses">One class per parameter; the last one repeats (or the last two, for paired parameters).</param>
public sealed record ExcelFunctionInfo(
    int Index,
    string Name,
    int MinArguments,
    int MaxArguments,
    char ReturnClass,
    string ParameterClasses,
    bool IsVolatile,
    bool HasParameterPairs)
{
    /// <summary>A function with a fixed argument count is stored as PtgFunc, otherwise PtgFuncVar.</summary>
    public bool IsFixedArity => MinArguments == MaxArguments;

    public char ParameterClass(int argumentIndex)
    {
        if (ParameterClasses.Length == 0)
            return 'V';
        if (argumentIndex < ParameterClasses.Length)
            return ParameterClasses[argumentIndex];
        if (HasParameterPairs && ParameterClasses.Length >= 2)
            return ParameterClasses[ParameterClasses.Length - 2 + (argumentIndex - ParameterClasses.Length) % 2];
        return ParameterClasses[^1];
    }
}

public static partial class ExcelFunctionTable
{
    public static bool TryGetByName(string name, out ExcelFunctionInfo info) =>
        Lookup.ByName.TryGetValue(name, out info!);

    public static bool TryGetByIndex(int index, out ExcelFunctionInfo info) =>
        Lookup.ByIndex.TryGetValue(index, out info!);

    // Separate class so the lookups are built after Entries (field initializers in partial files run in no fixed order).
    private static class Lookup
    {
        public static readonly Dictionary<string, ExcelFunctionInfo> ByName =
            Entries.ToDictionary(entry => entry.Name, StringComparer.OrdinalIgnoreCase);

        public static readonly Dictionary<int, ExcelFunctionInfo> ByIndex =
            Entries.ToDictionary(entry => entry.Index);
    }
}
