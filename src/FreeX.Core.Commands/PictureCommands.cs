using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class InsertPictureCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly PictureModel _picture;
    private bool _added;

    public string Label => "Insert Picture";
    public Guid PictureId => _picture.Id;

    public InsertPictureCommand(
        SheetId sheetId,
        CellAddress anchor,
        IReadOnlyCollection<byte> imageBytes,
        string contentType,
        double width = 240,
        double height = 140,
        string? name = null,
        string? title = null,
        string? altText = null,
        DrawingObjectHyperlink? hyperlink = null,
        PictureEmbeddedFile? embeddedFile = null,
        string? linkedImageTarget = null,
        byte[]? svgImageBytes = null)
    {
        _sheetId = sheetId;
        _picture = new PictureModel
        {
            Anchor = anchor,
            Kind = PictureKind.Image,
            ImageBytes = linkedImageTarget is null ? imageBytes.ToArray() : null,
            LinkedImageTarget = linkedImageTarget,
            LinkedPreview = linkedImageTarget is null ? null : new LinkedPicturePreview(imageBytes.ToArray(), contentType),
            ContentType = contentType,
            Width = width,
            Height = height,
            Name = name,
            Title = title,
            AltText = altText,
            Hyperlink = hyperlink,
            EmbeddedFile = embeddedFile,
            SvgImageBytes = svgImageBytes?.ToArray()
        };
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (_picture.Anchor.Sheet != _sheetId)
            return PictureCommandGuards.PictureAnchorOnTargetSheet();
        if (_picture.DisplayImageBytes is not { Length: > 0 })
            return new CommandOutcome(false, "Picture data cannot be empty.");
        if (PictureCommandGuards.RejectInvalidSize(_picture.Width, _picture.Height) is { } invalidSize)
            return invalidSize;

        var sheet = ctx.GetSheet(_sheetId);
        if (PictureCommandGuards.RejectIfEditObjectsBlocked(sheet) is { } protectedOutcome)
            return protectedOutcome;

        sheet.Pictures.Add(_picture);
        _added = true;
        return new CommandOutcome(true, AffectedCells: [_picture.Anchor]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_added) return;
        ctx.GetSheet(_sheetId).Pictures.Remove(_picture);
        _added = false;
    }
}

public static class ClipboardPictureService
{
    public static InsertPictureCommand CreateInsertCommand(
        SheetId sheetId,
        CellAddress anchor,
        IReadOnlyCollection<byte> pngBytes,
        int pixelWidth,
        int pixelHeight)
    {
        return new InsertPictureCommand(
            sheetId,
            anchor,
            pngBytes,
            "image/png",
            Math.Max(24, pixelWidth),
            Math.Max(18, pixelHeight));
    }
}
