using System.Reflection;

namespace Free.Shared.AppServices;

/// <summary>How a build of a Free-family app reaches users.</summary>
public enum DistributionChannelKind
{
    /// <summary>GitHub Releases / direct download. The app updates itself (Velopack).</summary>
    Direct,

    /// <summary>Microsoft Store (MSIX). The Store installs, updates, and uninstalls the app.</summary>
    MicrosoftStore,

    /// <summary>Mac App Store (sandboxed). The App Store installs and updates the app.</summary>
    MacAppStore,
}

/// <summary>
/// Build-time distribution channel, stamped by the <c>FreeDistributionChannel</c> MSBuild property
/// (see Directory.Build.props) as <c>AssemblyMetadata("FreeDistributionChannel", ...)</c>. Store
/// builds must not self-update, register file associations, or point users at other download
/// sites, so those paths ask this type first.
/// </summary>
public static class DistributionChannel
{
    public const string MetadataKey = "FreeDistributionChannel";
    public const string StoreProductUrlMetadataKey = "FreeStoreProductUrl";

    private static readonly Lazy<DistributionChannelKind> CurrentKind =
        new(() => FromAssembly(Assembly.GetEntryAssembly()));

    /// <summary>The channel of the running app (entry assembly). Direct when unstamped.</summary>
    public static DistributionChannelKind Current => CurrentKind.Value;

    /// <summary>True when an app store owns installation and updates.</summary>
    public static bool IsStoreManaged => IsStore(Current);

    public static bool IsStore(DistributionChannelKind kind) =>
        kind is DistributionChannelKind.MicrosoftStore or DistributionChannelKind.MacAppStore;

    public static DistributionChannelKind FromAssembly(Assembly? assembly) =>
        Parse(GetMetadata(assembly, MetadataKey));

    /// <summary>The store listing URL stamped into the build, or null when none was supplied.</summary>
    public static string? GetStoreProductUrl(Assembly? assembly = null)
    {
        var value = GetMetadata(assembly ?? Assembly.GetEntryAssembly(), StoreProductUrlMetadataKey);
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri
            : null;
    }

    public static DistributionChannelKind Parse(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "microsoftstore" or "msstore" or "msix" => DistributionChannelKind.MicrosoftStore,
            "macappstore" or "mas" => DistributionChannelKind.MacAppStore,
            _ => DistributionChannelKind.Direct,
        };

    private static string? GetMetadata(Assembly? assembly, string key) =>
        assembly?
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, key, StringComparison.Ordinal))?
            .Value;
}
