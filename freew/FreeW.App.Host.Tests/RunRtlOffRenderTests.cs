using System.Linq;
using System.Windows;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Host.Tests;

// Native WPF controls: these require Windows/STA execution and are not established by Mac source checks.
public sealed class RunRtlOffRenderTests
{
    [StaFact]
    public void InheritedAndDirectOffUseLocalLtrWithoutFlatteningAuthoredMetadata()
    {
        foreach (var level in new[] { "defaults", "paragraph", "character", "direct" })
        {
            var document = Source(level); var view = new DocumentView(); view.LoadModel(document);
            var nativeParagraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
            var nativeRun = nativeParagraph.Inlines.OfType<System.Windows.Documents.Run>().Single();
            Assert.Equal(FlowDirection.RightToLeft, nativeParagraph.FlowDirection);
            Assert.Equal(FlowDirection.LeftToRight, nativeRun.FlowDirection);
            Assert.Equal(FlowDirection.LeftToRight, nativeRun.ReadLocalValue(FrameworkElement.FlowDirectionProperty));
            view.CommitToModel();
            var paragraph = view.Model.Blocks.OfType<Paragraph>().Single(); var run = paragraph.Runs.Single();
            Assert.False(RunStyleCascade.Resolve(view.Model, paragraph, run).Rtl);
            Assert.Equal(level == "direct" ? RunToggleOverrides.Rtl : RunToggleOverrides.None, run.Formatting.ExplicitlyOff);
        }
    }

    [StaFact]
    public void OmittedFalseDoesNotGainALocalLtrOverride()
    {
        var document = Source("omitted"); document.DefaultRun = RunFormatting.Default;
        var view = new DocumentView(); view.LoadModel(document);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var run = paragraph.Inlines.OfType<System.Windows.Documents.Run>().Single();
        Assert.Equal(DependencyProperty.UnsetValue, run.ReadLocalValue(FrameworkElement.FlowDirectionProperty));
        Assert.Equal(FlowDirection.RightToLeft, run.FlowDirection);
    }

    [StaFact]
    public void ActualNativeDirectionChangesAuthorAndClearOnlyTheRtlOffBit()
    {
        var document = Source("omitted"); var view = new DocumentView(); view.LoadModel(document);
        var native = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single().Inlines.OfType<System.Windows.Documents.Run>().Single();
        native.FlowDirection = FlowDirection.LeftToRight; view.CommitToModel();
        var paragraph = view.Model.Blocks.OfType<Paragraph>().Single();
        Assert.False(paragraph.Runs.Single().Formatting.Rtl);
        Assert.True(paragraph.Runs.Single().Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Rtl));
        view.LoadModel(view.Model);
        native = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single().Inlines.OfType<System.Windows.Documents.Run>().Single();
        native.FlowDirection = FlowDirection.RightToLeft; view.CommitToModel();
        paragraph = view.Model.Blocks.OfType<Paragraph>().Single();
        Assert.True(paragraph.Runs.Single().Formatting.Rtl);
        Assert.False(paragraph.Runs.Single().Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Rtl));
    }

    private static TextDocument Source(string level)
    {
        var off = RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl };
        var document = new TextDocument { DefaultRun = level == "defaults" ? off : new RunFormatting { Rtl = true } };
        document.Blocks.Clear();
        document.Styles.Add("OffParagraph", new DocumentStyle { Id = "OffParagraph", Name = "Off paragraph", Run = off });
        document.Styles.Add("OffCharacter", new DocumentStyle { Id = "OffCharacter", Name = "Off character", Type = StyleType.Character, Run = off });
        var paragraph = new Paragraph("123") { Formatting = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true },
            StyleId = level == "paragraph" ? "OffParagraph" : null };
        paragraph.Runs.Single().StyleId = level == "character" ? "OffCharacter" : null;
        paragraph.Runs.Single().Formatting = level == "direct" ? off : RunFormatting.Default;
        document.Blocks.Add(paragraph); return document;
    }
}
