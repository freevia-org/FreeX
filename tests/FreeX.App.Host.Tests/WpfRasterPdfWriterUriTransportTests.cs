using System.IO;
using SharedPdfLinkOverlay = global::Free.Shared.Pdf.PdfLinkOverlay;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Wpf;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace FreeX.App.Host.Tests;

public sealed class WpfRasterPdfWriterUriTransportTests
{
    [Theory]
    [InlineData("https://example.invalid/Δ?q=🎼", "https://example.invalid/%CE%94?q=%F0%9F%8E%BC")]
    [InlineData("https://bücher.invalid/straße", "https://xn--bcher-kva.invalid/stra%C3%9Fe")]
    [InlineData("HTTPS://EXAMPLE.invalid:9443/a/../b%2fC#", "HTTPS://EXAMPLE.invalid:9443/a/../b%2fC#")]
    [InlineData("../Δ one?q=%25", "../%CE%94%20one?q=%25")]
    public void UriActionUsesTheSharedAsciiWireTargetWithoutChangingAuthoredTooltip(string source, string wire)
    {
        StaTestRunner.Run(() =>
        {
            var overlay = new SharedPdfLinkOverlay(10, 10, 20, 10, source, "Open");
            using var input = new MemoryStream(WpfRasterPdfWriter.WriteToBytes(Document(overlay)));
            using var pdf = PdfReader.Open(input, PdfDocumentOpenMode.Import);
            var annotation = Link(pdf);
            annotation.Elements.GetDictionary("/A")!.Elements.GetString("/URI").Should().Be(wire);
            annotation.Elements.GetString("/Contents").Should().Be("Open");
            overlay.Uri.Should().Be(source);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Δ\r\n🎼")]
    public void AuthoredUnicodeTooltipAndNullFallbackRemainTextStrings(string? tooltip)
    {
        StaTestRunner.Run(() =>
        {
            const string authored = "https://example.invalid/Δ";
            using var input = new MemoryStream(WpfRasterPdfWriter.WriteToBytes(Document(
                new SharedPdfLinkOverlay(10, 10, 20, 10, authored, tooltip))));
            using var pdf = PdfReader.Open(input, PdfDocumentOpenMode.Import);
            Link(pdf).Elements.GetString("/Contents").Should().Be(tooltip ?? authored);
        });
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("high-surrogate")]
    [InlineData("low-surrogate")]
    public void LastPageInvalidTargetDoesNotOverwriteExistingStream(string invalidKind)
    {
        StaTestRunner.Run(() =>
        {
            using var stream = new MemoryStream(); byte[] original = [1, 2, 3]; stream.Write(original);
            Action export = () => WpfRasterPdfWriter.Write(InvalidDocument(invalidKind), stream);
            export.Should().Throw<ArgumentException>(); stream.ToArray().Should().Equal(original);
        });
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("high-surrogate")]
    [InlineData("low-surrogate")]
    public void SaveValidatesBeforeOpeningAnExistingFile(string invalidKind)
    {
        StaTestRunner.Run(() =>
        {
            using var directory = new TestTemporaryDirectory();
            var path = Path.Combine(directory.Path, "existing.pdf"); byte[] original = [1, 2, 3]; File.WriteAllBytes(path, original);
            Action export = () => WpfRasterPdfWriter.Save(InvalidDocument(invalidKind), path);
            export.Should().Throw<ArgumentException>(); File.ReadAllBytes(path).Should().Equal(original);
        });
    }

    [Fact]
    public void SaveDoesNotCreateDirectoriesForAnInvalidTarget()
    {
        using var directory = new TestTemporaryDirectory();
        var parent = Path.Combine(directory.Path, "not-created");
        Action export = () => WpfRasterPdfWriter.Save(InvalidDocument("nul"), Path.Combine(parent, "invalid.pdf"));
        export.Should().Throw<ArgumentException>(); Directory.Exists(parent).Should().BeFalse();
    }

    private static PdfDictionary Link(PdfDocument pdf)
    {
        var annotations = pdf.Pages[0].Elements.GetArray("/Annots")!;
        annotations.Elements.Count.Should().Be(1);
        var item = annotations.Elements[0];
        if (item is PdfReference reference) item = reference.Value;
        return item.Should().BeAssignableTo<PdfDictionary>().Which;
    }

    private static PdfRasterDocument Document(SharedPdfLinkOverlay overlay) =>
        new([new PdfRasterPage(100, 80, [], LinkOverlays: [overlay])]);

    private static PdfRasterDocument InvalidDocument(string kind)
    {
        var suffix = kind == "nul" ? "\0tail" : new string(kind == "high-surrogate" ? (char)0xd800 : (char)0xdc00, 1);
        suffix[0].Should().Be(kind == "nul" ? '\0' : kind == "high-surrogate" ? (char)0xd800 : (char)0xdc00);
        return new([new PdfRasterPage(100, 80, []), new PdfRasterPage(100, 80, [], LinkOverlays:
            [new SharedPdfLinkOverlay(10, 10, 20, 10, "https://example.invalid/" + suffix, "Invalid")])]);
    }
}
