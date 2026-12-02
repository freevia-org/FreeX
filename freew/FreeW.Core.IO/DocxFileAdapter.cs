using System.IO;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// The native WordprocessingML adapter, covering the OOXML package family: <c>.docx</c>, the macro-enabled
/// <c>.docm</c>, and the templates <c>.dotx</c>/<c>.dotm</c>. All four share one document body — only the
/// package framing (the <c>document.xml</c> content type and whether macro parts are kept) differs — so they
/// are pure data over the existing static <see cref="DocxReader"/>/<see cref="DocxWriter"/> engine. Reading is
/// variant-agnostic (it keys on <c>word/document.xml</c>); writing selects the right
/// <see cref="DocxWriteOptions"/> per variant. One instance is registered per extension.
/// </summary>
public sealed class DocxFileAdapter : IDocumentFileAdapter, IPasswordProtectedDocumentFileAdapter
{
    private readonly DocxWriteOptions _writeOptions;
    private readonly bool _opensAsTemplate;
    private readonly bool _strictMode;
    private readonly DocxReadOptions _readOptions;

    public string Extension { get; }
    public string FormatName { get; }

    /// <summary>The encoding this explicit writer emits; loading remains namespace-agnostic.</summary>
    public OoxmlDocumentConformance Conformance => _strictMode
        ? OoxmlDocumentConformance.Strict
        : OoxmlDocumentConformance.Transitional;

    private DocxFileAdapter(string extension, string formatName, DocxWriteOptions writeOptions, bool opensAsTemplate, bool strictMode = false, HeaderFooterImportMode headerFooterMode = HeaderFooterImportMode.Legacy)
    {
        Extension = extension;
        FormatName = formatName;
        _writeOptions = writeOptions;
        _opensAsTemplate = opensAsTemplate;
        _strictMode = strictMode;
        if (!Enum.IsDefined(headerFooterMode)) throw new ArgumentOutOfRangeException(nameof(headerFooterMode));
        _readOptions = new DocxReadOptions(headerFooterMode);
    }

    /// <summary>The plain <c>.docx</c> Word Document (default).</summary>
    public DocxFileAdapter() : this(HeaderFooterImportMode.NativeRichTextSubset) { }

    public DocxFileAdapter(HeaderFooterImportMode headerFooterMode) : this(".docx", "Word Document", DocxWriteOptions.Docx, opensAsTemplate: false, headerFooterMode: headerFooterMode) { }

    public static DocxFileAdapter Docx() => Docx(HeaderFooterImportMode.NativeRichTextSubset);

    public static DocxFileAdapter Docx(HeaderFooterImportMode headerFooterMode) => new(".docx", "Word Document", DocxWriteOptions.Docx, opensAsTemplate: false, headerFooterMode: headerFooterMode);
    public static DocxFileAdapter Docm() => Docm(HeaderFooterImportMode.NativeRichTextSubset);

    public static DocxFileAdapter Docm(HeaderFooterImportMode headerFooterMode) => new(".docm", "Word Macro-Enabled Document", DocxWriteOptions.Docm, opensAsTemplate: false, headerFooterMode: headerFooterMode);
    public static DocxFileAdapter Dotx() => Dotx(HeaderFooterImportMode.NativeRichTextSubset);

    public static DocxFileAdapter Dotx(HeaderFooterImportMode headerFooterMode) => new(".dotx", "Word Template", DocxWriteOptions.Dotx, opensAsTemplate: true, headerFooterMode: headerFooterMode);
    public static DocxFileAdapter Dotm() => Dotm(HeaderFooterImportMode.NativeRichTextSubset);

    public static DocxFileAdapter Dotm(HeaderFooterImportMode headerFooterMode) => new(".dotm", "Word Macro-Enabled Template", DocxWriteOptions.Dotm, opensAsTemplate: true, headerFooterMode: headerFooterMode);

    /// <summary>
    /// ISO/IEC 29500 Strict Open XML Document adapter.  Load auto-detects whether the supplied stream
    /// is Strict or Transitional and hands the (rewritten) package to the existing
    /// <see cref="DocxReader"/> engine.  Save emits a Strict OOXML package by writing a transitional
    /// package first (via the existing <see cref="DocxWriter"/> engine) then rewriting all namespace
    /// URIs to their Strict equivalents.
    /// </summary>
    public static DocxFileAdapter Strict() => Strict(HeaderFooterImportMode.NativeRichTextSubset);

    public static DocxFileAdapter Strict(HeaderFooterImportMode headerFooterMode) =>
        new(".docx", "Strict Open XML Document", DocxWriteOptions.Docx, opensAsTemplate: false, strictMode: true, headerFooterMode: headerFooterMode);

    public IReadOnlyList<FileFormatDescriptor> Formats =>
        [new FileFormatDescriptor(Extension, FormatName, CanOpen: true, CanSave: true, OpensAsTemplate: _opensAsTemplate)];

    /// <summary>Whether <paramref name="stream"/> is an "Encrypt with Password" package (position preserved).</summary>
    public bool IsPasswordProtected(Stream stream) => EncryptedDocumentPackage.IsEncryptedPackage(stream);

    /// <summary>
    /// Decrypts an "Encrypt with Password" package with <paramref name="password"/> and loads it. The
    /// returned document remembers the password (<see cref="TextDocument.EncryptionPassword"/>) so
    /// every later save through this adapter stays encrypted.
    /// </summary>
    public TextDocument Load(Stream stream, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        using var package = EncryptedDocumentPackage.Decrypt(stream, password);
        var document = Load(package);
        document.EncryptionPassword = password;
        return document;
    }

    public void Save(TextDocument document, Stream stream)
    {
        if (string.IsNullOrEmpty(document.EncryptionPassword))
        {
            SavePlain(document, stream);
            return;
        }

        // Encrypt with Password: the plain package only ever exists in this in-memory buffer.
        using var plain = new MemoryStream();
        SavePlain(document, plain);
        EncryptedDocumentPackage.Encrypt(
            plain.GetBuffer().AsSpan(0, (int)plain.Length), stream, document.EncryptionPassword);
    }

    public TextDocument Load(Stream stream)
    {
        if (EncryptedDocumentPackage.IsEncryptedPackage(stream))
            throw new DocumentPasswordRequiredException();

        // The reader owns guarded Strict/Transitional detection for every Word-family adapter.
        // _strictMode selects the Save encoding only; normal Open must accept either namespace family.
        return DocxReader.Read(stream, _readOptions);
    }

    private void SavePlain(TextDocument document, Stream stream)
    {
        if (_strictMode)
        {
            // Write transitional into a temporary buffer, then rewrite → strict.
            using var transitionalMs = new System.IO.MemoryStream();
            DocxWriter.Write(document, transitionalMs, _writeOptions);
            transitionalMs.Position = 0;
            using var strictMs = StrictOoxmlTransform.RewriteTransitionalToStrict(transitionalMs);
            strictMs.CopyTo(stream);
            return;
        }
        DocxWriter.Write(document, stream, _writeOptions);
    }
}
