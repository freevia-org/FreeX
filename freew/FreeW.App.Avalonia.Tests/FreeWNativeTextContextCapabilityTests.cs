using System.Security.Cryptography;
using System.Text.Json;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class FreeWNativeTextContextCapabilityTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("12.0.4", false)]
    [InlineData("12.0.5+a8dd6417fd8918570edefdbecd92d16ac7620069", false)]
    [InlineData("12.0.4+0000000000000000000000000000000000000000", false)]
    [InlineData("12.0.4+a8dd6417fd8918570edefdbecd92d16ac7620069", false)]
    [InlineData("12.0.5-freex.grid.5", false)]
    [InlineData("12.0.4+69230de91e1582f0402b61686eccbbe0d1dc3f4a", false)]
    [InlineData("12.0.5-freex.grid.6.fontfeatures.5", false)]
    [InlineData("12.0.5-freex.grid.6.fontfeatures.6", false)]
    [InlineData("12.0.4+ca888278c0660dc092a09c4ec5c3533e73ab9b6d", false)]
    [InlineData("12.0.4+ba1cba4b1f87fec86020c60f3808d770f9eb6fdc", false)]
    [InlineData("12.0.4+ad23af581c0ba1eb5a22fe88c4fc2ef60f6f2bb9", false)]
    [InlineData("12.0.4+d7ad175aa06db4d7ddd6470920aa07b6fabfefda", false)]
    [InlineData("12.0.5-freex.grid.6.fontfeatures.7.bookmarks.1", false)]
    [InlineData("12.0.4+0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3", false)]
    [InlineData("12.0.4+9b73f4b0ab6bae3dae980aaf3e46c31dcca1f2e3", false)]
    [InlineData("12.0.4+4fbbd18b785706598b8f623c7df9f2b551fec55e", false)]
    [InlineData("12.0.5-freex.grid.8.freew.2", false)]
    [InlineData("12.0.4+106800d95337eb92053f1f31f8ed0a7ee0ca0559", false)]
    [InlineData("12.0.5-freex.grid.8.freew.3", false)]
    [InlineData("12.0.4+25062f638fc9e6446311a21fbcbfd9c08e1536e8", false)]
    [InlineData("12.0.5-freex.grid.8.freew.4", false)]
    [InlineData("12.0.4+6259d929125afc52b4bc5f86ac282c3a8a0e244a", false)]
    [InlineData("12.0.5-freex.grid.8.freew.5", false)]
    [InlineData("12.0.4+ac1c7946221f90519a9c9923469514da39b1d5cd", true)]
    public void ManagedBridgeMustMatchTheExactPackageAndSourceCommit(string? version, bool compatible) =>
        FreeWNativeTextContextCapability.MatchesManagedVersion(version).Should().Be(compatible);

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("bd80972b554098a50fb95395659fdd9bcc9d6dfb24ea856c5676e5f8444b45e9", false)]
    [InlineData("fa456fa2c677be2bab21eb0fc0cf2385547fa58a7c8f32d72bad8df59a8d260f", false)]
    [InlineData("4c322134383f610cf8884fd68cfaa2bfe1402754c4577fac9081827ad8bb2038", false)]
    [InlineData("f06312c81fccdc3c2172941830cee1abf0afd243219f45eb555046dc9a256266", false)]
    [InlineData("c9493e4b52b5f3e83791b89b3fea9f58ef82fdc75d617321a9336733bf980028", false)]
    [InlineData("0356b2d456d03aa5e47d888f51302d4b65b7e36980995fa0ffb4b3c0af8a7974", false)]
    [InlineData("382be99dc5bc908426897f40b581823e851596bc162d8f7262ff8eb2bb841979", false)]
    [InlineData("cf636b79d6d877e26e04a0b36ca69e75df1e3fb064a591d4f717470ae6786e7c", false)]
    [InlineData("4e15779c883557fb7163dae7790f95360a40379ebb8e63fbd20cfd1040dd5afb", false)]
    [InlineData("12a1cec181162a5eef9f073d33735ff9914ca461a908e7a2fbb425d1ce04218e", false)]
    [InlineData("426f339faabfa7ac50100f3cf98032f5d2abfab4ba107c4137de6db051e09c3c", true)]
    public void MatchingVersionAlsoRequiresTheExactManagedBridgeBytes(string? hash, bool expected) =>
        FreeWNativeTextContextCapability.MatchesManagedBridge(FreeWNativeTextContextCapability.ManagedInformationalVersion, hash)
            .Should().Be(expected);

    [Theory]
    [InlineData(true, "NSWindow", false, false)]
    [InlineData(true, "NSView", false, false)]
    [InlineData(true, "NSWindow", true, true)]
    [InlineData(true, "Headless", false, true)]
    [InlineData(true, "STUB", false, true)]
    [InlineData(true, null, false, true)]
    [InlineData(false, "HWND", false, true)]
    [InlineData(false, "XID", false, true)]
    public void OnlyActualCocoaRequiresTheVerifiedBridge(bool mac, string? descriptor, bool verified, bool expected)
    {
        var checks = 0;
        FreeWNativeTextContextCapability.AllowsBackend(mac, descriptor, () => { checks++; return verified; })
            .Should().Be(expected);
        checks.Should().Be(mac && (descriptor is "NSWindow" or "NSView") ? 1 : 0);
    }

    public static IEnumerable<object[]> PackageFaultCases =>
        from bundle in new[] { false, true }
        from fault in new[] { "metadata", "manifest", "library", "malformed", "source", "patch", "idl",
            "generator", "symbol", "abi", "version", "hash", "bytes", "dependencyCommit", "dependencyTree",
            "dependencyPatchSha256", "dependencyArchiveSha256", "managedNativeSha256", "managedNativeVersion", "old7a",
            "nativeSourceMode", "patchApplied", "generatedHeaderSha256", "embeddedNativeSha256", "integratedQualificationSha256" }
        select new object[] { bundle, fault };

    [Theory]
    [MemberData(nameof(PackageFaultCases))]
    public void StockMissingOrMismatchedPackagesNeverReachANativeMarker(bool bundle, string fault)
    {
        using var fixture = new PackageFixture(bundle);
        string? expectedHash = fixture.Hash;
        switch (fault)
        {
            case "metadata": expectedHash = null; break;
            case "manifest": File.Delete(fixture.ManifestPath); break;
            case "library": File.Delete(fixture.LibraryPath); break;
            case "malformed": File.WriteAllText(fixture.ManifestPath, "{"); break;
            case "source": fixture.Manifest["upstreamCommit"] = new string('0', 40); break;
            case "patch": fixture.Manifest["patchSha256"] = new string('0', 64); break;
            case "idl": fixture.Manifest["idlSha256"] = new string('0', 64); break;
            case "generator": fixture.Manifest["generatorVersion"] = "0.0.0"; break;
            case "symbol": fixture.Manifest["markerSymbol"] = "unknown_export"; break;
            case "abi": fixture.Manifest["markerAbi"] = "unknown"; break;
            case "version": fixture.Manifest["contractVersion"] = 2; break;
            case "hash": fixture.Manifest["librarySha256"] = new string('0', 64); break;
            case "bytes": File.AppendAllText(fixture.LibraryPath, "changed"); break;
            case "patchApplied": fixture.Manifest["patchApplied"] = true; break;
            case "old7a": fixture.Manifest["idlSha256"] = "e0c7b0e2b1155b38cb04306a91b992d7c89ccd78ef0905007bc1fd198fd76224"; break;
            default: fixture.Manifest[fault] = "wrong-or-old-dependency"; break;
        }
        if (fault is not ("manifest" or "malformed")) fixture.WriteManifest();
        var nativeCalls = 0;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, expectedHash,
            _ => { nativeCalls++; return true; }).Should().BeFalse();
        nativeCalls.Should().Be(0, "unverified package bytes must never be probed as native code");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrWronglyTypedIntegratedIdentityNeverReachesTheLoadedMarker(bool bundle)
    {
        foreach (var field in IntegratedFields)
        foreach (var missing in new[] { false, true })
        {
            using var fixture = new PackageFixture(bundle);
            if (missing) fixture.Manifest.Remove(field);
            else fixture.Manifest[field] = field == "patchApplied" ? (object)"false" : false;
            fixture.WriteManifest();
            var calls = 0;
            FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
                _ => { calls++; return true; }).Should().BeFalse($"{field} must have its exact integrated type and value");
            calls.Should().Be(0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACoherentHistoricalFamily3ManifestCannotActivateTheIntegratedBackend(bool bundle)
    {
        using var fixture = new PackageFixture(bundle);
        foreach (var field in IntegratedFields) fixture.Manifest.Remove(field);
        fixture.Manifest["dependencyCommit"] = "25062f638fc9e6446311a21fbcbfd9c08e1536e8";
        fixture.Manifest["dependencyTree"] = "722437248d4ede40bb8218010389340b8823c659";
        fixture.Manifest["dependencyPatchSha256"] = "c2da5c566abc3bc29ba151fb9032ce2f6f2a5bcef2982b246ef222bbca604961";
        fixture.Manifest["dependencyArchiveSha256"] = "4e91d0081bd4bf4558daad0c26c70546d4fb2f38bf51590a5124fdb52c8b5e7c";
        fixture.Manifest["managedNativeSha256"] = "4e15779c883557fb7163dae7790f95360a40379ebb8e63fbd20cfd1040dd5afb";
        fixture.Manifest["managedNativeVersion"] = "12.0.4+25062f638fc9e6446311a21fbcbfd9c08e1536e8";
        fixture.Manifest["idlSha256"] = "80da9051949e0ea486ea68ba7ceeb6966b663118b5b562d2b8db683709334725";
        fixture.WriteManifest();
        var calls = 0;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
            _ => { calls++; return true; }).Should().BeFalse();
        calls.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACoherentFamily4ManifestCannotActivateTheNewProducer(bool bundle)
    {
        using var fixture = new PackageFixture(bundle);
        fixture.Manifest["dependencyCommit"] = "6259d929125afc52b4bc5f86ac282c3a8a0e244a";
        fixture.Manifest["dependencyTree"] = "eebbfca3fe740d095f0db37b84f8d4cd5214a604";
        fixture.Manifest["dependencyPatchSha256"] = "fd084229f3d0ae528af3f9e04885f4b804d162bb36ee60c23817da68654e7224";
        fixture.Manifest["dependencyArchiveSha256"] = "9c11da883db4a3ed0a6a7fa73ae72eafb084b56e94289840166617b04608076c";
        fixture.Manifest["managedNativeSha256"] = "12a1cec181162a5eef9f073d33735ff9914ca461a908e7a2fbb425d1ce04218e";
        fixture.Manifest["managedNativeVersion"] = "12.0.4+6259d929125afc52b4bc5f86ac282c3a8a0e244a";
        fixture.Manifest["embeddedNativeSha256"] = "332d3a4901a5efe4c273f8090a42d99328ef21af900a1f1bc165768b5e024b25";
        fixture.Manifest["integratedQualificationSha256"] = "bfc1be0a2e4609fb0922ef565fdde3048d0ad16ea86ee04ea8209edc674587e9";
        fixture.WriteManifest();
        var calls = 0;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
            _ => { calls++; return true; }).Should().BeFalse();
        calls.Should().Be(0);
    }

    private static readonly string[] IntegratedFields =
    [
        "nativeSourceMode", "patchApplied", "generatedHeaderSha256", "embeddedNativeSha256", "integratedQualificationSha256",
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelfConsistentSubstituteBytesCannotActivateTheQualifiedIntegratedLeaf(bool bundle)
    {
        using var fixture = new PackageFixture(bundle);
        fixture.Hash.Should().NotBe(FreeWNativeTextContextCapability.EmbeddedNativeSha256);
        fixture.Manifest["embeddedNativeSha256"].Should().Be(FreeWNativeTextContextCapability.EmbeddedNativeSha256);
        // The file helper proves this is a coherent byte/hash/sidecar fixture, not corruption.
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash, _ => true)
            .Should().BeTrue();
        var calls = 0;
        // This is the same entry point used by VerifyCurrentProcessBridge, without loading code.
        FreeWNativeTextContextCapability.VerifyActivatedPackage(fixture.DirectoryPath, fixture.Hash,
            _ => { calls++; return true; }).Should().BeFalse();
        calls.Should().Be(0, "an unqualified native hash must be rejected before the loaded-image probe");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CorrectPackageStillRequiresTheAlreadyLoadedVersionMarker(bool bundle, bool markerPresent)
    {
        using var fixture = new PackageFixture(bundle);
        string? probedPath = null;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
            path => { probedPath = path; return markerPresent; }).Should().Be(markerPresent);
        probedPath.Should().Be(fixture.LibraryPath);
    }

    [Theory]
    [InlineData("missing-directory")]
    [InlineData("missing-file")]
    [InlineData("malformed")]
    [InlineData("mismatched-hash")]
    public void BundleCannotFallBackToAValidManifestMisplacedBesideTheLibrary(string resourceFault)
    {
        using var fixture = new PackageFixture(bundle: true);
        File.Copy(fixture.ManifestPath, Path.Combine(fixture.DirectoryPath, FreeWNativeTextContextCapability.ManifestFileName));
        switch (resourceFault)
        {
            case "missing-directory": Directory.Delete(Path.GetDirectoryName(fixture.ManifestPath)!, recursive: true); break;
            case "missing-file": File.Delete(fixture.ManifestPath); break;
            case "malformed": File.WriteAllText(fixture.ManifestPath, "{"); break;
            case "mismatched-hash":
                fixture.Manifest["librarySha256"] = new string('0', 64);
                fixture.WriteManifest();
                break;
        }
        var calls = 0;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
            _ => { calls++; return true; }).Should().BeFalse();
        calls.Should().Be(0, "bundle activation requires verified Resources evidence before consulting native code");
    }

    [Fact]
    public void BundleReadsItsResourceManifestAndProbesOnlyTheExecutableDirectoryLibrary()
    {
        using var fixture = new PackageFixture(bundle: true);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, FreeWNativeTextContextCapability.ManifestFileName), "{");
        // A decoy next to the resource manifest must not redirect the native marker probe.
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(fixture.ManifestPath)!, FreeWNativeTextContextCapability.LibraryFileName), "decoy");
        string? probed = null;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath + Path.DirectorySeparatorChar, fixture.Hash,
            path => { probed = path; return true; }).Should().BeTrue();
        probed.Should().Be(fixture.LibraryPath);
    }

    [Fact]
    public void StandaloneProbeWithContentsMacOSDirectoriesKeepsTheIntentionalFlatLayout()
    {
        using var fixture = new PackageFixture(standaloneMacOS: true);
        string? probed = null;
        FreeWNativeTextContextCapability.VerifyPackage(fixture.DirectoryPath, fixture.Hash,
            path => { probed = path; return true; }).Should().BeTrue();
        probed.Should().Be(fixture.LibraryPath);
    }

    private sealed class PackageFixture : IDisposable
    {
        private readonly TestTemporaryDirectory _temporaryDirectory = new("freew-native-context-");
        private string RootDirectory => _temporaryDirectory.Path;
        public string DirectoryPath { get; }
        public string LibraryPath => Path.Combine(DirectoryPath, FreeWNativeTextContextCapability.LibraryFileName);
        public string ManifestPath { get; }
        public string Hash { get; }
        public Dictionary<string, object> Manifest { get; }

        public PackageFixture(bool bundle = false, bool standaloneMacOS = false)
        {
            DirectoryPath = bundle ? Path.Combine(RootDirectory, "FreeW.app", "Contents", "MacOS")
                : standaloneMacOS ? Path.Combine(RootDirectory, "PrivateProbe", "Contents", "MacOS") : RootDirectory;
            ManifestPath = Path.Combine(bundle
                ? Path.Combine(RootDirectory, "FreeW.app", "Contents", "Resources") : DirectoryPath,
                FreeWNativeTextContextCapability.ManifestFileName);
            Directory.CreateDirectory(DirectoryPath);
            Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
            File.WriteAllText(LibraryPath, "test bytes; never loaded as a native library");
            Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(LibraryPath))).ToLowerInvariant();
            Manifest = new()
            {
                ["schemaVersion"] = 1, ["contractVersion"] = 1,
                ["nativeSourceMode"] = FreeWNativeTextContextCapability.NativeSourceMode,
                ["patchApplied"] = false,
                ["generatedHeaderSha256"] = FreeWNativeTextContextCapability.GeneratedHeaderSha256,
                ["embeddedNativeSha256"] = FreeWNativeTextContextCapability.EmbeddedNativeSha256,
                ["integratedQualificationSha256"] = FreeWNativeTextContextCapability.IntegratedQualificationSha256,
                ["upstreamCommit"] = FreeWNativeTextContextCapability.UpstreamCommit,
                ["patchSha256"] = FreeWNativeTextContextCapability.PatchSha256,
                ["idlSha256"] = FreeWNativeTextContextCapability.IdlSha256,
                ["dependencyCommit"] = FreeWNativeTextContextCapability.DependencyCommit,
                ["dependencyTree"] = FreeWNativeTextContextCapability.DependencyTree,
                ["dependencyPatchSha256"] = FreeWNativeTextContextCapability.DependencyPatchSha256,
                ["dependencyArchiveSha256"] = FreeWNativeTextContextCapability.DependencyArchiveSha256,
                ["managedNativeSha256"] = FreeWNativeTextContextCapability.ManagedNativeSha256,
                ["managedNativeVersion"] = FreeWNativeTextContextCapability.ManagedInformationalVersion,
                ["generatorVersion"] = "0.11.4",
                ["libraryFile"] = FreeWNativeTextContextCapability.LibraryFileName,
                ["librarySha256"] = Hash,
                ["markerSymbol"] = FreeWNativeTextContextCapability.MarkerSymbol,
                ["markerAbi"] = FreeWNativeTextContextCapability.MarkerAbi,
            };
            WriteManifest();
        }

        public void WriteManifest() => File.WriteAllText(ManifestPath, JsonSerializer.Serialize(Manifest));
        public void Dispose() => _temporaryDirectory.Dispose();
    }
}
