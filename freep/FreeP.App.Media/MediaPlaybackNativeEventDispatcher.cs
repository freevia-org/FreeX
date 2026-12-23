namespace FreeP.App.Media;

/// <summary>Checks native ownership on the destination context, not at event arrival.</summary>
public sealed class MediaPlaybackNativeEventDispatcher(SynchronizationContext context, Func<object?> currentPlayer)
{
    public void Post(object originatingPlayer, Action callback) => context.Post(_ =>
    {
        if (ReferenceEquals(originatingPlayer, currentPlayer()))
            callback();
    }, null);
}
