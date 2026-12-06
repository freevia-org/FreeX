using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using FreeX.App.Host;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class FormatCellsOrientationDialTests
{
    [Fact]
    public void PointerArcMapsToExcelSignedDegreesAndRaisesAngleChanges()
    {
        StaTestRunner.Run(() =>
        {
            var dial = new FormatCellsOrientationDial { Width = 120, Height = 96 };
            dial.Measure(new Size(120, 96));
            dial.Arrange(new Rect(0, 0, 120, 96));
            dial.Angle = 10;

            var reportedAngles = new List<int>();
            dial.AngleChanged += (_, angle) => reportedAngles.Add(angle);

            dial.SetAngleFromPointer(new Point(60, 2));
            dial.Angle.Should().Be(0, "the top of the protractor is horizontal text");
            dial.SetAngleFromPointer(new Point(2, 80));
            dial.Angle.Should().Be(90, "the left side tilts text counterclockwise");
            dial.SetAngleFromPointer(new Point(118, 80));
            dial.Angle.Should().Be(-90, "the right side tilts text clockwise");

            reportedAngles.Should().Equal(0, 90, -90);
        });
    }

    [Fact]
    public void AlignmentDialogKeepsDialAndExactDegreeEntrySynchronizedIncludingStackedText()
    {
        StaTestRunner.Run(() =>
        {
            var dialog = new FormatCellsDialog(
                new CellStyle { TextRotation = 255 },
                WorkbookTheme.Office,
                FormatCellsDialogTab.Alignment);
            dialog.Show();
            DispatcherTestPump.PumpDispatcher();

            try
            {
                var dial = dialog.FindName("DlgOrientationDial") as FormatCellsOrientationDial;
                var degrees = dialog.FindName("DlgTextRotationBox") as TextBox;
                dial.Should().NotBeNull();
                degrees.Should().NotBeNull();

                dial!.Angle.Should().Be(255);
                degrees!.Text.Should().Be("255", "opening stacked vertical text must not normalize it to zero degrees");

                dial.SetAngleFromPointer(new Point(0, dial.ActualHeight - 16));
                degrees.Text.Should().Be("90", "dragging the indicator should update exact degree entry");

                degrees.Text = "-37";
                dial.Angle.Should().Be(-37, "manual degree entry should move the protractor indicator");

                dial.Focus();
                Keyboard.Focus(dial);
                RaiseKey(dial, Key.Left);
                dial.Angle.Should().Be(-36);
                degrees.Text.Should().Be("-36");
                RaiseKey(dial, Key.Home);
                dial.Angle.Should().Be(0);
                degrees.Text.Should().Be("0");
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void AnglePropertyClampsPointerAnglesAndPreservesStackedTextValue()
    {
        StaTestRunner.Run(() =>
        {
            var dial = new FormatCellsOrientationDial();

            dial.Angle = 120;
            dial.Angle.Should().Be(90);
            dial.Angle = -120;
            dial.Angle.Should().Be(-90);
            dial.Angle = 255;
            dial.Angle.Should().Be(255);
        });
    }

    private static void RaiseKey(FormatCellsOrientationDial dial, Key key)
    {
        var source = PresentationSource.FromVisual(dial);
        source.Should().NotBeNull();
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source!, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.KeyDownEvent
        };
        dial.RaiseEvent(args);
    }
}
