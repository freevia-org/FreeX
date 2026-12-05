using FreeW.App.Host.Editing;
using ModelParagraph = FreeW.Core.Model.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class ParagraphOutlineMetadataRoundTripTests
{
    [StaTheory]
    [InlineData(7, false)] [InlineData(8, false)] [InlineData(9, false)]
    [InlineData(7, true)] [InlineData(8, true)] [InlineData(9, true)]
    public void ExplicitDeepLevelSelectionRestoresDirectMetadataThroughOneOwnerHistoryStep(int level, bool directBodyOverride)
    {
        var d = new TextDocument();
        var formatting = ParagraphFormatting.Default with
            { OutlineLevel = directBodyOverride ? 9 : null, SpaceAfterPt = 7, SpaceAfterIsSet = true };
        var p = new ModelParagraph { StyleId = "Heading2", Formatting = formatting,
            MarkFormatting = RunFormatting.Default with { Italic = true } };
        p.Runs.Add(new Run("source ", RunFormatting.Default with { Bold = true }));
        p.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber, FieldLocked = true });
        d.Blocks.Add(p);
        var view = new DocumentView(); view.LoadModel(d); view.CommitToModel();
        var before = Current().Formatting;
        before.OutlineLevel.Should().Be(directBodyOverride ? 9 : null);
        var mark = Current().MarkFormatting;
        view.Commands.CanUndo.Should().BeFalse();

        view.SetHeadingLevel(0, level);

        AssertState($"Heading{level}", level);
        (Current().Formatting with { OutlineLevel = before.OutlineLevel }).Should().Be(before);
        var applied = Current().Formatting;
        view.Commands.Undo().Should().BeTrue();
        // Built-in Heading2 keeps its semantic level even while the direct native body token is retained.
        AssertState("Heading2", 2);
        Current().Formatting.Should().Be(before);
        view.Commands.CanUndo.Should().BeFalse();
        view.Commands.Redo().Should().BeTrue();
        AssertState($"Heading{level}", level);
        Current().Formatting.Should().Be(applied);

        ModelParagraph Current() => view.Model.Blocks.OfType<ModelParagraph>().Single();
        void AssertState(string style, int? outline)
        {
            var actual = Current();
            actual.StyleId.Should().Be(style);
            ParagraphOutlineResolver.ResolveLevel(actual, view.Model).Should().Be(outline);
            actual.PlainText.Should().Be("source cached-source");
            actual.Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber)
                .Which.Text.Should().Be("cached-source");
            actual.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).FieldLocked.Should().BeTrue();
            actual.MarkFormatting.Should().Be(mark);
        }
    }

    [StaTheory]
    [InlineData(null)] [InlineData(0)] [InlineData(3)] [InlineData(9)]
    public void NativeRenderCommitPreservesRawOutlineRatherThanTheResolvedStyleValue(int? outline)
    {
        var d = new TextDocument(); d.Styles.Add("Custom", new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1 });
        var p = new ModelParagraph("source") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = outline } };
        d.Blocks.Add(p); var view = new DocumentView(); view.LoadModel(d); view.CommitToModel();
        var actual = view.Model.Blocks.OfType<ModelParagraph>().Single();
        actual.StyleId.Should().Be("Custom"); actual.PlainText.Should().Be("source"); actual.Formatting.OutlineLevel.Should().Be(outline);
        p.Formatting.OutlineLevel.Should().Be(outline);
    }
}
