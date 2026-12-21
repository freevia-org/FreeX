namespace FreeP.App.Compositor.Tests;

public sealed class CanvasGestureOwnershipTests
{
    [Fact]
    public void CanvasAdapters_DelegatePortableGestureStateAndPlanningToSharedSession()
    {
        var shared = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "CanvasGestureSession.cs");
        var router = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "CanvasGestureRouter.cs");
        var interaction = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "CanvasGestureInteractionPlanner.cs");
        var wpf = ReadRepoFile(
            "freep",
            "FreeP.App.Rendering.Wpf",
            "CanvasGestureHandler.cs");
        var avalonia = ReadRepoFile(
            "freep",
            "FreeP.App.Rendering.Avalonia",
            "AvaloniaCanvasGestureHandler.cs");

        shared.Should().Contain("public sealed class CanvasGestureSession");
        shared.Should().Contain("CanvasGesturePlanner.PlanMove");
        shared.Should().Contain("CanvasGesturePlanner.ComputeResizeBounds");
        shared.Should().Contain("CanvasGesturePlanner.PlanMultiRotate");
        router.Should().Contain("private readonly CanvasGestureSession _session");
        router.Should().Contain("HandlePointerPressed(CanvasGesturePressRequest request)");
        router.Should().Contain("PreviewPointer(");
        router.Should().Contain("public static class CanvasGesturePreviewProjector");
        var dispatcher = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "CanvasGesturePreviewDispatcher.cs");
        dispatcher.Should().Contain("public static class CanvasGesturePreviewDispatcher");
        dispatcher.Should().Contain("switch (visual.Kind)");
        router.Should().Contain("SlideCanvasGeometryPlanner.EmuBoundsToScreen(");
        router.Should().Contain("SlideCanvasGeometryPlanner.ShapeVisualBoundsToScreen(");
        router.Should().Contain("CompletePointer(");
        router.Should().Contain("HandleKeyDown(");
        router.Should().Contain("ShapeHitTester.MarqueeHitTest");
        router.Should().Contain("ChartPointHitTester.TryHitTest");
        router.Should().Contain("ZoomNavigationService.TryGetTargetSlideIndex");
        var glue = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "CanvasGestureHostGlue.cs");
        glue.Should().Contain("public sealed class CanvasGestureHostGlue");
        glue.Should().Contain("CanvasGestureInteractionPlanner.BuildPressRequest(");
        glue.Should().Contain("CanvasGestureInteractionPlanner.PlanCursor(");
        glue.Should().Contain("CanvasGesturePreviewProjector.Project(");
        glue.Should().Contain("CanvasGesturePreviewDispatcher.Apply(");
        glue.Should().Contain("CanvasGesturePressActionDispatcher.Dispatch(");
        glue.Should().Contain("OleActivationCoordinator.TryActivate(");
        glue.Should().Contain("SelectionAdornerGeometry.BuildProjection(");
        interaction.Should().Contain("BuildPressRequest(");
        interaction.Should().Contain("PlanCursor(");
        interaction.Should().Contain("SelectionAdornerProjectionPlan selection");

        foreach (var adapter in new[] { wpf, avalonia })
        {
            adapter.Should().Contain("CanvasGestureRouter _gestureRouter");
            adapter.Should().Contain("_gestureRouter.HandlePointerPressed(");
            adapter.Should().Contain("_gestureRouter.PreviewPointer(");
            adapter.Should().Contain("CanvasGestureHostGlue _glue");
            adapter.Should().Contain("_glue.CreatePressRequest(");
            adapter.Should().Contain("_glue.ApplyPressAction(");
            adapter.Should().Contain("_glue.ApplyPreviewPlan(");
            adapter.Should().Contain("_glue.PlanCursor(");
            adapter.Should().Contain("_glue.BuildAdornerProjection(");
            adapter.Should().Contain("_gestureRouter.CompletePointer(");
            adapter.Should().Contain("_gestureRouter.HandleKeyDown(");
            // The press/preview/cursor/adorner/OLE glue lives once in CanvasGestureHostGlue; a
            // native handler re-growing any of it is the duplication this guard exists to catch.
            adapter.Should().NotContain("CanvasGesturePreviewProjector.Project(");
            adapter.Should().NotContain("CanvasGesturePreviewDispatcher.Apply(");
            adapter.Should().NotContain("CanvasGestureInteractionPlanner.");
            adapter.Should().NotContain("CanvasGesturePressActionDispatcher.");
            adapter.Should().NotContain("OleActivationCoordinator.");
            adapter.Should().NotContain("SelectionAdornerGeometry.BuildProjection(");
            adapter.Should().NotContain("private CanvasGesturePressRequest CreatePressRequest(");
            adapter.Should().NotContain("private void ApplyPreviewPlan(");
            adapter.Should().NotContain("ShouldContinueDoubleClickSelection");
            adapter.Should().Contain("ToGestureModifiers(");
            adapter.Should().NotContain("CanvasGestureSession");
            adapter.Should().NotContain("private enum GestureKind");
            adapter.Should().NotContain("_dragStartScreen");
            adapter.Should().NotContain("_resizeOrigX");
            adapter.Should().NotContain("new CanvasMoveRequest");
            adapter.Should().NotContain("new CanvasResizeRequest");
            adapter.Should().NotContain("new CanvasRotationRequest");
            adapter.Should().NotContain("ShapeGeometryAdjustmentPlanner.BuildMutationPlan");
            adapter.Should().NotContain("PictureCropAuthoringPlanner.BuildMutationPlan");
            adapter.Should().NotContain("private const long SmallNudgeEmu");
            adapter.Should().NotContain("ChartPointHitTester.TryHitTest");
            adapter.Should().NotContain("ZoomNavigationService.TryGetTargetSlideIndex");
            adapter.Should().NotContain("ShapeHitTester.MarqueeHitTest");
            adapter.Should().NotContain("SlideCanvasGeometryPlanner.EmuBoundsToScreen(");
            adapter.Should().NotContain("SlideCanvasGeometryPlanner.ShapeVisualBoundsToScreen(");
            adapter.Should().NotContain("switch (visual.Kind)");
            adapter.Should().NotContain("_editor.Select(");
            adapter.Should().NotContain("_editor.ClearSelection(");
            adapter.Should().NotContain("_editor.MoveSelected(");
            adapter.Should().NotContain("_editor.ResizeShape(");
            adapter.Should().NotContain("_editor.RotateShape(");
            adapter.Should().NotContain("_editor.ApplySelectedTransforms(");
            adapter.Should().NotContain("_editor.DeleteSelected(");
        }
    }

    [Fact]
    public void SlideShowAdapters_DelegateInputRoutingAndCanvasMappingToSharedRuntime()
    {
        var session = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "SlideShowSessionController.cs");
        var runtime = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "SlideShowRuntimeApplication.cs");
        var runtimeSession = ReadRepoFile(
            "freep",
            "FreeP.App.Presentation",
            "SlideShowRuntimeSession.cs");
        var wpf = ReadRepoFile("freep", "FreeP.App.Host", "SlideShowWindow.cs");
        var avalonia = ReadRepoFile("freep", "FreeP.App.Avalonia", "SlideShowWindow.cs");

        session.Should().Contain("SlideShowPointerInteractionPlanner.PlanClick");
        session.Should().Contain("SlideShowHostPlanner.HitTestHyperlink(");
        session.Should().Contain("SlideShowPointerInteractionPlanner.MapToSlide(pointer), CreateTextHitTest(slide)");
        session.Should().Contain("SlideShowPointerInteractionPlanner.MapInkPoint");
        session.Should().Contain("SlideShowPointerClickIntentKind.Zoom");
        runtime.Should().Contain("_session.PlanPointerInput(pointer)");
        runtime.Should().Contain("_session.HitTestHyperlink(slide, pointer)");
        runtime.Should().Contain("_session.BeginPointerInk(pointer)");
        foreach (var adapter in new[] { wpf, avalonia })
        {
            adapter.Should().Contain("_runtime.HandlePointerInput");
            adapter.Should().Contain("_runtime.HitTestHyperlink");
            adapter.Should().NotContain("_runtime.BeginPointerInk");
            adapter.Should().NotContain("_runtime.AppendPointerInk");
            adapter.Should().NotContain("_runtime.EndPointerInk");
            adapter.Should().NotContain("_session.PlanPointerInput");
            adapter.Should().NotContain("SlideShowHostPlanner.MapCanvasPointToSlide");
            adapter.Should().NotContain("case SlideShowPointerClickIntentKind.");
            adapter.Should().NotContain("private uint? HitTestTriggerShape");
        }

        runtimeSession.Should().Contain("_runtime.BeginPointerInk(pointer)");
        runtimeSession.Should().Contain("_runtime.AppendPointerInk(pointer)");
        runtimeSession.Should().Contain("_runtime.EndPointerInk(pointer)");
    }

    private static string ReadRepoFile(params string[] pathParts) =>
        TestWorkspaceFileLocator.ReadAllText(pathParts);
}
