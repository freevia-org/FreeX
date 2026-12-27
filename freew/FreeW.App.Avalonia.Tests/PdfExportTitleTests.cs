using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PdfExportTitleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData("Report", "Report")]
    [InlineData(null, "Core title")]
    [InlineData("  ", "Core title")]
    public Task Save_UsesDisplayNameWhenProvidedAndPreservesCoreTitleOtherwise(string? displayName, string expected) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Properties.Title = "Core title";
            document.Paragraphs.Single().Runs.Add(new Run("Body text"));
            var view = new DocumentView();
            view.LoadDocument(document);

            using var stream = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, stream, displayName);

            var pdf = Encoding.Latin1.GetString(stream.ToArray());
            var titles = Regex.Matches(pdf, @"/Title\s*(?:\((?<literal>[^)]*)\)|<(?<hex>[0-9A-Fa-f]+)>)");
            titles.Count.Should().BeGreaterThan(0);
            var title = titles[^1];
            var hex = title.Groups["hex"].Value;
            var actual = hex.Length == 0 ? title.Groups["literal"].Value :
                hex.StartsWith("FEFF", StringComparison.OrdinalIgnoreCase)
                    ? Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex[4..]))
                    : Encoding.Latin1.GetString(Convert.FromHexString(hex));
            actual.Should().Be(expected);
            document.Properties.Title.Should().Be("Core title");
        }, CancellationToken.None);
}
