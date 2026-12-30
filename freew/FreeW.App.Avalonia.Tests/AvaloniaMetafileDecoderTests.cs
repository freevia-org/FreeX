using FreeW.App.Avalonia;
using FreeW.App.Presentation.DocumentFragments;

namespace FreeW.App.Avalonia.Tests;

public sealed class AvaloniaMetafileDecoderTests
{
    [Theory]
    [InlineData("invalid.wmf")]
    [InlineData("invalid.emf")]
    public async Task InvalidHeaderUsesSharedFailureAndCancellationPolicy(string name)
    {
        var decoder = new AvaloniaPictureDecoderPort();
        var selection = new FreeWPictureImportSelection(name, new object());
        var bytes = new byte[8];

        var facts = await decoder.DecodeAsync(selection, bytes, CancellationToken.None);
        Assert.Equal(FreeWPictureDecoderFacts.Unavailable, facts);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await decoder.DecodeAsync(selection, bytes, cancellation.Token));
    }
}
