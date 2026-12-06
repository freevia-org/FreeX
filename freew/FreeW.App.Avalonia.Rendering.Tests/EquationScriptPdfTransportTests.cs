using Avalonia.Headless;

namespace FreeW.App.Avalonia.Rendering.Tests;

// These assertions stay required independently of the native equation projection repair.
public sealed class EquationScriptPdfTransportTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", "text", "direct")]
    [InlineData("body", "text", "inherited")]
    [InlineData("body", "text", "off")]
    [InlineData("cell", "text", "direct")]
    [InlineData("cell", "text", "inherited")]
    [InlineData("cell", "text", "off")]
    [InlineData("body", "fraction", "direct")]
    [InlineData("body", "fraction", "inherited")]
    [InlineData("body", "fraction", "off")]
    [InlineData("cell", "fraction", "direct")]
    [InlineData("cell", "fraction", "inherited")]
    [InlineData("cell", "fraction", "off")]
    public Task PublicSavedPdfPreservesTheDeclaredEquationFontTextScaleAndOutlines(
        string surface, string kind, string declaration) => Session.Dispatch(() =>
    {
        var observed = EquationScriptFormattingFixture.Observe(surface, kind, declaration, "pdf");
        EquationScriptFormattingFixture.AssertPdfTransport(observed);
    }, CancellationToken.None);
}
