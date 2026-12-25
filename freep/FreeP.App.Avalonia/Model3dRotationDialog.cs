using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeP.App.Compositor;
using FreeP.App.Localization;

namespace FreeP.App.Avalonia;

internal sealed class Model3dRotationDialog : FreePDialogWindow
{
    public Model3dRotationDialog(Model3dRotationSession session)
    {
        Title = "3D Model Rotation";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 6 };
        var angles = session.InitialAngles;
        var boxes = new[] { MakeField("X rotation (degrees)", angles.X), MakeField("Y rotation (degrees)", angles.Y), MakeField("Z rotation (degrees)", angles.Z) };
        panel.Children.Add(new TextBlock { Text = Model3dRotationSession.PreviewNotice, TextWrapping = TextWrapping.Wrap });
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) => { foreach (var box in boxes) box.Text = Model3dRotationSession.Format(default).X; };
        var ok = new Button { Content = LocalizedUiText.Ok, IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (session.TryApply(boxes[0].Text, boxes[1].Text, boxes[2].Text))
                Close(true);
            else error.Text = "Enter angles between -360 and 360 degrees.";
        };
        var cancel = new Button { Content = LocalizedUiText.Cancel, IsCancel = true };
        cancel.Click += (_, _) => Close(false);
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        TextBox MakeField(string label, string value)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var box = new TextBox { Text = value };
            panel.Children.Add(box);
            return box;
        }
    }
}
