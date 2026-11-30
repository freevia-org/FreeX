using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ImportedBodyLineSpacingPolicyTests
{
    [Theory]
    [InlineData("absent", 278d / 240)]
    [InlineData("empty", 1)]
    [InlineData("240", 1)]
    [InlineData("276", 1.15)]
    [InlineData("278", 278d / 240)]
    public async Task ImportedOrdinaryParagraphUsesResolvedSourceSpacingAndTheNativeStrut(string defaults, double multiple)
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
            var natural = new FormattedText("Ag", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Calibri"), 12 * 4d / 3, Brushes.Black).Height;
            foreach (var pitch in ys.Zip(ys.Skip(1), (first, next) => next - first))
                pitch.Should().BeApproximately(natural * multiple, 0.01);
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
    public async Task UnsupportedOrdinaryStrutCasesRetainTheirExistingLayout(string kind)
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
            automatic.GetPlacedForBlock(2).Should().Equal(existing.GetPlacedForBlock(2));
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
            var natural = new FormattedText("Ag", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Calibri"), 12 * 4d / 3, Brushes.Black).Height;
            (ys[1] - ys[0]).Should().BeApproximately(natural * 278d / 240, 0.01);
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
