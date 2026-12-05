using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class EndnoteParagraphDecorationReservationTests
{
    private static readonly HeadlessUnitTestSession Session=
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(BorderLineStyle.Single)]
    [InlineData(BorderLineStyle.Double)]
    public Task EndnoteStartsBelowTheActualDecoratedBodyInkIncludingSpaceAndStrokeOutsets(BorderLineStyle style) =>
        Session.Dispatch(()=>
        {
            var document=DocumentEmbeddedFontTests.Document();document.Blocks.Clear();
            var format=new ParagraphFormatting {BorderDefinition=ParagraphBorder.FromNative(new(Bottom:new()
                {StyleToken=BorderLineStyles.ToToken(style),WidthPt=6,SpacePt=30,Color=WordParagraphColor.Literal("CC2233")}))};
            var body=new Paragraph {Formatting=format};body.Runs.Add(new Run("BODY",DocumentEmbeddedFontTests.Formatting()));
            var reference=new Run("1",DocumentEmbeddedFontTests.Formatting()) {EndnoteId=41};body.Runs.Add(reference);
            var note=new Paragraph();note.Runs.Add(new Run("ENDNOTETAG",DocumentEmbeddedFontTests.Formatting()));
            var owner=new Endnote(41);owner.Content.Add(note);document.Endnotes[41]=owner;document.Blocks.Add(body);
            var bodyRuns=body.Runs.ToArray();var noteRuns=note.Runs.ToArray();
            using var view=BodyTableGlyphPdfSaveTests.Layout(document);using var output=new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view,output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf=PdfDocument.Open(output.ToArray());pdf.NumberOfPages.Should().Be(1);
            var page=pdf.GetPage(1);
            var red=page.ExperimentalAccess.Paths.Where(path=>path.IsStroked&&Hex(path.StrokeColor)=="#CC2233").ToArray();
            var strokes=red.SelectMany(path=>path.SelectMany(subpath=>subpath.Commands.OfType<PdfSubpath.Line>())
                .Select(line=>(Line:line,Width:(double)path.LineWidth))).ToArray();
            strokes.Should().HaveCount(style==BorderLineStyle.Double?2:1);
            foreach(var stroke in strokes)
            {
                stroke.Line.From.Y.Should().BeApproximately(stroke.Line.To.Y,.001);
                stroke.Line.From.X.Should().BeApproximately(document.Page.MarginLeftPt-1.5,.001);
                stroke.Line.To.X.Should().BeApproximately(document.Page.WidthPt-document.Page.MarginRightPt+1.5,.001);
                stroke.Width.Should().Be(6);
            }
            if(style==BorderLineStyle.Double)
                Math.Abs(strokes[0].Line.From.Y-strokes[1].Line.From.Y).Should().BeGreaterThan(6,
                    "a double border has two distinct full-span strokes, rather than one duplicated segment");
            var paintedBottom=strokes.Min(stroke=>Math.Min(stroke.Line.From.Y,stroke.Line.To.Y)-stroke.Width/2);
            var endnote=page.GetWords().Single(word=>word.Text=="ENDNOTETAG");
            endnote.Letters.Max(letter=>letter.GlyphRectangle.Top).Should().BeLessThan(paintedBottom-.5,
                "the endnote must follow visible border ink, not only the body's text-line rectangle");
            body.Formatting.Should().BeSameAs(format);body.Runs.Should().Equal(bodyRuns);note.Runs.Should().Equal(noteRuns);
            document.Endnotes[41].Should().BeSameAs(owner);owner.Content.Should().ContainSingle().Which.Should().BeSameAs(note);
            reference.Text.Should().Be("1");reference.EndnoteId.Should().Be(41);
        },CancellationToken.None);

    private static string? Hex(IColor? color)
    {
        if(color is null)return null;var(r,g,b)=color.ToRGBValues();
        return $"#{(int)Math.Round((double)r*255):X2}{(int)Math.Round((double)g*255):X2}{(int)Math.Round((double)b*255):X2}";
    }
}
