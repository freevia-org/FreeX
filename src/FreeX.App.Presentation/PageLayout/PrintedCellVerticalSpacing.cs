using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

internal static class PrintedCellVerticalSpacing
{
    public static double Gap(VerticalAlignment alignment, double height, double textHeight, int lineCount, double inset) =>
        alignment is VerticalAlignment.Justify or VerticalAlignment.Distributed && lineCount > 1
            ? Math.Max(0, height - 4 * inset - textHeight) / (lineCount - 1) : 0;
}
