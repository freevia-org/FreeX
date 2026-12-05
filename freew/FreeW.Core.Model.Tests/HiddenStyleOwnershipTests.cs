namespace FreeW.Core.Model.Tests;

public sealed class HiddenStyleOwnershipTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
        public string? RevisionAuthor => null;
    }

    [Fact]
    public void ModifyAndCatalogUndoKeepNativeHiddenMetadataAndTheSameRelationships()
    {
        var document = Source();
        var original = document.Styles["hidden"];
        var command = new StyleCatalogCommand("Modify Style", target =>
            StyleManager.ModifyStyle(target, "hidden", name: "Renamed internal format", run: new RunFormatting { Italic = true }));
        var context = new Context(document);

        command.Apply(context);
        document.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        document.Styles["hidden"].Run.Italic.Should().BeTrue();
        command.Revert(context);
        document.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        document.Styles["hidden"].Name.Should().Be(original.Name);
        document.Styles["hidden"].Paragraph.Should().Be(original.Paragraph);
        command.Apply(context);
        document.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        document.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
        document.Styles["visible"].NextStyleId.Should().Be("hidden");
        original.Name.Should().Be("Internal paragraph format");
        original.Run.Italic.Should().BeFalse();
    }

    [Fact]
    public void MergeKeepsHiddenAncestorsAndTheirVisibleReferencingStyle()
    {
        var source = Source();
        var target = new TextDocument();

        var inserted = DocumentMerge.Merge(target, 0, source).Single().Should().BeOfType<Paragraph>().Which;

        inserted.StyleId.Should().Be("visible");
        target.Styles["visible"].HiddenFromUi.Should().BeFalse();
        target.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
        target.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        ParagraphStyleCascade.Resolve(target, inserted).IndentLeftPt.Should().Be(18);
        target.Styles["hidden"].Should().NotBeSameAs(source.Styles["hidden"]);
        source.Styles["hidden"].HiddenFromUi.Should().BeTrue();
    }

    [Fact]
    public void CompareNameDisambiguationKeepsAnOriginalHiddenStyleHidden()
    {
        var original = Source();
        var revised = new TextDocument();
        revised.Blocks.Add(new Paragraph("replacement"));
        revised.Styles["other"] = new DocumentStyle { Id = "other", Name = original.Styles["hidden"].Name };

        var result = DocumentCompare.Compare(original, revised, "test-editor", "2026-01-01T00:00:00Z");

        result.Styles["hidden"].Name.Should().NotBe(original.Styles["hidden"].Name);
        result.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        result.Styles["other"].HiddenFromUi.Should().BeFalse();
        result.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
        original.Styles["hidden"].Name.Should().Be("Internal paragraph format");
    }

    private static TextDocument Source()
    {
        var document = new TextDocument();
        document.Styles["hidden"] = new DocumentStyle
        {
            Id = "hidden", Name = "Internal paragraph format", HiddenFromUi = true,
            Paragraph = new ParagraphFormatting { IndentLeftPt = 18, IndentLeftIsSet = true },
        };
        document.Styles["visible"] = new DocumentStyle
        { Id = "visible", Name = "Visible paragraph", BasedOnStyleId = "hidden", NextStyleId = "hidden" };
        document.Blocks.Add(new Paragraph("source") { StyleId = "visible" });
        return document;
    }
}
