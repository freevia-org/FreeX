using System.Windows.Input;
using System.Windows.Threading;

namespace FreeX.App.Host;

public partial class MainWindow
{
    /// <summary>
    /// Like Excel, the worksheet takes the keyboard again when the window comes back from a
    /// dialog and nothing in it holds focus: after Ctrl+T's Create Table dialog closed, focus was
    /// left nowhere and every later key, Ctrl+S included, was lost.
    /// </summary>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsActive && SheetGrid is not null &&
                (Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, this)))
            {
                SheetGrid.Focus();
            }
        }));
    }
}
