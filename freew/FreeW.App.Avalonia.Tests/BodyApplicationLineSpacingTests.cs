using System.Security.Cryptography;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class BodyApplicationLineSpacingTests
{
    [Fact]
    public async Task ReferenceOmittedRuleUsesTheRecordedWordMultiplePitchWithoutChangingTheSource()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
            var path = Path.Combine(root, "freew", "FreeW.App.Avalonia.Tests", "Fixtures", "LineSpacing", "header-firstpage.docx");
            var bytes = File.ReadAllBytes(path);
            Convert.ToHexString(SHA256.HashData(bytes)).Should().Be(
                "86A715041E5354BA3E27B167CCE77608BB86CCEB4097F0026CAE84CD3E095E50");
            using var input = new MemoryStream(bytes);
            var document = DocxReader.Read(input);
            var paragraph = (Paragraph)document.Blocks[2];
            var formatting = paragraph.Formatting;
            var runs = paragraph.Runs.ToArray();
            var text = paragraph.PlainText;
            var view = new DocumentView
            {
                BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault,
            };
            view.LoadDocument(document);
            view.Measure(new Size(1100, 4000)); view.Arrange(new Rect(0, 0, 1100, 4000));
            var ys = view.GetPlacedForBlock(2).Select(glyph => glyph.Y).Distinct().Order().Take(3).ToArray();
            ys.Should().HaveCount(3);
            foreach (var pitch in ys.Zip(ys.Skip(1), (first, next) => (next - first) * 3d / 4))
                pitch.Should().BeApproximately(16.92, 0.1,
                    "the sanitized Word16 reference records156.02,172.94,189.86pt baselines for this12pt filler");
            paragraph.Formatting.Should().Be(formatting);
            paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
            paragraph.PlainText.Should().Be(text);
            paragraph.Runs.Should().Equal(runs);
            File.ReadAllBytes(path).Should().Equal(bytes);
        })).Should().BeTrue();
    }
    [Theory]
    [InlineData(false, "application")]
    [InlineData(true, "application")]
    [InlineData(false, "explicit-single")]
    [InlineData(true, "explicit-single")]
    [InlineData(false, "explicit115")]
    [InlineData(true, "explicit115")]
    [InlineData(false, "natural")]
    [InlineData(true, "natural")]
    [InlineData(false, "legacy-double")]
    [InlineData(true, "legacy-double")]
    public async Task ScalarAndShapedBodyKeepAuthoredNaturalAndApplicationIntentSeparate(bool shaped, string kind)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var text = shaped ? "Age\u0301" : "Age";
            var paragraph = Text(text + "\n" + text);
            var multiple = kind == "explicit-single" ? 1 : kind == "legacy-double" ? 2 : 1.15;
            paragraph.Formatting = paragraph.Formatting with
            {
                LineSpacing = multiple, LineSpacingIsSet = kind.StartsWith("explicit", StringComparison.Ordinal),
            };
            var document = Document(paragraph);
            document.UseWordApplicationDefaultLineSpacing = kind != "natural";
            var view = View(document);
            view.BodyUsesShapedLiteralText(paragraph).Should().Be(shaped);
            var ys = view.GetPlacedForBlock(0).Select(glyph => glyph.Y).Distinct().Order().ToArray();
            ys.Should().HaveCount(2);
            var expected = Natural() * (kind switch
            {
                "application" => 278d / 240,
                "explicit115" => 1.15,
                "legacy-double" => 2,
                _ => 1,
            });
            (ys[1] - ys[0]).Should().BeApproximately(expected, 0.01);
            paragraph.Formatting.LineSpacing.Should().Be(multiple);
            paragraph.Formatting.LineSpacingIsSet.Should().Be(kind.StartsWith("explicit", StringComparison.Ordinal));
            paragraph.Runs.Should().ContainSingle();
            paragraph.PlainText.Should().Be(text + "\n" + text);
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData(false, "keep-next-first-line")]
    [InlineData(true, "keep-next-first-line")]
    [InlineData(false, "keep-next-whole")]
    [InlineData(true, "keep-next-whole")]
    [InlineData(false, "keep-lines")]
    [InlineData(true, "keep-lines")]
    [InlineData(false, "widow")]
    [InlineData(true, "widow")]
    public async Task ApplicationPredictionAndEmissionReserveTheSameBodyAdvances(bool shaped, string kind)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var text = shaped ? "Age\u0301" : "Age";
            var expected = Natural() * 278d / 240;
            var fitLines = kind is "keep-next-whole" or "keep-lines" ? 3 : 2;
            var leading = (600 - 144) * 4d / 3 - fitLines * expected - 0.25 * 4d / 3;
            var filler = Text(string.Join("\n", Enumerable.Repeat("filler", 16)));
            filler.Formatting = filler.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = leading / 16 * 3d / 4, LineSpacingIsSet = true };
            var heading = Text(text);
            var count = kind == "widow" ? 4 : kind == "keep-next-whole" ? 2 : kind == "keep-lines" ? 3 : 1;
            var body = Text(string.Join("\n", Enumerable.Repeat(text, count)));
            if (kind.StartsWith("keep-next", StringComparison.Ordinal)) heading.Formatting = heading.Formatting with { KeepWithNext = true };
            if (kind is "keep-next-whole" or "keep-lines") body.Formatting = body.Formatting with { KeepLinesTogether = true };
            if (kind == "widow") body.Formatting = body.Formatting with { WidowControl = true, WidowControlIsSet = true };
            var document = kind.StartsWith("keep-next", StringComparison.Ordinal) ? Document(filler, heading, body) : Document(filler, body);
            document.Page.HeightPt = 600;
            var view = View(document);
            view.MoveCaretToBlockForTest(0, 0); var origin = view.CaretTop;
            view.MoveCaretToBlockForTest(1, 0);
            view.CaretPageIndex.Should().Be(0, "the measured group fits with a quarter point of slack");
            view.CaretTop.Should().BeApproximately(origin + leading, 0.01);
            view.MoveCaretToBlockForTest(document.Blocks.Count - 1, body.PlainText.LastIndexOf(text, StringComparison.Ordinal));
            view.CaretPageIndex.Should().Be(kind == "widow" ? 1 : 0);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task EmptyApplicationParagraphUsesItsResolvedMarkStrutWithoutAddingARun()
    {
        (await HeadlessUiThread.Run(() =>
        {
            double Distance(bool empty)
            {
                var middle = Text(empty ? string.Empty : "Ag");
                if (empty) middle.Runs.Clear();
                var document = Document(Text("First"), middle, Text("Last"));
                var view = View(document);
                var distance = view.GetPlacedForBlock(2).First().Y - view.GetPlacedForBlock(0).First().Y;
                middle.Runs.Count.Should().Be(empty ? 0 : 1);
                middle.Formatting.LineSpacingIsSet.Should().BeFalse();
                return distance;
            }
            Distance(true).Should().BeApproximately(Distance(false), 0.01);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task ChangingTheExplicitProfileInvalidatesTheCachedBodyPlan()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var paragraph = Text("Age\nAge");
            var view = new DocumentView(); view.LoadDocument(Document(paragraph)); Layout(view);
            double Pitch() { var ys = view.GetPlacedForBlock(0).Select(glyph => glyph.Y).Distinct().Order().ToArray(); return ys[1] - ys[0]; }
            Pitch().Should().BeApproximately(Natural() * 0.94, 0.01);
            view.BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault; Layout(view);
            Pitch().Should().BeApproximately(Natural() * 278d / 240, 0.01);
            view.BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.ExistingBehavior; Layout(view);
            Pitch().Should().BeApproximately(Natural() * 0.94, 0.01);
        })).Should().BeTrue();
    }

    private static readonly RunFormatting Format = new() { FontFamily = "Calibri", FontSizePt = 12 };
    private static double Natural() => new FormattedText("Age", CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface(DocumentFontFamilyResolver.Resolve("Calibri")), 16, Brushes.Black).Height;
    private static Paragraph Text(string text) => new()
    {
        Runs = { new Run(text, Format) },
        Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0, WidowControl = false, WidowControlIsSet = true },
    };
    private static TextDocument Document(params Paragraph[] paragraphs)
    {
        var document = new TextDocument { DefaultRun = Format };
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Blocks.AddRange(paragraphs); return document;
    }
    private static DocumentView View(TextDocument document)
    {
        var view = new DocumentView { BodyLineSpacingProfile = BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault };
        view.LoadDocument(document); Layout(view); return view;
    }
    private static void Layout(DocumentView view)
    {
        view.Measure(new Size(1100, 4000)); view.Arrange(new Rect(0, 0, 1100, 4000));
    }

}
