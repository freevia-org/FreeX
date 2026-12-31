using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// A What-If Data Table as Excel stores it: one <c>&lt;f t="dataTable" ref="B4:B6" dt2D="0" dtr="0"
/// r1="B1"/&gt;</c> on the first result cell, and plain cached values in the rest of the body.
/// FreeX keeps a table as a <see cref="DataTableRegistration"/> plus substituted formulas in the
/// body; this type maps between the two so a saved table opens in Excel as a live data table and an
/// Excel data table opens in FreeX as one.
/// </summary>
internal sealed record XlsxDataTableFormula(
    string Reference,
    bool IsTwoDimensional,
    bool IsRowInput,
    string? FirstInput,
    string? SecondInput,
    bool FirstInputDeleted = false,
    bool SecondInputDeleted = false)
{
    public static IReadOnlyList<XlsxDataTableFormula> Read(XElement? worksheetRoot, XNamespace ns)
    {
        if (worksheetRoot?.Element(ns + "sheetData") is not { } sheetData)
            return [];

        List<XlsxDataTableFormula>? tables = null;
        foreach (var formula in sheetData.Descendants(ns + "f"))
        {
            if (string.Equals((string?)formula.Attribute("t"), "dataTable", StringComparison.Ordinal) &&
                FromAttributes(name => (string?)formula.Attribute(name)) is { } table)
            {
                (tables ??= []).Add(table);
            }
        }

        return tables ?? (IReadOnlyList<XlsxDataTableFormula>)[];
    }

    public static XlsxDataTableFormula? FromAttributes(Func<string, string?> attribute)
    {
        if (attribute("ref") is not { Length: > 0 } reference)
            return null;

        // del1/del2: the input cell was deleted. Excel keeps the table, with #REF! in its results,
        // and r1/r2 as they were.
        return new XlsxDataTableFormula(
            reference,
            IsTrue(attribute("dt2D")),
            IsTrue(attribute("dtr")),
            NullIfEmpty(attribute("r1")),
            NullIfEmpty(attribute("r2")),
            IsTrue(attribute("del1")),
            IsTrue(attribute("del2")));
    }

    /// <summary>The FreeX registration for this table, or null when its references do not parse.</summary>
    public DataTableRegistration? ToRegistration(SheetId sheetId)
    {
        GridRange body;
        try
        {
            body = GridRange.ParseCellOrRange(Reference, sheetId);
        }
        catch (Exception)
        {
            return null;
        }

        if (body.Start.Row < 2 || body.Start.Col < 2)
            return null;

        var table = new GridRange(new CellAddress(sheetId, body.Start.Row - 1, body.Start.Col - 1), body.End);
        // A deleted input keeps whatever address the file gives (Excel writes the one it had); one
        // that is missing or does not parse stands at the table's corner, never read.
        if (Input(FirstInput, FirstInputDeleted) is not { } first)
            return null;

        if (IsTwoDimensional)
        {
            if (Input(SecondInput, SecondInputDeleted) is not { } second)
                return null;

            return new DataTableRegistration(table, table.Start, first, second, IsRowOriented: false, FirstInputDeleted, SecondInputDeleted);
        }

        var formulaCell = IsRowInput
            ? new CellAddress(sheetId, table.Start.Row + 1, table.Start.Col)
            : new CellAddress(sheetId, table.Start.Row, table.Start.Col + 1);
        return new DataTableRegistration(table, formulaCell, first, SecondInputCell: null, IsRowInput, FirstInputDeleted);

        CellAddress? Input(string? text, bool deleted) =>
            text is not null && CellAddress.TryParse(text, sheetId, out var address) ? address
            : deleted ? table.Start
            : null;
    }

    public static XlsxDataTableFormula FromRegistration(DataTableRegistration registration)
    {
        var body = registration.BodyRange;
        var reference = body.Start == body.End
            ? body.Start.ToA1()
            : body.Start.ToA1() + ":" + body.End.ToA1();
        return registration.SecondInputCell is { } second
            ? new XlsxDataTableFormula(reference, true, true, registration.InputCell.ToA1(), second.ToA1(),
                registration.InputCellDeleted, registration.SecondInputCellDeleted)
            : new XlsxDataTableFormula(reference, false, registration.IsRowOriented, registration.InputCell.ToA1(), null,
                registration.InputCellDeleted);
    }

    public XElement ToElement(XNamespace ns)
    {
        var element = new XElement(ns + "f",
            new XAttribute("t", "dataTable"),
            new XAttribute("ref", Reference),
            new XAttribute("dt2D", IsTwoDimensional ? "1" : "0"),
            new XAttribute("dtr", IsRowInput ? "1" : "0"));
        // In Excel's order: del1, del2, r1, r2.
        if (FirstInputDeleted)
            element.Add(new XAttribute("del1", "1"));
        if (SecondInputDeleted)
            element.Add(new XAttribute("del2", "1"));
        if (FirstInput is not null)
            element.Add(new XAttribute("r1", FirstInput));
        if (SecondInput is not null)
            element.Add(new XAttribute("r2", SecondInput));
        return element;
    }

    private static bool IsTrue(string? value) => value is "1" or "true";

    private static string? NullIfEmpty(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim().Replace("$", string.Empty, StringComparison.Ordinal);
}
