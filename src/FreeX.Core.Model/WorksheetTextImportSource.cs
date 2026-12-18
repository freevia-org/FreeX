namespace FreeX.Core.Model;

/// <summary>File and parsing settings used to refresh an explicitly imported text range.</summary>
public sealed record WorksheetTextImportSource(
    uint Row, uint Col, string FilePath, string Delimiter, string Encoding,
    char? CustomDelimiter, bool TreatConsecutiveDelimitersAsOne, char? TextQualifier,
    string? DecimalSeparator, string? ThousandsSeparator, uint RowCount, uint ColCount)
{
    public bool IsValid => Row is > 0 and <= CellAddress.MaxRow
        && Col is > 0 and <= CellAddress.MaxCol
        && RowCount <= CellAddress.MaxRow - Row + 1
        && ColCount <= CellAddress.MaxCol - Col + 1
        && !string.IsNullOrWhiteSpace(FilePath) && FilePath.Length <= 32768
        && !string.IsNullOrWhiteSpace(Delimiter) && !string.IsNullOrWhiteSpace(Encoding);
}
