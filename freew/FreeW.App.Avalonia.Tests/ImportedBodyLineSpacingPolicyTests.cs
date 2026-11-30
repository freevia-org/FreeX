using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ImportedBodyLineSpacingPolicyTests
{
    [Theory]
    [InlineData("absent", 16.92)]
    [InlineData("empty", 14.64)]
    [InlineData("240", 14.64)]
    [InlineData("276", 16.80)]
    [InlineData("278", 16.92)]
    public async Task ImportedOrdinaryParagraphUsesResolvedSourceSpacingAndTheNativeStrut(string defaults, double wordPitchPt)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Read(defaults);
            var paragraph = (Paragraph)document.Blocks[2];
            var originalFormatting = paragraph.Formatting;
            var originalRuns = paragraph.Runs.ToArray();
            var originalText = paragraph.PlainText;
            var view = new DocumentView();
            view.LoadDocument(document); Layout(view);
            var ys = view.GetPlacedForBlock(2).Select(glyph => glyph.Y).Distinct().Order().Take(3).ToArray();
            ys.Should().HaveCount(3);
            // Actual Word16 PDFs for this sanitized Calibri12 fixture: single14.64pt,
            // auto27616.80pt, auto27816.92pt. Allow the measured native font residual.
            foreach (var pitch in ys.Zip(ys.Skip(1), (first, next) => (next - first) * 3d / 4))
                pitch.Should().BeApproximately(wordPitchPt, 0.1);
            paragraph.Formatting.Should().BeSameAs(originalFormatting);
            paragraph.Runs.Should().Equal(originalRuns);
            paragraph.PlainText.Should().Be(originalText);
            paragraph.Formatting.LineSpacingIsSet.Should().BeFalse("the source paragraph has no direct line declaration");
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData("underline")]
    [InlineData("mixed-font")]
    [InlineData("rtl")]
    public async Task UnsupportedParagraphsRetainExistingGlyphWidthsAndLineAdvances(string kind)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Read("absent");
            var paragraph = (Paragraph)document.Blocks[2];
            if (kind == "underline")
                foreach (var run in paragraph.Runs) run.Formatting = run.Formatting with { Underline = true };
            else if (kind == "mixed-font")
                paragraph.Runs.Add(new Run("tail", RunFormatting.Default with { FontSizePt = 16 }));
            else paragraph.Formatting = paragraph.Formatting with { Rtl = true };
            var automatic = new DocumentView(); automatic.LoadDocument(document); Layout(automatic);
            var existing = new DocumentView { BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.ExistingBehavior };
            existing.LoadDocument(document); Layout(existing);
            var actual = automatic.GetPlacedForBlock(2).ToArray();
            var baseline = existing.GetPlacedForBlock(2).ToArray();
            // Earlier eligible paragraphs can grow and move this paragraph. Its own glyph widths
            // and line advances must retain the fallback policy, independent of that translation.
            actual.Select(glyph => (glyph.Ch, glyph.X, glyph.W, glyph.LineHeight, glyph.Item6))
                .Should().Equal(baseline.Select(glyph => (glyph.Ch, glyph.X, glyph.W, glyph.LineHeight, glyph.Item6)));
            var actualY = actual.Select(glyph => glyph.Y).Distinct().Order().Take(3).ToArray();
            var baselineY = baseline.Select(glyph => glyph.Y).Distinct().Order().Take(3).ToArray();
            actualY.Should().HaveCount(3); baselineY.Should().HaveCount(3);
            for (var index = 1; index < 3; index++)
                (actualY[index] - actualY[index - 1]).Should()
                    .BeApproximately(baselineY[index] - baselineY[index - 1], 0.000001);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task ReusingAViewDoesNotApplyImportedPolicyToAnUnbackedNativeDocument()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var native = TextDocument.CreateEmpty();
            native.Blocks.Clear(); native.Blocks.Add(new Paragraph("native\nnative"));
            native.Preserved.DocumentDefaults.Should().BeNull();
            var existing = new DocumentView { BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.ExistingBehavior };
            existing.LoadDocument(native); Layout(existing);
            var baseline = existing.GetPlacedForBlock(0).ToArray();
            var view = new DocumentView(); view.LoadDocument(native); Layout(view);
            view.GetPlacedForBlock(0).Should().Equal(baseline);
            view.LoadDocument(Read("absent")); Layout(view);
            var ys = view.GetPlacedForBlock(2).Select(glyph => glyph.Y).Distinct().Order().Take(2).ToArray();
            ((ys[1] - ys[0]) * 3d / 4).Should().BeApproximately(16.92, 0.1);
            view.LoadDocument(native); Layout(view);
            view.GetPlacedForBlock(0).Should().Equal(baseline);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task SavingAnImportedAbsentRootRetainsPolicyWithoutAuthoringALineDeclaration()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var original = Read("absent");
            var view = new DocumentView(); view.LoadDocument(original); Layout(view);
            var before = view.GetPlacedForBlock(2).Select(glyph => glyph.Y).Distinct().Order().Take(3).ToArray();
            using var output = new MemoryStream(); DocxWriter.Write(original, output);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
            using (var stream = zip.GetEntry("word/styles.xml")!.Open())
                XDocument.Load(stream).Root!.Element(W + "docDefaults").Should().BeNull();
            output.Position = 0;
            var reopened = DocxReader.Read(output);
            reopened.Preserved.DocumentDefaults.Should().NotBeNull();
            reopened.Preserved.DocumentDefaults!.HasSourceRoot.Should().BeFalse();
            reopened.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
            ((Paragraph)reopened.Blocks[2]).Formatting.LineSpacingIsSet.Should().BeFalse();
            view.LoadDocument(reopened); Layout(view);
            view.GetPlacedForBlock(2).Select(glyph => glyph.Y).Distinct().Order().Take(3).Should().Equal(before);
        })).Should().BeTrue();
    }

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static TextDocument Read(string defaults)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        var path = Path.Combine(root, "freew", "FreeW.App.Avalonia.Tests", "Fixtures", "LineSpacing", "header-firstpage.docx");
        using var input = new MemoryStream(); input.Write(File.ReadAllBytes(path)); input.Position = 0;
        if (defaults != "absent")
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Update, leaveOpen: true);
            var entry = zip.GetEntry("word/styles.xml")!;
            XDocument styles; using (var stream = entry.Open()) styles = XDocument.Load(stream);
            styles.Root!.Elements(W + "docDefaults").Remove();
            styles.Root.AddFirst(new XElement(W + "docDefaults", defaults == "empty" ? null :
                new XElement(W + "pPrDefault", new XElement(W + "pPr", new XElement(W + "spacing",
                    new XAttribute(W + "line", defaults), new XAttribute(W + "lineRule", "auto"))))));
            entry.Delete(); using var target = zip.CreateEntry("word/styles.xml").Open(); styles.Save(target);
        }
        input.Position = 0; return DocxReader.Read(input);
    }
    private static void Layout(DocumentView view)
    {
        view.Measure(new Size(1100, 4000)); view.Arrange(new Rect(0, 0, 1100, 4000));
    }
}
