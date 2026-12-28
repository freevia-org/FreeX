using Free.Shared.Shell;
using FreeP.Core.IO;
using FreeP.Core.Model;
using System.Text;
using System.Xml.Linq;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationSmartArtTextPaneSessionTests
{
    [Fact]
    public void ImportedHierarchy3_RejectsReparentCombinedWithUnrelatedRootReorder()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        var art = shape.SmartArt!;
        var roots = art.Data!.Nodes;
        var originalRootIds = roots.Select(n => n.ModelId).ToArray();
        var sales = roots.Single(n => n.Text == "CEO").Children.Single(n => n.Text == "VP Sales");
        var original = art.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).Bytes.ToArray();
        static IEnumerable<SmartArtNode> Flatten(IEnumerable<SmartArtNode> nodes) =>
            nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
        var rows = Flatten(roots.AsEnumerable().Reverse()).Where(n => n.ModelId != sales.ModelId)
            .Select(n => new SmartArtTextPaneOutlineRow(n.Text, n.Level, n.IsAssistant, n.ModelId)).ToList();
        rows.Add(new(sales.Text, 0, sales.IsAssistant, sales.ModelId));
        session.ApplyOutline(rows).Applied.Should().BeFalse();
        shape.SmartArt!.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).Bytes.Should().Equal(original);
        shape.SmartArt.Data!.Nodes.Select(n => n.ModelId).Should().Equal(originalRootIds);
    }

    [Fact]
    public void ImportedHierarchy3_MultipleParagraphsSurviveLiveMovesAndReload()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var art = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt).SmartArt!;
        var salesId = art.Data!.Nodes.Single(n => n.Text == "CEO").Children.Single(n => n.Text == "VP Sales").ModelId;
        XNamespace d = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
        XNamespace dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var dataPart = art.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml"));
        var data = XDocument.Parse(Encoding.UTF8.GetString(dataPart.Bytes));
        var drawingPart = art.Parts[art.DrawingPartPath!];
        var drawing = XDocument.Parse(Encoding.UTF8.GetString(drawingPart.Bytes));
        void SplitParagraph(XElement body)
        {
            var first = body.Elements(a + "p").Single();
            var second = new XElement(first);
            first.Descendants(a + "t").Single().Value = "VP";
            second.Descendants(a + "t").Single().Value = "Sales";
            foreach (var (paragraph, alignment, size) in new[] { (first, "l", 3100), (second, "r", 1800) })
            {
                var properties = paragraph.Element(a + "pPr");
                if (properties is null) { properties = new XElement(a + "pPr"); paragraph.AddFirst(properties); }
                properties.SetAttributeValue("algn", alignment);
                paragraph.Descendants(a + "rPr").Single().SetAttributeValue("sz", size);
            }
            first.AddAfterSelf(second);
        }
        SplitParagraph(data.Descendants(d + "pt").Single(p => (string?)p.Attribute("modelId") == salesId).Element(d + "t")!);
        var box = drawing.Descendants(dsp + "sp").Single(s => string.Concat(s.Descendants(a + "t").Select(t => t.Value)) == "VP Sales");
        SplitParagraph(box.Element(dsp + "txBody")!);
        dataPart.Bytes = Encoding.UTF8.GetBytes(data.ToString());
        drawingPart.Bytes = Encoding.UTF8.GetBytes(drawing.ToString());

        Presentation Reload()
        {
            using var stream = new MemoryStream();
            PptxPackageWriter.Write(presentation, stream);
            stream.Position = 0;
            return PptxPackageReader.Read(stream);
        }
        void Check(Presentation deck)
        {
            var op = SlideCompositor.Compose(deck, deck.Slides[1]).OfType<DrawOp.Shape>().Single(s =>
                s.Text is not null && string.Join("\n", s.Text.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text)))) == "VP\nSales");
            op.Text!.Paragraphs.Select(p => (p.Align, p.Runs.Single().FontSizePt))
                .Should().Equal((TextAlign.Left, 31d), (TextAlign.Right, 18d));
        }
        presentation = Reload();
        Check(presentation);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        session.SelectModel(salesId);
        session.ApplyAction(SmartArtNodeEditKind.Promote).Applied.Should().BeTrue();
        Check(presentation);
        Check(Reload());
        session.ApplyAction(SmartArtNodeEditKind.Demote).Applied.Should().BeTrue();
        Check(presentation);
        Check(Reload());
    }

    [Fact]
    public void ImportedHierarchy3_MixedCacheRunsAndEffectsReachLiveDrawOpsAfterMovesAndReload()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var art = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt).SmartArt!;
        XNamespace dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var part = art.Parts[art.DrawingPartPath!];
        var xml = XDocument.Parse(Encoding.UTF8.GetString(part.Bytes));
        var box = xml.Descendants(dsp + "sp").Single(s => string.Concat(s.Descendants(a + "t").Select(t => t.Value)) == "VP Sales");
        var run = box.Descendants(a + "r").Single();
        var second = new XElement(run);
        run.Element(a + "t")!.Value = "VP ";
        run.Element(a + "rPr")!.SetAttributeValue("sz", 3100);
        run.Element(a + "rPr")!.SetAttributeValue("b", 1);
        second.Element(a + "t")!.Value = "Sales";
        second.Element(a + "rPr")!.SetAttributeValue("sz", 1800);
        second.Element(a + "rPr")!.SetAttributeValue("b", 0);
        run.AddAfterSelf(second);
        var props = box.Element(dsp + "spPr")!;
        props.Element(a + "effectLst")?.Remove();
        props.Add(new XElement(a + "effectLst", new XElement(a + "glow", new XAttribute("rad", 12345),
            new XElement(a + "srgbClr", new XAttribute("val", "12AB34")))));
        part.Bytes = Encoding.UTF8.GetBytes(xml.ToString());

        Presentation Reload()
        {
            using var stream = new MemoryStream();
            PptxPackageWriter.Write(presentation, stream);
            stream.Position = 0;
            return PptxPackageReader.Read(stream);
        }

        void Check(Presentation deck)
        {
            var op = SlideCompositor.Compose(deck, deck.Slides[1]).OfType<DrawOp.Shape>().Single(s =>
                s.Text is not null && string.Concat(s.Text.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Text)) == "VP Sales");
            var runs = op.Text!.Paragraphs.SelectMany(p => p.Runs).ToArray();
            runs.Select(r => (r.Text, r.FontSizePt, r.Bold)).Should().Equal(("VP ", 31d, true), ("Sales", 18d, false));
            op.Effects!.HasGlow.Should().BeTrue();
        }

        presentation = Reload();
        Check(presentation);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        session.SelectModel(shape.SmartArt!.Data!.Nodes.Single(n => n.Text == "CEO").Children.Single(n => n.Text == "VP Sales").ModelId);
        var promote = session.ApplyAction(SmartArtNodeEditKind.Promote);
        promote.Applied.Should().BeTrue($"{promote.Message}; data: {session.LastDataPartRewriteResult}; drawing: {session.LastDrawingCacheRegenerationResult}");
        Check(presentation);
        Check(Reload());
        session.ApplyAction(SmartArtNodeEditKind.Demote).Applied.Should().BeTrue();
        Check(presentation);
        Check(Reload());
    }

    [Fact]
    public void ImportedHierarchy3_PromoteDemotePreservesAuthoredCacheFormattingAcrossSaveReopen()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var art = shape.SmartArt!;
        var id = art.Data!.Nodes.Single(n => n.Text == "CEO").Children.Single(n => n.Text == "VP Sales").ModelId;
        XNamespace dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement TextShape(XDocument doc) => doc.Descendants(dsp + "sp").Single(s =>
            string.Concat(s.Descendants(a + "t").Select(t => t.Value)) == "VP Sales");
        var part = art.Parts[art.DrawingPartPath!];
        var drawing = XDocument.Parse(Encoding.UTF8.GetString(part.Bytes));
        var source = TextShape(drawing);
        var textId = (string)source.Attribute("modelId")!;
        source.Descendants(a + "rPr").First().SetAttributeValue("sz", 3100);
        var firstRun = source.Descendants(a + "r").First();
        var firstText = firstRun.Element(a + "t")!;
        var remainingText = firstText.Value[1..];
        firstText.Value = firstText.Value[..1];
        var secondRun = new XElement(firstRun);
        secondRun.Element(a + "t")!.Value = remainingText;
        secondRun.Element(a + "rPr")!.SetAttributeValue("sz", 2200);
        firstRun.AddAfterSelf(new XElement(a + "br", new XElement(a + "rPr", new XAttribute("sz", 1700))), secondRun);
        var properties = source.Element(dsp + "spPr")!;
        properties.Element(a + "effectLst")?.Remove();
        properties.Add(new XElement(a + "effectLst", new XElement(a + "glow", new XAttribute("rad", 12345),
            new XElement(a + "srgbClr", new XAttribute("val", "12AB34")))));
        part.Bytes = Encoding.UTF8.GetBytes(drawing.ToString());

        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        session.SelectModel(id);

        void Check(SmartArtShape current)
        {
            var cache = XDocument.Parse(Encoding.UTF8.GetString(current.Parts[current.DrawingPartPath!].Bytes));
            var box = TextShape(cache);
            ((string?)box.Attribute("modelId")).Should().Be(textId);
            ((string?)box.Descendants(a + "rPr").First().Attribute("sz")).Should().Be("3100");
            void CheckBreak(XElement textBox)
            {
                var lineBreak = textBox.Descendants(a + "br").Single();
                ((string?)lineBreak.Element(a + "rPr")?.Attribute("sz")).Should().Be("1700");
                ((string?)lineBreak.ElementsAfterSelf(a + "r").First().Element(a + "rPr")?.Attribute("sz"))
                    .Should().Be("2200");
            }
            CheckBreak(box);
            ((string?)box.Element(dsp + "spPr")?.Element(a + "effectLst")?.Element(a + "glow")?.Attribute("rad"))
                .Should().Be("12345");
            using var stream = new MemoryStream();
            PptxPackageWriter.Write(presentation, stream);
            stream.Position = 0;
            var reopened = PptxPackageReader.Read(stream).Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt).SmartArt!;
            var savedBox = TextShape(XDocument.Parse(Encoding.UTF8.GetString(reopened.Parts[reopened.DrawingPartPath!].Bytes)));
            ((string?)savedBox.Descendants(a + "rPr").First().Attribute("sz")).Should().Be("3100");
            CheckBreak(savedBox);
            ((string?)savedBox.Element(dsp + "spPr")?.Element(a + "effectLst")?.Element(a + "glow")?.Attribute("rad"))
                .Should().Be("12345");
        }

        session.ApplyAction(SmartArtNodeEditKind.Promote).Applied.Should().BeTrue();
        Check(shape.SmartArt!);
        session.ApplyAction(SmartArtNodeEditKind.Demote).Applied.Should().BeTrue();
        Check(shape.SmartArt!);
    }

    [Fact]
    public void ImportedHierarchy3_PromoteDemoteLeafRefreshesNativeRolesAndCache()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        var original = shape.SmartArt!;
        var root = original.Data!.Nodes.Single(n => n.Text == "CEO");
        var sales = root.Children.Single(n => n.Text == "VP Sales");
        var id = sales.ModelId;
        var rootId = root.ModelId;
        var dataPath = original.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).PartPath;
        var originalBytes = original.Parts[dataPath].Bytes.ToArray();
        session.SelectModel(id);

        void Check(bool promoted)
        {
            var art = shape.SmartArt!;
            var data = art.Data!;
            var ceo = data.Nodes.Single(n => n.ModelId == rootId);
            (promoted ? data.Nodes : ceo.Children).Select(n => n.ModelId).Should().Contain(id);
            (promoted ? ceo.Children : data.Nodes).Select(n => n.ModelId).Should().NotContain(id);
            XNamespace d = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
            var graph = XDocument.Parse(Encoding.UTF8.GetString(art.Parts[dataPath].Bytes));
            var points = graph.Descendants(d + "pt").ToDictionary(p => (string)p.Attribute("modelId")!);
            var incoming = graph.Descendants(d + "cxn").Single(e => ((string?)e.Attribute("type") ?? "parOf") == "parOf" &&
                (string?)e.Attribute("destId") == id);
            var parentId = (string)incoming.Attribute("srcId")!;
            (promoted ? (string?)points[parentId].Attribute("type") == "doc" : parentId == rootId).Should().BeTrue();
            var textRole = points.Values.Select(p => p.Element(d + "prSet"))
                .Single(p => (string?)p?.Attribute("presAssocID") == id &&
                    (string?)p.Attribute("presName") is "rootText" or "childText")!;
            ((string?)textRole.Attribute("presName")).Should().Be(promoted ? "rootText" : "childText");
            foreach (var edge in graph.Descendants(d + "cxn"))
            {
                points.Should().ContainKey((string)edge.Attribute("srcId")!);
                points.Should().ContainKey((string)edge.Attribute("destId")!);
            }
            foreach (var siblings in graph.Descendants(d + "cxn")
                         .Where(e => (string?)e.Attribute("type") == "presParOf")
                         .GroupBy(e => (string?)e.Attribute("srcId")))
                siblings.Select(e => (int)e.Attribute("srcOrd")!).Order()
                    .Should().Equal(Enumerable.Range(0, siblings.Count()));
            foreach (var group in points.Values.Select(p => p.Element(d + "prSet"))
                         .Where(p => p?.Attribute("presStyleLbl") is not null).Cast<XElement>()
                         .GroupBy(p => ((string?)p.Attribute("presName"), (string?)p.Attribute("presStyleLbl"))))
            {
                group.Select(p => (int)p.Attribute("presStyleIdx")!).Order().Should().Equal(Enumerable.Range(0, group.Count()));
                group.Should().OnlyContain(p => (int)p.Attribute("presStyleCnt")! == group.Count());
            }
            var box = art.FallbackShapes.Single(s => s.PlainText == "VP Sales");
            var parentBox = art.FallbackShapes.Single(s => s.PlainText == "CEO");
            if (promoted) box.OffsetYEmu.Should().Be(parentBox.OffsetYEmu);
            else box.OffsetYEmu.Should().BeGreaterThan(parentBox.OffsetYEmu);
            using var stream = new MemoryStream();
            PptxPackageWriter.Write(presentation, stream);
            stream.Position = 0;
            var reopened = PptxPackageReader.Read(stream).Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt).SmartArt!;
            var restoredCeo = reopened.Data!.Nodes.Single(n => n.ModelId == rootId);
            (promoted ? reopened.Data.Nodes : restoredCeo.Children).Select(n => n.ModelId).Should().Contain(id);
            var restoredBox = reopened.FallbackShapes.Single(s => s.PlainText == "VP Sales");
            (restoredBox.OffsetXEmu, restoredBox.OffsetYEmu, restoredBox.ExtentCxEmu, restoredBox.ExtentCyEmu)
                .Should().Be((box.OffsetXEmu, box.OffsetYEmu, box.ExtentCxEmu, box.ExtentCyEmu));
        }

        var promote = session.ApplyAction(SmartArtNodeEditKind.Promote);
        promote.Applied.Should().BeTrue(promote.Message);
        Check(true);
        var demote = session.ApplyAction(SmartArtNodeEditKind.Demote);
        demote.Applied.Should().BeTrue(demote.Message);
        Check(false);
        editor.Undo();
        Check(true);
        editor.Undo();
        shape.SmartArt!.Parts[dataPath].Bytes.Should().Equal(originalBytes);
        editor.Redo();
        Check(true);
        editor.Redo();
        Check(false);
    }

    [Fact]
    public void ImportedHierarchy3_RejectsRootAndSubtreeBoundaryEditsAtomically()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        var roots = shape.SmartArt!.Data!.Nodes;
        var ceo = roots.Single(n => n.Text == "CEO");
        var marketing = roots.Single(n => n.Text == "VP Marketing");
        var data = shape.SmartArt.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).Bytes.ToArray();
        session.SelectModel(ceo.ModelId);
        session.ApplyAction(SmartArtNodeEditKind.Promote).Applied.Should().BeFalse();
        session.ApplyAction(SmartArtNodeEditKind.Demote).Applied.Should().BeFalse();
        session.SelectModel(marketing.ModelId);
        session.ApplyAction(SmartArtNodeEditKind.Demote).Applied.Should().BeFalse("subtrees cannot cross the bounded leaf boundary");
        static IEnumerable<SmartArtNode> Flatten(IEnumerable<SmartArtNode> nodes) =>
            nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
        var rows = Flatten(roots).Select(n => new SmartArtTextPaneOutlineRow(n.Text, n.Level, n.IsAssistant, n.ModelId)).ToList();
        var ceoRow = rows[0];
        var salesRow = rows[1];
        rows[0] = salesRow with { Level = 0 };
        rows[1] = ceoRow with { Level = 1 };
        rows[2] = rows[2] with { Level = 2 };
        session.ApplyOutline(rows).Applied.Should().BeFalse("an ancestor cannot be moved under its descendant");
        shape.SmartArt.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).Bytes.Should().Equal(data);
        shape.SmartArt.Data!.Nodes.Select(n => n.ModelId).Should().Equal(roots.Select(n => n.ModelId));
    }

    [Fact]
    public void KeyboardRoute_CommitsPendingTextBeforeRefreshingOutline()
    {
        var (editor, shape) = CreateEditor();
        var session = CreateSession(editor, _ => { });
        session.SelectModel("n1");

        var result = session.ApplyKeyboardRoute(SmartArtTextPaneShortcutKey.Enter,
            FreeKeyModifiers.None, [
                new SmartArtTextPaneOutlineRow("Pending", 0, false, "n1"),
                new SmartArtTextPaneOutlineRow("Build", 0, false, "n2")]);

        result!.Applied.Should().BeTrue(result.Message);
        shape.SmartArt!.Data!.Nodes.Should().Contain(n => n.Text == "Pending");
        shape.SmartArt.Data.Nodes.Should().HaveCount(3);
        editor.Undo();
        shape.SmartArt.Data.Nodes.Should().HaveCount(2);
        shape.SmartArt.Data.Nodes.Should().Contain(n => n.Text == "Pending");
        editor.Undo();
        shape.SmartArt.Data.Nodes.Should().Contain(n => n.Text == "Plan");
    }

    [Theory]
    [InlineData(SmartArtNodeEditKind.AddSiblingAfter)]
    [InlineData(SmartArtNodeEditKind.Remove)]
    [InlineData(SmartArtNodeEditKind.MoveDown)]
    public void ImportedHierarchy3_SiblingEditsPreserveNativeGraphAcrossUndoAndReopen(SmartArtNodeEditKind kind)
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var original = shape.SmartArt!;
        static IEnumerable<SmartArtNode> Flatten(IEnumerable<SmartArtNode> nodes) =>
            nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
        var target = Flatten(original.Data!.Nodes).Single(n => n.Text == "VP Sales");
        var dataPath = original.Parts.Values.Single(p => p.ContentType.EndsWith("diagramData+xml")).PartPath;
        var originalBytes = original.Parts[dataPath].Bytes.ToArray();
        var otherParts = original.Parts.Where(p => p.Key != dataPath && p.Key != original.DrawingPartPath)
            .ToDictionary(p => p.Key, p => p.Value.Bytes.ToArray());
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        session.SelectModel(target.ModelId);

        var result = session.ApplyAction(kind);
        result.Applied.Should().BeTrue(result.Message);
        var changed = shape.SmartArt!;
        var expected = Flatten(changed.Data!.Nodes).Select(n => (n.ModelId, n.Text)).ToArray();
        changed.Parts[dataPath].Bytes.Should().NotEqual(originalBytes);
        foreach (var (key, bytes) in otherParts)
            changed.Parts[key].Bytes.Should().Equal(bytes);

        XNamespace d = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
        var graph = XDocument.Parse(Encoding.UTF8.GetString(changed.Parts[dataPath].Bytes));
        var points = graph.Descendants(d + "pt").ToDictionary(p => (string)p.Attribute("modelId")!);
        points.Values.Should().Contain(p => (string?)p.Attribute("type") == "doc");
        points.Values.Should().Contain(p => (string?)p.Attribute("type") == "pres");
        foreach (var edge in graph.Descendants(d + "cxn"))
        {
            points.Should().ContainKey((string)edge.Attribute("srcId")!);
            points.Should().ContainKey((string)edge.Attribute("destId")!);
        }
        foreach (var siblings in graph.Descendants(d + "cxn")
                     .Where(e => (string?)e.Attribute("type") == "presParOf")
                     .GroupBy(e => (string?)e.Attribute("srcId")))
            siblings.Select(e => (int)e.Attribute("srcOrd")!).Order()
                .Should().Equal(Enumerable.Range(0, siblings.Count()));
        XNamespace dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
        var cache = XDocument.Parse(Encoding.UTF8.GetString(changed.Parts[changed.DrawingPartPath!].Bytes));
        var cacheIds = cache.Descendants(dsp + "sp").Select(s => (string)s.Attribute("modelId")!).ToArray();
        cacheIds.Should().NotBeEmpty().And.OnlyHaveUniqueItems();
        foreach (var id in cacheIds)
            ((string?)points[id].Attribute("type")).Should().Be("pres");
        var parent = Flatten(changed.Data.Nodes).Single(n => n.Children.Any(c => c.ModelId == target.ModelId) ||
            (kind == SmartArtNodeEditKind.Remove && n.Children.Any(c => c.Text == "VP Engineering")));
        foreach (var (child, index) in parent.Children.Select((child, index) => (child, index)))
        {
            var edge = graph.Descendants(d + "cxn").Single(e => ((string?)e.Attribute("type") ?? "parOf") == "parOf" &&
                (string?)e.Attribute("srcId") == parent.ModelId && (string?)e.Attribute("destId") == child.ModelId);
            ((string?)edge.Attribute("srcOrd")).Should().Be(index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        var styled = points.Values.Where(p => (string?)p.Attribute("type") == "pres")
            .Select(p => p.Element(d + "prSet")).Where(p => p?.Attribute("presStyleLbl") is not null)
            .Cast<XElement>().GroupBy(p => ((string?)p.Attribute("presName"), (string?)p.Attribute("presStyleLbl")));
        foreach (var group in styled)
        {
            group.Select(p => (int)p.Attribute("presStyleIdx")!).Order().Should().Equal(Enumerable.Range(0, group.Count()));
            group.Should().OnlyContain(p => (int)p.Attribute("presStyleCnt")! == group.Count());
        }
        var logicalOrder = Flatten(changed.Data.Nodes).Select(n => n.ModelId).ToArray();
        var childStyles = styled.Where(g => g.Key == ("childText", "bgAcc1")).SelectMany(g => g)
            .Where(p => (string?)p.Attribute("presName") == "childText").ToArray();
        childStyles.OrderBy(p => (int)p.Attribute("presStyleIdx")!)
            .Select(p => (string)p.Attribute("presAssocID")!)
            .Should().Equal(logicalOrder.Where(id => childStyles.Any(p => (string?)p.Attribute("presAssocID") == id)));
        var stylePlan = SmartArtStylePlanner.Build(SmartArtFamily.Hierarchy, changed.QuickStyle, changed.Colors,
            presentation.Theme, presentation.Slides[1].ColorMapOverride);
        foreach (var properties in childStyles)
        {
            var node = Flatten(changed.Data.Nodes).Single(n => n.ModelId == (string?)properties.Attribute("presAssocID"));
            if (string.IsNullOrWhiteSpace(node.Text)) continue;
            var expectedStyle = stylePlan.GetHierarchy3RoleStyle((int)properties.Attribute("presStyleIdx")!, node.Level);
            var box = changed.FallbackShapes.Single(s => s.PlainText == node.Text);
            ((ShapeFill.Solid)box.Fill!).Color.Resolved.Should().Be(expectedStyle.Fill.Resolved);
            ((ShapeOutline.Visible)box.Outline!).Color.Resolved.Should().Be(expectedStyle.Outline.Resolved);
        }

        static (string Text, long X, long Y, long W, long H)[] Boxes(SmartArtShape art) =>
            art.FallbackShapes.Where(s => !string.IsNullOrWhiteSpace(s.PlainText))
                .OrderBy(s => s.PlainText, StringComparer.Ordinal)
                .Select(s => (s.PlainText, s.OffsetXEmu, s.OffsetYEmu, s.ExtentCxEmu, s.ExtentCyEmu)).ToArray();
        var expectedBoxes = Boxes(changed);
        if (kind == SmartArtNodeEditKind.AddSiblingAfter)
        {
            var reportBoxes = parent.Children.Select(n => expectedBoxes.Single(b => b.Text == n.Text)).ToArray();
            reportBoxes.Select(b => b.X).Distinct().Should().HaveCount(1);
            reportBoxes.Select(b => b.Y).Should().BeInAscendingOrder();
            reportBoxes.Select(b => b.Y).Should().OnlyHaveUniqueItems();
        }
        if (kind != SmartArtNodeEditKind.Remove)
        {
            changed.FallbackShapes.Where(s => s.PlainText is "VP Sales" or "VP Engineering")
                .Select(s => ((s.Fill as ShapeFill.Solid)?.Color.Resolved,
                    (s.Outline as ShapeOutline.Visible)?.Color.Resolved)).Distinct().Should().HaveCount(2,
                    "sibling style roles use their current palette positions");
        }
        editor.Undo();
        shape.SmartArt!.Parts[dataPath].Bytes.Should().Equal(originalBytes);
        editor.Redo();
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var reopened = PptxPackageReader.Read(stream).Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt).SmartArt!;
        Flatten(reopened.Data!.Nodes).Select(n => (n.ModelId, n.Text)).Should().Equal(expected);
        Boxes(reopened).Should().Equal(expectedBoxes);
        XNode.DeepEquals(cache, XDocument.Parse(Encoding.UTF8.GetString(reopened.Parts[reopened.DrawingPartPath!].Bytes)))
            .Should().BeTrue();
    }

    [Fact]
    public void ImportedHierarchy3_OutlineInsertUsesNewIdentityAndRejectsSubtreeRemoval()
    {
        var path = Path.Combine(FindWorkspaceRoot(), "tools", "FreeP.RenderCompare", "corpus", "14-smartart-live.pptx");
        var presentation = PptxPackageReader.Read(path);
        var shape = presentation.Slides[1].Shapes.First(s => s.Kind == SlideShapeKind.SmartArt);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.SelectSlide(1);
        editor.Select(shape.Id);
        var session = CreateSession(editor);
        static IEnumerable<SmartArtNode> Flatten(IEnumerable<SmartArtNode> nodes) =>
            nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
        var nodes = Flatten(shape.SmartArt!.Data!.Nodes).ToArray();
        var root = nodes.Single(n => n.Text == "CEO");
        session.SelectModel(root.ModelId);
        session.ApplyAction(SmartArtNodeEditKind.Remove).Applied.Should().BeFalse();
        Flatten(shape.SmartArt.Data.Nodes).Select(n => n.ModelId).Should().Equal(nodes.Select(n => n.ModelId));

        var rows = nodes.Select(n => new SmartArtTextPaneOutlineRow(n.Text, n.Level, n.IsAssistant, n.ModelId)).ToList();
        rows.Insert(Array.FindIndex(nodes, n => n.Text == "VP Sales") + 1,
            new SmartArtTextPaneOutlineRow("VP Operations", 1, false, null));
        var result = session.ApplyOutline(rows);
        result.Applied.Should().BeTrue(result.Message);
        var inserted = Flatten(shape.SmartArt.Data!.Nodes).Single(n => n.Text == "VP Operations");
        Guid.TryParse(inserted.ModelId, out _).Should().BeTrue();
        editor.Undo();
        Flatten(shape.SmartArt.Data!.Nodes).Select(n => n.ModelId).Should().Equal(nodes.Select(n => n.ModelId));
        editor.Redo();
        Flatten(shape.SmartArt.Data!.Nodes).Single(n => n.Text == "VP Operations").ModelId.Should().Be(inserted.ModelId);
    }

    [Fact]
    public void Refresh_ProjectsRendererReadyPaneStateAndNormalizesSelection()
    {
        var (editor, _) = CreateEditor();
        PresentationSmartArtTextPanePlan? rendered = null;
        var session = CreateSession(editor, plan => rendered = plan);

        var plan = session.Refresh();

        plan.Should().BeSameAs(rendered);
        plan.Heading.Should().Be("SmartArt Text Pane - Roadmap SmartArt");
        plan.Message.Should().Be("Rows mirror the shared SmartArt outline.");
        plan.Rows.Select(row => row.Text).Should().Equal("Plan", "Build");
        plan.SelectedModelId.Should().Be("n1");
        plan.CanApply.Should().BeTrue();
        plan.CanEditSelectedRow.Should().BeTrue();
        plan.CanToggleAssistant.Should().BeFalse();
        session.SelectedModelId.Should().Be("n1");
    }

    [Fact]
    public void OutlineAndKeyboardMutations_OwnCommitSequenceAndRemainUndoable()
    {
        var (editor, shape) = CreateEditor();
        var dirtyCount = 0;
        var canvasCount = 0;
        var hostCount = 0;
        var renderCount = 0;
        var session = CreateSession(
            editor,
            _ => renderCount++,
            () => dirtyCount++,
            () => canvasCount++,
            () => hostCount++);

        var applied = session.ApplyOutline([
            new SmartArtTextPaneOutlineRow("Discover", 0, false, "n1"),
            new SmartArtTextPaneOutlineRow("Build", 0, false, "n2")
        ]);

        applied.Applied.Should().BeTrue(applied.Message);
        shape.SmartArt!.Data!.Nodes[0].Text.Should().Be("Discover");
        session.LastDataPartRewriteResult!.Applied.Should().BeTrue();
        session.LastDrawingCacheRegenerationResult!.Applied.Should().BeTrue();
        dirtyCount.Should().Be(1);
        canvasCount.Should().Be(1);
        hostCount.Should().Be(1);
        renderCount.Should().Be(1);

        editor.Undo();
        shape.SmartArt.Data.Nodes[0].Text.Should().Be("Plan");
        editor.Redo();
        shape.SmartArt.Data.Nodes[0].Text.Should().Be("Discover");

        session.SelectModel("n1");
        var keyboard = session.ApplyKeyboardRoute(
            SmartArtTextPaneShortcutKey.Enter,
            FreeKeyModifiers.None);

        keyboard!.Applied.Should().BeTrue(keyboard.Message);
        session.LastKeyboardRoute!.RouteId.Should().Be("smartart.text-pane.enter.add-sibling-after");
        shape.SmartArt.Data.Nodes.Should().HaveCount(3);
        dirtyCount.Should().Be(2);
        canvasCount.Should().Be(2);
        hostCount.Should().Be(2);
        renderCount.Should().Be(2);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("mixed-runs")]
    [InlineData("duplicate-unidentified")]
    public void LiveLayoutTextEdit_PreservesAuthoredDrawingOrRejectsAtomically(string scenario)
    {
        var (editor, shape) = CreateEditor();
        var smartArt = shape.SmartArt!;
        smartArt.Data!.Nodes[1].Text = scenario == "duplicate-unidentified" ? "Plan" : "Build";
        var secondText = smartArt.Data.Nodes[1].Text;
        var drawing = smartArt.Parts[smartArt.DrawingPartPath!];
        string CachedShape(string id, string text, bool mixed, int x) =>
            $"<dsp:sp{(scenario == "duplicate-unidentified" ? "" : $" modelId=\"{id}\"")}>" +
            $"<dsp:spPr><a:xfrm><a:off x=\"{x}\" y=\"45\"/><a:ext cx=\"123\" cy=\"456\"/></a:xfrm></dsp:spPr>" +
            "<dsp:txBody><a:p><a:r><a:rPr b=\"1\"/><a:t>" + (mixed ? "Pl" : text) + "</a:t></a:r>" +
            (mixed ? "<a:r><a:rPr i=\"1\"/><a:t>an</a:t></a:r>" : "") + "</a:p></dsp:txBody></dsp:sp>";
        drawing.Bytes = Encoding.UTF8.GetBytes(
            "<dsp:drawing xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><dsp:spTree>" +
            CachedShape("n1", "Plan", scenario == "mixed-runs", 952500) +
            CachedShape("n2", secondText, false, 1905000) + "</dsp:spTree></dsp:drawing>");
        smartArt.FallbackShapes.AddRange(new[] { "Plan", secondText }.Select((text, index) => new SlideShape
        {
            Id = (uint)(111 + index),
            Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = DrawingShapeKind.Rectangle,
            OffsetXEmu = 952500 * (index + 1),
            OffsetYEmu = 45,
            ExtentCxEmu = 123,
            ExtentCyEmu = 456,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = text } } } } },
        }));
        var originalDrawing = drawing.Bytes.ToArray();
        var originalData = smartArt.Parts["ppt/diagrams/data1.xml"].Bytes.ToArray();
        var session = CreateSession(editor);
        var result = session.ApplyOutline([
            new SmartArtTextPaneOutlineRow("Discover", 0, false, "n1"),
            new SmartArtTextPaneOutlineRow(secondText, 0, false, "n2")
        ]);

        if (scenario != "valid")
        {
            result.Applied.Should().BeFalse();
            shape.SmartArt.Should().BeSameAs(smartArt);
            smartArt.Data.Nodes[0].Text.Should().Be("Plan");
            drawing.Bytes.Should().Equal(originalDrawing);
            smartArt.Parts["ppt/diagrams/data1.xml"].Bytes.Should().Equal(originalData);
            return;
        }

        result.Applied.Should().BeTrue(result.Message);
        var xml = Encoding.UTF8.GetString(shape.SmartArt!.Parts[smartArt.DrawingPartPath!].Bytes);
        xml.Should().Contain("x=\"952500\"").And.Contain("x=\"1905000\"")
            .And.Contain("b=\"1\"").And.Contain("Discover");
        shape.SmartArt.FallbackShapes.Select(item => item.PlainText).Should().Equal("Discover", secondText);
        shape.SmartArt.PreferPreservedDrawing.Should().BeTrue();
        // WPF and Avalonia both consume these shared compositor operations.
        var ops = SlideCompositor.Compose(editor.Presentation, editor.CurrentSlide!);
        ops.OfType<DrawOp.Shape>().Single(op => op.ShapeId == 111).BoundsDip.X.Should().Be(196);
        ops.OfType<DrawOp.Shape>().Single(op => op.ShapeId == 112).BoundsDip.X.Should().Be(296);
        editor.Undo();
        shape.SmartArt.Parts[smartArt.DrawingPartPath!].Bytes.Should().Equal(originalDrawing);
        shape.SmartArt.PreferPreservedDrawing.Should().BeFalse();
        editor.Redo();
        shape.SmartArt.PreferPreservedDrawing.Should().BeTrue();
    }

    [Fact]
    public void SmartArtGeometry_RegenerationClearsOnlyFreePProvenance()
    {
        var drawing = System.Xml.Linq.XDocument.Parse(
            "<dsp:drawing xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><dsp:spTree>" +
            "<dsp:sp><dsp:spPr><a:extLst><a:ext uri=\"other\"/></a:extLst></dsp:spPr>" +
            "<dsp:txBody/></dsp:sp></dsp:spTree></dsp:drawing>");
        SmartArtDrawingProvenance.Mark(drawing).Should().BeTrue();
        SmartArtDrawingProvenance.IsMarked(drawing).Should().BeTrue();
        SmartArtDrawingProvenance.Clear(drawing);
        SmartArtDrawingProvenance.IsMarked(drawing).Should().BeFalse();
        drawing.ToString().Should().Contain("uri=\"other\"");
    }

    [Fact]
    public void SmartArtGeometry_RoundTripRestoresOnlyUnambiguousOwnership()
    {
        foreach (var mode in new[] { "direct", "text", "presentation", "duplicate", "conflict", "unmarked" })
        {
            var (editor, shape) = CreateEditor();
            var smart = shape.SmartArt!;
            if (mode == "duplicate")
                smart.Data!.Nodes[1].Text = "Plan";
            SmartArtEditingPlanner.RewriteDataPart(smart).Applied.Should().BeTrue();
            smart.DiagramRelIds["dm"] = "rIdDm1";
            smart.DiagramRelIds["lo"] = "rIdLo1";
            smart.Parts["ppt/diagrams/layout1.xml"] = new DiagramPart
            {
                PartPath = "ppt/diagrams/layout1.xml",
                ContentType = "application/vnd.openxmlformats-officedocument.drawingml.diagramLayout+xml",
                Bytes = Encoding.UTF8.GetBytes(
                    "<dgm:layoutDef xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" " +
                    "uniqueId=\"urn:microsoft.com/office/officeart/2005/8/layout/verticalBoxList\" />")
            };
            smart.PartRels["ppt/diagrams/data1.xml"] = Encoding.UTF8.GetBytes(
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rIdDrawing1\" Type=\"http://schemas.microsoft.com/office/2007/relationships/diagramDrawing\" Target=\"drawing1.xml\" /></Relationships>");
            if (mode == "presentation")
            {
                var part = smart.Parts["ppt/diagrams/data1.xml"];
                var doc = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(part.Bytes));
                System.Xml.Linq.XNamespace d = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
                var points = doc.Root!.Element(d + "ptLst")!;
                var connections = doc.Root.Element(d + "cxnLst")!;
                foreach (var (node, id) in new[] { ("n1", "p1"), ("n2", "p2") })
                {
                    points.Add(new System.Xml.Linq.XElement(d + "pt",
                        new System.Xml.Linq.XAttribute("modelId", id), new System.Xml.Linq.XAttribute("type", "pres")));
                    connections.Add(new System.Xml.Linq.XElement(d + "cxn",
                        new System.Xml.Linq.XAttribute("modelId", "c" + id),
                        new System.Xml.Linq.XAttribute("type", "presOf"),
                        new System.Xml.Linq.XAttribute("srcId", node), new System.Xml.Linq.XAttribute("destId", id)));
                }
                part.Bytes = Encoding.UTF8.GetBytes(doc.ToString());
            }
            string Cached(string id, string text, int x)
            {
                var identity = mode is "text" or "duplicate" ? "" : $" modelId=\"{id}\"";
                return $"<dsp:sp{identity}><dsp:nvSpPr><dsp:cNvPr id=\"{x}\" name=\"node\" /></dsp:nvSpPr>" +
                    $"<dsp:spPr><a:xfrm><a:off x=\"{x * 9525}\" y=\"0\"/><a:ext cx=\"952500\" cy=\"476250\"/></a:xfrm>" +
                    "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></dsp:spPr>" +
                    $"<dsp:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>{text}</a:t></a:r></a:p></dsp:txBody></dsp:sp>";
            }
            var firstId = mode == "presentation" ? "p1" : mode == "conflict" ? "n2" : "n1";
            var secondId = mode == "presentation" ? "p2" : mode == "conflict" ? "n1" : "n2";
            var drawingXml = System.Xml.Linq.XDocument.Parse(
                "<dsp:drawing xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" " +
                "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><dsp:spTree>" +
                Cached(firstId, "Plan", 100) + Cached(secondId, mode == "duplicate" ? "Plan" : "Build", 200) +
                "</dsp:spTree></dsp:drawing>");
            if (mode != "unmarked")
                SmartArtDrawingProvenance.Mark(drawingXml).Should().BeTrue();
            smart.Parts[smart.DrawingPartPath!].Bytes = Encoding.UTF8.GetBytes(drawingXml.ToString());
            using var stream = new MemoryStream();
            PptxPackageWriter.Write(editor.Presentation, stream);
            stream.Position = 0;
            var reloaded = PptxPackageReader.Read(stream);
            var restored = reloaded.Slides[0].Shapes.Single(item => item.Kind == SlideShapeKind.SmartArt).SmartArt!;
            restored.PreferPreservedDrawing.Should().Be(mode is "direct" or "text" or "presentation", mode);
            if (restored.PreferPreservedDrawing)
            {
                var ops = SlideCompositor.Compose(reloaded, reloaded.Slides[0]).OfType<DrawOp.Shape>();
                ops.Single(op => op.ShapeId == 100).BoundsDip.X.Should().Be(196);
            }
        }
    }

    [Fact]
    public void SmartArtGeometry_BothHostCanvasesConsumeSharedCompositor()
    {
        var root = FindWorkspaceRoot();
        foreach (var renderer in new[] { "FreeP.App.Rendering.Wpf", "FreeP.App.Rendering.Avalonia" })
        {
            var canvas = File.ReadAllText(Path.Combine(root, "freep", renderer, "SlideCanvas.cs"));
            canvas.Should().Contain("SlideCompositor.Compose(");
        }
    }

    [Fact]
    public void PictureAndAssistantMutations_UseSelectedModelAndRefreshThePane()
    {
        var (pictureEditor, pictureShape) = CreateEditor(pictureLayout: true);
        var pictureRenderCount = 0;
        var pictureSession = CreateSession(pictureEditor, _ => pictureRenderCount++);
        pictureSession.SelectModel("n1");

        var replaced = pictureSession.ApplyPicture([9, 8, 7, 6], "image/png");
        var cleared = pictureSession.ClearPicture();

        replaced.Applied.Should().BeTrue(replaced.Message);
        cleared.Applied.Should().BeTrue(cleared.Message);
        pictureShape.SmartArt!.Data!.Nodes[0].Picture.Should().BeNull();
        pictureRenderCount.Should().Be(2);

        var (hierarchyEditor, hierarchyShape) = CreateEditor(hierarchy: true);
        var hierarchyRenderCount = 0;
        var hierarchySession = CreateSession(hierarchyEditor, _ => hierarchyRenderCount++);
        hierarchySession.SelectModel("n2");

        var toggled = hierarchySession.ToggleAssistant();

        toggled.Applied.Should().BeTrue(toggled.Message);
        hierarchyShape.SmartArt!.Data!.Nodes[0].Children.Single().IsAssistant.Should().BeTrue();
        hierarchyRenderCount.Should().Be(1);
        hierarchyEditor.Undo();
        hierarchyShape.SmartArt.Data.Nodes[0].Children.Single().IsAssistant.Should().BeFalse();
    }

    [Fact]
    public void MainWindowSourceGuards_KeepSmartArtSemanticsInPresentationSession()
    {
        var root = FindWorkspaceRoot();
        var wpf = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Host", "MainWindow.cs"));
        var avalonia = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Avalonia", "MainWindow.cs"));

        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain(
                "private readonly PresentationSmartArtTextPaneSession _smartArtTextPaneSession;");
            source.Should().Contain("_smartArtTextPaneSession.ApplyOutline(ReadSmartArtTextPaneRows())");
            source.Should().Contain("_smartArtTextPaneSession.ApplyKeyboardRoute(key, modifiers, ReadSmartArtTextPaneRows())");
            source.Should().Contain("_smartArtTextPaneSession.ApplyPicture(imageBytes, contentType)");
            source.Should().Contain("_smartArtTextPaneSession.ToggleAssistant()");
            source.Should().Contain("RenderSmartArtTextPane(PresentationSmartArtTextPanePlan plan)");
            source.Should().Contain("BuildSmartArtTextPaneRow(SmartArtNodeOutlineItem item)");
            source.Should().Contain("TryMapSmartArtTextPaneKey(");
            source.Should().NotContain("SmartArtEditingPlanner.ApplyTextPaneOutline(");
            source.Should().NotContain("SmartArtEditingPlanner.PlanTextPaneKeyboardRoute(");
            source.Should().NotContain("SmartArtEditingPlanner.RewriteDataPart(");
            source.Should().NotContain("SmartArtEditingPlanner.RegenerateDrawingCache(");
            source.Should().NotContain("SmartArtEditingPlanner.SynchronizePreservedDrawingText(");
            source.Should().NotContain("Editor.EditSmartArt(");
            source.Should().NotContain("Editor.ReplaceSmartArtNodePicture(");
            source.Should().NotContain("Editor.ClearSmartArtNodePicture(");
            source.Should().NotContain("Editor.ToggleSmartArtAssistant(");
            source.Should().NotContain("private bool CommitSmartArtTextPaneMutation(");
        }
    }

    private static PresentationSmartArtTextPaneSession CreateSession(
        EditingSession editor,
        Action<PresentationSmartArtTextPanePlan>? render = null,
        Action? markDirty = null,
        Action? refreshCanvas = null,
        Action? updateHost = null)
    {
        return new PresentationSmartArtTextPaneSession(
            () => editor,
            new PresentationSmartArtTextPaneSessionCallbacks(
                markDirty ?? (() => { }),
                refreshCanvas ?? (() => { }),
                updateHost ?? (() => { }),
                render ?? (_ => { })));
    }

    private static (EditingSession Editor, SlideShape Shape) CreateEditor(
        bool hierarchy = false,
        bool pictureLayout = false)
    {
        var presentation = Presentation.CreateEmpty();
        var data = new SmartArtData
        {
            Family = hierarchy ? SmartArtFamily.Hierarchy : SmartArtFamily.List,
            LayoutUniqueId = hierarchy
                ? "urn:microsoft.com/office/officeart/2005/8/layout/orgChart"
                : pictureLayout
                    ? "urn:microsoft.com/office/officeart/2005/8/layout/pictureCaptionList"
                    : "urn:microsoft.com/office/officeart/2005/8/layout/verticalBoxList",
            IsLiveLayoutSupported = true
        };
        var first = new SmartArtNode { ModelId = "n1", Text = "Plan", Level = 0 };
        var second = new SmartArtNode { ModelId = "n2", Text = "Build", Level = hierarchy ? 1 : 0 };
        if (hierarchy)
            first.Children.Add(second);
        else
            data.Nodes.Add(second);
        data.Nodes.Insert(0, first);

        var smartArt = new SmartArtShape
        {
            Data = data,
            DrawingPartPath = "ppt/diagrams/drawing1.xml"
        };
        smartArt.Parts["ppt/diagrams/data1.xml"] = new DiagramPart
        {
            PartPath = "ppt/diagrams/data1.xml",
            ContentType = "application/vnd.openxmlformats-officedocument.drawingml.diagramData+xml",
            Bytes = Encoding.UTF8.GetBytes(
                "<dgm:dataModel xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" />")
        };
        smartArt.Parts["ppt/diagrams/drawing1.xml"] = new DiagramPart
        {
            PartPath = "ppt/diagrams/drawing1.xml",
            ContentType = "application/vnd.ms-office.drawingml.diagramDrawing+xml",
            Bytes = Encoding.UTF8.GetBytes(
                "<dsp:drawing xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" />")
        };

        var shape = new SlideShape
        {
            Id = 970,
            Name = "Roadmap SmartArt",
            Kind = SlideShapeKind.SmartArt,
            OffsetXEmu = 914_400,
            OffsetYEmu = 457_200,
            ExtentCxEmu = 4_572_000,
            ExtentCyEmu = 2_743_200,
            SmartArt = smartArt
        };
        presentation.Slides[0].Shapes.Add(shape);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.Select(shape.Id);
        return (editor, shape);
    }

    private static string FindWorkspaceRoot() =>
        TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
}
