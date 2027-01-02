using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class LinkedTextBoxFlowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalLineMayUseTrailingLeadingWithoutAdvancingToNextFrame(bool unequalWidths)
    {
        var (doc, owner, next) = Chain();
        owner.TextParagraphs[0].Runs[0].Text = string.Join(" ", Enumerable.Repeat("word", 6));
        var story = LinkedTextBoxFlowPlanner.BuildTextPlan(owner, doc)! with { LinkedFrame = null };
        var frame = new LinkedTextBoxFramePlan(0, [106.67, 106.67], 0, 0)
        {
            WidthsDip = [32, unequalWidths ? 36 : 32]
        };
        DrawingObjectTextLayoutPlan Layout(int index) => LinkedTextBoxFlowPlanner.Layout(
            story, frame with { FrameIndex = index }, index == 0 ? 32 : frame.WidthsDip[1], 106.67,
            (s, _) => s.Length * 5, _ => 20, defaultFontSizePt: 9);

        Layout(0).Lines.Should().HaveCount(5);
        Layout(1).Lines.Should().HaveCount(1);
        Layout(1).CaretStops.First().Offset.Should().Be(25);
    }

    [Fact]
    public void OriginalView_RestoresParagraphStyleAndFormattingInEveryLinkedFrame()
    {
        var (doc, owner, next) = Chain();
        doc.Styles["Old"] = new DocumentStyle
        {
            Id = "Old", Name = "Old", Run = new RunFormatting { Bold = true }
        };
        doc.Styles["New"] = new DocumentStyle
        {
            Id = "New", Name = "New", Run = new RunFormatting { Italic = true }
        };
        var paragraph = owner.TextParagraphs[0];
        paragraph.StyleId = "New";
        paragraph.Formatting = new ParagraphFormatting { Alignment = TextAlignment.Right, AlignmentIsSet = true };
        paragraph.ParagraphFormatRevision = new(
            new ParagraphFormatting { Alignment = TextAlignment.Center, AlignmentIsSet = true }, "Alice", null)
        {
            HasPreviousStyleId = true, PreviousStyleId = "Old"
        };
        foreach (var frame in new[] { owner, next })
        {
            var original = LinkedTextBoxFlowPlanner.BuildTextPlan(frame, doc, new(ReviewDisplayMode.Original))!;
            var current = LinkedTextBoxFlowPlanner.BuildTextPlan(frame, doc, new(ReviewDisplayMode.NoMarkup))!;
            original.Paragraphs[0].Alignment.Should().Be(TextAlignment.Center);
            original.Paragraphs[0].Runs[0].Formatting.Bold.Should().BeTrue();
            original.Paragraphs[0].Runs[0].Formatting.Italic.Should().BeFalse();
            current.Paragraphs[0].Alignment.Should().Be(TextAlignment.Right);
            current.Paragraphs[0].Runs[0].Formatting.Italic.Should().BeTrue();
        }
        paragraph.StyleId.Should().Be("New");
        paragraph.Formatting.Alignment.Should().Be(TextAlignment.Right);
    }

    [Fact]
    public void LinkedStory_ResolvesParagraphAndCharacterStylesBeforeDirectFormatting()
    {
        var (doc, owner, next) = Chain();
        doc.DefaultRun = new RunFormatting { FontFamily = "Calibri", FontSizePt = 11 };
        doc.Styles["Box"] = new DocumentStyle
        {
            Id = "Box", Name = "Box", Run = new RunFormatting { Bold = true, FontSizePt = 16 },
            Paragraph = new ParagraphFormatting { Alignment = TextAlignment.Center, AlignmentIsSet = true }
        };
        doc.Styles["Em"] = new DocumentStyle
        {
            Id = "Em", Name = "Em", Run = new RunFormatting { Italic = true, ColorHex = "#4472C4" }
        };
        var paragraph = owner.TextParagraphs[0];
        paragraph.StyleId = "Box";
        var run = paragraph.Runs[0];
        run.StyleId = "Em";
        run.Formatting = new RunFormatting { FontSizePt = 18, ExplicitlyOff = RunToggleOverrides.Bold };

        foreach (var frame in new[] { owner, next })
        {
            var plan = LinkedTextBoxFlowPlanner.BuildTextPlan(frame, doc)!;
            var projected = plan.Paragraphs[0];
            projected.Alignment.Should().Be(TextAlignment.Center);
            var format = projected.Runs[0].Formatting;
            format.FontFamily.Should().Be("Calibri");
            format.FontSizePt.Should().Be(18);
            format.Bold.Should().BeFalse();
            format.Italic.Should().BeTrue();
            format.ColorHex.Should().Be("#4472C4");
        }
        run.Formatting.FontFamily.Should().BeNull();
    }

    [Theory]
    [InlineData(ReviewDisplayMode.AllMarkup, "oldnew")]
    [InlineData(ReviewDisplayMode.SimpleMarkup, "new")]
    [InlineData(ReviewDisplayMode.NoMarkup, "new")]
    [InlineData(ReviewDisplayMode.Original, "old")]
    public void ReviewModes_ProjectLinkedStoryWithoutChangingSource(ReviewDisplayMode mode, string expected)
    {
        var (doc, owner, next) = Chain();
        var paragraph = owner.TextParagraphs[0];
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run("old") { Revision = RevisionKind.Deleted, RevisionAuthor = "Alice" });
        paragraph.Runs.Add(new Run("new") { Revision = RevisionKind.Inserted, RevisionAuthor = "Bob" });
        var policy = new ReviewDisplayPolicy(mode);
        var first = LinkedTextBoxFlowPlanner.BuildTextPlan(owner, doc, policy)!;
        var continuation = LinkedTextBoxFlowPlanner.BuildTextPlan(next, doc, policy)!;

        first.Text.Should().Be(expected);
        continuation.Text.Should().Be(expected);
        first.Paragraphs[0].Runs.Select(r => r.RunIndex).Should().Equal(0, 1);
        paragraph.PlainText.Should().Be("oldnew");
        if (mode == ReviewDisplayMode.AllMarkup)
        {
            first.Paragraphs[0].Runs[0].Formatting.Strikethrough.Should().BeTrue();
            first.Paragraphs[0].Runs[1].Formatting.Underline.Should().BeTrue();
        }
    }

    [Fact]
    public void OriginalView_UsesPreviousFormattingWithoutMutatingTheRun()
    {
        var (doc, owner, _) = Chain();
        var run = owner.TextParagraphs[0].Runs[0];
        run.Formatting = RunFormatting.Default with { Bold = true };
        run.FormatRevision = new(RunFormatting.Default with { Italic = true }, "Alice", null);
        var plan = LinkedTextBoxFlowPlanner.BuildTextPlan(owner, doc, new(ReviewDisplayMode.Original))!;
        plan.Paragraphs[0].Runs[0].Formatting.Bold.Should().BeFalse();
        plan.Paragraphs[0].Runs[0].Formatting.Italic.Should().BeTrue();
        run.Formatting.Bold.Should().BeTrue();
    }

    private static (TextDocument Document, Shape Owner, Shape Next) Chain()
    {
        var owner = Shape.TextBoxWith("one\ntwo\nthree", 75, 18);
        owner.TextBoxStoryId = 7;
        owner.Placement = new() { Wrapping = ImageWrapping.Square };
        var next = new Shape(ShapeKind.TextBox, 75, 18)
        {
            LinkedTextBox = new(7, 1), Placement = new() { Wrapping = ImageWrapping.Square }
        };
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromShape(owner));
        paragraph.Runs.Add(Run.FromShape(next));
        doc.Blocks.Add(paragraph);
        return (doc, owner, next);
    }

    [Fact]
    public void Flow_UsesSourceOffsetsAcrossFramesAndReflowsAfterEdit()
    {
        var (doc, owner, next) = Chain();
        DrawingObjectTextLayoutPlan Layout(Shape shape) => DrawingObjectTextLayoutPlanner.LayoutPlan(
            LinkedTextBoxFlowPlanner.BuildTextPlan(shape, doc)!, 100, 24,
            (s, _) => s.Length * 5, _ => 12);
        var first = Layout(owner);
        var second = Layout(next);
        string.Concat(first.Glyphs.Select(g => g.Text)).Should().Be("one");
        string.Concat(second.Glyphs.Select(g => g.Text)).Should().Be("two");
        second.CaretStops.First().Offset.Should().Be(4);
        LinkedTextBoxFlowPlanner.BuildTextPlan(next, doc)!.LinkedFrame!.OwnerRunIndex.Should().Be(0);
        owner.TextParagraphs[0].Runs[0].Text = "new\nnext";
        string.Concat(Layout(next).Glyphs.Select(g => g.Text)).Should().Be("next");
    }

    [Fact]
    public void RotatedFrames_UseLogicalTextDimensionsAndSourceOffsets()
    {
        foreach (var direction in new[] { ShapeTextDirection.Rotate90, ShapeTextDirection.Rotate270 })
        {
            var (doc, owner, next) = Chain();
            owner.TextDirection = next.TextDirection = direction;
            owner.WidthPt = next.WidthPt = 18;
            owner.HeightPt = 30;
            next.HeightPt = 100;
            owner.TextParagraphs[0].Runs[0].Text = "one two three four";

            DrawingObjectTextLayoutPlan Layout(Shape shape) => DrawingObjectTextLayoutPlanner.LayoutPlan(
                LinkedTextBoxFlowPlanner.BuildTextPlan(shape, doc)!, shape.HeightPt * 96 / 72, shape.WidthPt * 96 / 72,
                (s, _) => s.Length * 5, _ => 12);

            string.Concat(Layout(owner).Glyphs.Select(g => g.Text)).Should().Be("one ");
            var continuation = Layout(next);
            string.Concat(continuation.Glyphs.Select(g => g.Text)).Should().Be("two three four");
            continuation.CaretStops.First().Offset.Should().Be(4);
            next.TextDirection = (ShapeTextDirection)99;
            LinkedTextBoxStory.Resolve(doc, next).Should().BeNull();
        }
    }

    [Fact]
    public void MixedDirections_UseEachFramesOwnLogicalSizeAndRenderingDirection()
    {
        var (doc, owner, next) = Chain();
        owner.WidthPt = 30;
        owner.HeightPt = 18;
        next.WidthPt = 18;
        next.HeightPt = 50;
        next.TextDirection = ShapeTextDirection.Rotate90;
        var last = new Shape(ShapeKind.TextBox, 18, 80)
        {
            LinkedTextBox = new(7, 2), TextDirection = ShapeTextDirection.Rotate270,
            Placement = new() { Wrapping = ImageWrapping.Square }
        };
        doc.Paragraphs.Single().Runs.Add(Run.FromShape(last));

        DrawingObjectTextLayoutPlan Layout(Shape shape)
        {
            var plan = LinkedTextBoxFlowPlanner.BuildTextPlan(shape, doc)!;
            plan.Direction.Should().Be(shape.TextDirection);
            var rotated = shape.TextDirection != ShapeTextDirection.Horizontal;
            return DrawingObjectTextLayoutPlanner.LayoutPlan(plan,
                (rotated ? shape.HeightPt : shape.WidthPt) * 96 / 72,
                (rotated ? shape.WidthPt : shape.HeightPt) * 96 / 72,
                (s, _) => s.Length * 5, _ => 12);
        }

        string.Concat(Layout(owner).Glyphs.Select(g => g.Text)).Should().Be("one");
        var middle = Layout(next);
        string.Concat(middle.Glyphs.Select(g => g.Text)).Should().Be("two");
        middle.CaretStops.First().Offset.Should().Be(4);
        var end = Layout(last);
        string.Concat(end.Glyphs.Select(g => g.Text)).Should().Be("three");
        end.CaretStops.First().Offset.Should().Be(8);
    }

    [Fact]
    public void UnequalWidths_ReflowRemainingTextWithoutLosingSourceOffsets()
    {
        var (doc, owner, next) = Chain();
        owner.WidthPt = 30;
        next.WidthPt = 100;
        owner.TextParagraphs[0].Runs[0].Text = "one two three four";
        var secondRun = new Run(" five");
        owner.TextParagraphs[0].Runs.Add(secondRun);

        DrawingObjectTextLayoutPlan Layout(Shape shape) => DrawingObjectTextLayoutPlanner.LayoutPlan(
            LinkedTextBoxFlowPlanner.BuildTextPlan(shape, doc)!, shape.WidthPt * 96 / 72, shape.HeightPt * 96 / 72,
            (s, _) => s.Length * 5, _ => 12);

        var first = Layout(owner);
        var second = Layout(next);
        string.Concat(first.Glyphs.Select(g => g.Text)).Should().Be("one ");
        string.Concat(second.Glyphs.Select(g => g.Text)).Should().Be("two three four five");
        second.CaretStops.First().Offset.Should().Be(4);
        second.Glyphs.Last().RunIndex.Should().Be(1);
        second.Glyphs.Last().Offset.Should().Be(4);
    }

    [Fact]
    public void AmbiguousOrIncompatibleChains_DoNotRedirect()
    {
        var (doc, owner, next) = Chain();
        next.WidthPt = 0;
        LinkedTextBoxStory.Resolve(doc, owner).Should().BeNull();
        LinkedTextBoxFlowPlanner.BuildTextPlan(next, doc).Should().BeNull();
        next.WidthPt = 75;
        next.LinkedTextBox = new(7, 2);
        LinkedTextBoxStory.Resolve(doc, next).Should().BeNull();
    }
}
