using Avalonia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Read-only display coordinates. Atomic fields/reference labels intentionally have no
    // fabricated raw-cache interior; their canonical Run identity remains available.
    internal sealed record ReadAloudMappedRange(Paragraph Paragraph, Run SourceRun, int SourceRunIndex,
        int DisplayStart, int DisplayLength, int? ModelRunStart, int? ModelRunLength,
        int RootBlock, int Row, int Column, int ParagraphIndex, object Occurrence);

    // The following observable read-only surfaces establish the pending normal-shipping REDs.
    // Source mapping/painting will be implemented only after the authorized verification boundary.
    internal IReadOnlyList<ReadAloudMappedRange> MapReadAloudRange(
        ReadAloudUiCapture capture, int segmentIndex, SpeechProgressRange range) => [];
    internal IReadOnlyList<Rect> ReadAloudHighlightRectangles => [];
}
