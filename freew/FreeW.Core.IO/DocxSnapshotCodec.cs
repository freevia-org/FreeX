using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal enum SnapshotStoryContract { Legacy, Ordered, SourceOnlyOpaque }
internal sealed record SnapshotStoryProfile(SnapshotStoryContract Contract, HeaderFooterSourceConstraints Constraints);

/// <summary>
/// Internal-document snapshots retain their actual OOXML encoding and each emitted story's model
/// contract. The private snapshot marker is consumed before ordinary import and is never model data.
/// </summary>
public static class DocxSnapshotCodec
{
    internal const string MarkerPart = "freew/snapshot.xml";
    private const string MarkerContentType = "application/vnd.freew.snapshot+xml";
    private static readonly XNamespace Metadata = "urn:freew:document-snapshot:1";
    private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const HeaderFooterSourceConstraints KnownConstraints = HeaderFooterSourceConstraints.NumberingReferences
        | HeaderFooterSourceConstraints.CommentReferences | HeaderFooterSourceConstraints.WriterOwnedDependencies;

    public static IDocumentFileAdapter FileAdapter { get; } = new SnapshotAdapter();

    public static TextDocument Clone(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var buffer = WritePlain(document);
        var clone = ReadPlain(buffer);
        clone.EncryptionPassword = document.EncryptionPassword;
        return clone;
    }

    public static void Write(TextDocument document, string path)
    {
        // Validate and build the complete snapshot before creating/truncating a destination.
        using var buffer = new MemoryStream();
        FileAdapter.Save(document, buffer);
        buffer.Position = 0;
        using var file = File.Create(path);
        buffer.CopyTo(file);
    }

    public static TextDocument Read(string path)
    {
        using var file = File.OpenRead(path);
        return FileAdapter.Load(file);
    }

    private static MemoryStream WritePlain(TextDocument document)
    {
        var profiles = new Dictionary<string, SnapshotStoryProfile>(StringComparer.OrdinalIgnoreCase);
        var buffer = new MemoryStream();
        try
        {
            DocxWriter.WriteSnapshotDocument(document, buffer, (part, story) =>
            {
                var profile = story.OriginalSource is { } source
                    ? new SnapshotStoryProfile(SnapshotStoryContract.SourceOnlyOpaque, source.Constraints)
                    : new SnapshotStoryProfile(story.HasOrderedBlocks ? SnapshotStoryContract.Ordered : SnapshotStoryContract.Legacy,
                        HeaderFooterSourceConstraints.None);
                if (profiles.TryGetValue(part, out var existing) && existing != profile)
                    throw Invalid("Conflicting story contracts reference the same part.");
                profiles[part] = profile;
            });
            if (document.Preserved.SourceDocxConformance == OoxmlDocumentConformance.Strict)
            {
                buffer.Position = 0;
                var strict = StrictOoxmlTransform.RewriteTransitionalToStrict(buffer);
                buffer.Dispose();
                buffer = strict;
            }
            var needsMarker = profiles.Values.Any(profile => profile.Contract != SnapshotStoryContract.Legacy);
            buffer.Position = 0;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                ValidateEntryNames(zip);
                if (zip.Entries.Any(entry => string.Equals(entry.FullName, MarkerPart, StringComparison.OrdinalIgnoreCase)))
                    throw Invalid("The snapshot metadata part name is already in use.");
                var types = OpcXml.LoadXmlOrNull(zip, "[Content_Types].xml") ?? throw Invalid("Content types are missing.");
                if (types.Root?.Name != ContentTypes + "Types"
                    || types.Root.Elements(ContentTypes + "Override").Any(element =>
                        string.Equals((string?)element.Attribute("PartName"), "/" + MarkerPart, StringComparison.OrdinalIgnoreCase)))
                    throw Invalid("The snapshot metadata content type name is already in use.");
                ValidateStoryMap(zip, profiles);
                if (needsMarker)
                {
                    types.Root.Add(new XElement(ContentTypes + "Override", new XAttribute("PartName", "/" + MarkerPart),
                        new XAttribute("ContentType", MarkerContentType)));
                    ReplaceXml(zip, "[Content_Types].xml", types);
                }
            }
            buffer.Position = 0;
            // Legacy is the ordinary reader contract: do not make those recovery files private.
            if (!needsMarker) return buffer;
            string digest;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true))
                digest = PackageDigest(zip, profiles);
            buffer.Position = 0;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                var marker = new XDocument(new XElement(Metadata + "snapshot",
                    new XAttribute("version", "1"), new XAttribute("packageDigest", digest),
                    profiles.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair =>
                        new XElement(Metadata + "story", new XAttribute("part", pair.Key),
                            new XAttribute("contract", pair.Value.Contract),
                            new XAttribute("constraints", (int)pair.Value.Constraints)))));
                ReplaceXml(zip, MarkerPart, marker);
            }
            buffer.Position = 0;
            return buffer;
        }
        catch { buffer.Dispose(); throw; }
    }

    private static TextDocument ReadPlain(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        WorkbookOpenSizeGuard.EnsureArchiveWithinLimits(zip);
        ValidateEntryNames(zip);
        var markerEntry = zip.Entries.SingleOrDefault(entry =>
            string.Equals(entry.FullName, MarkerPart, StringComparison.OrdinalIgnoreCase));
        if (markerEntry is null)
        {
            // Existing marker-free recovery files keep their original Legacy reader contract.
            using var oldSnapshot = CopyPackage(zip, removeMarker: false);
            return DocxReader.Read(oldSnapshot);
        }
        if (markerEntry.FullName != MarkerPart) throw Invalid("Foreign snapshot metadata part name.");
        var marker = OpcXml.LoadXmlOrNull(zip, MarkerPart) ?? throw Invalid("Snapshot metadata is missing.");
        var root = marker.Root;
        if (root?.Name != Metadata + "snapshot" || (string?)root.Attribute("version") != "1"
            || root.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration
                && attribute.Name != "version" && attribute.Name != "packageDigest")
            || root.Nodes().Any(node => node switch
                { XElement => false, XText text => !string.IsNullOrWhiteSpace(text.Value), _ => true }))
            throw Invalid("Unsupported snapshot metadata schema or version.");
        var profiles = new Dictionary<string, SnapshotStoryProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in root.Elements())
        {
            if (element.Name != Metadata + "story" || element.HasElements || !string.IsNullOrWhiteSpace(element.Value)
                || element.Attributes().Count() != 3
                || element.Attributes().Any(attribute => attribute.Name != "part" && attribute.Name != "contract" && attribute.Name != "constraints")
                || !Enum.TryParse<SnapshotStoryContract>((string?)element.Attribute("contract"), out var contract)
                || !Enum.IsDefined(contract)
                || (string?)element.Attribute("contract") != contract.ToString()
                || !int.TryParse((string?)element.Attribute("constraints"), NumberStyles.None, CultureInfo.InvariantCulture, out var flags)
                || (flags & ~(int)KnownConstraints) != 0
                || contract != SnapshotStoryContract.SourceOnlyOpaque && flags != 0)
                throw Invalid("Invalid snapshot story contract.");
            var part = (string?)element.Attribute("part");
            if (part is null || !part.StartsWith("/", StringComparison.Ordinal)
                || !profiles.TryAdd(part, new SnapshotStoryProfile(contract, (HeaderFooterSourceConstraints)flags)))
                throw Invalid("Duplicate or invalid snapshot story part.");
        }
        var types = OpcXml.LoadXmlOrNull(zip, "[Content_Types].xml");
        var declarations = types?.Root?.Elements(ContentTypes + "Override").Where(element =>
            string.Equals((string?)element.Attribute("PartName"), "/" + MarkerPart, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (types?.Root?.Name != ContentTypes + "Types" || declarations is not { Length: 1 } || (string?)declarations[0].Attribute("ContentType") != MarkerContentType)
            throw Invalid("Invalid snapshot metadata content type.");
        if (!string.Equals((string?)root.Attribute("packageDigest"), PackageDigest(zip, profiles), StringComparison.Ordinal))
            throw Invalid("Snapshot metadata does not match this package.");
        ValidateStoryMap(zip, profiles);
        using var clean = CopyPackage(zip, removeMarker: true);
        return DocxReader.Read(clean, DocxReadOptions.Legacy with { SnapshotStories = profiles });
    }

    internal static void RefuseSnapshotMetadata(ZipArchive zip)
    {
        if (zip.Entries.Any(entry => IsReservedPart(entry.FullName)))
            throw Invalid("This is a recovery snapshot. Open it through Recover Documents.");
        var types = OpcXml.LoadXmlOrNull(zip, "[Content_Types].xml");
        if (types?.Root?.Elements().Any(element =>
                IsReservedPart((string?)element.Attribute("PartName"))
                || (string?)element.Attribute("ContentType") == MarkerContentType) == true)
            throw Invalid("This is a recovery snapshot. Open it through Recover Documents.");
    }

    internal static void RefuseSnapshotMetadata(TextDocument document)
    {
        if (document.Preserved.Parts.Any(part => IsReservedPart(part.PartName)
                || part.ContentTypeOverride == MarkerContentType)
            || document.Preserved.ContentTypeDefaults.Values.Contains(MarkerContentType))
            throw Invalid("Recovery snapshot metadata cannot be saved as document content. Open it through Recover Documents first.");
    }

    private static bool IsReservedPart(string? name) => string.Equals(name?.TrimStart('/'), MarkerPart,
        StringComparison.OrdinalIgnoreCase);

    private static void ValidateEntryNames(ZipArchive zip)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (name.EndsWith("/", StringComparison.Ordinal)) continue;
            if (name.StartsWith("/", StringComparison.Ordinal) || name.Contains('\\')
                || name.Split('/').Any(segment => segment is "" or "." or "..") || !names.Add(name))
                throw Invalid("Duplicate or ambiguous snapshot part name.");
        }
    }

    private static void ValidateStoryMap(ZipArchive zip, IReadOnlyDictionary<string, SnapshotStoryProfile> profiles)
    {
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relationship in OpcRelationships.Load(zip, "word/_rels/document.xml.rels"))
        {
            var isHeader = relationship.Type.EndsWith("/header", StringComparison.Ordinal);
            if (!isHeader && !relationship.Type.EndsWith("/footer", StringComparison.Ordinal)) continue;
            if (relationship.IsExternal) throw Invalid("A snapshot story cannot be external.");
            var part = OpcPathHelper.ResolveAbsolutePartName("/word", relationship.Target)
                ?? throw Invalid("Invalid snapshot story target.");
            referenced.Add(part);
            if (!profiles.ContainsKey(part)) throw Invalid("Snapshot story contract is missing.");
            var entry = zip.GetEntry(part.TrimStart('/')) ?? throw Invalid("Missing snapshot story part.");
            using var input = entry.Open();
            using var xml = XmlReader.Create(input, SecureXmlReaderSettings.Create());
            xml.MoveToContent();
            var localName = isHeader ? "hdr" : "ftr";
            if (xml.LocalName != localName
                || xml.NamespaceURI is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                    or "http://purl.oclc.org/ooxml/wordprocessingml/main"))
                throw Invalid("Invalid snapshot story root.");
        }
        if (!referenced.SetEquals(profiles.Keys)) throw Invalid("Snapshot metadata references a foreign story part.");
    }

    private static string PackageDigest(ZipArchive zip, IReadOnlyDictionary<string, SnapshotStoryProfile> profiles)
    {
        // Bind metadata to the package and contracts for consistency, not authenticity.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        hash.AppendData(Encoding.UTF8.GetBytes("FreeW snapshot v1\0"));
        hash.AppendData(LittleEndian(profiles.Count));
        foreach (var profile in profiles.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var name = Encoding.UTF8.GetBytes(profile.Key);
            hash.AppendData(LittleEndian(name.Length));
            hash.AppendData(name);
            hash.AppendData(LittleEndian((int)profile.Value.Contract));
            hash.AppendData(LittleEndian((int)profile.Value.Constraints));
        }
        foreach (var entry in zip.Entries.Where(entry => entry.FullName != MarkerPart)
                     .OrderBy(entry => entry.FullName, StringComparer.Ordinal))
        {
            var name = Encoding.UTF8.GetBytes(entry.FullName);
            hash.AppendData(LittleEndian(name.Length));
            hash.AppendData(name);
            hash.AppendData(LittleEndian(entry.Length));
            using var input = entry.Open();
            int count;
            while ((count = input.Read(buffer)) != 0) hash.AppendData(buffer.AsSpan(0, count));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static byte[] LittleEndian(int value)
    {
        var bytes = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] LittleEndian(long value)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return bytes;
    }

    private static MemoryStream CopyPackage(ZipArchive source, bool removeMarker)
    {
        var output = new MemoryStream();
        try
        {
            using (var destination = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var entry in source.Entries)
                {
                    if (removeMarker && entry.FullName == MarkerPart) continue;
                    using var target = destination.CreateEntry(entry.FullName).Open();
                    if (removeMarker && entry.FullName == "[Content_Types].xml")
                    {
                        var xml = OpcXml.LoadXmlOrNull(source, entry.FullName)!;
                        xml.Root!.Elements(ContentTypes + "Override").Where(element =>
                            string.Equals((string?)element.Attribute("PartName"), "/" + MarkerPart, StringComparison.OrdinalIgnoreCase)).Remove();
                        xml.Save(target, SaveOptions.DisableFormatting);
                    }
                    else { using var input = entry.Open(); input.CopyTo(target); }
                }
            output.Position = 0;
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static void ReplaceXml(ZipArchive zip, string name, XDocument xml)
    {
        zip.GetEntry(name)?.Delete();
        using var stream = zip.CreateEntry(name).Open();
        xml.Save(stream, SaveOptions.DisableFormatting);
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private sealed class SnapshotAdapter : IDocumentFileAdapter, IPasswordProtectedDocumentFileAdapter
    {
        public string Extension => ".docx";
        public string FormatName => "Word recovery snapshot";
        public IReadOnlyList<FileFormatDescriptor> Formats { get; } = [new(".docx", "Word recovery snapshot", true, true)];
        public bool IsPasswordProtected(Stream stream) => EncryptedDocumentPackage.IsEncryptedPackage(stream);
        public TextDocument Load(Stream stream)
        {
            if (IsPasswordProtected(stream)) throw new DocumentPasswordRequiredException();
            return ReadPlain(stream);
        }
        public TextDocument Load(Stream stream, string password)
        {
            using var plain = EncryptedDocumentPackage.Decrypt(stream, password);
            var document = ReadPlain(plain);
            document.EncryptionPassword = password;
            return document;
        }
        public void Save(TextDocument document, Stream stream)
        {
            using var plain = WritePlain(document);
            if (document.EncryptionPassword is { Length: > 0 } password)
                EncryptedDocumentPackage.Encrypt(plain.GetBuffer().AsSpan(0, (int)plain.Length), stream, password);
            else plain.CopyTo(stream);
        }
    }
}
