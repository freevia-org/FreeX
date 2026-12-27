using Free.Shared.Pdf;

namespace FreeW.App.Avalonia.Tests;

internal static class PdfTestOps
{
    internal static IEnumerable<PdfDrawOp> FlattenClips(this IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfClipGroup clip)
            {
                foreach (var child in clip.Ops.FlattenClips())
                    yield return child;
            }
            else
                yield return operation;
        }
    }
}
