using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Enables Cocoa text context only for the verified, already loaded integrated native package.</summary>
internal static class FreeWNativeTextContextCapability
{
    internal const string UpstreamCommit = "a8dd6417fd8918570edefdbecd92d16ac7620069";
    // Historical private-patch lineage; this integrated family never reapplies that patch.
    internal const string PatchSha256 = "a32ea93966412e1d7924ad404dee53b3f59a1f681278124eea6c830f766bb1b0";
    internal const string NativeSourceMode = "integrated-source-embedded-v1";
    internal const string GeneratedHeaderSha256 = "9ea6769ada280beec0652067e057269b4a35bbf9f613908aee9e325dc7687fbb";
    internal const string EmbeddedNativeSha256 = "68fd1d83681ff64253665ca72e4dda51f42eee16765645383c23d6cce2648353";
    // HELD until this producer has an actual native/managed qualification envelope.
    internal const string IntegratedQualificationSha256 = "";
    internal const string IdlSha256 = "06a5ebbec0207955291ec75e69dff000a436974155d959a481986b73f1a1c73c";
    internal const string DependencyCommit = "ac1c7946221f90519a9c9923469514da39b1d5cd";
    internal const string DependencyTree = "ee1d60a330ce1429fee21c9378d8952ba40de77d";
    internal const string DependencyPatchSha256 = "4358468aa6f1eaad1b20a7edba65b0b33a86789a473c58ff5732434828917f6a";
    internal const string DependencyArchiveSha256 = "760c28f12b1b6f63614cf25c948b1c723bbdb18a1dd65009e902562ed7c01de5";
    internal const string ManagedNativeSha256 = "426f339faabfa7ac50100f3cf98032f5d2abfab4ba107c4137de6db051e09c3c";
    internal const string LibraryFileName = "libAvaloniaNative.dylib";
    internal const string ManifestFileName = "FreeW.NativeTextContext.json";
    internal const string AssemblyHashKey = "FreeW.NativeTextContext.Sha256";
    internal const string MarkerSymbol = "FreeW_AvaloniaNative_TextContext_V1";
    internal const string MarkerAbi = "cdecl:int32(void)";
    internal const string ManagedInformationalVersion = "12.0.4+ac1c7946221f90519a9c9923469514da39b1d5cd";
    private static readonly Lazy<bool> CurrentProcessBridge = new(VerifyCurrentProcessBridge);

    internal static bool AllowsClient(TopLevel? topLevel) => AllowsBackend(
        OperatingSystem.IsMacOS(), topLevel?.TryGetPlatformHandle()?.HandleDescriptor,
        () => CurrentProcessBridge.Value);

    internal static bool AllowsBackend(bool isMacOS, string? handleDescriptor, Func<bool> verifyPackagedBridge) =>
        !isMacOS || handleDescriptor is not ("NSWindow" or "NSView") || verifyPackagedBridge();

    private static bool VerifyCurrentProcessBridge()
    {
        // The native backend must already exist before this Cocoa window can query a client.
        // Inspect that loaded assembly; never load a candidate assembly to manufacture a match.
        var managedBridges = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name == "Avalonia.Native").ToArray();
        if (managedBridges.Length != 1 || !MatchesLoadedManagedBridge(managedBridges[0]))
            return false;
        var hashes = typeof(FreeWNativeTextContextCapability).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key == AssemblyHashKey).Select(attribute => attribute.Value).ToArray();
        return hashes.Length == 1 && VerifyActivatedPackage(AppContext.BaseDirectory, hashes[0], VerifyAlreadyLoadedMarker);
    }

    internal static bool MatchesManagedVersion(string? version) =>
        string.Equals(version, ManagedInformationalVersion, StringComparison.Ordinal);

    internal static bool MatchesManagedBridge(string? version, string? sha256) =>
        MatchesManagedVersion(version) && string.Equals(sha256, ManagedNativeSha256, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesLoadedManagedBridge(Assembly assembly)
    {
        try
        {
            if (string.IsNullOrEmpty(assembly.Location)) return false;
            using var stream = File.OpenRead(assembly.Location);
            return MatchesManagedBridge(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                Convert.ToHexString(SHA256.HashData(stream)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    // Activation must use the exact qualified embedded leaf, not merely a self-consistent
    // replacement file and assembly metadata. Keep the loaded-image/marker proof downstream.
    internal static bool VerifyActivatedPackage(string directory, string? assemblyHash, Func<string, bool> verifyLoadedMarker) =>
        IsSha256(IntegratedQualificationSha256)
        && string.Equals(assemblyHash, EmbeddedNativeSha256, StringComparison.OrdinalIgnoreCase)
        && VerifyPackage(directory, assemblyHash, verifyLoadedMarker);

    // Kept separate from the loader so malformed/missing package evidence can be tested without
    // loading a native library. The signed library hash is also pinned in the managed assembly.
    internal static bool VerifyPackage(string directory, string? assemblyHash, Func<string, bool> verifyLoadedMarker)
    {
        if (!IsSha256(assemblyHash))
            return false;
        try
        {
            var executableDirectory = new DirectoryInfo(Path.GetFullPath(directory));
            // Bundle sidecars are signed resources, not code beside the Mach-O images. Never
            // rescue an incomplete bundle with legacy evidence misplaced in Contents/MacOS.
            // Standalone publish outputs and private probes deliberately retain the flat layout.
            var isAppBundle = executableDirectory.Name.Equals("MacOS", StringComparison.OrdinalIgnoreCase)
                && executableDirectory.Parent is { } contents
                && contents.Name.Equals("Contents", StringComparison.OrdinalIgnoreCase)
                && contents.Parent?.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) == true;
            var manifestDirectory = isAppBundle
                ? Path.Combine(executableDirectory.Parent!.FullName, "Resources")
                : executableDirectory.FullName;
            var manifestPath = Path.Combine(manifestDirectory, ManifestFileName);
            var libraryPath = Path.GetFullPath(Path.Combine(directory, LibraryFileName));
            var manifestFile = new FileInfo(manifestPath);
            var libraryFile = new FileInfo(libraryPath);
            if (!manifestFile.Exists || manifestFile.Length > 16 * 1024 || manifestFile.LinkTarget is not null
                || !libraryFile.Exists || libraryFile.Length <= 0 || libraryFile.Length > 64 * 1024 * 1024
                || libraryFile.LinkTarget is not null)
                return false;
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = manifest.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1
                || root.GetProperty("contractVersion").GetInt32() != 1
                || root.GetProperty("nativeSourceMode").GetString() != NativeSourceMode
                || root.GetProperty("patchApplied").GetBoolean()
                || root.GetProperty("generatedHeaderSha256").GetString() != GeneratedHeaderSha256
                || root.GetProperty("embeddedNativeSha256").GetString() != EmbeddedNativeSha256
                || root.GetProperty("integratedQualificationSha256").GetString() != IntegratedQualificationSha256
                || root.GetProperty("upstreamCommit").GetString() != UpstreamCommit
                || root.GetProperty("patchSha256").GetString() != PatchSha256
                || root.GetProperty("idlSha256").GetString() != IdlSha256
                || root.GetProperty("dependencyCommit").GetString() != DependencyCommit
                || root.GetProperty("dependencyTree").GetString() != DependencyTree
                || root.GetProperty("dependencyPatchSha256").GetString() != DependencyPatchSha256
                || root.GetProperty("dependencyArchiveSha256").GetString() != DependencyArchiveSha256
                || root.GetProperty("managedNativeSha256").GetString() != ManagedNativeSha256
                || root.GetProperty("managedNativeVersion").GetString() != ManagedInformationalVersion
                || root.GetProperty("generatorVersion").GetString() != "0.11.4"
                || root.GetProperty("libraryFile").GetString() != LibraryFileName
                || root.GetProperty("markerSymbol").GetString() != MarkerSymbol
                || root.GetProperty("markerAbi").GetString() != MarkerAbi
                || !string.Equals(root.GetProperty("librarySha256").GetString(), assemblyHash, StringComparison.OrdinalIgnoreCase))
                return false;
            using var library = File.OpenRead(libraryPath);
            var actualHash = Convert.ToHexString(SHA256.HashData(library));
            return string.Equals(actualHash, assemblyHash, StringComparison.OrdinalIgnoreCase)
                && verifyLoadedMarker(libraryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException
            or FormatException or OverflowException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool VerifyAlreadyLoadedMarker(string path)
    {
        if (!OperatingSystem.IsMacOS())
            return false;
        // Darwin dlfcn.h: NOLOAD returns null unless this exact image is already loaded. LOCAL
        // neither publishes nor replaces process-wide symbols. Balance only our acquired reference.
        const int rtldLazy = 0x1, rtldLocal = 0x4, rtldNoLoad = 0x10;
        var handle = Dlopen(path, rtldLazy | rtldLocal | rtldNoLoad);
        if (handle == IntPtr.Zero)
            return false;
        try
        {
            if (!NativeLibrary.TryGetExport(handle, MarkerSymbol, out var marker)
                || Dladdr(marker, out var info) == 0 || Marshal.PtrToStringUTF8(info.FileName) is not { } loadedPath
                || !string.Equals(Path.GetFullPath(loadedPath), path, StringComparison.Ordinal))
                return false;
            return Marshal.GetDelegateForFunctionPointer<ContractVersion>(marker)() == 1;
        }
        finally { Dlclose(handle); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ContractVersion();

    [StructLayout(LayoutKind.Sequential)]
    private struct DlInfo
    {
        public IntPtr FileName;
        public IntPtr BaseAddress;
        public IntPtr SymbolName;
        public IntPtr SymbolAddress;
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")]
    private static extern IntPtr Dlopen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dladdr")]
    private static extern int Dladdr(IntPtr address, out DlInfo info);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlclose")]
    private static extern int Dlclose(IntPtr handle);
}
