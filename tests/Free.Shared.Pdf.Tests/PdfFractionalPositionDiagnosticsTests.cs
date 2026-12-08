using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Graphics.Operations.TextShowing;
using UglyToad.PdfPig.Graphics.Operations.TextState;
using UglyToad.PdfPig.Tokens;
using Xunit.Abstractions;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfFractionalPositionDiagnosticsTests(ITestOutputHelper output)
{
    private const string Text = "12,34";
    private const string FontSha256 = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private const double Size = 11;
    private const double Origin = 10;
    // Independently read from the pinned Carlito head/hmtx/cmap tables, not from either writer.
    private static readonly ushort[] GlyphIds = [400, 401, 311, 402, 403];
    private static readonly double[] FontUnitAdvances = [1038d / 2048, 1038d / 2048, 511d / 2048, 1038d / 2048, 1038d / 2048];

    [Theory]
    [InlineData("scalar-run")]
    [InlineData("positioned-run")]
    [InlineData("separate-scalar-glyphs")]
    public void SavedGlyphOriginsRetainIndependentFractionalPositions(string control)
    {
        var fontBytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fonts", "Carlito-Regular.ttf"));
        Convert.ToHexStringLower(SHA256.HashData(fontBytes)).Should().Be(FontSha256);
        using var data = SKData.CreateCopy(fontBytes);
        using var typeface = SKTypeface.FromData(data);
        using var font = new SKFont(typeface, (float)Size);
        font.GetGlyphs(Text).Should().Equal(GlyphIds);
        // Deliberately non-nominal spacing distinguishes the positioned transport from remeasurement.
        double[] advances = control == "positioned-run" ? [0.37, 0.41, 0.19, 0.53, 0.5] : FontUnitAdvances;
        var expected = new double[Text.Length];
        var x = Origin;
        for (var i = 0; i < expected.Length; i++) { expected[i] = x; x += advances[i] * Size; }
        PdfText TextAt(double at, string text) => new(at, 60, Size, PdfFontFace.Regular, new(0, 0, 0), text, "pinned-carlito");
        PdfDrawOp[] ops = control == "separate-scalar-glyphs"
            ? Text.Select((character, i) => (PdfDrawOp)TextAt(expected[i], character.ToString())).ToArray()
            : [TextAt(Origin, Text) with
            {
                Shaping = control == "positioned-run"
                    ? new PdfShapedText(FontSha256, GlyphIds.Select((glyph, i) => new PdfShapedGlyph(glyph, i, advances[i])))
                    : null
            }];
        var bytes = SkiaPdfWriter.WriteToBytes(new PdfContentDocument([new(200, 100, ops)]),
            null, (_, _) => new MemoryStream(fontBytes, false));
        var pdfHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var evidenceDirectory = Environment.GetEnvironmentVariable("FREEX_PDF_FRACTIONAL_EVIDENCE_DIRECTORY");
        // Explicit caller-owned evidence location only; ordinary execution writes no files.
        if (!string.IsNullOrEmpty(evidenceDirectory))
        {
            Path.IsPathFullyQualified(evidenceDirectory).Should().BeTrue();
            Directory.Exists(evidenceDirectory).Should().BeTrue("the caller owns and prepares its external evidence directory");
            File.WriteAllBytes(Path.Combine(evidenceDirectory, control + ".pdf"), bytes);
        }
        output.WriteLine($"PDF_FRACTIONAL_SOURCE control={control} fontSHA256={FontSha256} pdfSHA256={pdfHash} bytes={bytes.Length}");
        using var pdf = PdfDocument.Open(bytes);
        var page = pdf.GetPage(1);
        var contents = Resolve(pdf, Entry(page.Dictionary, "Contents"));
        IEnumerable<IToken> contentTokens = contents is ArrayToken contentArray ? contentArray.Data : new[] { contents };
        var originalStreams = contentTokens.Select(token =>
        {
            var stream = Resolve(pdf, token) as StreamToken ?? throw new InvalidDataException("Expected page content stream.");
            return Encoding.Latin1.GetString(stream.Decode(DefaultFilterProvider.Instance).ToArray());
        }).ToArray();
        output.WriteLine("PDF_FRACTIONAL_ORIGINAL_CONTENT " + JsonSerializer.Serialize(originalStreams));
        var operators = page.Operations.Select(operation =>
        {
            using var stream = new MemoryStream();
            operation.Write(stream);
            return Encoding.Latin1.GetString(stream.ToArray()).Trim();
        }).ToArray();
        output.WriteLine("PDF_FRACTIONAL_OPERATORS " + JsonSerializer.Serialize(operators));
        var observer = page.Letters.Select(letter => letter.StartBaseLine.X).ToArray();
        output.WriteLine("PDF_FRACTIONAL_OBSERVER " + JsonSerializer.Serialize(new
        { expectedX = expected, pdfPigX = observer, pdfPigY = page.Letters.Select(letter => letter.StartBaseLine.Y).ToArray() }));
        var serialized = ReplayGeneratedOrigins(pdf);
        var report = JsonSerializer.Serialize(new { control, pdfHash, fontSha256 = FontSha256, expectedX = expected, serializedX = serialized, pdfPigX = observer, originalStreams, operators });
        output.WriteLine("PDF_FRACTIONAL_RESULT " + report);
        if (!string.IsNullOrEmpty(evidenceDirectory)) File.WriteAllText(Path.Combine(evidenceDirectory, control + ".json"), report);
        string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be(Text);
        serialized.Should().HaveCount(Text.Length);
        observer.Should().HaveCount(Text.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            // Same 0.03pt bound as the existing native PDF spacing oracle; never widened here.
            serialized[i].Should().BeApproximately(expected[i], 0.03, $"serialized glyph {i} must retain the independent origin ({control})");
            observer[i].Should().BeApproximately(serialized[i], 0.03, $"PdfPig glyph {i} must agree with saved operators ({control})");
            observer[i].Should().BeApproximately(expected[i], 0.03, $"observed glyph {i} must retain the independent origin ({control})");
        }
    }

    // A deliberately narrow replay of the generated, unrotated Identity-H test page. This uses
    // public parsed operands and embedded CID widths, never PdfPig Letters or font measurement.
    // Unsupported forms, text state, matrices or font encodings fail instead of guessing origins.
    private double[] ReplayGeneratedOrigins(PdfDocument pdf)
    {
        var page = pdf.GetPage(1);
        var resources = Resources(pdf, page.Dictionary);
        var fonts = Dictionary(pdf, Entry(resources, "Font"));
        var widths = new Dictionary<string, (Dictionary<int, double> Widths, double Default)>();
        var origins = new List<double>();
        var stack = new Stack<(string? Font, double Size, double Translate)>();
        string? selected = null;
        double size = 0, translate = 0, lineX = 0, textX = 0;
        foreach (var operation in page.Operations)
        {
            switch (operation.Operator)
            {
                case "q": stack.Push((selected, size, translate)); break;
                case "Q": (selected, size, translate) = stack.Pop(); break;
                case "cm":
                {
                    var m = ((ModifyCurrentTransformationMatrix)operation).Value;
                    if (m[0] != 1 || m[1] != 0 || m[2] != 0 || Math.Abs((double)m[3]) != 1)
                        throw new InvalidDataException("Unsupported generated CTM.");
                    translate += (double)m[4]; break;
                }
                case "BT": lineX = textX = 0; break;
                case "Tf":
                    var tf = (SetFontAndSize)operation;
                    selected = tf.Font.Data; size = (double)tf.Size; break;
                case "Tm":
                {
                    // Read the six numeric operands through the pinned operation serializer,
                    // not through Letter geometry (the independent observer under test).
                    var n = Numbers(operation);
                    if (n.Length != 6 || n[0] != 1 || n[1] != 0 || n[2] != 0 || Math.Abs(n[3]) != 1)
                        throw new InvalidDataException("Unsupported generated text matrix.");
                    lineX = textX = n[4]; break;
                }
                case "Td": case "TD":
                    var move = Numbers(operation);
                    if (move.Length != 2) throw new InvalidDataException("Invalid text translation.");
                    lineX += move[0]; textX = lineX; break;
                case "Tj":
                    var show = (ShowText)operation;
                    Add(show.Bytes ?? LiteralBytes(show.Text ?? throw new InvalidDataException("Missing Tj bytes."))); break;
                case "TJ":
                    foreach (var token in ((ShowTextsWithPositioning)operation).Array)
                    {
                        if (token is HexToken hex) Add(hex.Bytes.ToArray());
                        else if (token is StringToken text) Add(text.GetBytes());
                        else if (token is NumericToken number) textX -= (double)number.Data / 1000 * size;
                        else throw new InvalidDataException("Unsupported TJ operand.");
                    }
                    break;
                case "Tc": case "Tw": case "Ts":
                    if (Numbers(operation).Single() != 0) throw new InvalidDataException("Unsupported nonzero text state.");
                    break;
                case "Tz":
                    if (Numbers(operation).Single() != 100) throw new InvalidDataException("Unsupported text scaling.");
                    break;
                case "gs":
                    var state = Dictionary(pdf, Entry(Dictionary(pdf, Entry(resources, "ExtGState")),
                        ((SetGraphicsStateParametersFromDictionary)operation).Name.Data));
                    if (state.ContainsKey(NameToken.Create("Font")) ||
                        state.TryGet(NameToken.Create("SMask"), out IToken mask) && Resolve(pdf, mask) is not NameToken { Data: "None" })
                        throw new InvalidDataException("Unsupported font/mask graphics state.");
                    break;
                case "Do": case "'": case "\"": case "T*":
                    throw new InvalidDataException("Unsupported generated text/form path: " + operation.Operator);
            }
        }
        if (stack.Count != 0) throw new InvalidDataException("Unbalanced saved state.");
        return origins.ToArray();

        void Add(byte[] encoded)
        {
            if (selected is null || size <= 0 || (encoded.Length & 1) != 0) throw new InvalidDataException("Invalid Identity-H text state.");
            if (!widths.TryGetValue(selected, out var metrics))
            {
                var font = Dictionary(pdf, Entry(fonts, selected));
                if (Name(pdf, Entry(font, "Subtype")) != "Type0" || Name(pdf, Entry(font, "Encoding")) != "Identity-H")
                    throw new InvalidDataException("Unsupported generated font encoding.");
                var children = Resolve(pdf, Entry(font, "DescendantFonts")) as ArrayToken
                    ?? throw new InvalidDataException("Missing descendants.");
                var cidFont = Dictionary(pdf, children.Data.Single());
                if (Name(pdf, Entry(cidFont, "Subtype")) != "CIDFontType2") throw new InvalidDataException("Unsupported CID font.");
                var map = new Dictionary<int, double>();
                var w = Resolve(pdf, Entry(cidFont, "W")) as ArrayToken ?? throw new InvalidDataException("Missing CID widths.");
                for (var i = 0; i < w.Data.Count;)
                {
                    var first = (int)Number(pdf, w.Data[i++]);
                    var next = Resolve(pdf, w.Data[i++]);
                    if (next is ArrayToken array)
                    {
                        for (var j = 0; j < array.Data.Count; j++) map.Add(first + j, Number(pdf, array.Data[j]));
                    }
                    else
                    {
                        var last = (int)Number(pdf, next);
                        var width = Number(pdf, w.Data[i++]);
                        for (var cid = first; cid <= last; cid++) map.Add(cid, width);
                    }
                }
                metrics = (map, cidFont.TryGet(NameToken.Create("DW"), out IToken dw) ? Number(pdf, dw) : 1000);
                widths.Add(selected, metrics);
                output.WriteLine("PDF_FRACTIONAL_CID_WIDTHS " + JsonSerializer.Serialize(new { resource = selected, widths = map, defaultWidth = metrics.Default }));
            }
            for (var i = 0; i < encoded.Length; i += 2)
            {
                var cid = BinaryPrimitives.ReadUInt16BigEndian(encoded.AsSpan(i, 2));
                origins.Add(translate + textX);
                textX += metrics.Widths.GetValueOrDefault(cid, metrics.Default) / 1000 * size;
            }
        }
    }

    private static double[] Numbers(UglyToad.PdfPig.Graphics.Operations.IGraphicsStateOperation operation)
    {
        using var stream = new MemoryStream();
        operation.Write(stream);
        return Encoding.ASCII.GetString(stream.ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .SkipLast(1).Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
    }
    private static byte[] LiteralBytes(string text) => text.All(c => c <= 255)
        ? text.Select(c => (byte)c).ToArray() : throw new InvalidDataException("Non-byte literal string.");
    private static double Number(PdfDocument pdf, IToken token) => Resolve(pdf, token) is NumericToken n
        ? (double)n.Data : throw new InvalidDataException("Expected number.");
    private static string Name(PdfDocument pdf, IToken token) => Resolve(pdf, token) is NameToken n
        ? n.Data : throw new InvalidDataException("Expected name.");
    private static DictionaryToken Dictionary(PdfDocument pdf, IToken token) => Resolve(pdf, token) as DictionaryToken
        ?? throw new InvalidDataException("Expected dictionary.");
    private static IToken Entry(DictionaryToken dictionary, string name) => dictionary.TryGet(NameToken.Create(name), out IToken token)
        ? token : throw new InvalidDataException("Missing " + name);
    private static IToken Resolve(PdfDocument pdf, IToken token)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            if (token is not IndirectReferenceToken reference) return token;
            token = pdf.Structure.GetObject(reference.Data).Data;
        }
        throw new InvalidDataException("Unbounded indirect reference.");
    }
    private static DictionaryToken Resources(PdfDocument pdf, DictionaryToken page)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            if (page.TryGet(NameToken.Create("Resources"), out IToken resources)) return Dictionary(pdf, resources);
            if (!page.TryGet(NameToken.Create("Parent"), out IToken parent)) break;
            page = Dictionary(pdf, parent);
        }
        throw new InvalidDataException("Missing/unbounded resources.");
    }
}
