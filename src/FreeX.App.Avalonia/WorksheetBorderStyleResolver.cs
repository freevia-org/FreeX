using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>Resolves worksheet border styles, including conditional borders, for one grid render.</summary>
internal sealed class WorksheetBorderStyleResolver
{
    private readonly Sheet _sheet;
    private readonly Workbook _workbook;
    private readonly ConditionalFormatRenderEvaluator? _formats;
    private readonly Dictionary<(uint Row, uint Col), CellStyle?> _cache = new();

    public WorksheetBorderStyleResolver(Sheet sheet, Workbook workbook)
    {
        _sheet = sheet;
        _workbook = workbook;
        if (sheet.ConditionalFormats.Any(rule => rule.FormatIfTrue is { } style &&
            (style.BorderTop.Style != BorderStyle.None || style.BorderRight.Style != BorderStyle.None ||
             style.BorderBottom.Style != BorderStyle.None || style.BorderLeft.Style != BorderStyle.None ||
             style.BorderDiagonalDown.Style != BorderStyle.None || style.BorderDiagonalUp.Style != BorderStyle.None)))
            _formats = new ConditionalFormatRenderEvaluator(sheet, workbook);
    }

    public bool Matches(Sheet sheet, Workbook workbook) =>
        ReferenceEquals(_sheet, sheet) && ReferenceEquals(_workbook, workbook);

    public CellStyle? Resolve(uint row, uint col)
    {
        if (_formats is not null && _cache.TryGetValue((row, col), out var cached))
            return cached;

        var styleId = _sheet.GetEffectiveStyleId(row, col);
        var style = styleId != StyleId.Default || _sheet.GetCell(row, col) is not null || _sheet.GetStyleOnly(row, col).HasValue
            ? _workbook.GetStyle(styleId) : null;
        if (_formats is null)
            return style;
        if (_formats is { HasRules: true } &&
            _formats.Evaluate(new CellAddress(_sheet.Id, row, col), _sheet.GetValue(row, col)).Style is { } cf)
        {
            if (cf.BorderTop.Style != BorderStyle.None || cf.BorderRight.Style != BorderStyle.None ||
                cf.BorderBottom.Style != BorderStyle.None || cf.BorderLeft.Style != BorderStyle.None ||
                cf.BorderDiagonalDown.Style != BorderStyle.None || cf.BorderDiagonalUp.Style != BorderStyle.None)
            {
                style = (style ?? CellStyle.Default).Clone();
                if (cf.BorderTop.Style != BorderStyle.None) style.BorderTop = cf.BorderTop;
                if (cf.BorderRight.Style != BorderStyle.None) style.BorderRight = cf.BorderRight;
                if (cf.BorderBottom.Style != BorderStyle.None) style.BorderBottom = cf.BorderBottom;
                if (cf.BorderLeft.Style != BorderStyle.None) style.BorderLeft = cf.BorderLeft;
                if (cf.BorderDiagonalDown.Style != BorderStyle.None) style.BorderDiagonalDown = cf.BorderDiagonalDown;
                if (cf.BorderDiagonalUp.Style != BorderStyle.None) style.BorderDiagonalUp = cf.BorderDiagonalUp;
            }
        }

        _cache[(row, col)] = style;
        return style;
    }
}
