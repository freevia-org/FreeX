using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewKeyboardSelectionTests
{
    [Fact]
    public async Task ShiftArrows_SelectWholeTextElementsAcrossRuns_AndCollapse()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            const string text = "A😀e\u0301Z";
            var canvas = new PrintPreviewTextCanvas();
            var first = new SelectableTextBlock { Text = "A😀" };
            var second = new SelectableTextBlock { Text = "e\u0301Z" };
            Canvas.SetLeft(second, 50);
            canvas.Children.Add(first);
            canvas.Children.Add(second);
            canvas.RegisterText(0, first, new PreviewTextSource(0, text, 0));
            canvas.RegisterText(1, second, new PreviewTextSource(0, text, 3));
            var window = new Window { Width = 300, Height = 100, Content = canvas };
            try
            {
                window.Show();
                canvas.Focus();
                void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers)
                {
                    window.KeyPress(key, modifiers, physical, null);
                    window.KeyRelease(key, modifiers, physical, null);
                }

                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
                canvas.GetSelectedText().Should().Be("A");
                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
                canvas.GetSelectedText().Should().Be("A😀");
                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
                canvas.GetSelectedText().Should().Be("A😀e\u0301");
                Press(Key.Left, PhysicalKey.ArrowLeft, RawInputModifiers.None);
                canvas.HasSelection.Should().BeFalse();
                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
                canvas.GetSelectedText().Should().Be("A");
                Press(Key.End, PhysicalKey.End, RawInputModifiers.Shift);
                canvas.GetSelectedText().Should().Be(text);
                Press(Key.Home, PhysicalKey.Home, RawInputModifiers.None);
                canvas.HasSelection.Should().BeFalse();
                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift | RawInputModifiers.Alt);
                canvas.GetSelectedText().Should().Be("A😀");
                Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift | RawInputModifiers.Alt);
                canvas.GetSelectedText().Should().Be(text);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
    [Fact]
    public async Task WordSelection_ContinuesAcrossFormattedRuns()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            const string text = "formatting words";
            var canvas = new PrintPreviewTextCanvas();
            var first = new SelectableTextBlock { Text = "for" };
            var second = new SelectableTextBlock { Text = "matting words" };
            Canvas.SetLeft(second, 30);
            canvas.Children.Add(first);
            canvas.Children.Add(second);
            canvas.RegisterText(0, first, new PreviewTextSource(0, text, 0));
            canvas.RegisterText(1, second, new PreviewTextSource(0, text, 3));
            var window = new Window { Width = 300, Height = 100, Content = canvas };
            try
            {
                window.Show();
                canvas.Focus();
                void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers)
                {
                    window.KeyPress(key, modifiers, physical, null);
                    window.KeyRelease(key, modifiers, physical, null);
                }

                var wordSelection = RawInputModifiers.Shift | RawInputModifiers.Alt;
                Press(Key.Right, PhysicalKey.ArrowRight, wordSelection);
                canvas.GetSelectedText().Should().Be("formatting ");
                Press(Key.Right, PhysicalKey.ArrowRight, wordSelection);
                canvas.GetSelectedText().Should().Be(text);
                Press(Key.Left, PhysicalKey.ArrowLeft, wordSelection);
                canvas.GetSelectedText().Should().Be("formatting ");
                Press(Key.Left, PhysicalKey.ArrowLeft, wordSelection);
                canvas.HasSelection.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

}
