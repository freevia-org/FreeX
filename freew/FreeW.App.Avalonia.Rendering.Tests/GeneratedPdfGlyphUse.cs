// Reads the generated Skia regression PDFs; unsupported form/font paths fail explicitly.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Graphics.Operations.TextShowing;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Graphics.Operations.TextState;
using UglyToad.PdfPig.Tokens;

namespace FreeW.App.Avalonia.Rendering.Tests;

internal static class GeneratedPdfGlyphUse
{
    internal sealed record FontResource(string ResourceName, string BaseFont,
        byte[]? EmbeddedTrueTypeProgram, byte[]? ToUnicodeCMap, byte[]? CidToGidMap);
    internal sealed record EncodedRun(int OperationIndex, FontResource Font,
        byte[] EncodedBytes, ushort[] Cids, ushort[] EmbeddedProgramGids);

    internal static IReadOnlyList<EncodedRun> Read(PdfDocument document, int pageNumber)
    {
        var page = document.GetPage(pageNumber);
        var resources = Resources(document, page.Dictionary);
        var fontDictionary = AsDictionary(document, Entry(resources, "Font"));
        var fonts = new Dictionary<string, FontResource>(StringComparer.Ordinal);
        var output = new List<EncodedRun>();
        var stack = new Stack<string?>();
        string? selected = null;
        for (var index = 0; index < page.Operations.Count; index++)
        {
            var operation = page.Operations[index];
            switch (operation.Operator)
            {
                case "q": stack.Push(selected); break;
                case "Q":
                    if (stack.Count == 0) throw new InvalidDataException("Unbalanced Q.");
                    selected = stack.Pop(); break;
                case "Tf": selected = ((SetFontAndSize)operation).Font.Data; break;
                case "gs":
                    var states = AsDictionary(document, Entry(resources, "ExtGState"));
                    var stateName = ((SetGraphicsStateParametersFromDictionary)operation).Name.Data;
                    var state = AsDictionary(document, Entry(states, stateName));
                    // Ordinary alpha/blend changes preserve Tf. A font override would require
                    // explicit state handling; a mask may hide text in another form resource.
                    if (state.ContainsKey(NameToken.Create("Font")) ||
                        state.TryGet(NameToken.Create("SMask"), out IToken mask) &&
                        Resolve(document, mask) is not NameToken { Data: "None" })
                        throw new InvalidDataException("Unsupported font/soft-mask ExtGState: " + stateName);
                    break;
                case "Tj":
                    var show = (ShowText)operation;
                    Add(show.Bytes ?? LiteralBytes(show.Text ?? throw new InvalidDataException("Missing Tj bytes/text.")), index); break;
                case "TJ":
                    foreach (var token in ((ShowTextsWithPositioning)operation).Array)
                    {
                        if (token is HexToken hex) Add(hex.Bytes.ToArray(), index);
                        else if (token is StringToken text) Add(text.GetBytes(), index);
                        else if (token is not NumericToken)
                            throw new InvalidDataException("Unsupported TJ token.");
                    }
                    break;
                case "Do": case "'": case "\"":
                    // Do requires a nested resource/state walk; quote operators require their
                    // own byte extraction. Never silently omit either from this narrow oracle.
                    throw new InvalidDataException("Unsupported generated-PDF text/form path: " + operation.Operator);
            }
        }
        if (stack.Count != 0) throw new InvalidDataException("Unbalanced q.");
        return output;

        void Add(byte[] bytes, int operationIndex)
        {
            if (bytes.Length == 0) return; // A resource is "used" only by nonempty shown bytes.
            if (selected is null) throw new InvalidDataException("Shown text has no Tf.");
            if (!fonts.TryGetValue(selected, out var font))
            {
                font = ReadFont(document, selected, Entry(fontDictionary, selected));
                fonts.Add(selected, font);
            }
            if ((bytes.Length & 1) != 0) throw new InvalidDataException("Odd Identity-H code length.");
            var cids = new ushort[bytes.Length / 2];
            var gids = new ushort[cids.Length];
            for (var i = 0; i < cids.Length; i++)
            {
                var cid = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(i * 2, 2));
                cids[i] = cid;
                if (font.CidToGidMap is null) gids[i] = cid; // Explicit /Identity only.
                else
                {
                    var offset = cid * 2;
                    // Entries outside a CIDToGIDMap stream map to .notdef; retain that fact.
                    gids[i] = offset + 2 <= font.CidToGidMap.Length
                        ? BinaryPrimitives.ReadUInt16BigEndian(font.CidToGidMap.AsSpan(offset, 2))
                        : (ushort)0;
                }
            }
            output.Add(new EncodedRun(operationIndex, font, bytes.ToArray(), cids, gids));
        }
    }

    private static FontResource ReadFont(PdfDocument document, string name, IToken token)
    {
        var font = AsDictionary(document, token);
        var baseFont = AsName(document, Entry(font, "BaseFont"));
        if (AsName(document, Entry(font, "Subtype")) != "Type0" ||
            AsName(document, Entry(font, "Encoding")) != "Identity-H")
            throw new InvalidDataException("Unsupported generated font: " + name + "/" + baseFont);
        var descendants = Resolve(document, Entry(font, "DescendantFonts")) as ArrayToken
            ?? throw new InvalidDataException("Missing descendant array.");
        if (descendants.Data.Count != 1) throw new InvalidDataException("Unexpected descendants.");
        var descendant = AsDictionary(document, descendants.Data[0]);
        if (AsName(document, Entry(descendant, "Subtype")) != "CIDFontType2")
            throw new InvalidDataException("Unsupported descendant: " + baseFont);
        var mapToken = Resolve(document, Entry(descendant, "CIDToGIDMap"));
        byte[]? map = mapToken switch
        {
            NameToken { Data: "Identity" } => null,
            StreamToken stream => stream.Decode(DefaultFilterProvider.Instance).ToArray(),
            _ => throw new InvalidDataException("Unsupported CIDToGIDMap.")
        };
        var descriptor = AsDictionary(document, Entry(descendant, "FontDescriptor"));
        return new FontResource(name, baseFont, OptionalStream(document, descriptor, "FontFile2"),
            OptionalStream(document, font, "ToUnicode"), map);
    }

    private static byte[]? OptionalStream(PdfDocument document, DictionaryToken dictionary, string name)
    {
        if (!dictionary.TryGet(NameToken.Create(name), out IToken token)) return null;
        var stream = Resolve(document, token) as StreamToken
            ?? throw new InvalidDataException(name + " is not a stream.");
        return stream.Decode(DefaultFilterProvider.Instance).ToArray();
    }
    private static DictionaryToken Resources(PdfDocument document, DictionaryToken page)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            if (page.TryGet(NameToken.Create("Resources"), out IToken resources))
                return AsDictionary(document, resources);
            if (!page.TryGet(NameToken.Create("Parent"), out IToken parent)) break;
            page = AsDictionary(document, parent);
        }
        throw new InvalidDataException("Missing/unbounded inherited Resources.");
    }
    private static IToken Resolve(PdfDocument document, IToken token)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            if (token is not IndirectReferenceToken reference) return token;
            token = document.Structure.GetObject(reference.Data).Data;
        }
        throw new InvalidDataException("Unbounded indirect reference.");
    }
    private static IToken Entry(DictionaryToken dictionary, string name) =>
        dictionary.TryGet(NameToken.Create(name), out IToken token) ? token
            : throw new InvalidDataException("Missing dictionary entry: " + name);
    private static DictionaryToken AsDictionary(PdfDocument document, IToken token) =>
        Resolve(document, token) as DictionaryToken ?? throw new InvalidDataException("Expected dictionary.");
    private static string AsName(PdfDocument document, IToken token) =>
        (Resolve(document, token) as NameToken)?.Data ?? throw new InvalidDataException("Expected name.");
    private static byte[] LiteralBytes(string text)
    {
        if (text.Any(character => character > 255))
            throw new InvalidDataException("Unsupported literal-byte representation.");
        return text.Select(character => (byte)character).ToArray();
    }
}
