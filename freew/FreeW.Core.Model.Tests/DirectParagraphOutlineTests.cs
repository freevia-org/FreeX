namespace FreeW.Core.Model.Tests;

public sealed class DirectParagraphOutlineTests
{
    [Theory]
    [InlineData(0, 1)] [InlineData(3, 4)] [InlineData(8, 9)] [InlineData(9, null)]
    public void CustomNamedParagraphUsesDirectHeadingOrBodyWithoutChangingItsStyle(int raw, int? expected)
    {
        var document = Document(); var p = Paragraph("source", raw); document.Blocks.Add(p);
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().Be(expected);
        ParagraphStyleCascade.Resolve(document, p).OutlineLevel.Should().Be(raw);
        p.Formatting.OutlineLevel.Should().Be(raw); p.StyleId.Should().Be("Custom");
        document.Styles["Custom"].OutlineLevel.Should().Be(1);
    }

    [Theory]
    [InlineData("Heading1", 1)] [InlineData("Heading9", 9)]
    public void WordBuiltInStyleIgnoresOutlineOverrideButRawTransportRemainsAvailable(string id, int expected)
    {
        var document = new TextDocument(); var p = new Paragraph("Word exception")
            { StyleId = id, Formatting = ParagraphFormatting.Default with { OutlineLevel = 9 } };
        document.Blocks.Add(p);
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().Be(expected);
        ParagraphStyleCascade.Resolve(document, p).OutlineLevel.Should().Be(expected - 1);
        p.Formatting.OutlineLevel.Should().Be(9);
    }

    [Fact]
    public void AuthoredStyleBodyValueStopsBasedOnAndDefaultHeadingInheritance()
    {
        var document = Document(); document.DefaultParagraph = ParagraphFormatting.Default with { OutlineLevel = 0 };
        document.Styles["BodyChild"] = new DocumentStyle { Id = "BodyChild", Name = "Body child", BasedOnStyleId = "Custom", OutlineLevel = 9 };
        var p = new Paragraph("body") { StyleId = "BodyChild" }; document.Blocks.Add(p);
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().BeNull();
        ParagraphStyleCascade.Resolve(document, p).OutlineLevel.Should().Be(9);
        p.Formatting.OutlineLevel.Should().BeNull();
    }

    [Fact]
    public void DocumentDefaultAndNamedDefaultUsePresenceWithoutTurningLegacyTitleIntoAWordOutlineValue()
    {
        var document = new TextDocument { DefaultParagraph = ParagraphFormatting.Default with { OutlineLevel = 4 } };
        var p = new Paragraph("unstyled");
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().Be(5); p.Formatting.OutlineLevel.Should().BeNull();
        document.Styles.Add("DefaultNamed", new DocumentStyle { Id = "DefaultNamed", Name = "Default named", IsDefault = true, OutlineLevel = 9 });
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().BeNull();
        var title = new Paragraph("legacy UI title") { StyleId = "Title" };
        ParagraphOutlineResolver.ResolveLevel(title).Should().BeNull("Title's legacy UI classification is not authored Word outline metadata");
        ParagraphOutlineResolver.ResolveValue(title).Should().BeNull();
        DocumentOutline.TryGetLevel("Title", out var legacyUiLevel).Should().BeTrue();
        legacyUiLevel.Should().Be(0, "the separate string-only compatibility helper retains its historical UI contract");
    }

    [Theory]
    [InlineData("Title")]
    [InlineData("Heading10")]
    [InlineData("heading1")]
    [InlineData("HEADING1")]
    public void NamesAndCaseDistinctIdsNeedRealOutlineMetadataInsteadOfLegacyHeuristics(string id)
    {
        var d = new TextDocument();
        var style = new DocumentStyle { Id = id, Name = "Custom display name" }; d.Styles.Add(id, style);
        var p = new Paragraph("source") { StyleId = id }; d.Blocks.Add(p);
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().BeNull();
        ParagraphStyleCascade.Resolve(d, p).OutlineLevel.Should().BeNull();
        DocumentOutline.Of(d).Should().BeEmpty();

        d.DefaultParagraph = ParagraphFormatting.Default with { OutlineLevel = 1 };
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().Be(2, "authored defaults, not spelling, supply the level");
        style.Paragraph = ParagraphFormatting.Default with { OutlineLevel = 4 };
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().Be(5, "an actual style property is a valid heading source for every ID");
        p.Formatting = ParagraphFormatting.Default with { OutlineLevel = 9 };
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().BeNull("case-distinct custom IDs do not inherit an undocumented Word exception");
        p.Formatting.OutlineLevel.Should().Be(9);
        p.Formatting = ParagraphFormatting.Default with { OutlineLevel = 0 };
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().Be(1);
        p.Formatting = ParagraphFormatting.Default;
        style.Paragraph = ParagraphFormatting.Default with { OutlineLevel = 9 };
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().BeNull();
        p.StyleId.Should().Be(id); style.Name.Should().Be("Custom display name");
    }

    [Fact]
    public void OutlineIncludesOnlyActualHeadingNodesSharingTheSameCommonStyle()
    {
        var document = Document(); document.Blocks.Add(Paragraph("ordinary", 9));
        document.Blocks.Add(Paragraph("two", 1)); document.Blocks.Add(Paragraph("four", 3));
        DocumentOutline.Of(document).Select(e => (e.Text, e.Level)).Should().Equal(("two", 2), ("four", 4));
        OutlineViewModel.Build(document).Select(row => row.IsHeading).Should().Equal(false, true, true);
        var toc = TableOfContents.Build(document);
        toc.Should().Contain(p => p.PlainText.Contains("two", StringComparison.Ordinal));
        toc.Should().Contain(p => p.PlainText.Contains("four", StringComparison.Ordinal));
        toc.Should().NotContain(p => p.PlainText.Contains("ordinary", StringComparison.Ordinal));
        document.Styles["Custom"].OutlineLevel.Should().Be(1);
    }

    [Fact]
    public void OutlineActionOnCustomBodyPreservesNamedIdentityAndRawFieldsThroughUndoRedo()
    {
        var document = Document(); var p = Paragraph("literal", 9);
        p.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); document.Blocks.Add(p);
        var runs = p.Runs.ToArray(); var previous = p.Formatting; var bus = new DocumentCommandBus(new Context(document));
        OutlineMutationCoordinator.Demote(bus, document, 0).Should().BeTrue();
        p.StyleId.Should().Be("Custom"); p.Formatting.OutlineLevel.Should().Be(0);
        ParagraphOutlineResolver.ResolveLevel(p, document).Should().Be(1);
        bus.Undo().Should().BeTrue(); p.Formatting.Should().Be(previous); p.StyleId.Should().Be("Custom");
        bus.Redo().Should().BeTrue(); p.Formatting.OutlineLevel.Should().Be(0);
        p.Runs.Should().Equal(runs); p.Runs.Last().Text.Should().Be("cached-source");
        p.Runs.Last().FieldKind.Should().Be(RunFieldKind.PageNumber);
        OutlineMutationCoordinator.SetHeadingLevel(bus, document, 0, 1).Should().BeFalse("an unchanged level must not freeze inherited properties or create history");
    }

    [Fact]
    public void DocumentAwareSubtreeMoveRecognizesCustomStyleHeadingsAndExplicitBodyNodes()
    {
        var document = Document(); var first = Paragraph("first", 0); var body = Paragraph("body", 9);
        var child = Paragraph("child", 1); var second = Paragraph("second", 0);
        document.Blocks.AddRange([first, body, child, second]);
        OutlineTools.SubtreeRange(document, 0).Should().Be((0, 3));
        var bus = new DocumentCommandBus(new Context(document));
        OutlineMutationCoordinator.MoveHeading(bus, document, 0, moveUp: false).WasMoved.Should().BeTrue();
        document.Blocks.Should().Equal(second, first, body, child);
        bus.Undo().Should().BeTrue(); document.Blocks.Should().Equal(first, body, child, second);
    }

    [Fact]
    public void RealParagraphClonerAndSplitKeepDirectOutlineAndNamedStyle()
    {
        var source = Paragraph("alpha beta", 9); var copied = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        var tail = RevisionEditPlanner.SplitParagraph(copied, 6);
        foreach (var p in new[] { source, copied, tail })
        { p.Formatting.OutlineLevel.Should().Be(9); p.StyleId.Should().Be("Custom"); }
        source.PlainText.Should().Be("alpha beta"); copied.PlainText.Should().Be("alpha "); tail.PlainText.Should().Be("beta");
    }

    [Fact]
    public void SequenceChapterResetUsesActualDirectHeadingsAndSkipsTheSharedStyleBodyNode()
    {
        var d = new TextDocument(); d.Styles["Custom"] = new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 0 };
        Paragraph Counter() { var p = new Paragraph(); p.Runs.Add(Run.ComplexFieldRun(" SEQ Figure \\s 1 ", "?")); return p; }
        d.Blocks.Add(Counter()); d.Blocks.Add(Paragraph("ordinary", 9)); d.Blocks.Add(Counter());
        d.Blocks.Add(Paragraph("chapter", 0)); d.Blocks.Add(Counter());
        ComplexFieldEngine.Recompute(d, 0, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(d, 2, 0).Should().Be("2");
        ComplexFieldEngine.Recompute(d, 4, 0).Should().Be("1");
        d.Styles["Custom"].OutlineLevel.Should().Be(0);
        ((Paragraph)d.Blocks[1]).Formatting.OutlineLevel.Should().Be(9);
    }

    private static TextDocument Document()
    {
        var d = new TextDocument(); d.Styles.Add("Custom", new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1 }); return d;
    }
    private static Paragraph Paragraph(string text, int outline) => new(text)
        { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = outline } };
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
