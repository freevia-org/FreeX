using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Compositor.MathLayout;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia.Tests;

/// <summary>
/// Wave 100 Avalonia-host proof paired with the WPF test: both render the same
/// shared MathBox plan after package/local default precedence is resolved.
/// </summary>
public sealed class OmmlMathDefaultsParityTests
{
    private const string MathNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    [Fact]
    public async Task Avalonia_DrawingRunSize_UsesAuthoredSize()
    {
        await Session.Dispatch(() =>
        {
            var node = OmmlParser.ParsePowerPoint(
                "<m:oMath xmlns:m=\"" + MathNamespace + "\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                "<m:r><a:rPr sz=\"2400\"/><m:t>x</m:t></m:r><m:r><m:t>y</m:t></m:r></m:oMath>", "xy");
            var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18);
            var glyphs = MathBoxRenderPlanner.Plan(layout, 0, 0, SrgbColor.Black, "Cambria Math")
                .OfType<MathDrawOp.DrawGlyph>().ToDictionary(g => g.Text);
            glyphs["x"].FontSizePt.Should().Be(24);
            glyphs["y"].FontSizePt.Should().Be(18);
            var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
            using DrawingContext context = bitmap.CreateDrawingContext();
            SlideCanvas.RenderParaWithMath(context, new ResolvedParagraph
            {
                Runs = new[] { new ResolvedRun { Text = "xy", FontFamily = "Cambria Math", MathLayout = layout, Color = SrgbColor.Black } }
            }, 0, 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Avalonia_GrowingDelimiterSeparator_UsesSharedBracketPlan()
    {
        await Session.Dispatch(() =>
        {
            var node = new MathNode.Delim("(", ")", new MathNode[]
            {
                new MathNode.Frac(new MathNode.Run("a"), new MathNode.Run("b")), new MathNode.Run("x")
            }, "|");
            var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18);
            var brackets = MathBoxRenderPlanner.Plan(layout, 0, 0, SrgbColor.Black, "Cambria Math")
                .OfType<MathDrawOp.DrawBracket>().ToDictionary(b => b.Character);
            brackets["|"].ScaledHeight.Should().BeApproximately(brackets["("].ScaledHeight, 0.01);
            var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
            using DrawingContext context = bitmap.CreateDrawingContext();
            SlideCanvas.RenderParaWithMath(context, new ResolvedParagraph
            {
                Runs = new[] { new ResolvedRun { Text = "x", FontFamily = "Cambria Math", MathLayout = layout, Color = SrgbColor.Black } }
            }, 0, 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Avalonia_TallSideLimits_UsesSeparatedSharedPlan()
    {
        await Session.Dispatch(() =>
        {
            var node = new MathNode.Nary("∫", false,
                new MathNode.Frac(new MathNode.Run("c"), new MathNode.Run("d")),
                new MathNode.Frac(new MathNode.Run("a"), new MathNode.Run("b")), new MathNode.Run("x"));
            var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18);
            var glyphs = MathBoxRenderPlanner.Plan(layout, 0, 0, SrgbColor.Black, "Cambria Math")
                .OfType<MathDrawOp.DrawGlyph>().ToDictionary(g => g.Text);
            glyphs["b"].Y.Should().BeLessThan(glyphs["c"].Y);
            var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
            using DrawingContext context = bitmap.CreateDrawingContext();
            SlideCanvas.RenderParaWithMath(context, new ResolvedParagraph
            {
                Runs = new[] { new ResolvedRun { Text = "x", FontFamily = "Cambria Math", MathLayout = layout, Color = SrgbColor.Black } }
            }, 0, 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Avalonia_MatrixColumnJustification_UsesSharedPlan()
    {
        await Session.Dispatch(() =>
        {
            var node = OmmlParser.ParsePowerPoint(
                "<m:oMath xmlns:m=\"" + MathNamespace + "\">" +
                "<m:m><m:mPr><m:mcs><m:mc><m:mcPr><m:count m:val=\"2\"/>" +
                "<m:mcJc m:val=\"right\"/></m:mcPr></m:mc></m:mcs></m:mPr>" +
                "<m:mr><m:e><m:r><m:t>x</m:t></m:r></m:e><m:e><m:r><m:t>y</m:t></m:r></m:e></m:mr>" +
                "<m:mr><m:e><m:r><m:t>xxxx</m:t></m:r></m:e><m:e><m:r><m:t>yyyy</m:t></m:r></m:e></m:mr>" +
                "</m:m></m:oMath>", "xy");
            var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18);
            var glyphs = MathBoxRenderPlanner.Plan(layout, 0, 0, SrgbColor.Black, "Cambria Math")
                .OfType<MathDrawOp.DrawGlyph>().ToDictionary(g => g.Text);
            glyphs["x"].X.Should().BeGreaterThan(glyphs["xxxx"].X);
            glyphs["y"].X.Should().BeGreaterThan(glyphs["yyyy"].X);
            var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
            using DrawingContext context = bitmap.CreateDrawingContext();
            SlideCanvas.RenderParaWithMath(context, new ResolvedParagraph
            {
                Runs = new[] { new ResolvedRun { Text = "xy", FontFamily = "Cambria Math", MathLayout = layout, Color = SrgbColor.Black } }
            }, 0, 0);
        }, CancellationToken.None);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

    [Fact]
    public async Task Avalonia_RendersSharedMathPlanWithPackageFallbackAndLocalOverride()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var run = ComposeMathRun(
                    new OmmlMathProperties(MathFontFamily: "Arial"),
                    "<m:mathPr><m:mathFont m:val=\"Times New Roman\"/></m:mathPr>");

                var glyph = MathBoxRenderPlanner.Plan(
                        run.MathLayout!,
                        0,
                        0,
                        SrgbColor.Black,
                        run.FontFamily)
                    .OfType<MathDrawOp.DrawGlyph>()
                    .Single();
                glyph.FontFamily.Should().Be("Times New Roman");

                var paragraph = new ResolvedParagraph { Runs = new[] { run } };
                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(drawingContext, paragraph, 10, 20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_DefJc_UsesSharedInheritedParagraphPlan()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var node = OmmlParser.ParsePowerPoint(
                    "<m:oMathPara xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\">" +
                    "<m:oMath><m:r><m:t>x</m:t></m:r></m:oMath></m:oMathPara>",
                    "x",
                    new MathNode.MathProperties(
                        DefaultJustification: MathNode.MathParagraphJustification.Right,
                        DisplayDefaults: true));
                var natural = MathLayoutEngine.Layout(
                    ((MathNode.MathParagraph)node).Content, "Cambria Math", 18.0);
                var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18.0, paragraphWidthDip: 180);
                var glyph = MathBoxRenderPlanner.Plan(layout, 10, 20, SrgbColor.Black, "Cambria Math")
                    .OfType<MathDrawOp.DrawGlyph>()
                    .Single();

                glyph.X.Should().BeApproximately(10 + 180 - natural.Metrics.Width, 0.01);

                var paragraph = new ResolvedParagraph
                {
                    Runs = new[]
                    {
                        new ResolvedRun
                        {
                            Text = "x",
                            FontFamily = "Cambria Math",
                            MathLayout = layout,
                            Color = SrgbColor.Black,
                        },
                    },
                };
                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(drawingContext, paragraph, 10, 20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_AbsentDispDef_IgnoresDefJcAndKeepsParagraphDefaults()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var node = OmmlParser.ParsePowerPoint(
                    "<m:oMathPara xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\">" +
                    "<m:mathPr><m:defJc m:val=\"right\"/></m:mathPr>" +
                    "<m:oMath><m:r><m:t>x</m:t></m:r></m:oMath></m:oMathPara>",
                    "x");
                var natural = MathLayoutEngine.Layout(
                    ((MathNode.MathParagraph)node).Content, "Cambria Math", 18.0);
                var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18.0, paragraphWidthDip: 180);
                var glyph = MathBoxRenderPlanner.Plan(layout, 10, 20, SrgbColor.Black, "Cambria Math")
                    .OfType<MathDrawOp.DrawGlyph>()
                    .Single();

                glyph.X.Should().BeApproximately(10 + (180 - natural.Metrics.Width) / 2.0, 0.01);

                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(drawingContext, new ResolvedParagraph
                {
                    Runs = new[]
                    {
                        new ResolvedRun
                        {
                            Text = "x",
                            FontFamily = "Cambria Math",
                            MathLayout = layout,
                            Color = SrgbColor.Black,
                        },
                    },
                }, 10, 20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_UsesDocumentIntegralLimitDefaultInVisibleSharedPlacement()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var run = ComposeMathRun(
                    new OmmlMathProperties(IntegralLimitLocation: "undOvr"),
                    string.Empty,
                    "<m:nary><m:naryPr/>" +
                    "<m:sub><m:r><m:t>0</m:t></m:r></m:sub>" +
                    "<m:sup><m:r><m:t>1</m:t></m:r></m:sup>" +
                    "<m:e><m:r><m:t>x</m:t></m:r></m:e></m:nary>");

                var glyphs = MathBoxRenderPlanner.Plan(
                        run.MathLayout!, 0, 0, SrgbColor.Black, run.FontFamily)
                    .OfType<MathDrawOp.DrawGlyph>()
                    .ToArray();
                var operatorGlyph = glyphs.Single(g => g.Text == "\u222B");
                glyphs.Single(g => g.Text == "1").Y.Should().BeLessThan(operatorGlyph.Y);
                glyphs.Single(g => g.Text == "0").Y.Should().BeGreaterThan(operatorGlyph.Y);

                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(
                    drawingContext,
                    new ResolvedParagraph { Runs = new[] { run } },
                    10,
                    20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_DocumentMathMarginsChangeSharedLayoutAndRender()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var withoutMargins = ComposeMathRun(
                    new OmmlMathProperties(DisplayDefaults: true),
                    "<m:mathPr><m:defJc m:val=\"left\"/></m:mathPr>");
                var withMargins = ComposeMathRun(
                    new OmmlMathProperties(DisplayDefaults: true, LeftMargin: "720", RightMargin: "360"),
                    "<m:mathPr><m:defJc m:val=\"left\"/></m:mathPr>");

                var withoutGlyph = MathBoxRenderPlanner.Plan(
                        withoutMargins.MathLayout!, 0, 0, SrgbColor.Black, withoutMargins.FontFamily)
                    .OfType<MathDrawOp.DrawGlyph>().Single();
                var withGlyph = MathBoxRenderPlanner.Plan(
                        withMargins.MathLayout!, 0, 0, SrgbColor.Black, withMargins.FontFamily)
                    .OfType<MathDrawOp.DrawGlyph>().Single();

                withGlyph.X.Should().BeApproximately(withoutGlyph.X + 48, 0.01);
                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(
                    drawingContext,
                    new ResolvedParagraph { Runs = new[] { withMargins } },
                    10,
                    20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_DocumentMathWrapPropertiesUseSharedContinuationPlan()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var run = ComposeMathRun(
                    new OmmlMathProperties(DisplayDefaults: true, WrapIndent: "15", WrapRight: true),
                    "<m:mathPr><m:defJc m:val=\"left\"/></m:mathPr>",
                    "<m:r><m:t>x</m:t></m:r><m:r><m:t>+</m:t></m:r>" +
                    "<m:r><m:t>y</m:t></m:r><m:r><m:t>+</m:t></m:r>" +
                    "<m:r><m:t>z</m:t></m:r>");
                var node = OmmlParser.ParsePowerPoint(
                    "<m:oMathPara xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:mathPr><m:dispDef/><m:defJc m:val=\"left\"/></m:mathPr>" +
                    "<m:oMath><m:r><m:t>x</m:t></m:r><m:r><m:t>+</m:t></m:r><m:r><m:t>y</m:t></m:r><m:r><m:t>+</m:t></m:r><m:r><m:t>z</m:t></m:r></m:oMath></m:oMathPara>",
                    "x",
                    new MathNode.MathProperties(DisplayDefaults: true, WrapIndentTwips: 15, WrapRight: true));
                var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18.0, paragraphWidthDip: 60);
                var wrapped = Assert.IsType<MathBox.Container>(
                    Assert.IsType<MathBox.Container>(layout.Children[0]).Children[0]);
                wrapped.Children.Should().HaveCount(2);
                wrapped.Children[1].X.Should().BeApproximately(60 - wrapped.Children[1].Metrics.Width, 0.01);

                var bitmap = new RenderTargetBitmap(new PixelSize(320, 120));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(
                    drawingContext,
                    new ResolvedParagraph { Runs = new[] { run } },
                    10,
                    20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_MultipleDisplayEquationsUseSharedRunAlignmentPlan()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var node = OmmlParser.ParsePowerPoint(
                    "<m:oMathPara xmlns:m=\"" + MathNamespace + "\">" +
                    "<m:oMath><m:r><m:t>mmmm</m:t></m:r>" +
                    "<m:r><m:rPr><m:aln/></m:rPr><m:t>=1</m:t></m:r></m:oMath>" +
                    "<m:oMath><m:r><m:t>x</m:t></m:r>" +
                    "<m:r><m:rPr><m:aln/></m:rPr><m:t>=22</m:t></m:r></m:oMath>" +
                    "</m:oMathPara>",
                    "x");
                var layout = MathLayoutEngine.Layout(node, "Cambria Math", 18.0, paragraphWidthDip: 240);
                var glyphs = MathBoxRenderPlanner.Plan(layout, 10, 20, SrgbColor.Black, "Cambria Math")
                    .OfType<MathDrawOp.DrawGlyph>()
                    .ToArray();

                glyphs.Single(g => g.Text == "=1").X.Should().BeApproximately(
                    glyphs.Single(g => g.Text == "=22").X,
                    0.01,
                    "Avalonia must consume the shared run-alignment draw plan");

                var bitmap = new RenderTargetBitmap(new PixelSize(320, 160));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(
                    drawingContext,
                    new ResolvedParagraph
                    {
                        Runs = new[]
                        {
                            new ResolvedRun
                            {
                                Text = "x",
                                FontFamily = "Cambria Math",
                                MathLayout = layout,
                                Color = SrgbColor.Black,
                            },
                        },
                    },
                    10,
                    20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    [Fact]
    public async Task Avalonia_AuthoredEqArrayMultipleAlignmentColumnsUseSharedPlan()
    {
        Exception? thrown = null;
        await Session.Dispatch(() =>
        {
            try
            {
                var run = ComposeMathRun(
                    new OmmlMathProperties(),
                    string.Empty,
                    "<m:eqArr>" +
                    "<m:e><m:r><m:t>a</m:t></m:r><m:aln/><m:r><m:t>eq1</m:t></m:r><m:aln/><m:r><m:t>tail1</m:t></m:r></m:e>" +
                    "<m:e><m:r><m:t>long</m:t></m:r><m:aln/><m:r><m:t>eq2</m:t></m:r><m:aln/><m:r><m:t>tail2</m:t></m:r></m:e>" +
                    "</m:eqArr>");

                var glyphs = MathBoxRenderPlanner.Plan(run.MathLayout!, 10, 20, SrgbColor.Black, "Cambria Math")
                    .OfType<MathDrawOp.DrawGlyph>()
                    .ToArray();
                glyphs.Single(g => g.Text == "eq1").X.Should().BeApproximately(
                    glyphs.Single(g => g.Text == "eq2").X,
                    0.01,
                    "Avalonia must consume both authored alignment columns from the shared plan");
                glyphs.Single(g => g.Text == "tail1").X.Should().BeApproximately(
                    glyphs.Single(g => g.Text == "tail2").X,
                    0.01,
                    "Avalonia must preserve the second authored alignment column");

                var bitmap = new RenderTargetBitmap(new PixelSize(320, 140));
                using DrawingContext drawingContext = bitmap.CreateDrawingContext();
                SlideCanvas.RenderParaWithMath(
                    drawingContext,
                    new ResolvedParagraph { Runs = new[] { run } },
                    10,
                    20);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        }, CancellationToken.None);

        thrown.Should().BeNull();
    }

    private static ResolvedRun ComposeMathRun(
        OmmlMathProperties documentDefaults,
        string localProperties,
        string? mathContent = null)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.DocumentMathProperties = documentDefaults;
        var slide = presentation.Slides[0];
        slide.Shapes.Clear();
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph
        {
            Runs =
            {
                new Run
                {
                    Text = "x",
                    Math = new MathRunInfo
                    {
                        RawXml =
                            "<m:oMathPara xmlns:m=\"" + MathNamespace + "\">" +
                            localProperties +
                            "<m:oMath>" +
                            (mathContent ?? "<m:r><m:t>x</m:t></m:r>") +
                            "</m:oMath></m:oMathPara>"
                    }
                }
            }
        });
        slide.Shapes.Add(new SlideShape
        {
            Id = 102,
            Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = Free.Shared.Drawing.DrawingShapeKind.Rectangle,
            ExtentCxEmu = 2_000_000,
            ExtentCyEmu = 1_000_000,
            TextBody = body
        });

        return SlideCompositor.Compose(presentation, slide)
            .OfType<DrawOp.Shape>()
            .Single(shape => shape.ShapeId == 102)
            .Text!.Paragraphs.Single()
            .Runs.Single();
    }
}
