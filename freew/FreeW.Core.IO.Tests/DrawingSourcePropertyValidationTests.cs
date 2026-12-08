namespace FreeW.Core.IO.Tests;

public sealed class DrawingSourcePropertyValidationTests
{
    [Theory]
    [InlineData("body")] [InlineData("header")] [InlineData("nested-footer")]
    public void InvalidTypedAnchorRefusesBeforeAnyOutputBytes(string surface)
    {
        var shape = new Shape(ShapeKind.TextBox, 90, 40)
        { TextBodyProperties = new ShapeTextBodyProperties(Anchor: (ShapeTextAnchor)999) };
        shape.TextParagraphs.Add(new Paragraph("TEXT")); var paragraph = new Paragraph();
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        if (surface == "nested-footer")
        {
            var inner = Group(shape); var outer = Group(inner); paragraph.Runs.Add(Run.FromDrawingGroup(outer));
            document.Footer = new HeaderFooter { Paragraphs = { paragraph } };
        }
        else
        {
            paragraph.Runs.Add(Run.FromShape(shape));
            if (surface == "body") document.Blocks.Add(paragraph);
            else document.Header = new HeaderFooter { Paragraphs = { paragraph } };
        }
        using var output = new MemoryStream(); output.Write([9, 8, 7]); output.Position = 1;
        Action write = () => DocxWriter.Write(document, output);
        write.Should().Throw<InvalidDataException>(); output.ToArray().Should().Equal(9, 8, 7);
        shape.TextBodyProperties!.Anchor.Should().Be((ShapeTextAnchor)999); shape.PlainText.Should().Be("TEXT");
    }

    [Fact]
    public void PublicHeaderFooterCloneKeepsImmutableNamesAndBodyValuesWithoutSharingMutableOwners()
    {
        var shape = new Shape(ShapeKind.TextBox, 90, 40)
        {
            NonVisualNames = new("outer", "shape"),
            TextBodyProperties = new(0, 45720, null, 0, ShapeTextAnchor.Center, false),
        };
        shape.TextParagraphs.Add(new Paragraph("TEXT"));
        var image = new InlineImage([1, 2, 3], 12, 12) { NonVisualNames = new(null, "picture") };
        var group = Group(shape); group.Children[1] = image; group.NonVisualNames = new("container", "group");
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromDrawingGroup(group));
        var original = new HeaderFooter { Paragraphs = { paragraph } };
        var clone = DocumentModelCloner.CloneHeaderFooter(original, RevisionClonePolicy.Preserve)!;
        var copiedGroup = clone.Paragraphs[0].Runs[0].DrawingGroup!; copiedGroup.Should().NotBeSameAs(group);
        copiedGroup.NonVisualNames.Should().Be(group.NonVisualNames);
        var copiedShape = (Shape)copiedGroup.Children[0]; copiedShape.Should().NotBeSameAs(shape);
        copiedShape.NonVisualNames.Should().Be(shape.NonVisualNames); copiedShape.TextBodyProperties.Should().Be(shape.TextBodyProperties);
        var copiedImage = (InlineImage)copiedGroup.Children[1]; copiedImage.Should().NotBeSameAs(image);
        copiedImage.NonVisualNames.Should().Be(image.NonVisualNames);
        copiedShape.NonVisualNames = new("changed", "changed");
        copiedShape.TextBodyProperties = copiedShape.TextBodyProperties! with { LeftInsetEmu = 999 };
        copiedImage.NonVisualNames = new(null, "changed"); copiedGroup.NonVisualNames = new("changed", "changed");
        shape.NonVisualNames.Should().Be(new DrawingNonVisualNames("outer", "shape"));
        shape.TextBodyProperties!.LeftInsetEmu.Should().Be(0); shape.TextBodyProperties!.AnchorCenter.Should().BeFalse();
        image.NonVisualNames.Should().Be(new DrawingNonVisualNames(null, "picture"));
        group.NonVisualNames.Should().Be(new DrawingNonVisualNames("container", "group"));
    }
    [Fact]
    public void SyntheticGroupDecoderContainersDoNotBecomeAuthoredNameRoles()
    {
        var shape = new Shape(ShapeKind.TextBox, 90, 40) { NonVisualNames = new(null, "Leaf Ψ") };
        shape.TextParagraphs.Add(new Paragraph("TEXT"));
        var inner = Group(shape); inner.NonVisualNames = new(null, "Inner Ω");
        var outer = Group(inner); outer.NonVisualNames = new("Outer Δ", "Object Ж");
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromDrawingGroup(outer));
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        document.Header = new HeaderFooter { Paragraphs = { paragraph } };
        using var encoded = new MemoryStream(); DocxFileAdapter.Docx().Save(document, encoded); encoded.Position = 0;
        var imported = DocxFileAdapter.Docx().Load(encoded).Header!.Paragraphs[0].Runs[0].DrawingGroup!;
        imported.NonVisualNames.Should().Be(new DrawingNonVisualNames("Outer Δ", "Object Ж"));
        var importedInner = (DrawingGroup)imported.Children[0];
        importedInner.NonVisualNames.Should().Be(new DrawingNonVisualNames(null, "Inner Ω"));
        ((Shape)importedInner.Children[0]).NonVisualNames.Should().Be(new DrawingNonVisualNames(null, "Leaf Ψ"));
    }

    private static DrawingGroup Group(object first)
    {
        var group = new DrawingGroup(); group.Children.Add(first); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12)); group.ChildOffsets.Add((100, 0)); return group;
    }
}
