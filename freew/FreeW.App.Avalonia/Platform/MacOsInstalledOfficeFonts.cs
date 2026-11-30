using System.Security;

namespace FreeW.App.Avalonia.Platform;

/// <summary>Uses an existing local Office Aptos family for this process, before font caches start.</summary>
internal static class MacOsInstalledOfficeFonts
{
    internal static readonly string[] BundleIdentifiers =
    [
        "com.microsoft.Word", "com.microsoft.Excel", "com.microsoft.Powerpoint", "com.microsoft.onenote.mac",
    ];

    private static readonly (string File, string PostScript, uint Traits)[] Faces =
    [
        ("Aptos.ttf", "Aptos", 0),
        ("Aptos-Bold.ttf", "Aptos-Bold", 2),
        ("Aptos-Italic.ttf", "Aptos-Italic", 1),
        ("Aptos-Bold-Italic.ttf", "Aptos-BoldItalic", 3),
    ];

    internal static void Initialize()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        try
        {
            using var services = new MacOsOfficeFontServices();
            TryLoad(services);
        }
        catch (Exception error) when (IsAccessFailure(error))
        {
            // Optional installed assets must not prevent opening a document.
        }
    }

    internal static bool TryLoad(IInstalledOfficeFontServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        try
        {
            // Respect a user's existing family and version, including incomplete local families.
            if (services.IsAptosAvailable())
                return false;
        }
        catch (Exception error) when (IsAccessFailure(error)) { return false; }

        foreach (var identifier in BundleIdentifiers)
        {
            List<string>? paths = null;
            try
            {
                var application = services.FindApplication(identifier);
                if (application is null
                    || !string.Equals(services.GetBundleIdentifier(application), identifier, StringComparison.Ordinal))
                    continue;

                paths = [];
                foreach (var face in Faces)
                {
                    var path = Path.Combine(application, "Contents", "Resources", "DFonts", face.File);
                    var descriptor = services.ReadFont(path);
                    if (descriptor is null
                        || !string.Equals(descriptor.Family, "Aptos", StringComparison.Ordinal)
                        || !string.Equals(descriptor.PostScriptName, face.PostScript, StringComparison.Ordinal)
                        || (descriptor.SymbolicTraits & 3) != face.Traits)
                    {
                        paths = null;
                        break;
                    }
                    paths.Add(path);
                }
            }
            catch (Exception error) when (IsAccessFailure(error)) { continue; }

            if (paths is null)
                continue;

            // Do not combine versions from several apps. Roll back only registrations we own if
            // this family's registration is incomplete, and leave the normal fallback available.
            var registered = new List<string>();
            var completed = false;
            try
            {
                foreach (var path in paths)
                {
                    if (!services.RegisterForProcess(path))
                        return false;
                    registered.Add(path);
                }
                completed = true;
                return true;
            }
            catch (Exception error) when (IsAccessFailure(error)) { return false; }
            finally
            {
                if (!completed)
                {
                    for (var index = registered.Count - 1; index >= 0; index--)
                    {
                        try { services.UnregisterForProcess(registered[index]); }
                        catch (Exception error) when (IsAccessFailure(error)) { }
                    }
                }
            }
        }
        return false;
    }

    private static bool IsAccessFailure(Exception error) => error is
        IOException or UnauthorizedAccessException or SecurityException or
        DllNotFoundException or EntryPointNotFoundException;
}

internal sealed record InstalledOfficeFontDescriptor(string Family, string PostScriptName, uint SymbolicTraits);

internal interface IInstalledOfficeFontServices
{
    bool IsAptosAvailable();
    string? FindApplication(string bundleIdentifier);
    string? GetBundleIdentifier(string application);
    InstalledOfficeFontDescriptor? ReadFont(string path);
    bool RegisterForProcess(string path);
    void UnregisterForProcess(string path);
}
