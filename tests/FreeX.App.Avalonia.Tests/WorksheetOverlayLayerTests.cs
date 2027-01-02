using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetOverlayLayerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommentEditorStaysAboveDrawingObjects(bool threaded, bool explicitOrder)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var shape = new DrawingShapeModel
                {
                    Anchor = new CellAddress(sheet.Id, 1, 1), Width = 500, Height = 300
                };
                sheet.DrawingShapes.Add(shape);
                if (explicitOrder)
                    sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                window.Session.UpdateViewportSize(880, 1440);
                window.Session.SetViewportOrigin(1, 2);
                window.Session.Viewport.DrawingObjects.Should().Contain(item => item.Id == shape.Id);
                var openEditor = typeof(MainWindow).GetMethod(
                    threaded ? "ShowNewThreadedCommentDialogAsync" : "ShowNewNoteDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                ((Task)openEditor.Invoke(window, null)!).GetAwaiter().GetResult();

                var overlay = (Canvas)typeof(MainWindow).GetMethod("BuildDrawingObjectOverlay",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [window.Session.Viewport])!;
                var children = overlay.Children.ToList();
                var editor = children.Single(child => AutomationProperties.GetAutomationId(child) ==
                    (threaded ? "WorksheetThreadedCommentInlineEditor" : "WorksheetNoteInlineEditor"));
                var drawing = children.Where(child => child.Tag is DrawingObjectRenderPlan or DrawingObjectZOrderEntry).ToArray();
                drawing.Should().NotBeEmpty();
                children.IndexOf(editor).Should().BeGreaterThan(drawing.Max(children.IndexOf),
                    "the editor must remain visible and interactive above the drawing layer");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

}
