namespace FreeW.Core.Model;

/// <summary>DrawingML word-processing shape continuation identity (wps:linkedTxbx).</summary>
public sealed record LinkedTextBoxReference(ushort Id, ushort Sequence);

public sealed record LinkedTextBoxFrame(Shape Shape, int BlockIndex, int RunIndex);

/// <summary>
/// Resolves only unambiguous, contiguous chains in the main story. The first frame owns all
/// paragraphs; continuations never own a copy. Invalid or unsupported chains remain intact in
/// the model for serialization, but are not used to redirect editing or layout.
/// </summary>
public static class LinkedTextBoxStory
{
    public static IReadOnlyList<LinkedTextBoxFrame>? Resolve(TextDocument document, Shape frame)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(frame);
        var frames = new List<LinkedTextBoxFrame>();
        for (var b = 0; b < document.Blocks.Count; b++)
        {
            if (document.Blocks[b] is not Paragraph paragraph) continue;
            for (var r = 0; r < paragraph.Runs.Count; r++)
                if (paragraph.Runs[r].Shape is { } shape)
                    frames.Add(new(shape, b, r));
        }

        // CT_TextboxInfo defaults an omitted id to zero.
        ushort? id = frame.LinkedTextBox?.Id ?? frame.TextBoxStoryId
            ?? (frame.Kind == ShapeKind.TextBox && frame.HasText ? (ushort)0 : null);
        if (id is null || !frames.Any(f => ReferenceEquals(f.Shape, frame))) return null;
        var owners = frames.Where(f => f.Shape.Kind == ShapeKind.TextBox && f.Shape.HasText
            && (f.Shape.TextBoxStoryId ?? 0) == id && f.Shape.LinkedTextBox is null).ToArray();
        // Ordinary unnumbered text boxes also default to zero. An explicit owner
        // identifies the linked story without treating those boxes as competitors.
        var explicitOwners = owners.Where(f => f.Shape.TextBoxStoryId.HasValue).ToArray();
        if (explicitOwners.Length > 0)
            owners = explicitOwners;
        var continuations = frames.Where(f => f.Shape.LinkedTextBox?.Id == id)
            .OrderBy(f => f.Shape.LinkedTextBox!.Sequence).ToArray();
        if (owners.Length != 1 || continuations.Length == 0 || !owners[0].Shape.HasText) return null;
        var chain = new[] { owners[0] }.Concat(continuations).ToArray();
        if (!chain.Any(f => ReferenceEquals(f.Shape, frame))) return null;
        for (var i = 0; i < chain.Length; i++)
        {
            var shape = chain[i].Shape;
            if (shape.Kind != ShapeKind.TextBox
                || shape.TextDirection is not (ShapeTextDirection.Horizontal or ShapeTextDirection.Rotate90 or ShapeTextDirection.Rotate270)
                || !shape.IsFloating || shape.RotationAngle != 0 || shape.FlipH || shape.FlipV
                || !double.IsFinite(shape.WidthPt) || !double.IsFinite(shape.HeightPt)
                || shape.WidthPt <= 0 || shape.HeightPt <= 0
                || (i > 0 && (shape.LinkedTextBox?.Sequence != i || shape.HasText || shape.TextBoxStoryId is not null)))
                return null;
        }
        return chain;
    }
}
