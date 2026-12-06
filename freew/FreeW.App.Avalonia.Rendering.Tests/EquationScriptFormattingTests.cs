using Avalonia.Headless;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class EquationScriptFormattingTests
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
    [InlineData("body", "literal", "direct")]
    [InlineData("body", "literal", "inherited")]
    [InlineData("cell", "literal", "direct")]
    [InlineData("cell", "literal", "inherited")]
    public Task NativeEquationStyleAndLiteralScriptPolicyRemainIndependent(
        string surface, string kind, string declaration) => Session.Dispatch(() =>
    {
        var observed = EquationScriptFormattingFixture.Observe(surface, kind, declaration, "native");
        EquationScriptFormattingFixture.AssertNativePolicy(observed);
        if (kind == "literal") EquationScriptFormattingFixture.AssertPdfTransport(observed);
    }, CancellationToken.None);
}
