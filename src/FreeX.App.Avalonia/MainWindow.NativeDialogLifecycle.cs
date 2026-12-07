using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static Action ConfigureNativeDialogInitialFocus(
        Window dialog,
        Control root,
        Control initialFocus) =>
        ConfigureNativeDialogInitialFocusWithResolver(dialog, root, () => initialFocus);

    private static Action ConfigureNativeDialogInitialFocusWithResolver(
        Window dialog,
        Control root,
        Func<Control?> resolveInitialFocus)
    {
        dialog.Focusable = true;
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);

        var initialFocusComplete = false;
        var focusAttemptInProgress = false;
        var timedRetryCount = 0;
        var timedRetries = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };

        EventHandler? layoutUpdated = null;

        void CompleteInitialFocus()
        {
            initialFocusComplete = true;
            timedRetries.Stop();
            dialog.LayoutUpdated -= layoutUpdated;
        }

        bool EstablishInitialFocus()
        {
            if (initialFocusComplete || focusAttemptInProgress || !dialog.IsVisible)
                return initialFocusComplete;

            focusAttemptInProgress = true;
            try
            {
                var initialFocus = resolveInitialFocus();
                if (initialFocus is not null && initialFocus.IsVisible && initialFocus.IsEffectivelyEnabled)
                {
                    initialFocus.BringIntoView();
                    if (initialFocus.Focus() &&
                        ReferenceEquals(dialog.FocusManager?.GetFocusedElement(), initialFocus))
                    {
                        CompleteInitialFocus();
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                focusAttemptInProgress = false;
            }
        }

        void QueueFocusRetries()
        {
            Dispatcher.UIThread.Post(() => EstablishInitialFocus(), DispatcherPriority.Input);
            Dispatcher.UIThread.Post(() => EstablishInitialFocus(), DispatcherPriority.Background);
            if (!initialFocusComplete && !timedRetries.IsEnabled)
                timedRetries.Start();
        }

        timedRetries.Tick += (_, _) =>
        {
            timedRetryCount++;
            if (EstablishInitialFocus() || !dialog.IsVisible || timedRetryCount >= 8)
                timedRetries.Stop();
        };

        layoutUpdated = (_, _) =>
        {
            if (EstablishInitialFocus())
                dialog.LayoutUpdated -= layoutUpdated;
        };

        dialog.LayoutUpdated += layoutUpdated;
        dialog.Opened += (_, _) =>
        {
            dialog.Activate();
            dialog.UpdateLayout();
            EstablishInitialFocus();
            QueueFocusRetries();
        };
        dialog.Activated += (_, _) =>
        {
            EstablishInitialFocus();
            if (!initialFocusComplete)
                QueueFocusRetries();
        };
        dialog.Closed += (_, _) => CompleteInitialFocus();

        // An explicit later focus decision supersedes all queued, timed and layout retries.
        return CompleteInitialFocus;
    }

    private static void ConfigureDeferredDialogCancel(Window dialog, Button cancelButton)
    {
        dialog.AddHandler(
            InputElement.KeyDownEvent,
            (_, args) =>
            {
                if (args.Key != Key.Escape || args.KeyModifiers != KeyModifiers.None)
                    return;

                args.Handled = true;
                Dispatcher.UIThread.Post(
                    () => InvokeDeferredDialogCancel(dialog, cancelButton),
                    DispatcherPriority.Input);
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    private static void InvokeDeferredDialogCancel(Window dialog, Button cancelButton)
    {
        if (!dialog.IsVisible)
            return;

        cancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, cancelButton));
        if (dialog.IsVisible)
            dialog.Close();
    }
}
