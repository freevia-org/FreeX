extern alias ProductionWpf;

using System.Windows;
using FluentAssertions;
using MainWindow = ProductionWpf::FreeX.App.Host.MainWindow;

namespace FreeX.App.Host.Tests;

public sealed class DataValidationInputPromptLayoutTests
{
    [Fact]
    public void PromptBounds_PlaceShortPromptBelowCellWhenItFits()
    {
        var bounds = MainWindow.GetDvInputMessageBounds(new Rect(30, 40, 50, 20), 1.5, new Size(500, 400), 36);

        bounds.Should().Be(new Rect(45, 92, 160, 36));
    }

    [Fact]
    public void PromptBounds_MoveAboveCellNearViewportBottom()
    {
        var bounds = MainWindow.GetDvInputMessageBounds(new Rect(470, 340, 30, 20), 1, new Size(500, 400), 180);

        bounds.Should().Be(new Rect(340, 158, 160, 180));
    }

    [Fact]
    public void PromptBounds_KeepLongPromptInsideSmallViewport()
    {
        var bounds = MainWindow.GetDvInputMessageBounds(new Rect(20, 45, 30, 20), 1, new Size(100, 100), 900);

        bounds.Should().Be(new Rect(0, 0, 100, 100));
    }

    [Fact]
    public void PromptBounds_LimitHeightForScrollingInLargeViewport()
    {
        var bounds = MainWindow.GetDvInputMessageBounds(new Rect(10, 10, 20, 20), 1, new Size(800, 600), 900);

        bounds.Should().Be(new Rect(10, 32, 160, 240));
    }
}
