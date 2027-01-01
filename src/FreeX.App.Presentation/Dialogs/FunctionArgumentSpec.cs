namespace FreeX.App.Presentation.Dialogs;

/// <summary>
/// One argument of a worksheet function: its display name, a short description, and whether it is
/// optional. Backs a single argument row in the Function Arguments editor.
/// </summary>
public sealed record FunctionArgumentSpec(string Name, string Description, bool Optional = false);

/// <summary>
/// Portable per-function argument metadata for the Insert Function / Function Arguments editor: the
/// ordered argument list a function takes plus a live formula-preview builder.
/// </summary>
/// <remarks>
/// The function <em>list</em> and per-function category/description (BuildCatalog / FilterCatalog /
/// CreateFormula) are already provided by the existing portable catalog planner in the app-services
/// layer; that planner lives outside this layer's dependency set and is intentionally not duplicated.
/// This catalog adds only the per-argument specs that planner lacks (the ordered argument names,
/// optional flags, and descriptions) and a preview builder that lays a live <c>=FUNC(a, b)</c> string
/// over typed argument values.
/// </remarks>
public static class FunctionArgumentCatalog
{
    private static readonly FunctionArgumentSpec[] DefaultArguments =
    [
        new("Number1", "A number, cell reference, or range.")
    ];

    /// <summary>
    /// The ordered argument specs for a function. Falls back to a single generic argument for any
    /// function not in the catalog, matching the desktop dialog.
    /// </summary>
    public static IReadOnlyList<FunctionArgumentSpec> GetArgumentSpecs(string functionName)
    {
        ArgumentNullException.ThrowIfNull(functionName);
        var normalized = Normalize(functionName);
        return KnownArguments.TryGetValue(normalized, out var arguments)
            ? arguments
            : DefaultArguments;
    }

    /// <summary>True when the catalog has explicit argument specs for the function.</summary>
    public static bool HasArgumentSpecs(string functionName)
    {
        ArgumentNullException.ThrowIfNull(functionName);
        return KnownArguments.ContainsKey(Normalize(functionName));
    }

    /// <summary>The number of required (non-optional) leading arguments.</summary>
    public static int RequiredArgumentCount(string functionName) =>
        GetArgumentSpecs(functionName).Count(argument => !argument.Optional);

    /// <summary>Returns the next repeatable argument group after the displayed rows.</summary>
    public static IReadOnlyList<FunctionArgumentSpec> GetNextArgumentGroup(string functionName, int displayedCount)
    {
        ArgumentNullException.ThrowIfNull(functionName);
        if (displayedCount < 1 || displayedCount >= 255)
            return [];

        var name = Normalize(functionName);
        if (name is "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" or "COUNTIFS")
        {
            var prefix = name == "COUNTIFS" ? 0 : 1;
            if (displayedCount < prefix + 2 || (displayedCount - prefix) % 2 != 0 || displayedCount + 2 > 255)
                return [];
            var number = (displayedCount - prefix) / 2 + 1;
            return
            [
                new($"Criteria_range{number}", "An additional range to test.", Optional: true),
                new($"Criteria{number}", "The condition for the additional range.", Optional: true)
            ];
        }

        if (name == "IFS")
        {
            if (displayedCount % 2 != 0 || displayedCount + 2 > 254)
                return [];
            var number = displayedCount / 2 + 1;
            return
            [
                new($"Logical_test{number}", "An additional condition to evaluate.", Optional: true),
                new($"Value_if_true{number}", "The value returned when the additional condition is TRUE.", Optional: true)
            ];
        }

        var (prefixCount, stem, description) = name switch
        {
            "SUM" or "AVERAGE" or "MIN" or "MAX" => (0, "Number", "An additional number, reference, or range."),
            "COUNT" or "COUNTA" => (0, "Value", "An additional value, reference, or range."),
            "AND" or "OR" => (0, "Logical", "An additional condition to test."),
            "CONCAT" => (0, "Text", "An additional text item, reference, or range."),
            "SUMPRODUCT" => (0, "Array", "An additional array or range to multiply."),
            "SUBTOTAL" => (1, "Ref", "An additional range to subtotal."),
            _ => (-1, "", "")
        };
        if (prefixCount < 0 || displayedCount <= prefixCount)
            return [];
        return [new($"{stem}{displayedCount - prefixCount + 1}", description, Optional: true)];
    }

    /// <summary>
    /// Builds the function call text, e.g. <c>SUM(A1, A2)</c>, without a leading equals sign.
    /// Trailing blank arguments are trimmed so an untouched optional box does not leave a dangling
    /// comma; interior blanks are preserved as empty slots.
    /// </summary>
    public static string BuildFormula(string functionName, IEnumerable<string?> arguments)
    {
        ArgumentNullException.ThrowIfNull(functionName);
        ArgumentNullException.ThrowIfNull(arguments);

        var normalized = Normalize(functionName);
        var cleaned = CleanArguments(arguments);

        return $"{normalized}({string.Join(", ", cleaned)})";
    }

    /// <summary>
    /// Builds the live formula preview, e.g. <c>=SUM(A1, A2)</c>. Always prefixed with <c>=</c> for
    /// the formula-result line.
    /// </summary>
    public static string BuildPreview(string functionName, IEnumerable<string?> arguments) =>
        $"={BuildFormula(functionName, arguments)}";

    private static string Normalize(string functionName) =>
        functionName.Trim().ToUpperInvariant();

    private static List<string> CleanArguments(IEnumerable<string?> arguments)
    {
        var cleaned = arguments.Select(argument => argument?.Trim() ?? "").ToList();
        while (cleaned.Count > 0 && cleaned[^1].Length == 0)
            cleaned.RemoveAt(cleaned.Count - 1);
        return cleaned;
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<FunctionArgumentSpec>> KnownArguments =
        new Dictionary<string, IReadOnlyList<FunctionArgumentSpec>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SUM"] =
            [
                new("Number1", "The first number, cell reference, or range."),
                new("Number2", "Additional numbers, cell references, or ranges.", Optional: true)
            ],
            ["AVERAGE"] =
            [
                new("Number1", "The first number, cell reference, or range."),
                new("Number2", "Additional numbers, cell references, or ranges.", Optional: true)
            ],
            ["COUNT"] =
            [
                new("Value1", "The first value, cell reference, or range."),
                new("Value2", "Additional values, cell references, or ranges.", Optional: true)
            ],
            ["COUNTA"] =
            [
                new("Value1", "The first value, cell reference, or range."),
                new("Value2", "Additional values, cell references, or ranges.", Optional: true)
            ],
            ["MIN"] =
            [
                new("Number1", "The first number, cell reference, or range."),
                new("Number2", "Additional numbers, cell references, or ranges.", Optional: true)
            ],
            ["MAX"] =
            [
                new("Number1", "The first number, cell reference, or range."),
                new("Number2", "Additional numbers, cell references, or ranges.", Optional: true)
            ],
            ["IF"] =
            [
                new("Logical_test", "Any value or expression that can be evaluated as TRUE or FALSE."),
                new("Value_if_true", "The value returned when the logical test is TRUE."),
                new("Value_if_false", "The value returned when the logical test is FALSE.", Optional: true)
            ],
            ["IFS"] =
            [
                new("Logical_test1", "The first condition to evaluate."),
                new("Value_if_true1", "The value returned when the first condition is TRUE."),
                new("Logical_test2", "An additional condition to evaluate.", Optional: true),
                new("Value_if_true2", "The value returned when the additional condition is TRUE.", Optional: true)
            ],
            ["AND"] =
            [
                new("Logical1", "The first condition to test."),
                new("Logical2", "Additional conditions to test.", Optional: true)
            ],
            ["OR"] =
            [
                new("Logical1", "The first condition to test."),
                new("Logical2", "Additional conditions to test.", Optional: true)
            ],
            ["NOT"] = [new("Logical", "A value or expression that can be evaluated as TRUE or FALSE.")],
            ["IFERROR"] =
            [
                new("Value", "The expression to check for an error."),
                new("Value_if_error", "The value returned if the expression evaluates to an error.")
            ],
            ["IFNA"] =
            [
                new("Value", "The expression to check for the #N/A error."),
                new("Value_if_na", "The value returned if the expression evaluates to #N/A.")
            ],
            ["XLOOKUP"] =
            [
                new("Lookup_value", "The value to search for."),
                new("Lookup_array", "The array or range to search."),
                new("Return_array", "The array or range to return from."),
                new("If_not_found", "The value returned when no match is found.", Optional: true),
                new("Match_mode", "The match behavior: exact, next smaller, next larger, or wildcard.", Optional: true),
                new("Search_mode", "The search direction and binary-search option.", Optional: true)
            ],
            ["VLOOKUP"] =
            [
                new("Lookup_value", "The value to search for in the first column."),
                new("Table_array", "The range containing lookup and return columns."),
                new("Col_index_num", "The column number in the table to return."),
                new("Range_lookup", "TRUE for approximate match or FALSE for exact match.", Optional: true)
            ],
            ["HLOOKUP"] =
            [
                new("Lookup_value", "The value to search for in the first row."),
                new("Table_array", "The range containing lookup and return rows."),
                new("Row_index_num", "The row number in the table to return."),
                new("Range_lookup", "TRUE for approximate match or FALSE for exact match.", Optional: true)
            ],
            ["INDEX"] =
            [
                new("Array", "The range or array from which to return a value."),
                new("Row_num", "The row position in the array."),
                new("Column_num", "The column position in the array.", Optional: true)
            ],
            ["MATCH"] =
            [
                new("Lookup_value", "The value to match."),
                new("Lookup_array", "The one-row or one-column range to search."),
                new("Match_type", "1, 0, or -1 to choose approximate or exact matching.", Optional: true)
            ],
            ["XMATCH"] =
            [
                new("Lookup_value", "The value to match."),
                new("Lookup_array", "The array or range to search."),
                new("Match_mode", "The match behavior: exact, next smaller, next larger, or wildcard.", Optional: true),
                new("Search_mode", "The search direction and binary-search option.", Optional: true)
            ],
            ["LEFT"] =
            [
                new("Text", "The text containing the characters to extract."),
                new("Num_chars", "The number of characters to extract.", Optional: true)
            ],
            ["RIGHT"] =
            [
                new("Text", "The text containing the characters to extract."),
                new("Num_chars", "The number of characters to extract.", Optional: true)
            ],
            ["MID"] =
            [
                new("Text", "The text containing the characters to extract."),
                new("Start_num", "The position of the first character to extract."),
                new("Num_chars", "The number of characters to extract.")
            ],
            ["LEN"] = [new("Text", "The text whose length is returned.")],
            ["TRIM"] = [new("Text", "The text from which extra spaces are removed.")],
            ["TEXT"] =
            [
                new("Value", "The value to format."),
                new("Format_text", "The number format code to apply.")
            ],
            ["CONCAT"] =
            [
                new("Text1", "The first text item, cell reference, or range."),
                new("Text2", "Additional text items, references, or ranges.", Optional: true)
            ],
            ["SUBSTITUTE"] =
            [
                new("Text", "The text in which to substitute characters."),
                new("Old_text", "The text to replace."),
                new("New_text", "The replacement text."),
                new("Instance_num", "The occurrence to replace. Omit to replace all occurrences.", Optional: true)
            ],
            ["FIND"] =
            [
                new("Find_text", "The text to find."),
                new("Within_text", "The text to search within."),
                new("Start_num", "The character position at which to start.", Optional: true)
            ],
            ["SEARCH"] =
            [
                new("Find_text", "The text to find; wildcards are allowed."),
                new("Within_text", "The text to search within."),
                new("Start_num", "The character position at which to start.", Optional: true)
            ],
            ["TODAY"] = [],
            ["NOW"] = [],
            ["DATE"] =
            [
                new("Year", "The year component of the date."),
                new("Month", "The month component of the date."),
                new("Day", "The day component of the date.")
            ],
            ["YEAR"] = [new("Serial_number", "The date whose year is returned.")],
            ["MONTH"] = [new("Serial_number", "The date whose month is returned.")],
            ["DAY"] = [new("Serial_number", "The date whose day is returned.")],
            ["ROUND"] =
            [
                new("Number", "The number to round."),
                new("Num_digits", "The number of digits to round to.")
            ],
            ["ABS"] = [new("Number", "The number whose absolute value is returned.")],
            ["SQRT"] = [new("Number", "The number whose square root is returned.")],
            ["POWER"] =
            [
                new("Number", "The base number."),
                new("Power", "The exponent to raise the base number to.")
            ],
            ["ROUNDUP"] =
            [
                new("Number", "The number to round away from zero."),
                new("Num_digits", "The number of digits to round to.")
            ],
            ["ROUNDDOWN"] =
            [
                new("Number", "The number to round toward zero."),
                new("Num_digits", "The number of digits to round to.")
            ],
            ["SUMPRODUCT"] =
            [
                new("Array1", "The first array or range to multiply."),
                new("Array2", "An additional array or range to multiply.", Optional: true)
            ],
            ["SUBTOTAL"] =
            [
                new("Function_num", "The number specifying the subtotal function."),
                new("Ref1", "The first range to subtotal."),
                new("Ref2", "An additional range to subtotal.", Optional: true)
            ],
            ["AGGREGATE"] =
            [
                new("Function_num", "The number specifying the aggregate function."),
                new("Options", "The number specifying which values to ignore."),
                new("Ref1", "The first range or array to aggregate."),
                new("Ref2", "An additional range or the rank for a ranking function.", Optional: true)
            ],
            ["SUMIF"] =
            [
                new("Range", "The range to evaluate."),
                new("Criteria", "The condition that determines which cells are added."),
                new("Sum_range", "The cells to add. Omit to add cells in Range.", Optional: true)
            ],
            ["COUNTIF"] =
            [
                new("Range", "The range to evaluate."),
                new("Criteria", "The condition that determines which cells are counted.")
            ],
            ["AVERAGEIF"] =
            [
                new("Range", "The range to evaluate."),
                new("Criteria", "The condition that determines which cells are averaged."),
                new("Average_range", "The cells to average. Omit to average cells in Range.", Optional: true)
            ],
            ["SUMIFS"] =
            [
                new("Sum_range", "The cells to add."),
                new("Criteria_range1", "The first range to test."),
                new("Criteria1", "The condition for the first range."),
                new("Criteria_range2", "An additional range to test.", Optional: true),
                new("Criteria2", "The condition for the additional range.", Optional: true)
            ],
            ["AVERAGEIFS"] =
            [
                new("Average_range", "The cells to average."),
                new("Criteria_range1", "The first range to test."),
                new("Criteria1", "The condition for the first range."),
                new("Criteria_range2", "An additional range to test.", Optional: true),
                new("Criteria2", "The condition for the additional range.", Optional: true)
            ],
            ["COUNTIFS"] =
            [
                new("Criteria_range1", "The first range to test."),
                new("Criteria1", "The condition for the first range."),
                new("Criteria_range2", "An additional range to test.", Optional: true),
                new("Criteria2", "The condition for the additional range.", Optional: true)
            ],
            ["MAXIFS"] =
            [
                new("Max_range", "The cells from which to return the maximum."),
                new("Criteria_range1", "The first range to test."),
                new("Criteria1", "The condition for the first range."),
                new("Criteria_range2", "An additional range to test.", Optional: true),
                new("Criteria2", "The condition for the additional range.", Optional: true)
            ],
            ["MINIFS"] =
            [
                new("Min_range", "The cells from which to return the minimum."),
                new("Criteria_range1", "The first range to test."),
                new("Criteria1", "The condition for the first range."),
                new("Criteria_range2", "An additional range to test.", Optional: true),
                new("Criteria2", "The condition for the additional range.", Optional: true)
            ],
            ["SEQUENCE"] =
            [
                new("Rows", "The number of rows to return."),
                new("Columns", "The number of columns to return.", Optional: true),
                new("Start", "The first number in the sequence.", Optional: true),
                new("Step", "The increment between numbers.", Optional: true)
            ],
            ["SORT"] =
            [
                new("Array", "The range or array to sort."),
                new("Sort_index", "The row or column to sort by.", Optional: true),
                new("Sort_order", "1 for ascending or -1 for descending.", Optional: true),
                new("By_col", "TRUE to sort columns, FALSE to sort rows.", Optional: true)
            ],
            ["UNIQUE"] =
            [
                new("Array", "The range or array to inspect."),
                new("By_col", "TRUE to compare columns, FALSE to compare rows.", Optional: true),
                new("Exactly_once", "TRUE to return only values that occur once.", Optional: true)
            ],
            ["TEXTSPLIT"] =
            [
                new("Text", "The text to split."),
                new("Col_delimiter", "The delimiter separating columns."),
                new("Row_delimiter", "The delimiter separating rows.", Optional: true),
                new("Ignore_empty", "TRUE to ignore consecutive delimiters.", Optional: true),
                new("Match_mode", "0 for case-sensitive or 1 for case-insensitive matching.", Optional: true),
                new("Pad_with", "The value used to pad missing cells.", Optional: true)
            ],
            ["TEXTBEFORE"] =
            [
                new("Text", "The text to search."),
                new("Delimiter", "The text marking the end of the result."),
                new("Instance_num", "Which occurrence of the delimiter to use.", Optional: true),
                new("Match_mode", "0 for case-sensitive or 1 for case-insensitive matching.", Optional: true),
                new("Match_end", "1 to treat the end of text as a delimiter.", Optional: true),
                new("If_not_found", "The value returned when the delimiter is absent.", Optional: true)
            ],
            ["TEXTAFTER"] =
            [
                new("Text", "The text to search."),
                new("Delimiter", "The text marking the start of the result."),
                new("Instance_num", "Which occurrence of the delimiter to use.", Optional: true),
                new("Match_mode", "0 for case-sensitive or 1 for case-insensitive matching.", Optional: true),
                new("Match_end", "1 to treat the end of text as a delimiter.", Optional: true),
                new("If_not_found", "The value returned when the delimiter is absent.", Optional: true)
            ],
            ["TOCOL"] =
            [
                new("Array", "The array to return as a column."),
                new("Ignore", "0 to keep all, 1 to ignore blanks, 2 to ignore errors, 3 to ignore both.", Optional: true),
                new("Scan_by_column", "TRUE to scan by column instead of by row.", Optional: true)
            ],
            ["TOROW"] =
            [
                new("Array", "The array to return as a row."),
                new("Ignore", "0 to keep all, 1 to ignore blanks, 2 to ignore errors, 3 to ignore both.", Optional: true),
                new("Scan_by_column", "TRUE to scan by column instead of by row.", Optional: true)
            ],
            ["WRAPROWS"] =
            [
                new("Vector", "The row or column to wrap."),
                new("Wrap_count", "The maximum number of values in each row."),
                new("Pad_with", "The value used to pad the final row.", Optional: true)
            ],
            ["WRAPCOLS"] =
            [
                new("Vector", "The row or column to wrap."),
                new("Wrap_count", "The maximum number of values in each column."),
                new("Pad_with", "The value used to pad the final column.", Optional: true)
            ],
            ["FILTER"] =
            [
                new("Array", "The range or array to filter."),
                new("Include", "A Boolean array whose TRUE values are returned."),
                new("If_empty", "The value returned when no rows or columns match.", Optional: true)
            ],
            ["SORTBY"] =
            [
                new("Array", "The range or array to sort."),
                new("By_array1", "The range or array to sort by."),
                new("Sort_order1", "1 for ascending or -1 for descending.", Optional: true),
                new("By_array2", "An additional range or array to sort by.", Optional: true)
            ],
            ["TAKE"] =
            [
                new("Array", "The array from which to take rows or columns."),
                new("Rows", "The number of rows to take."),
                new("Columns", "The number of columns to take.", Optional: true)
            ],
            ["DROP"] =
            [
                new("Array", "The array from which to drop rows or columns."),
                new("Rows", "The number of rows to drop."),
                new("Columns", "The number of columns to drop.", Optional: true)
            ],
            ["EXPAND"] =
            [
                new("Array", "The array to expand."),
                new("Rows", "The target row count."),
                new("Columns", "The target column count.", Optional: true),
                new("Pad_with", "The value used to fill new cells.", Optional: true)
            ],
            ["DSUM"] =
            [
                new("Database", "The database range including headers."),
                new("Field", "The field name or index to aggregate."),
                new("Criteria", "The criteria range including headers.")
            ],
            ["DGET"] =
            [
                new("Database", "The database range including headers."),
                new("Field", "The field name or index to return."),
                new("Criteria", "The criteria range including headers.")
            ],
            ["CONVERT"] =
            [
                new("Number", "The value to convert."),
                new("From_unit", "The unit to convert from."),
                new("To_unit", "The unit to convert to.")
            ],
            ["BITAND"] =
            [
                new("Number1", "The first nonnegative integer."),
                new("Number2", "The second nonnegative integer.")
            ],
            ["MAP"] =
            [
                new("Array1", "The first array to map."),
                new("Lambda", "The LAMBDA to apply to each value."),
                new("Array2", "An additional array to map with the same shape.", Optional: true)
            ],
            ["REDUCE"] =
            [
                new("Initial_value", "The starting accumulator value."),
                new("Array", "The array to reduce."),
                new("Lambda", "The LAMBDA that receives accumulator and value.")
            ],
            ["MAKEARRAY"] =
            [
                new("Rows", "The number of rows in the generated array."),
                new("Columns", "The number of columns in the generated array."),
                new("Lambda", "The LAMBDA that receives row and column indexes.")
            ],
            ["LAMBDA"] =
            [
                new("Parameter_or_calculation", "A parameter name or the calculation returned by the LAMBDA."),
                new("Calculation", "The calculation returned by the LAMBDA.", Optional: true)
            ],
            ["GETPIVOTDATA"] =
            [
                new("Data_field", "The PivotTable data-field caption to return."),
                new("Pivot_table", "A reference to a cell inside the PivotTable."),
                new("Field1", "A field name used to filter the returned value.", Optional: true),
                new("Item1", "The item name paired with Field1.", Optional: true)
            ]
        };
}
