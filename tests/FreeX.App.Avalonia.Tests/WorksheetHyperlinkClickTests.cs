using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetHyperlinkClickTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PlainClickFollowsOnReleaseButDragSelects(bool drag, bool merged)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            var link = new CellAddress(sheet.Id, 1, 1);
            var destination = new CellAddress(sheet.Id, 3, 3);
            sheet.SetCell(link, new TextValue("Link"));
            if (merged)
                sheet.AddMergedRegion(new GridRange(link, new CellAddress(sheet.Id, 1, 2)));
            sheet.Hyperlinks[link] = "C3";
            sheet.HyperlinkMetadata[link] = new HyperlinkMetadata(HyperlinkTargetKind.PlaceInThisDocument);
            window.Session.UpdateViewportSize(881, 1440);
            window.Show();
            try
            {
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                Point CellCenter(string id)
                {
                    var cell = window.GetVisualDescendants().OfType<Border>()
                        .Single(c => AutomationProperties.GetAutomationId(c) == "Cell_" + id);
                    return cell.TranslatePoint(new Point(cell.Bounds.Width * (merged ? 0.75 : 0.5), cell.Bounds.Height / 2), window)!.Value;
                }
                var start = CellCenter("A1");
                var end = drag ? CellCenter("B1") : start;
                window.MouseMove(start, RawInputModifiers.None);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.Session.ActiveCell.Should().Be(link);
                if (drag)
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
                if (drag)
                {
                    window.Session.ActiveCell.Should().Be(link);
                    window.Session.SelectedRange.End.Col.Should().Be(2);
                }
                else
                    window.Session.ActiveCell.Should().Be(destination);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public void FollowRequiresSameCellSmallMovementAndTimelyRelease()
    {
        var address = new CellAddress(SheetId.New(), 1, 1);
        var click = new WorksheetHyperlinkClick(address, new Point(10, 10), 0);
        var limit = TimeSpan.FromSeconds(1);
        click.ShouldFollow(address, new Point(12, 11), Stopwatch.Frequency / 2, limit).Should().BeTrue();
        click.ShouldFollow(address, new Point(14, 10), 0, limit).Should().BeFalse();
        click.ShouldFollow(null, new Point(10, 10), 0, limit).Should().BeFalse();
        click.ShouldFollow(address, new Point(10, 10), Stopwatch.Frequency * 2, limit).Should().BeFalse();
    }
}
