using System.Text.Json;

namespace FreeW.Core.Model.Tests;

// Model-frame contracts, not font measurement or an independently observed Word resize policy.
public sealed class GroupedWordArtFrameTests
{
    [Theory]
    [InlineData(200d, 80d, 200d, 80d)]
    [InlineData(200d, null, 200d, 32d)]
    [InlineData(null, 80d, 24.8d, 80d)]
    [InlineData(0d, 80d, 24.8d, 80d)]
    [InlineData(200d, 0d, 200d, 32d)]
    public void PositiveAuthoredAxesWinWithoutChangingTheOtherAxisFallback(
        double? width, double? height, double expectedWidth, double expectedHeight)
    {
        var fixture = new Fixture(width, height, nested: false);
        var before = Snapshot(fixture.WordArt);

        fixture.Parent.ChildWidthPt(1).Should().BeApproximately(expectedWidth, .000001);
        fixture.Parent.ChildHeightPt(1).Should().BeApproximately(expectedHeight, .000001);

        Snapshot(fixture.WordArt).Should().Be(before);
        fixture.AssertOtherSourceUnchanged(); fixture.Bus.CanUndo.Should().BeFalse(); fixture.Changed.Should().Be(0);
    }

    [Fact]
    public void AlreadyAuthoredFrameIsANoOpWithoutChangingFontOrHistory()
    {
        var fixture = new Fixture(200, 80, nested: false);
        var before = Snapshot(fixture.WordArt);
        var command = new SetDrawingGroupChildSizeCommand(0, 0, fixture.Path, 200, 80);

        command.HasEffect(fixture.Context).Should().BeFalse("the requested frame is already authored on this exact WordArt");
        fixture.Bus.Execute(command);

        Snapshot(fixture.WordArt).Should().Be(before); fixture.AssertOtherSourceUnchanged();
        fixture.Bus.CanUndo.Should().BeFalse(); fixture.Bus.CanRedo.Should().BeFalse(); fixture.Changed.Should().Be(0);
    }

    [Theory]
    [InlineData(200d, 80d, false)]
    [InlineData(200d, null, true)]
    [InlineData(null, 80d, false)]
    public void ResizeWritesRequestedFrameAndUndoRestoresExactNullableFrameAndFont(
        double? width, double? height, bool nested)
    {
        var fixture = new Fixture(width, height, nested);
        var before = Snapshot(fixture.WordArt);
        var expected = fixture.WordArt.Clone(); expected.WidthPt = 400; expected.HeightPt = 160;
        var after = Snapshot(expected);
        var command = new SetDrawingGroupChildSizeCommand(0, 0, fixture.Path, 400, 160);
        command.HasEffect(fixture.Context).Should().BeTrue();

        fixture.Bus.Execute(command);

        fixture.WordArt.WidthPt.Should().Be(400); fixture.WordArt.HeightPt.Should().Be(160);
        fixture.WordArt.FontSizePt.Should().Be(20, "NoAutoFit frame resizing is not a request to rewrite authored text formatting");
        Snapshot(fixture.WordArt).Should().Be(after); fixture.AssertOtherSourceUnchanged();
        fixture.Parent.ChildWidthPt(1).Should().Be(400); fixture.Parent.ChildHeightPt(1).Should().Be(160);
        fixture.Changed.Should().Be(1); fixture.Bus.CanUndo.Should().BeTrue();

        fixture.Bus.Undo().Should().BeTrue();
        fixture.WordArt.WidthPt.Should().Be(width); fixture.WordArt.HeightPt.Should().Be(height);
        fixture.WordArt.FontSizePt.Should().Be(20); Snapshot(fixture.WordArt).Should().Be(before);
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(2); fixture.Bus.CanUndo.Should().BeFalse();

        fixture.Bus.Redo().Should().BeTrue();
        Snapshot(fixture.WordArt).Should().Be(after); fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(3);
        fixture.Parent.ChildWidthPt(1).Should().Be(400); fixture.Parent.ChildHeightPt(1).Should().Be(160);
    }

    [Fact]
    public void UnframedWordArtRetainsItsExistingProportionalFontResizeCompatibility()
    {
        var fixture = new Fixture(null, null, nested: true);
        var before = Snapshot(fixture.WordArt);
        fixture.Parent.ChildWidthPt(1).Should().BeApproximately(24.8, .000001);
        fixture.Parent.ChildHeightPt(1).Should().Be(32);
        var expected = fixture.WordArt.Clone(); expected.FontSizePt = 40;
        var after = Snapshot(expected);

        fixture.Bus.Execute(new SetDrawingGroupChildSizeCommand(0, 0, fixture.Path, 49.6, 64));

        fixture.WordArt.WidthPt.Should().BeNull(); fixture.WordArt.HeightPt.Should().BeNull();
        fixture.WordArt.FontSizePt.Should().BeApproximately(40, .000001); Snapshot(fixture.WordArt).Should().Be(after);
        fixture.Parent.ChildWidthPt(1).Should().BeApproximately(49.6, .000001); fixture.Parent.ChildHeightPt(1).Should().Be(64);
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(1);
        fixture.Bus.Undo().Should().BeTrue(); Snapshot(fixture.WordArt).Should().Be(before);
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(2);
        fixture.Bus.Redo().Should().BeTrue(); Snapshot(fixture.WordArt).Should().Be(after);
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(3);
    }

    [Theory]
    [InlineData(WordArtTextFitMode.Unspecified)]
    [InlineData(WordArtTextFitMode.ShapeAutoFit)]
    [InlineData(WordArtTextFitMode.NormalAutoFit)]
    public void AuthoredFrameResizePreservesOtherFitModesAndTheirSourceMetadata(WordArtTextFitMode mode)
    {
        var fixture = new Fixture(200, 80, nested: true);
        fixture.WordArt.TextFitMode = mode;
        if (mode == WordArtTextFitMode.NormalAutoFit)
        {
            fixture.WordArt.NormalAutoFitFontScale = 80000;
            fixture.WordArt.NormalAutoFitLineSpacingReduction = 12000;
        }
        fixture.WordArt.TextFitMode.Should().Be(mode);
        AssertAuthoredFrameRoundTrip(fixture);
    }

    [Theory]
    [InlineData(0d, 80d)]
    [InlineData(200d, 0d)]
    public void PartialFrameUndoRestoresTheOriginalRawZeroAxis(double width, double height)
    {
        var fixture = new Fixture(width, height, nested: false);
        AssertAuthoredFrameRoundTrip(fixture);
    }

    private static void AssertAuthoredFrameRoundTrip(Fixture fixture)
    {
        (fixture.WordArt.WidthPt is > 0 || fixture.WordArt.HeightPt is > 0).Should().BeTrue();
        var originalWidth = fixture.WordArt.WidthPt; var originalHeight = fixture.WordArt.HeightPt;
        var originalFont = fixture.WordArt.FontSizePt; var before = Snapshot(fixture.WordArt);
        var expected = fixture.WordArt.Clone(); expected.WidthPt = 400; expected.HeightPt = 160;
        var after = Snapshot(expected);
        var command = new SetDrawingGroupChildSizeCommand(0, 0, fixture.Path, 400, 160);
        command.HasEffect(fixture.Context).Should().BeTrue(); fixture.Bus.Execute(command);
        fixture.WordArt.WidthPt.Should().Be(400); fixture.WordArt.HeightPt.Should().Be(160);
        fixture.WordArt.FontSizePt.Should().Be(originalFont);
        Snapshot(fixture.WordArt).Should().Be(after, "a model frame-size request preserves all authored font and fit metadata");
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(1);
        new SetDrawingGroupChildSizeCommand(0, 0, fixture.Path, 400, 160).HasEffect(fixture.Context).Should().BeFalse();
        fixture.Bus.Undo().Should().BeTrue();
        fixture.WordArt.WidthPt.Should().Be(originalWidth); fixture.WordArt.HeightPt.Should().Be(originalHeight);
        Snapshot(fixture.WordArt).Should().Be(before); fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(2);
        fixture.Bus.Redo().Should().BeTrue(); Snapshot(fixture.WordArt).Should().Be(after);
        fixture.AssertOtherSourceUnchanged(); fixture.Changed.Should().Be(3);
    }

    private static string Snapshot(object source) => JsonSerializer.Serialize(source, source.GetType());

    private sealed class TestContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }

    private sealed class Fixture
    {
        internal readonly TextDocument Document = TextDocument.CreateEmpty();
        internal readonly DrawingGroup Root, Parent;
        internal readonly WordArt WordArt;
        internal readonly int[] Path;
        internal readonly IDocumentCommandContext Context;
        internal readonly DocumentCommandBus Bus;
        internal int Changed;
        private readonly Paragraph _paragraph, _body;
        private readonly Run _run;
        private readonly Shape _sibling;
        private readonly Shape? _outerSibling;
        private readonly object[] _rootChildren, _parentChildren;
        private readonly (double X, double Y)[] _rootOffsets, _parentOffsets;
        private readonly string _rootProperties, _parentProperties, _siblingBefore, _bodyBefore;
        private readonly string? _outerSiblingBefore;

        internal Fixture(double? width, double? height, bool nested)
        {
            WordArt = new WordArt("AB", WordArtStyle.GlowGold, 20)
            {
                WidthPt = width, HeightPt = height, FontFamily = "Carlito", Bold = true,
                Warp = WordArtWarp.Wave1, RotationAngle = 15, FlipV = true,
                TextFitMode = WordArtTextFitMode.NoAutoFit, AltText = "Frame fixture",
            };
            _sibling = new Shape(ShapeKind.Ellipse, 50, 30) { FillColorHex = "#123456" };
            Parent = new DrawingGroup { WidthPt = 500, HeightPt = 240, RotationAngle = -18, FlipV = true };
            Parent.Children.Add(_sibling); Parent.Children.Add(WordArt);
            Parent.ChildOffsets.Add((4, 8)); Parent.ChildOffsets.Add((60, 18));
            if (nested)
            {
                Root = new DrawingGroup { WidthPt = 640, HeightPt = 320, RotationAngle = 27, FlipH = true };
                _outerSibling = new Shape(ShapeKind.Rectangle, 48, 24) { FillColorHex = "#654321" };
                Root.Children.Add(Parent); Root.Children.Add(_outerSibling);
                Root.ChildOffsets.Add((24, 12)); Root.ChildOffsets.Add((400, 160)); Path = [0, 1];
            }
            else { Root = Parent; Path = [1]; }
            Document.Blocks.Clear(); Document.Properties.Clear();
            _run = Run.FromDrawingGroup(Root); _paragraph = new Paragraph { Runs = { _run } };
            _body = new Paragraph("BODY_UNTOUCHED"); Document.Blocks.Add(_paragraph); Document.Blocks.Add(_body);
            Context = new TestContext(Document); Bus = new DocumentCommandBus(Context); Bus.Changed += () => Changed++;
            _rootChildren = Root.Children.ToArray(); _parentChildren = Parent.Children.ToArray();
            _rootOffsets = Root.ChildOffsets.ToArray(); _parentOffsets = Parent.ChildOffsets.ToArray();
            _rootProperties = GroupProperties(Root); _parentProperties = GroupProperties(Parent);
            _siblingBefore = Snapshot(_sibling); _outerSiblingBefore = _outerSibling is null ? null : Snapshot(_outerSibling);
            _bodyBefore = Snapshot(_body);
        }

        internal void AssertOtherSourceUnchanged()
        {
            Document.Blocks.Should().HaveCount(2); Document.Blocks[0].Should().BeSameAs(_paragraph);
            Document.Blocks[1].Should().BeSameAs(_body); Snapshot(_body).Should().Be(_bodyBefore);
            _paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(_run); _run.DrawingGroup.Should().BeSameAs(Root);
            Root.Children.SequenceEqual(_rootChildren, ReferenceEqualityComparer.Instance).Should().BeTrue();
            Parent.Children.SequenceEqual(_parentChildren, ReferenceEqualityComparer.Instance).Should().BeTrue();
            Parent.Children[1].Should().BeSameAs(WordArt); Root.ChildOffsets.Should().Equal(_rootOffsets); Parent.ChildOffsets.Should().Equal(_parentOffsets);
            GroupProperties(Root).Should().Be(_rootProperties); GroupProperties(Parent).Should().Be(_parentProperties);
            Snapshot(_sibling).Should().Be(_siblingBefore);
            if (_outerSibling is not null) Snapshot(_outerSibling).Should().Be(_outerSiblingBefore);
        }

        private static string GroupProperties(DrawingGroup group) => Snapshot(new
        {
            group.WidthPt, group.HeightPt, group.RotationAngle, group.FlipH, group.FlipV, group.NonVisualNames, group.Placement,
        });
    }
}
