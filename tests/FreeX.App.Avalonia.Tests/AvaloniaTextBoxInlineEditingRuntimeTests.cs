using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Headless production proof for the real Avalonia drawing text-box editor. These tests exercise
/// the mounted worksheet TextBox and its command-backed commit path, rather than only inspecting
/// source text or a planner in isolation.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaTextBoxInlineEditingRuntimeTests
{
    [Fact]
    public async Task InlineEditorUsesTheClickedPaneForAnObjectCrossingDividers()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 150, height: 80, row: 1, col: 1);
                var sheet = window.Session.ActiveSheet;
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
                window.Session.SetViewportOrigin(3, 3);
                typeof(MainWindow).GetField("_drawingTextEditPane",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(window, ((Guid, DrawingPaneClip?))(textBox.Id, new DrawingPaneClip(64, 20, 320, 220)));

                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var grid = window.RebuildSheetGridForTest();
                var chrome = FindByAutomationId<Border>(grid, "TextBoxInlineEditorChrome");
                chrome.Should().NotBeNull();
                Canvas.GetLeft(chrome!).Should().Be(-64);
                Canvas.GetTop(chrome).Should().Be(-20);
                chrome.Parent.Should().BeOfType<Canvas>().Which.Clip.Should().NotBeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShapeTextHyperlink_ActivatesTheHitRun()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = window.Session.Workbook.AddSheet("FirstLink");
                var second = window.Session.Workbook.AddSheet("SecondLink");
                var shape = new DrawingShapeModel
                {
                    Anchor = new CellAddress(sheet.Id, 2, 2), Width = 260, Height = 100,
                    Kind = DrawingShapeKind.Rectangle,
                    ShapeTextDocument = new DrawingShapeTextDocument(
                    [
                        new([new(DrawingShapeTextInlineKind.Run, "First ",
                                 style: new(Hyperlink: new DrawingObjectHyperlink("FirstLink!B2"))),
                             new(DrawingShapeTextInlineKind.Run, "Second",
                                 style: new(Hyperlink: new DrawingObjectHyperlink("SecondLink!C4")))])
                    ])
                };
                sheet.DrawingShapes.Add(shape);
                window.Session.UpdateViewportSize(700, 1000);
                typeof(MainWindow).GetMethod("BeginShapeInlineEdit",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [shape.Id]);
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, KeyModifiers = KeyModifiers.None
                });
                Dispatcher.UIThread.RunJobs();
                var visual = FindByAutomationId<Control>(window, $"DrawingObjectShape{shape.Id:N}")!;
                var block = visual.GetVisualDescendants().OfType<TextBlock>()
                    .Single(t => t.Tag is global::FreeX.App.Presentation.DrawingUI.ResolvedShapeTextParagraph);
                var character = block.TextLayout.HitTestTextRange(7, 1).Single();
                var point = block.TranslatePoint(new Point(character.X + character.Width / 2, character.Y + character.Height / 2), window)!.Value;
                var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                window.MouseMove(point, modifier);
                window.MouseDown(point, MouseButton.Left, modifier | RawInputModifiers.LeftMouseButton);
                window.MouseUp(point, MouseButton.Left, modifier);
                window.Session.ActiveSheet.Id.Should().Be(second.Id);
                window.Session.ActiveCell.Row.Should().Be(4);
                window.Session.ActiveCell.Col.Should().Be(3);
                window.Session.ActiveSheet.Id.Should().NotBe(first.Id);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShapeInlineEdit_PreservesRunFormattingAndSupportsUndoAndSave()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var document = new DrawingShapeTextDocument(
                [
                    new([new(DrawingShapeTextInlineKind.Run, "Hello ", style: new(FontSizePoints: 18, Bold: true)),
                         new(DrawingShapeTextInlineKind.Run, "world", style: new(Italic: true))])
                ]);
                var shape = new DrawingShapeModel
                {
                    Anchor = new CellAddress(sheet.Id, 2, 2), Width = 220, Height = 100,
                    Kind = DrawingShapeKind.Rectangle, ShapeTextDocument = document,
                    RotationDegrees = 18, ShapeTextWrap = false
                };
                sheet.DrawingShapes.Add(shape);
                window.Session.SetZoomPercent(125);
                window.Session.UpdateViewportSize(700, 1000);
                typeof(MainWindow).GetMethod("BeginShapeInlineEdit",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [shape.Id]);
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, KeyModifiers = KeyModifiers.None
                });
                var menuBuilder = typeof(MainWindow).GetMethod("BuildDrawingObjectRibbonMenu",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
                var menu = (global::Free.Shared.Ribbon.RibbonMenu)menuBuilder.Invoke(null,
                    [SelectionPaneObjectKind.Shape, true, false, false, false])!;
                menu.Items.Should().ContainSingle(item => item.CommandId.HasValue && item.CommandId.Value.Value == "EditDrawingText");
                var connectorMenu = (global::Free.Shared.Ribbon.RibbonMenu)menuBuilder.Invoke(null,
                    [SelectionPaneObjectKind.Shape, false, false, false, false])!;
                connectorMenu.Items.Should().NotContain(item => item.CommandId.HasValue && item.CommandId.Value.Value == "EditDrawingText");
                typeof(MainWindow).GetMethod("DispatchDrawingObjectContextMenuCommand",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [new global::Free.Shared.Ribbon.RibbonCommandId("EditDrawingText")]);
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue("the context menu opens the selected shape editor");
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, KeyModifiers = KeyModifiers.None
                });
                Dispatcher.UIThread.RunJobs();
                var shapeVisual = FindByAutomationId<Control>(window, $"DrawingObjectShape{shape.Id:N}");
                shapeVisual.Should().NotBeNull();
                var point = shapeVisual!.TranslatePoint(new Point(shapeVisual.Bounds.Width / 2, shapeVisual.Bounds.Height / 2), window);
                point.Should().NotBeNull();
                window.MouseMove(point!.Value, RawInputModifiers.None);
                for (var click = 0; click < 2; click++)
                {
                    window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
                }
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue("double-clicking a shape opens its text editor");
                var editor = window.TextBoxInlineEditorForTest!;
                editor.FontSize.Should().Be(30);
                editor.FontWeight.Should().Be(FontWeight.Bold);
                editor.TextWrapping.Should().Be(TextWrapping.NoWrap);
                ((RotateTransform)editor.RenderTransform!).Angle.Should().Be(18);
                window.TextBoxInlineEditorForTest!.Text = "Hello brave world";
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.None
                });
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
                shape.ShapeText.Should().Be("Hello brave world");
                shape.ShapeTextDocument!.Paragraphs.Single().Inlines.Last().Style!.Italic.Should().BeTrue();
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                shape.ShapeTextDocument.Should().BeSameAs(document);
                window.Session.RedoLastEdit().Success.Should().BeTrue();
                using var stream = new MemoryStream();
                var adapter = new global::FreeX.Core.IO.XlsxFileAdapter();
                adapter.Save(window.Session.Workbook, stream);
                stream.Position = 0;
                var saved = adapter.Load(stream).Sheets.Single(s => s.Name == sheet.Name).DrawingShapes.Single();
                saved.ShapeText.Should().Be("Hello brave world");
                saved.ShapeTextDocument!.Paragraphs.Single().Inlines.Last().Style!.Italic.Should().BeTrue();

                var destination = window.Session.Workbook.AddSheet("Links");
                shape.Hyperlink = new DrawingObjectHyperlink("Links!C4");
                var linkedMenu = (global::Free.Shared.Ribbon.RibbonMenu)menuBuilder.Invoke(null,
                    [SelectionPaneObjectKind.Shape, true, true, false, false])!;
                linkedMenu.Items.Should().ContainSingle(item => item.CommandId.HasValue && item.CommandId.Value.Value == "OpenDrawingHyperlink");
                typeof(MainWindow).GetMethod("DispatchDrawingObjectContextMenuCommand",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [new global::Free.Shared.Ribbon.RibbonCommandId("OpenDrawingHyperlink")]);
                window.Session.ActiveSheet.Id.Should().Be(destination.Id);
                window.Session.ActiveCell.Row.Should().Be(4);
                window.Session.ActiveCell.Col.Should().Be(3);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task RoutedShiftEnterKeepsThreeLines_AndPlainEnterCommitsOnePersistedCommand()
    {
        await Session.Dispatch(() =>
        {
            using var temp = new TestTemporaryDirectory("freex-textbox-routed-enter-");
            var oldProduct = global::Free.Shared.AppServices.AppProduct.Current;
            var optionsVariable = global::FreeX.App.Services.AppOptionsStore.OptionsPathEnvironmentVariable;
            var colorsVariable = global::FreeX.App.Services.RecentColorsStore.RecentColorsPathEnvironmentVariable;
            var oldOptions = Environment.GetEnvironmentVariable(optionsVariable);
            var oldColors = Environment.GetEnvironmentVariable(colorsVariable);
            MainWindow? window = null;
            try
            {
                var profile = Path.Combine(temp.Path, "profile");
                global::Free.Shared.AppServices.AppProduct.Current = new global::Free.Shared.AppServices.AppProductIdentity(
                    profile, "FREEX_DIAGNOSTICS", "FreeX");
                Environment.SetEnvironmentVariable(optionsVariable, Path.Combine(profile, "options.json"));
                Environment.SetEnvironmentVariable(colorsVariable, Path.Combine(profile, "colors.json"));
                window = CreateShownWindow();
                var textBox = AddTextBox(window, "Before", width: 220, height: 110);
                var beforeDepth = window.Session.UndoStackDepth;
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var editor = window.TextBoxInlineEditorForTest!;
                editor.IsFocused.Should().BeTrue();
                editor.SelectAll();
                window.KeyTextInput("First line");
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                window.KeyTextInput("Second line");
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                window.KeyTextInput("Third line");
                var expected = string.Join(editor.NewLine, "First line", "Second line", "Third line");
                editor.Text.Should().Be(expected);
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
                textBox.Text.Should().Be("Before");
                window.Session.UndoStackDepth.Should().Be(beforeDepth);

                // Dispatch through the real keyboard device/TextBox class handlers, not the
                // test seam that directly invokes TextBoxInlineEditor_KeyDown.
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse("plain Enter commits before AcceptsReturn inserts a newline");
                editor.IsVisible.Should().BeFalse();
                textBox.Text.Should().Be(expected);
                window.Session.UndoStackDepth.Should().Be(beforeDepth + 1);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                textBox.Text.Should().Be("Before");
                window.Session.RedoLastEdit().Success.Should().BeTrue();
                textBox.Text.Should().Be(expected);
                using var stream = new MemoryStream();
                var adapter = new global::FreeX.Core.IO.XlsxFileAdapter();
                adapter.Save(window.Session.Workbook, stream);
                stream.Position = 0;
                var reloaded = adapter.Load(stream);
                // XLSX XML normalizes CRLF text runs to LF when loaded back into the workbook model.
                var persistedExpected = expected.Replace(editor.NewLine, "\n", StringComparison.Ordinal);
                reloaded.Sheets.Single(sheet => sheet.Name == window.Session.ActiveSheet.Name)
                    .TextBoxes.Should().ContainSingle().Which.Text.Should().Be(persistedExpected);

                var committedDepth = window.Session.UndoStackDepth;
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                window.TextBoxInlineEditorForTest!.SelectAll();
                window.KeyTextInput("Discard this draft");
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
                textBox.Text.Should().Be(expected);
                window.Session.UndoStackDepth.Should().Be(committedDepth);
            }
            finally
            {
                try
                {
                    if (window is not null)
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
                }
                finally
                {
                    global::Free.Shared.AppServices.AppProduct.Current = oldProduct;
                    Environment.SetEnvironmentVariable(optionsVariable, oldOptions);
                    Environment.SetEnvironmentVariable(colorsVariable, oldColors);
                }
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, true, true, "Body text")]
    [InlineData(true, false, true, "Body text")]
    [InlineData(true, false, false, "Body text")]
    [InlineData(false, false, false, "Body text")]
    [InlineData(false, true, false, "")]
    [InlineData(false, true, false, "   ")]
    public async Task TextBoxViewport_UsesWpfPaintAndTextLayoutWithoutReplacingBlankText(
        bool hasFill, bool noOutline, bool authoredColors, string text)
    {
        await Session.Dispatch(() =>
        {
            using var temp = new TestTemporaryDirectory("freex-textbox-viewport-");
            var oldProduct = global::Free.Shared.AppServices.AppProduct.Current;
            var optionsVariable = global::FreeX.App.Services.AppOptionsStore.OptionsPathEnvironmentVariable;
            var colorsVariable = global::FreeX.App.Services.RecentColorsStore.RecentColorsPathEnvironmentVariable;
            var oldOptions = Environment.GetEnvironmentVariable(optionsVariable);
            var oldColors = Environment.GetEnvironmentVariable(colorsVariable);
            MainWindow? window = null;
            try
            {
                var profile = Path.Combine(temp.Path, "profile");
                global::Free.Shared.AppServices.AppProduct.Current = new global::Free.Shared.AppServices.AppProductIdentity(
                    profile, "FREEX_DIAGNOSTICS", "FreeX");
                Environment.SetEnvironmentVariable(optionsVariable, Path.Combine(profile, "options.json"));
                Environment.SetEnvironmentVariable(colorsVariable, Path.Combine(profile, "colors.json"));
                window = CreateShownWindow();
                var textBox = AddTextBox(window, text, width: 120, height: 120);
                textBox.Name = "Accessible object name";
                textBox.HasFill = hasFill;
                textBox.OutlineHasNoFill = noOutline;
                // Retained colors must not defeat explicit No Fill / No Line flags.
                textBox.FillColor = authoredColors ? new CellColor(23, 71, 109) : null;
                textBox.OutlineColor = authoredColors ? new CellColor(137, 83, 29) : null;
                window.Session.UpdateViewportSize(701, 1001);
                var projected = window.Session.Viewport.DrawingObjects.Single(item => item.Id == textBox.Id);
                projected.FillColor.Should().Be(hasFill
                    ? authoredColors ? new CellColor(23, 71, 109) : CellColor.White
                    : null);
                projected.OutlineColor.Should().Be(noOutline
                    ? null
                    : authoredColors ? new CellColor(137, 83, 29) : new CellColor(89, 89, 89));

                var grid = window.RebuildSheetGridForTest();
                var container = FindByAutomationId<global::Avalonia.Controls.Grid>(
                    grid, $"DrawingObjectTextBox{textBox.Id:N}")!;
                container.Should().NotBeNull();
                var surface = container.Children[0].Should().BeOfType<global::Avalonia.Controls.Grid>().Subject;
                var body = surface.Children[0].Should().BeOfType<Border>().Subject;
                body.Measure(new Size(120, 120));
                body.Arrange(new Rect(0, 0, 120, 120));
                if (hasFill)
                    body.Background.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(
                        authoredColors ? Color.FromArgb(242, 23, 71, 109) : Color.FromArgb(242, 255, 255, 255));
                else
                    body.Background.Should().BeNull("No Fill must leave underlying worksheet cells visible");
                if (noOutline)
                    body.BorderBrush.Should().BeNull("No Line must not become a fallback gray border");
                else
                    body.BorderBrush.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(
                        authoredColors ? Color.FromRgb(137, 83, 29) : Color.FromRgb(89, 89, 89));
                body.BorderThickness.Should().Be(new Thickness(noOutline ? 0 : 1));
                var label = body.Child.Should().BeOfType<TextBlock>().Subject;
                label.Text.Should().Be(text, "the accessibility name is not drawing text");
                label.FontFamily.Name.Should().StartWith("Calibri");
                label.FontSize.Should().Be(12);
                label.TextWrapping.Should().Be(TextWrapping.Wrap);
                label.TextTrimming.Should().Be(TextTrimming.None);
                label.Bounds.X.Should().BeApproximately(4, 0.001);
                label.Bounds.Y.Should().BeApproximately(4, 0.001);
                label.Bounds.Width.Should().BeApproximately(112, 0.001);
                label.Bounds.Height.Should().BeApproximately(112, 0.001);
                textBox.Text.Should().Be(text);

                // Selection chrome must remain separate from the authored body outline.
                typeof(MainWindow).GetMethod("SelectDrawingObject",
                    global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [projected]);
                var selectedGrid = window.RebuildSheetGridForTest();
                var selected = FindByAutomationId<global::Avalonia.Controls.Grid>(
                    selectedGrid, $"DrawingObjectTextBox{textBox.Id:N}")!;
                var selectedSurface = selected.Children[0].Should().BeOfType<global::Avalonia.Controls.Grid>().Subject;
                var selectedBody = selectedSurface.Children[0].Should().BeOfType<Border>().Subject;
                selectedBody.BorderThickness.Should().Be(new Thickness(noOutline ? 0 : 1));
                if (!hasFill)
                    selectedBody.Background.Should().BeNull();
                if (noOutline)
                    selectedBody.BorderBrush.Should().BeNull();
                var adorner = selected.Children[1].Should().BeOfType<Canvas>().Subject;
                var selectionBorder = adorner.Children[0].Should().BeOfType<Border>().Subject;
                selectionBorder.BorderThickness.Should().Be(new Thickness(1.5));
                selectionBorder.BorderBrush.Should().BeAssignableTo<ISolidColorBrush>().Which.Color
                    .Should().Be(Color.FromRgb(0x20, 0x7A, 0xC5));
            }
            finally
            {
                try
                {
                    if (window is not null)
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
                }
                finally
                {
                    global::Free.Shared.AppServices.AppProduct.Current = oldProduct;
                    Environment.SetEnvironmentVariable(optionsVariable, oldOptions);
                    Environment.SetEnvironmentVariable(colorsVariable, oldColors);
                }
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BeginTextBoxInlineEdit_MountsRotatedMultilineEditorAtScaledObjectBounds()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 200, height: 80, rotation: 18);
                textBox.TextFontFamily = "Cambria";
                textBox.TextFontSizePoints = 18;
                textBox.TextBold = true;
                textBox.TextItalic = true;
                textBox.TextColor = new CellColor(12, 34, 56);
                textBox.TextHAlign = DrawingShapeTextHAlign.Right;
                textBox.TextVAnchor = DrawingShapeTextVAnchor.Bottom;

                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var renderedGrid = window.RebuildSheetGridForTest();
                var editor = FindByAutomationId<TextBox>(renderedGrid, "TextBoxInlineEditor");
                var chrome = FindByAutomationId<Border>(renderedGrid, "TextBoxInlineEditorChrome");

                editor.Should().NotBeNull();
                chrome.Should().NotBeNull();
                editor!.Text.Should().Be("Before");
                editor.AcceptsReturn.Should().BeTrue();
                editor.TextWrapping.Should().Be(TextWrapping.Wrap);
                editor.GetValue(ScrollViewer.VerticalScrollBarVisibilityProperty)
                    .Should().Be(ScrollBarVisibility.Auto);
                editor.GetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty)
                    .Should().Be(ScrollBarVisibility.Disabled);
                ((global::Avalonia.Media.RotateTransform)editor.RenderTransform!).Angle.Should().Be(18);
                ((global::Avalonia.Media.RotateTransform)chrome!.RenderTransform!).Angle.Should().Be(18);
                editor.FontFamily.Name.Should().StartWith("Cambria");
                editor.FontSize.Should().Be(24);
                editor.FontWeight.Should().Be(FontWeight.Bold);
                editor.FontStyle.Should().Be(FontStyle.Italic);
                editor.TextAlignment.Should().Be(TextAlignment.Right);
                editor.VerticalContentAlignment.Should().Be(global::Avalonia.Layout.VerticalAlignment.Bottom);
                ((ISolidColorBrush)editor.Foreground!).Color.Should().Be(Color.FromRgb(12, 34, 56));
                Canvas.GetLeft(editor).Should().BeGreaterThan(0);
                Canvas.GetTop(editor).Should().BeGreaterThan(0);
                editor.Width.Should().BeGreaterThan(0);
                editor.Height.Should().BeGreaterThan(0);
                AutomationProperties.GetAutomationId(editor).Should().Be("TextBoxInlineEditor");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ModifiedEnterRemainsMultiline_EnterCommitsAsOneUndoableCommand_AndEscapeCancelsLaterEdit()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 180, height: 70);
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var editor = window.TextBoxInlineEditorForTest!;
                editor.Text = "First line";

                var modifiedEnter = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Enter,
                    KeyModifiers = KeyModifiers.Control,
                };
                window.RaiseTextBoxInlineEditorKeyDownForTest(modifiedEnter);
                modifiedEnter.Handled.Should().BeFalse();
                textBox.Text.Should().Be("Before");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();

                editor.Text = "First line\nSecond line";

                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Enter,
                    KeyModifiers = KeyModifiers.None,
                });

                textBox.Text.Should().Be("First line\nSecond line");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
                window.Session.CanUndo.Should().BeTrue();
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                textBox.Text.Should().Be("Before");

                window.BeginTextBoxInlineEditForTest(textBox.Id);
                window.TextBoxInlineEditorForTest!.Text = "Cancelled";
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    KeyModifiers = KeyModifiers.None,
                });

                textBox.Text.Should().Be("Before");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TabCommitsEditedTextBoxAndClosesEditor()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 180, height: 70);
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                window.TextBoxInlineEditorForTest!.Text = "Tabbed";

                var tab = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Tab,
                    KeyModifiers = KeyModifiers.None,
                };
                window.RaiseTextBoxInlineEditorKeyDownForTest(tab);

                tab.Handled.Should().BeTrue();
                textBox.Text.Should().Be("Tabbed");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LostFocusCommitsAfterDeferredFocusSettlement()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 180, height: 70);
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var editor = window.TextBoxInlineEditorForTest!;
                editor.Text = "After focus loss";
                editor.IsFocused.Should().BeTrue();

                window.FocusManager!.Focus(window.SheetGridHostForTest).Should().BeTrue();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);

                textBox.Text.Should().Be("After focus loss");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
                window.FocusManager.GetFocusedElement().Should().NotBe(editor);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task InsertTextBoxStartsEmptyInlineEditor()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                window.InsertTextBoxAtActiveCellForTest();

                var textBox = window.Session.ActiveSheet.TextBoxes.Should().ContainSingle().Subject;
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
                window.TextBoxInlineEditorForTest!.Text.Should().BeEmpty();
                window.SelectedDrawingObjectIdForTest.Should().Be(textBox.Id);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PendingFormulaEditCommitsBeforeTextBoxEditorStarts()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var formulaAddress = window.Session.ActiveCell;
                window.BeginFormulaEditForTest(formulaAddress, "Original");
                window.FormulaBoxTextForTest = "Pending";
                var textBox = AddTextBox(window, "Before", width: 180, height: 70, row: 5, col: 5);

                window.BeginTextBoxInlineEditForTest(textBox.Id);

                sheet.GetValue(formulaAddress).Should().Be(new TextValue("Pending"));
                window.Session.FormulaEditAddress.Should().BeNull();
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ViewportPanRebuildKeepsEditorMountedPositionedAndFocused()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateShownWindow();
            try
            {
                var textBox = AddTextBox(window, "Before", width: 180, height: 70, row: 5, col: 5);
                window.BeginTextBoxInlineEditForTest(textBox.Id);
                var editor = window.TextBoxInlineEditorForTest!;
                var initialLeft = Canvas.GetLeft(editor);
                var initialTop = Canvas.GetTop(editor);

                window.Session.PanViewport(2, 2).Should().BeTrue();
                window.RefreshShellForViewportPanForTest();

                var remounted = FindByAutomationId<TextBox>(window, "TextBoxInlineEditor");
                remounted.Should().BeSameAs(editor);
                remounted!.IsVisible.Should().BeTrue();
                remounted.IsFocused.Should().BeTrue();
                Canvas.GetLeft(remounted).Should().NotBe(initialLeft);
                Canvas.GetTop(remounted).Should().NotBe(initialTop);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(remounted);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ProtectedTextBox_LeavesEditorOpenAndTextUnchangedWhenCommitIsRejected()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var textBox = AddTextBox(window, "Protected", width: 180, height: 70);
                var sheet = window.Session.ActiveSheet;
                sheet.IsProtected = true;
                sheet.ProtectionPermissions.Clear();
                sheet.ProtectionPermissions.Add(SheetProtectionPermission.SelectLockedCells);

                window.BeginTextBoxInlineEditForTest(textBox.Id);
                window.TextBoxInlineEditorForTest!.Text = "Rejected";
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Enter,
                    KeyModifiers = KeyModifiers.None,
                });

                textBox.Text.Should().Be("Protected");
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    KeyModifiers = KeyModifiers.None,
                });
                window.IsTextBoxInlineEditorActiveForTest.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
        }, CancellationToken.None);
    }

    private static TextBoxModel AddTextBox(
        MainWindow window,
        string text,
        double width,
        double height,
        double rotation = 0,
        uint row = 2,
        uint col = 2)
    {
        var sheet = window.Session.ActiveSheet;
        sheet.ShowHeadings = false;
        var textBox = new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, row, col),
            Height = height,
            RotationDegrees = rotation,
            Text = text,
            Width = width,
        };
        sheet.TextBoxes.Add(textBox);
        window.Session.UpdateViewportSize(700, 1000);
        return textBox;
    }

    private static MainWindow CreateShownWindow()
    {
        var window = new MainWindow([]);
        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        window.Session.ActiveSheet.TextBoxes.Clear();
        return window;
    }

    private static T? FindByAutomationId<T>(Control? root, string automationId)
        where T : Control =>
        root is null
            ? null
            : root.GetVisualDescendants()
                .OfType<T>()
                .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == automationId);
}
