using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static class DataValidationCirclePlanner
{
    public static IReadOnlyList<CellAddress> FindInvalidDataCells(Workbook workbook, Sheet sheet, int maximumCount = int.MaxValue)
    {
        if (maximumCount <= 0 || sheet.DataValidations.Count == 0 || sheet.CellCount == 0)
            return [];

        var invalidCells = new List<CellAddress>();
        foreach (var address in sheet.EnumerateValueBearingCells())
        {
            var value = sheet.GetValue(address);
            foreach (var rule in DataValidationService.GetApplicable(sheet, address))
            {
                if (DataValidationService.Validate(rule, value, sheet, address, workbook) is null)
                    continue;

                invalidCells.Add(address);
                if (invalidCells.Count == maximumCount)
                    return invalidCells;
                break;
            }
        }

        return invalidCells;
    }
}
