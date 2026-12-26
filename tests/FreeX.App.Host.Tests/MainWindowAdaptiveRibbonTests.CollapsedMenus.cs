using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowAdaptiveRibbonTests
{
    [Fact]
    public void CollapsedRibbonMenuItems_MirrorSourceMenuStateAndOpenedUpdates()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SelectRibbonTab("View", 220);
            var freezePanes = harness.CollapsedActiveMenuItem("Window", "Freeze Panes");

            freezePanes.Should().NotBeNull(harness.DebugActiveRibbonChildren);

            // The collapsed Window overflow clones the live "Freeze Panes" submenu, so it must mirror the
            // source's full set of options together with their keyboard shortcuts.
            var options = freezePanes!.Items.OfType<MenuItem>().ToList();
            options.Select(item => item.Header?.ToString())
                .Should().Equal(new[] { "Freeze Panes", "Freeze Top Row", "Freeze First Column", "Unfreeze Panes" },
                    "the cloned Freeze Panes submenu should mirror every source option in order");
            options.Select(item => item.InputGestureText)
                .Should().Equal(new[] { "F", "R", "C", "U" },
                    "each cloned option should carry the same keyboard shortcut as its source item");

            // Opening the cloned submenu must run the source's deferred refresh path without throwing and
            // leave the option set intact (it is the live submenu-opened update hook for the clone).
            freezePanes.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, freezePanes));
            freezePanes.Items.OfType<MenuItem>().Select(item => item.Header?.ToString())
                .Should().Equal(new[] { "Freeze Panes", "Freeze Top Row", "Freeze First Column", "Unfreeze Panes" },
                    "the cloned submenu options should stay stable after the submenu-opened refresh runs");
        });
    }

}
