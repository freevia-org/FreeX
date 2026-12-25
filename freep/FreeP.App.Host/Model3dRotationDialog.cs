using System.Windows;
using System.Windows.Controls;
using Free.Shared.Ribbon.Wpf;
using FreeP.App.Compositor;
using FreeP.App.Localization;

namespace FreeP.App.Host;

internal sealed class Model3dRotationDialog : DialogWindow
{
    public Model3dRotationDialog(Model3dRotationSession session)
    {
        Title = "3D Model Rotation";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(14) };
        var angles = session.InitialAngles;
        var boxes = new[] { MakeField("X rotation (degrees)", angles.X), MakeField("Y rotation (degrees)", angles.Y), MakeField("Z rotation (degrees)", angles.Z) };
        panel.Children.Add(new TextBlock { Text = Model3dRotationSession.PreviewNotice, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) });
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var reset = new Button { Content = "Reset", Margin = new Thickness(4) };
        reset.Click += (_, _) => { foreach (var box in boxes) box.Text = Model3dRotationSession.Format(default).X; };
        var ok = new Button { Content = LocalizedUiText.Ok, IsDefault = true, Margin = new Thickness(4) };
        ok.Click += (_, _) =>
        {
            if (session.TryApply(boxes[0].Text, boxes[1].Text, boxes[2].Text))
                DialogResult = true;
            else error.Text = "Enter angles between -360 and 360 degrees.";
        };
        var cancel = new Button { Content = LocalizedUiText.Cancel, IsCancel = true, Margin = new Thickness(4) };
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        TextBox MakeField(string label, string value)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var box = new TextBox { Text = value, Margin = new Thickness(0, 2, 0, 6) };
            panel.Children.Add(box);
            return box;
        }
    }
}
