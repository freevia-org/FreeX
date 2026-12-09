using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Graphics.Operations.TextState;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Test-only reader for these generated, unrotated PDFs. The existing GID/font decoder
// remains unchanged. This adds the independent size state that normalized outlines omit.
internal static class SmallCapsPdfPhysicalEvidence
{
    internal sealed record Glyph(string OutlineSha256, double EffectiveEmPoints, int Page, int Operation);
    private readonly record struct Graphics(double CtmX, double CtmY, double FontSize);

    internal static Glyph[] Read(byte[] bytes)
    {
        using var pdf = PdfDocument.Open(bytes);
        var result = new List<Glyph>();
        for (var pageNumber = 1; pageNumber <= pdf.NumberOfPages; pageNumber++)
        {
            var page = pdf.GetPage(pageNumber);
            var sizes = Sizes(page.Operations);
            foreach (var run in GeneratedPdfGlyphUse.Read(pdf, pageNumber))
            {
                if (!sizes.TryGetValue(run.OperationIndex, out var size))
                    throw new InvalidDataException("Shown glyphs have no validated effective font size.");
                var program = run.Font.EmbeddedTrueTypeProgram
                    ?? throw new InvalidDataException("Expected the fixture's embedded TrueType program.");
                foreach (var gid in run.EmbeddedProgramGids)
                {
                    if (gid == 0) throw new InvalidDataException("The generated PDF uses .notdef.");
                    result.Add(new(Outline(program, gid), size, pageNumber, run.OperationIndex));
                }
            }
        }
        return result.ToArray();
    }

    internal static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes);
        using var typeface = SKTypeface.FromData(data)
            ?? throw new InvalidDataException("Fixture font bytes could not be opened.");
        using var font = new SKFont(typeface, 16);
        using var path = font.GetGlyphPath(gid);
        return path is null ? "no-outline" : Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
    }

    private static Dictionary<int, double> Sizes(IEnumerable<IGraphicsStateOperation> source)
    {
        var operations = source.ToArray();
        var output = new Dictionary<int, double>();
        var stack = new Stack<Graphics>();
        var state = new Graphics(1, 1, 0);
        var textX = 1d; var textY = 1d;
        for (var index = 0; index < operations.Length; index++)
        {
            var operation = operations[index];
            switch (operation.Operator)
            {
                case "q": stack.Push(state); break;
                case "Q":
                    if (stack.Count == 0) throw new InvalidDataException("Unbalanced saved graphics state.");
                    state = stack.Pop(); break;
                case "cm":
                {
                    var values = Numbers(operation); Diagonal(values);
                    state = state with { CtmX = state.CtmX * values[0], CtmY = state.CtmY * values[3] };
                    break;
                }
                case "BT": textX = textY = 1; break;
                case "Tm":
                {
                    var values = Numbers(operation); Diagonal(values);
                    textX = values[0]; textY = values[3]; break;
                }
                case "Tf":
                    state = state with { FontSize = (double)((SetFontAndSize)operation).Size };
                    break;
                case "Tc": case "Tw": case "Ts":
                    if (Numbers(operation).Single() != 0)
                        throw new InvalidDataException("Unsupported nonzero text spacing/rise.");
                    break;
                case "Tz":
                    if (Numbers(operation).Single() != 100)
                        throw new InvalidDataException("Unsupported horizontal text scaling.");
                    break;
                case "Tj": case "TJ":
                {
                    var x = Math.Abs(state.CtmX * textX * state.FontSize);
                    var y = Math.Abs(state.CtmY * textY * state.FontSize);
                    if (!double.IsFinite(x) || !double.IsFinite(y) || y <= 0 || Math.Abs(x - y) > 0.00000001
                        || state.CtmX * textX <= 0 || state.CtmY * textY <= 0)
                        throw new InvalidDataException("Unsupported nonuniform/nonfinite text em transform.");
                    output.Add(index, y); break;
                }
                case "Do": case "'": case "\"":
                    throw new InvalidDataException("Unsupported generated form/text-showing path.");
                case "gs":
                    // The unchanged GeneratedPdfGlyphUse reader validates any font/soft-mask
                    // override in this graphics state before its glyph evidence is consumed.
                    _ = (SetGraphicsStateParametersFromDictionary)operation;
                    break;
            }
        }
        if (stack.Count != 0) throw new InvalidDataException("Unbalanced saved graphics state.");
        return output;
    }

    private static void Diagonal(double[] values)
    {
        if (values.Length != 6 || values.Any(value => !double.IsFinite(value))
            || values[1] != 0 || values[2] != 0 || values[0] == 0 || values[3] == 0)
            throw new InvalidDataException("Unsupported generated skew/rotation/matrix.");
    }

    private static double[] Numbers(IGraphicsStateOperation operation)
    {
        using var stream = new MemoryStream(); operation.Write(stream);
        return Encoding.ASCII.GetString(stream.ToArray())
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SkipLast(1)
            .Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
    }
}
