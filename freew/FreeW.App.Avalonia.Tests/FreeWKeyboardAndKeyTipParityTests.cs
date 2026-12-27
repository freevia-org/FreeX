using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia;
using FreeW.App.Avalonia.Ribbon;
using FreeW.Core.Model;
using FreeW.Ribbon.Definitions;

namespace FreeW.App.Avalonia.Tests;

public sealed class FreeWKeyboardAndKeyTipParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task StandaloneAltTogglesKeyTipsAndEscapeDismissesThem()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                Press(window, Key.LeftAlt).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();

                Press(window, Key.LeftAlt).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();

                Press(window, Key.RightAlt).Handled.Should().BeTrue();
                Press(window, Key.Escape).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task StandaloneF10UsesTheSameKeyTipModeAsAlt()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                Press(window, Key.F10).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();

                Press(window, Key.Escape).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShiftF10RemainsAvailableToTheContextMenuRoute()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var shortcut = Press(window, Key.F10, KeyModifiers.Shift);

                shortcut.Handled.Should().BeFalse();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AvaloniaShellRendersOneAuthoritativeFileKeyTip()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var tabs = window.RibbonControlForTest.Should().BeOfType<TabControl>().Subject;
                tabs.Items.OfType<TabItem>().Count(item => item.Tag?.ToString() == "FileTab")
                    .Should().Be(1);
                tabs.Items.OfType<TabItem>().Count(item => item.Tag?.ToString() == "file")
                    .Should().Be(0);

                Press(window, Key.LeftAlt).Handled.Should().BeTrue();
                Press(window, Key.F).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task VisibleKeyTipActivatesMatchingTopLevelTab()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                Press(window, Key.LeftAlt);
                var activation = Press(window, Key.N);

                activation.Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();
                var tabs = window.RibbonControlForTest.Should().BeOfType<TabControl>().Subject;
                ((TabItem)tabs.SelectedItem!).Tag.Should().Be("insert");
                Press(window, Key.Escape).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task UnknownTopLevelKeyLeavesKeyTipsVisible()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                Press(window, Key.LeftAlt);
                var unknown = Press(window, Key.Q);

                unknown.Handled.Should().BeFalse();
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HomeBoldKeyTipRunsTheCommandBeforeReturningToEditing()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph());
                window.Editor.LoadDocument(document);

                Press(window, Key.LeftAlt).Handled.Should().BeTrue();
                Press(window, Key.H).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();
                Press(window, Key.D1).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
                window.Editor.InsertText("Bold");
                ((Paragraph)window.Editor.Document.Blocks[0]).Runs.Should()
                    .Contain(run => run.Text == "Bold" && run.Formatting.Bold);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task InsertShapesKeyTipsOpenTheMenuAndExecuteItsItem()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph());
                window.Editor.LoadDocument(document);

                Press(window, Key.LeftAlt);
                Press(window, Key.N);
                Press(window, Key.S);
                Press(window, Key.H);
                window.RibbonKeyTipsVisibleForTest.Should().BeTrue();
                Press(window, Key.R).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
                ((Paragraph)window.Editor.Document.Blocks[0]).Runs.Should()
                    .Contain(run => run.Shape != null && run.Shape.Kind == ShapeKind.Rectangle);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NarrowRibbonKeyTipsOpenTheRenderedCollapsedGroup()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var host = new Window { Width = 180, Height = 200 };
            try
            {
                var ribbon = window.RibbonControlForTest!;
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph());
                window.Editor.LoadDocument(document);
                ((Border)ribbon.Parent!).Child = null;
                host.Content = ribbon;
                host.Show();
                host.Measure(new Size(180, 200));
                host.Arrange(new Rect(0, 0, 180, 200));
                Press(window, Key.LeftAlt);
                Press(window, Key.H);

                var collapsed = ribbon.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsVisible && Equals(button.Tag, "collapsed:font"));
                var groupId = ((string)collapsed.Tag!)["collapsed:".Length..];
                var portable = FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia);
                var definition = FreeWAvaloniaKeyTipProjection.Apply(portable, FreeWRibbon.Build());
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var tip = definition.FindTab("home")!.Groups
                    .Select(group => (group.Id, Tip: RibbonCollapsedGroupPresentationPlanner.ResolveGroupKeyTip(group, used)))
                    .Single(group => group.Id == groupId).Tip;
                foreach (var character in tip)
                {
                    var key = Enum.Parse<Key>(char.IsDigit(character) ? $"D{character}" : character.ToString());
                    Press(window, key).Handled.Should().BeTrue();
                }

                collapsed.Flyout!.IsOpen.Should().BeTrue();
                Press(window, Key.D1).Handled.Should().BeTrue();
                window.RibbonKeyTipsVisibleForTest.Should().BeFalse();
                collapsed.Flyout.IsOpen.Should().BeFalse();
                window.Editor.InsertText("Bold");
                ((Paragraph)window.Editor.Document.Blocks[0]).Runs.Should()
                    .Contain(run => run.Text == "Bold" && run.Formatting.Bold);
            }
            finally
            {
                host.Close();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShiftF1ReachesRevealFormattingWithoutControl()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.RevealPane.IsVisible.Should().BeFalse();

                var shortcut = Press(window, Key.F1, KeyModifiers.Shift);

                shortcut.Handled.Should().BeTrue();
                window.RevealPane.IsVisible.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(KeyModifiers.Control)]
    [InlineData(KeyModifiers.Meta)]
    public async Task SelectAllUsesTheSharedControlGestureOnDesktopPlatforms(KeyModifiers modifier)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                const string text = "Select this document text";
                window.Editor.InsertText(text);
                window.Editor.SelectedText.Should().BeEmpty();

                var shortcut = Press(window, Key.A, modifier);

                shortcut.Handled.Should().BeTrue();
                window.Editor.SelectedText.Should().Be(text);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CtrlShiftZIsNotClaimedWhenWpfDoesNotMapIt()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                Press(window, Key.Z, KeyModifiers.Control | KeyModifiers.Shift)
                    .Handled.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static KeyEventArgs Press(
        MainWindow window,
        Key key,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = modifiers };
        window.RaiseKeyDownForTest(args);
        return args;
    }
}
