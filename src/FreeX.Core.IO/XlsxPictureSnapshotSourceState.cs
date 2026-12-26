using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Tracks the cached contents of source-loaded picture groups for XLSX saves.</summary>
internal static class XlsxPictureSnapshotSourceState
{
    public static void Capture(PictureModel picture)
    {
        if (!picture.IsSourceLoaded || picture.Kind != PictureKind.CellRangeSnapshot)
            return;

        picture.SourceXlsxSnapshotState = new PictureSnapshotSourceState(
            picture.Cells.Select(cell => cell with { Style = cell.Style?.Clone() }).ToArray(),
            picture.SourceRowCount, picture.SourceColumnCount, picture.IsLinkedToSourceRange,
            picture.LinkedSourceRange, picture.LinkedSourceSheetName);
    }

    public static bool IsPreserved(PictureModel picture)
    {
        if (!picture.IsSourceLoaded)
            return false;
        if (picture.Kind != PictureKind.CellRangeSnapshot)
            return true;

        var source = picture.SourceXlsxSnapshotState;
        return source is not null &&
            source.RowCount == picture.SourceRowCount && source.ColumnCount == picture.SourceColumnCount &&
            source.IsLinked == picture.IsLinkedToSourceRange && source.LinkedRange == picture.LinkedSourceRange &&
            source.LinkedSheetName == picture.LinkedSourceSheetName && source.Cells.SequenceEqual(picture.Cells);
    }
}
