using Avalonia.Media.Imaging;
using FreeW.App.Presentation.Dialogs;
using Tmds.DBus.Protocol;
using PortalRequest = FreeW.App.Avalonia.Portal.Request;
using PortalScreenshot = FreeW.App.Avalonia.Portal.Screenshot;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Uses the compositor's own area selector when the screenshot portal supports it.</summary>
internal static class WaylandScreenClipPortal
{
    private const string Destination = "org.freedesktop.portal.Desktop";
    private const string DesktopPath = "/org/freedesktop/portal/desktop";
    private const uint AreaTarget = 4;

    public static async Task<(bool Handled, ScreenClipCapture? Capture)> TryCaptureAsync(CancellationToken cancellationToken)
    {
        var address = DBusAddress.Session;
        if (string.IsNullOrEmpty(address))
            return (false, null);

        using var connection = new DBusConnection(address);
        PortalScreenshot screenshot;
        try
        {
            await connection.ConnectAsync().AsTask().WaitAsync(cancellationToken);
            screenshot = new PortalScreenshot(connection, Destination, DesktopPath);
            var targets = await screenshot.GetAvailableTargetsAsync().WaitAsync(cancellationToken);
            if ((targets & AreaTarget) == 0 || string.IsNullOrEmpty(connection.UniqueName))
                return (false, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Older portals do not expose AvailableTargets. Let the host use its existing fallback.
            return (false, null);
        }

        var token = "freew" + Guid.NewGuid().ToString("N");
        var sender = connection.UniqueName!.TrimStart(':').Replace('.', '_');
        var requestPath = $"{DesktopPath}/request/{sender}/{token}";
        var request = new PortalRequest(connection, Destination, requestPath);
        var completion = new TaskCompletionSource<(uint Response, Dictionary<string, VariantValue> Results)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var observer = await request.WatchResponseAsync((error, response) =>
        {
            if (error is not null)
                completion.TrySetException(error);
            else
                completion.TrySetResult(response);
        }, false);
        var options = new Dictionary<string, VariantValue>
        {
            ["handle_token"] = VariantValue.String(token),
            ["interactive"] = VariantValue.Bool(true),
            ["target"] = VariantValue.UInt32(AreaTarget)
        };

        (uint Response, Dictionary<string, VariantValue> Results) response;
        try
        {
            var handle = await screenshot.ScreenshotAsync(string.Empty, options).WaitAsync(cancellationToken);
            if (handle.ToString() != requestPath)
                throw new InvalidOperationException("The screenshot portal returned an unexpected request path.");
            response = await completion.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { await request.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception) { }
            throw;
        }

        if (response.Response == 1)
            return (true, null);
        if (response.Response != 0 || !response.Results.TryGetValue("uri", out var uriValue)
            || uriValue.Type != VariantValueType.String || !TryGetLocalImageUri(uriValue.GetString(), out var uri))
            throw new InvalidOperationException("The screenshot portal did not return a local image.");

        // The portal owns the returned file; copy its pixels without deleting it.
        var bytes = await FileByteReadWorkflow.ReadLocalPathBytesAsync(uri!.LocalPath, cancellationToken);
        using var input = new MemoryStream(bytes, writable: false);
        using var bitmap = new Bitmap(input);
        using var png = new MemoryStream();
        bitmap.Save(png);
        return (true, new ScreenClipCapture(png.ToArray(), bitmap.PixelSize.Width, bitmap.PixelSize.Height));
    }

    internal static bool TryGetLocalImageUri(string? value, out Uri? uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.IsFile && !uri.IsUnc
        && string.IsNullOrEmpty(uri.Host);
}
