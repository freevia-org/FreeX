using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Enables Cocoa text context only for the verified, already loaded FreeW-local native patch.</summary>
internal static class FreeWNativeTextContextCapability
{
    internal const string UpstreamCommit = "a8dd6417fd8918570edefdbecd92d16ac7620069";
    internal const string PatchSha256 = "bc4cee2a467a0fd2efd8c749f249f4b1ecc2ee395d11b84d4f03c69767ce8561";
    internal const string IdlSha256 = "80da9051949e0ea486ea68ba7ceeb6966b663118b5b562d2b8db683709334725";
    internal const string DependencyCommit = "a5e154f3ebfe29ca13c37815e738d6e7cad1906c";
    internal const string DependencyTree = "00bb220d07dfca4d2999dda2a68685b56ca61cbe";
    internal const string DependencyPatchSha256 = "04beba8d4491a116f774ce673b59be3f5bbdf5b2d10d1d19647768522aac5cd0";
    internal const string DependencyArchiveSha256 = "44d241da42afb2462251ffb91870fd3823d8d0e64f1fb94fe477531398d2bf5e";
    internal const string ManagedNativeSha256 = "bf1975c2cbd8dfc2e236f8ee50ff6e581f814bb7d71134895597363fcd914e31";
    internal const string LibraryFileName = "libAvaloniaNative.dylib";
    internal const string ManifestFileName = "FreeW.NativeTextContext.json";
    internal const string AssemblyHashKey = "FreeW.NativeTextContext.Sha256";
    internal const string MarkerSymbol = "FreeW_AvaloniaNative_TextContext_V1";
    internal const string MarkerAbi = "cdecl:int32(void)";
    internal const string ManagedInformationalVersion = "12.0.4+a5e154f3ebfe29ca13c37815e738d6e7cad1906c";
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
        return hashes.Length == 1 && VerifyPackage(AppContext.BaseDirectory, hashes[0], VerifyAlreadyLoadedMarker);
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
