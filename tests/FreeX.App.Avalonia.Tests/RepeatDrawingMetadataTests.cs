using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RepeatDrawingMetadataTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("effect")]
    [InlineData("effectDialog")]
    [InlineData("gradient")]
    [InlineData("altText")]
    public Task MetadataAppliesToGroupedShapesAndRepeatsOnCurrentShape(string change) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            window.Session.SelectAllVisibleSheets();
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);
            var firstShape = first.DrawingShapes.Single();
            window.Session.SelectCell(new CellAddress(first.Id, 5, 6));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Ellipse);

            if (change == "effect")
            {
                typeof(MainWindow).GetMethod("ApplySelectedShapeEffect", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [DrawingShapeEffectPreset.Glow]);
            }
            else
            {
                var methodName = change switch
                {
                    "effectDialog" => "OpenShapeEffectsDialogAsync",
                    "gradient" => "OpenShapeGradientDialogAsync",
                    _ => "EditSelectedDrawingObjectAltTextAsync"
                };
                var method = typeof(MainWindow).GetMethod(
                    methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
                var pending = (Task)method.Invoke(window, null)!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                var buttonId = "PictureShapeInputOkButton";
                if (change == "effectDialog")
                {
                    Find<ComboBox>("ShapeEffectsPresetBox").SelectedIndex = 4;
                    buttonId = "ShapeEffectsOkButton";
                }
                else if (change == "gradient")
                {
                    Find<ComboBox>("ShapeGradientDirectionBox").SelectedIndex = 1;
                    buttonId = "ShapeGradientOkButton";
                }
                else
                    Find<TextBox>("PictureShapeInputBox").Text = "Accessible shape";
                Find<Button>(buttonId).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
            }

            void Check(Sheet sheet, uint row, uint col)
            {
                var shape = sheet.DrawingShapes.Single(item => item.Anchor.Row == row && item.Anchor.Col == col);
                if (change is "effect" or "effectDialog")
                    shape.EffectPreset.Should().Be(DrawingShapeEffectPreset.Glow);
                else if (change == "gradient")
                {
                    shape.GradientFillEndColor.Should().NotBeNull();
                    shape.GradientFillDirection.Should().Be(DrawingShapeGradientDirection.Horizontal);
                }
                else
                    shape.AltText.Should().Be("Accessible shape");
            }

            Check(first, 5, 6);
            Check(second, 5, 6);
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, firstShape.Id);
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            Check(first, 2, 2);
            Check(second, 2, 2);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            Check(first, 2, 2);
            Check(second, 2, 2);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
