using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Host.Tests;

public sealed class PptxPackageReaderSourceTests
{
    [Fact]
    public void SmartArtAndDspXmlParsing_UsesSharedOpcXmlLoader()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));

        ExtractMethod(source, "private static SmartArtData? ReadSmartArtData(")
            .Should()
            .Contain("OpcXml.LoadXml(")
            .And.NotContain("XDocument.Load(");

        ExtractMethod(source, "private static void ReadDspDrawing(")
            .Should()
            .Contain("OpcXml.LoadXml(")
            .And.NotContain("XDocument.Load(");
    }

    [Fact]
    public void PackageLoadXml_UsesSharedHardenedOpcXmlLoader()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));

        source.Should()
            .Contain("OpcXml.TryLoadXml(archive,")
            .And.Contain("OpcRelationships.LoadTargets")
            .And.Contain("OpcRelationships.FirstTargetByType")
            .And.NotContain("private static XDocument? LoadXml(")
            .And.NotContain("private static List<(string id, string type, string target)> LoadRels(")
            .And.NotContain("XDocument.Load(");
    }

    [Fact]
    public void ShapeTree_RelationshipTargetsAreLoadedAtMostOncePerOwningPart()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));
        const string loadRelationships =
            "OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(partPath))";

        Regex.Matches(source, Regex.Escape(loadRelationships))
            .Should().HaveCount(1,
                "the shape-tree owner should load relationships once and every shape reader should reuse them");
        ExtractMethod(source, "private static IEnumerable<SlideShape> ReadShapesFromTree(")
            .Should()
            .Contain("partRels ??= slideRels")
            .And.Contain("partRels, slideRels")
            .And.Contain("partPath, partRels, mcChoiceEl");
        ExtractMethod(source, "private static SlideShape ReadGrpSp(")
            .Should()
            .Contain("theme, partRels)")
            .And.NotContain(loadRelationships);

        foreach (var signature in new[]
                 {
                     "private static SlideShape? ReadGraphicFrame(",
                     "private static SlideShape ReadPreservedGraphicFrame(",
                     "private static SlideShape? ReadContentPartInk(",
                     "private static SmartArtShape ReadSmartArt(",
                     "private static SlideShape? ReadOleObject(",
                     "private static SlideShape ReadPic(",
                     "private static IReadOnlyList<MediaCaptionTrackInfo> ReadMediaCaptionTracks(",
                 })
        {
            ExtractMethod(source, signature).Should()
                .Contain("IReadOnlyList<OpcRelationshipTarget> partRels")
                .And.NotContain(loadRelationships,
                    $"{signature} should consume the owning part's preloaded relationship targets");
        }
    }

    [Fact]
    public void MediaTiming_IndexesTheShapeTreeOnceWithDepthFirstFirstWinsSemantics()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));
        var reader = ExtractMethod(source, "private static void ReadMediaPlaybackStartModes(");
        var indexer = ExtractMethod(source, "private static Dictionary<uint, SlideShape> IndexShapesById(");

        reader.Should()
            .Contain("Dictionary<uint, SlideShape>? shapesById = null;")
            .And.Contain("shapesById ??= IndexShapesById(slide.Shapes);")
            .And.Contain("shapesById.TryGetValue(shapeId, out var shape)")
            .And.NotContain("FindShapeRecursive(");
        indexer.Should().Contain("AddShapesById(shapes, shapesById)");
        ExtractMethod(source, "private static void AddShapesById(").Should()
            .Contain("shapesById.TryAdd(shape.Id, shape)")
            .And.Contain("AddShapesById(shape.Children, shapesById)");
        source.Should().NotContain("private static SlideShape? FindShapeRecursive(");
    }

    [Fact]
    public void SlideCatalog_IndexesNumericIdsOnceWithFirstCaseInsensitiveMatch()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));
        var method = ExtractMethod(source, "private static Presentation ReadArchive(");

        method.Should()
            .Contain("new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)")
            .And.Contain("numericIdByRelationshipId.TryAdd(rId, sldIdEl.Attribute(\"id\")?.Value)")
            .And.Contain("numericIdByRelationshipId.TryGetValue(rId, out var numericId)");
        Regex.Matches(method, @"sldIdList\s*\.FirstOrDefault")
            .Should().BeEmpty("slide numeric ids should not rescan the complete presentation list");
    }

    [Fact]
    public void DocumentMathProperties_ReadWrapIndentAndWrapRightWithOpenXmlDefaults()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));

        ExtractMethod(source, "private static OmmlMathProperties? ReadOmmlMathProperties(")
            .Should()
            .Contain("WrapIndent: ReadTwipsMeasureValue(mathProperties.Element(M + \"wrapIndent\"))")
            .And.Contain("WrapRight: ReadOnOffValue(mathProperties.Element(M + \"wrapRight\"))");
        ExtractMethod(source, "private static string? ReadTwipsMeasureValue(")
            .Should()
            .Contain("return string.IsNullOrWhiteSpace(value) ? \"1440\" : value.Trim();");
    }

    [Fact]
    public void CorePropertiesRead_UsesSharedOpcDocumentPropertiesHelper()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));

        source.Should()
            .Contain("OpcDocumentProperties.ReadCoreProperties(")
            .And.Contain("presentation.Properties,")
            .And.NotContain("private static void ReadCoreProperties(")
            .And.NotContain("XDocument.Load(");
    }

    [Fact]
    public void SmartArtPictureLayouts_AreAdmittedOnlyThroughDeterministicNodeImages()
    {
        var source = File.ReadAllText(Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx"),
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));

        ExtractMethod(source, "private static SmartArtData? ReadSmartArtData(")
            .Should()
            .Contain("var isLiveLayoutSupported = IsLiveSmartArtLayoutSupported(layoutUniqueId, family);")
            .And.Contain("if (IsPictureNodeLayout(layoutUniqueId))")
            .And.Contain("isLiveLayoutSupported = false;")
            .And.Contain("IsLiveLayoutSupported = isLiveLayoutSupported");

        ExtractMethod(source, "private static bool IsLiveSmartArtLayoutSupported(")
            .Should()
            .Contain("\"circlearrowprocess\"")
            .And.Contain("\"hierarchy1\"");

        ExtractMethod(source, "private static void TryAttachPictureNodePictures(")
            .Should()
            .Contain("if (pictures.Count != nodes.Count)")
            .And.Contain("data.IsLiveLayoutSupported = false;")
            .And.Contain("nodes[i].Picture = pictures[i].Picture;")
            .And.Contain("data.IsLiveLayoutSupported = true;");

        ExtractMethod(source, "private static SmartArtData? ReadSmartArtData(")
            .Should()
            .Contain("DiagramML defaults an untyped connection to parOf")
            .And.Contain("sourcePoint.type")
            .And.Contain("doc");

        ExtractMethod(source, "private static bool IsLiveSmartArtLayoutSupported(")
            .Should()
            .Contain("picturecaptionlist")
            .And.Contain("pictureaccentprocess")
            .And.Contain("pictureaccentlist")
            .And.Contain("picturestack")
            .And.Contain("picturelineup")
            .And.Contain("picturegrid")
            .And.Contain("pyramidlist")
            .And.Contain("invertedpyramid")
            .And.Contain("relationship1")
            .And.Contain("opposingideas")
            .And.Contain("convergingradial")
            .And.Contain("interlockingrings")
            .And.Contain("cycle2")
            .And.Contain("verticalprocess")
            .And.Contain("horizontalhierarchy")
            .And.Contain("hierarchy3")
            .And.Contain("increasingcircleprocess");

        ExtractMethod(source, "private static bool CanUseCycle2NodeAndArrowCache(")
            .Should()
            .Contain("DrawingShapeKind.Ellipse")
            .And.Contain("DrawingShapeKind.RightArrow")
            .And.Contain("nodeShapes.Count + arrowShapes.Count != smart.FallbackShapes.Count")
            .And.Contain("HasUnsupportedSmartArtShapeEffects")
            .And.Contain("string.IsNullOrWhiteSpace(shape.PlainText)");

        ExtractMethod(source, "private static bool CanUseHierarchy3NodeAndConnectorCache(")
            .Should()
            .Contain("visibleNodes.Count == 4")
            .And.Contain("connectorShapes.Count == 4")
            .And.Contain("HasUnsupportedHierarchy3ShapeEffects")
            .And.Contain("HasUnsupportedHierarchy3DrawingEffects");

        ExtractMethod(source, "private static bool CanUseIncreasingCircleProcessCache(")
            .Should()
            .Contain("nodes.Count != 4")
            .And.Contain("shapes.Count != 7")
            .And.Contain("DrawingShapeKind.Ellipse")
            .And.Contain("DrawingShapeKind.Line")
            .And.Contain("minimumScale = 0.52")
            .And.Contain("HasUnsupportedSmartArtShapeEffects")
            .And.Contain("HasUnsupportedSmartArtDrawingEffects");

        ExtractMethod(source, "private static bool CanUseProcess1NodeAndConnectorCache(")
            .Should()
            .Contain("nodes.Count != 5")
            .And.Contain("shapes.Count != 9")
            .And.Contain("DrawingShapeKind.RoundedRectangle")
            .And.Contain("DrawingShapeKind.Line")
            .And.Contain("HasUnsupportedSmartArtShapeEffects")
            .And.Contain("HasUnsupportedSmartArtDrawingEffects")
            .And.Contain("Distinct(StringComparer.Ordinal)");

        ExtractMethod(source, "private static bool CanUseGridMatrixCache(")
            .Should()
            .Contain("nodes.Count is < 1 or > 4")
            .And.Contain("shapes.Count != nodes.Count")
            .And.Contain("if (shapes.Count == 1)")
            .And.Contain("DrawingShapeKind.Rectangle")
            .And.Contain("shape.ExtentCyEmu != cellSize")
            .And.Contain("gridSize * 0.025")
            .And.Contain("HasUnsupportedSmartArtDrawingEffects");

        ExtractMethod(source, "private static bool HasUnsupportedSmartArtShapeEffects(")
            .Should()
            .Contain("effects.HasOuterShadow")
            .And.Contain("effects.HasGlow")
            .And.Contain("effects.BevelTop is not null")
            .And.Contain("effects.Scene3d is not null");

        ExtractMethod(source, "private static bool HasUnsupportedSmartArtDrawingEffects(")
            .Should()
            .Contain("smart.DrawingPartPath")
            .And.Contain("effectList.Elements().Any()")
            .And.Contain("return true");
    }

    [Fact]
    public void DrawingMlSrgbParsing_UsesSharedRgbHelper()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var packageReaderSource = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.Core.IO",
            "PptxPackageReader.cs"));
        var colorReaderSource = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.Core.IO",
            "PptxColorReader.cs"));

        ExtractMethod(packageReaderSource, "private static bool TryParseHex6(")
            .Should()
            .Contain("DrawingMlRgbColor.TryParseHexRgb")
            .And.NotContain("byte.TryParse");

        ExtractMethod(colorReaderSource, "private static SrgbColor? ParseHexColor(")
            .Should()
            .Contain("DrawingMlRgbColor.TryParseHexRgb")
            .And.NotContain("byte.TryParse");
    }

    [Fact]
    public void Read_PresentationXmlWithDtd_DoesNotApplyParsedPayload()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="ppt/presentation.xml" />
                </Relationships>
                """);

            WriteEntry(archive, "ppt/presentation.xml", """
                <!DOCTYPE p:presentation [ <!ENTITY x "blocked"> ]>
                <p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
                  <p:sldSz cx="9144000" cy="5143500" />
                  <p:sldIdLst>&x;</p:sldIdLst>
                </p:presentation>
                """);
        }

        stream.Position = 0;

        var presentation = PptxPackageReader.Read(stream);

        presentation.SlideSizeCxEmu.Should().Be(new Presentation().SlideSizeCxEmu);
        presentation.SlideSizeCyEmu.Should().Be(new Presentation().SlideSizeCyEmu);
        presentation.Slides.Should().BeEmpty();
    }

    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"method '{signature}' should exist");

        var nextMethod = Regex.Match(
            source[(start + signature.Length)..],
            @"\r?\n    (private|internal|public) static ");

        return nextMethod.Success
            ? source[start..(start + signature.Length + nextMethod.Index)]
            : source[start..];
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }

}
