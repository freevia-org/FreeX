using System.IO;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class SmartArtDefaultLiveRendererContractTests
{
    [Fact]
    public void AvaloniaVerticalChevronText_UsesSharedShapeTextBodies()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Rendering.Avalonia", "SlideCanvas.cs"));
        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().Contain("case DrawOp.Shape shape:");
        source.Should().Contain("RenderShape(");
        source.Should().NotContain("LayoutVerticalChevronList(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(");
    }

    [Fact]
    public void AvaloniaChevronText_UsesSharedShapeTextBodies()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Rendering.Avalonia", "SlideCanvas.cs"));
        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().Contain("case DrawOp.Shape shape:");
        source.Should().Contain("RenderShape(");
        source.Should().NotContain("LayoutChevronProcess(");
    }

    [Fact]
    public void WpfAndAvaloniaOrgChartRendering_ConsumeTheSameSharedShapePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var wpfSource = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Rendering.Wpf", "SlideCanvas.cs"));
        var avaloniaSource = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Rendering.Avalonia", "SlideCanvas.cs"));

        foreach (var source in new[] { wpfSource, avaloniaSource })
        {
            source.Should().Contain("SlideCompositor.Compose(");
            source.Should().Contain("case DrawOp.Shape shape:");
            source.Should().Contain("RenderShape(");
            source.Should().NotContain("SmartArtLayoutEngine.Layout(",
                "org-chart geometry is produced once by the shared compositor, not by either renderer");
        }
    }

    [Fact]
    public void AvaloniaSlideCanvas_ConsumesSharedCompositorForSmartArtDrawOps()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().Contain("SlideRenderExecutionPlanner.Plan(");
        source.Should().Contain("RenderCommand(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "SmartArt geometry must remain shared with WPF through SlideCompositor");
    }

    [Fact]
    public void AvaloniaHierarchy3Rendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutHierarchy3(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "hierarchy3 geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaGroupedListRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutGroupedList(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "grouped-list bands must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaRelationship1Rendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutBasicRelationship(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "relationship1 geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaGridMatrixRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutGridMatrix(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "gridMatrix geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaBasicMatrixRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutBasicMatrix(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "basicMatrix geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaTitledMatrixRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutTitledMatrix(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "titledMatrix geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaIncreasingCircleProcessRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutIncreasingCircleProcess(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "increasingCircleProcess geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaVerticalArrowListRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().Contain("case DrawOp.Shape shape:");
        source.Should().Contain("RenderShape(");
        source.Should().NotContain("LayoutVerticalArrowList(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "verticalArrowList geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaProcess1Rendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutProcess(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "process1 geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaAccentProcessRendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutAccentProcess(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "accentProcess geometry must remain renderer-neutral");
    }

    [Fact]
    public void AvaloniaList1Rendering_ConsumesTheSharedLivePlan()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "SlideCanvas.cs"));

        source.Should().Contain("SlideCompositor.Compose(");
        source.Should().NotContain("LayoutList(");
        source.Should().NotContain("SmartArtLayoutEngine.Layout(",
            "list1 geometry must remain renderer-neutral");
    }
}
