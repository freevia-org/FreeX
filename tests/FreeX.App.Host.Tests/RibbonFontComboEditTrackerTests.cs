using System.Windows.Controls;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class RibbonFontComboEditTrackerTests
{
    [Fact]
    public void LeavingUnchangedFontBox_DoesNotApplyDisplayedFontToMixedSelection()
    {
        StaTestRunner.Run(() =>
        {
            var tracker = new RibbonFontComboEditTracker();
            var combo = new ComboBox { IsEditable = true, Text = "Calibri" };

            tracker.Begin(combo);
            tracker.Begin(combo); // focus moves between children of the same combo

            tracker.Finish(combo).Should().BeFalse();
        });
    }

    [Fact]
    public void EditedText_CommitsOnceAndTracksEachBoxIndependently()
    {
        StaTestRunner.Run(() =>
        {
            var tracker = new RibbonFontComboEditTracker();
            var font = new ComboBox { IsEditable = true, Text = "Calibri" };
            var size = new ComboBox { IsEditable = true, Text = "11" };
            tracker.Begin(font);
            tracker.Begin(size);
            font.Text = "Arial";

            tracker.Finish(font).Should().BeTrue();
            tracker.Finish(font).Should().BeFalse();
            tracker.Finish(size).Should().BeFalse();
        });
    }

    [Fact]
    public void ExplicitCommit_DoesNotCommitAgainOnFocusLoss()
    {
        StaTestRunner.Run(() =>
        {
            var tracker = new RibbonFontComboEditTracker();
            var combo = new ComboBox { IsEditable = true, Text = "11" };
            tracker.Begin(combo);
            combo.Text = "14";
            tracker.MarkCommitted(combo);

            tracker.Finish(combo).Should().BeFalse();
        });
    }
}
