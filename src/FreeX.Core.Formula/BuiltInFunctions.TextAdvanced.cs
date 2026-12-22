using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.XPath;

using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Additional text, XML, and character conversion functions.

    // TEXTJOIN(delimiter, ignore_empty, text1, [text2, ...])
    private static ScalarValue Textjoin(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count < 3) return ErrorValue.Value;
        if (args[0] is ErrorValue e0) return e0;
        // TEXTJOIN consumes the first cell of an array/reference for ignore_empty.
        var ignoreEmptyArg = args[1] is RangeValue controlRange ? controlRange.Cells[0, 0] : args[1];
        if (ignoreEmptyArg is ErrorValue controlError) return controlError;
        if (!TryDirectLogicalBool(ignoreEmptyArg, out bool ignoreEmpty)) return ErrorValue.Value;
        var delimiters = FlattenTextjoinArgument(args[0]);
        if (delimiters.Error is not null) return delimiters.Error;
        var parts = new List<string>();
        for (int i = 2; i < args.Count; i++)
        {
            if (args[i] is ErrorValue e) return e;
            var values = FlattenTextjoinArgument(args[i]);
            if (values.Error is not null) return values.Error;
            foreach (var t in values.Text)
            {
                if (ignoreEmpty && t.Length == 0) continue;
                parts.Add(t);
            }
        }
        var result = JoinTextjoinParts(parts, delimiters.Text);
        return ExceedsExcelTextLimit(result) ? ErrorValue.Value : new TextValue(result);
    }

    private static (List<string> Text, ErrorValue? Error) FlattenTextjoinArgument(ScalarValue value)
    {
        var text = new List<string>();
        if (value is RangeValue range)
        {
            foreach (var cell in range.Flatten())
            {
                if (cell is ErrorValue e) return (text, e);
                text.Add(ToText(cell));
            }
        }
        else
        {
            text.Add(ToText(value));
        }

        return (text, null);
    }

    private static string JoinTextjoinParts(IReadOnlyList<string> parts, IReadOnlyList<string> delimiters)
    {
        if (parts.Count == 0) return "";
        if (delimiters.Count == 0) return string.Concat(parts);

        var result = new StringBuilder(parts[0]);
        for (int i = 1; i < parts.Count; i++)
        {
            result.Append(delimiters[(i - 1) % delimiters.Count]);
            result.Append(parts[i]);
        }

        return result.ToString();
    }

    private static ScalarValue Exact(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        return MapBinaryMathArgs(args[0], args[1], ExactScalar);
    }

    private static ScalarValue ExactScalar(ScalarValue left, ScalarValue right)
    {
        if (left is ErrorValue leftError) return leftError;
        if (right is ErrorValue rightError) return rightError;
        return new BoolValue(string.Equals(ToText(left), ToText(right), StringComparison.Ordinal));
    }

    private static ScalarValue Code(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapTextAdvancedRange(range, CodeScalar);
        return CodeScalar(args[0]);
    }

    private static ScalarValue CodeScalar(ScalarValue value)
    {
        if (value is ErrorValue e) return e;
        var text = ToText(value);
        if (text.Length == 0) return ErrorValue.Value;
        return new NumberValue(ExcelAnsiCodec.Encode(text[0]));
    }

    private static ScalarValue Char(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapTextAdvancedRange(range, CharScalar);
        return CharScalar(args[0]);
    }

    private static ScalarValue CharScalar(ScalarValue value)
    {
        if (value is ErrorValue e) return e;
        var n = ToNumber(value);
        if (!double.IsFinite(n)) return ErrorValue.Value;
        int code = (int)Math.Truncate(n);
        if (code <= 0 || code > 255) return ErrorValue.Value;
        return new TextValue(ExcelAnsiCodec.Decode(code).ToString());
    }

    private static RangeValue MapTextAdvancedRange(RangeValue range, Func<ScalarValue, ScalarValue> map)
    {
        var cells = new ScalarValue[range.RowCount, range.ColCount];
        for (int r = 0; r < range.RowCount; r++)
            for (int c = 0; c < range.ColCount; c++)
            {
                var cell = range.Cells[r, c];
                cells[r, c] = cell is ErrorValue ? cell : map(cell);
            }

        return new RangeValue(cells);
    }

    private static ScalarValue Asc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapTextAdvancedRange(range, AscScalar);
        return AscScalar(args[0]);
    }

    private static ScalarValue AscScalar(ScalarValue value) =>
        TextResult(ConvertDbcsWidthForCurrentCulture()
            ? ConvertToHalfWidth(ToText(value))
            : ToText(value));

    private static ScalarValue Dbcs(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapTextAdvancedRange(range, DbcsScalar);
        return DbcsScalar(args[0]);
    }

    private static ScalarValue DbcsScalar(ScalarValue value) =>
        TextResult(ConvertDbcsWidthForCurrentCulture()
            ? ConvertToFullWidth(ToText(value))
            : ToText(value));

    private static ScalarValue Phonetic(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        var value = args[0] is RangeValue rv ? rv.At(1, 1) : args[0];
        return value is ErrorValue rangeError ? rangeError : TextResult(ToText(value));
    }

    private static ScalarValue BahtText(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapTextAdvancedRange(range, BahtTextScalar);
        return BahtTextScalar(args[0]);
    }

    private static ScalarValue BahtTextScalar(ScalarValue input)
    {
        var value = ToNumber(input);
        if (!double.IsFinite(value)) return ErrorValue.Value;

        var rounded = Math.Round(Math.Abs(value) + 1e-12, 2, MidpointRounding.AwayFromZero);
        if (rounded > long.MaxValue) return ErrorValue.Num;

        long baht = (long)Math.Floor(rounded);
        int satang = (int)Math.Round((rounded - baht) * 100, MidpointRounding.AwayFromZero);
        if (satang == 100)
        {
            baht++;
            satang = 0;
        }

        var result = new StringBuilder();
        if (value < 0) result.Append("ลบ");
        if (baht > 0 || satang == 0)
        {
            result.Append(ThaiNumberToText(baht));
            result.Append("บาท");
        }
        result.Append(satang == 0 ? "ถ้วน" : ThaiNumberToText(satang) + "สตางค์");
        return TextResult(result.ToString());
    }

    private static ScalarValue EncodeUrl(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, EncodeUrlScalar);
        return EncodeUrlScalar(args[0]);
    }

    private static ScalarValue EncodeUrlScalar(ScalarValue value) =>
        TextResult(Uri.EscapeDataString(ToText(value)));

    private static ScalarValue FilterXml(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args[0] is RangeValue && args[1] is RangeValue)
            return MapBinaryMathArgs(args[0], args[1], FilterXmlScalar);
        if (args[1] is RangeValue xpathRange) return MapUnaryTextRange(xpathRange, value => FilterXmlScalar(args[0], value));
        if (args[0] is RangeValue xmlRange) return MapUnaryTextRange(xmlRange, value => FilterXmlScalar(value, args[1]));
        return FilterXmlScalar(args[0], args[1]);
    }

    private static ScalarValue FilterXmlScalar(ScalarValue xmlValue, ScalarValue xpathValue)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            using var stringReader = new StringReader(ToText(xmlValue));
            using var xmlReader = XmlReader.Create(stringReader, settings);
            var document = new XPathDocument(xmlReader);
            var navigator = document.CreateNavigator();
            var xpath = ToText(xpathValue);
            var result = navigator.Evaluate(xpath);

            return result switch
            {
                XPathNodeIterator nodes => FilterXmlNodeResult(nodes),
                string s when s.Length > 0 => TextResult(s),
                double d when double.IsFinite(d) => TextResult(d.ToString(CultureInfo.InvariantCulture)),
                bool b => TextResult(b ? "TRUE" : "FALSE"),
                _ => ErrorValue.Value
            };
        }
        catch (XmlException)
        {
            return ErrorValue.Value;
        }
        catch (XPathException)
        {
            return ErrorValue.Value;
        }
        catch (ArgumentException)
        {
            return ErrorValue.Value;
        }
    }

    private static ScalarValue FilterXmlNodeResult(XPathNodeIterator nodes)
    {
        var values = new List<ScalarValue>();
        while (nodes.MoveNext())
        {
            values.Add(TextResult(nodes.Current?.Value ?? ""));
        }

        return values.Count switch
        {
            0 => ErrorValue.Value,
            1 => values[0],
            _ => new RangeValue(ToVerticalRange(values))
        };
    }

    private static ScalarValue[,] ToVerticalRange(IReadOnlyList<ScalarValue> values)
    {
        var cells = new ScalarValue[values.Count, 1];
        for (int i = 0; i < values.Count; i++)
            cells[i, 0] = values[i];
        return cells;
    }

    private static string ConvertToHalfWidth(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == '\u3000')
            {
                sb.Append(' ');
            }
            else if (ch is >= '\uFF01' and <= '\uFF5E')
            {
                sb.Append((char)(ch - 0xFEE0));
            }
            else if (FullWidthKanaToHalfWidth.TryGetValue(ch, out var kana))
            {
                sb.Append(kana);
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static bool ConvertDbcsWidthForCurrentCulture() =>
        IsDbcsCulture(CultureInfo.CurrentCulture) || IsDbcsCulture(CultureInfo.CurrentUICulture);

    private static bool IsDbcsCulture(CultureInfo culture)
    {
        if (culture.Name.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ||
            culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
            culture.Name.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
            return true;

        return culture.TextInfo.ANSICodePage is 932 or 936 or 949 or 950 or 1361;
    }

    private static string ConvertToFullWidth(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == ' ')
            {
                sb.Append('\u3000');
            }
            else if (ch is >= '!' and <= '~')
            {
                sb.Append((char)(ch + 0xFEE0));
            }
            else if (i + 1 < text.Length &&
                     (text[i + 1] == '\uFF9E' || text[i + 1] == '\uFF9F') &&
                     HalfWidthKanaToFullWidth.TryGetValue(text.Substring(i, 2), out var combinedKana))
            {
                sb.Append(combinedKana);
                i++;
            }
            else if (HalfWidthKanaToFullWidth.TryGetValue(ch.ToString(), out var kana))
            {
                sb.Append(kana);
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static string ThaiNumberToText(long value)
    {
        if (value == 0) return "ศูนย์";
        if (value >= 1_000_000)
        {
            var high = value / 1_000_000;
            var low = value % 1_000_000;
            return ThaiNumberToText(high) + "ล้าน" + (low == 0 ? "" : ThaiNumberUnderMillionToText((int)low));
        }

        return ThaiNumberUnderMillionToText((int)value);
    }

    private static string ThaiNumberUnderMillionToText(int value)
    {
        string[] digits = ["", "หนึ่ง", "สอง", "สาม", "สี่", "ห้า", "หก", "เจ็ด", "แปด", "เก้า"];
        string[] positions = ["", "สิบ", "ร้อย", "พัน", "หมื่น", "แสน"];
        var chars = value.ToString(CultureInfo.InvariantCulture).Reverse().ToArray();
        var sb = new StringBuilder();

        for (int pos = chars.Length - 1; pos >= 0; pos--)
        {
            int digit = chars[pos] - '0';
            if (digit == 0) continue;

            if (pos == 1)
            {
                sb.Append(digit switch
                {
                    1 => "สิบ",
                    2 => "ยี่สิบ",
                    _ => digits[digit] + "สิบ"
                });
            }
            else if (pos == 0 && digit == 1 && value > 10)
            {
                sb.Append("เอ็ด");
            }
            else
            {
                sb.Append(digits[digit]);
                sb.Append(positions[pos]);
            }
        }

        return sb.ToString();
    }

    private static readonly Dictionary<char, string> FullWidthKanaToHalfWidth = new()
    {
        ['。'] = "｡", ['「'] = "｢", ['」'] = "｣", ['、'] = "､", ['・'] = "･",
        ['ヲ'] = "ｦ", ['ァ'] = "ｧ", ['ィ'] = "ｨ", ['ゥ'] = "ｩ", ['ェ'] = "ｪ", ['ォ'] = "ｫ",
        ['ャ'] = "ｬ", ['ュ'] = "ｭ", ['ョ'] = "ｮ", ['ッ'] = "ｯ", ['ー'] = "ｰ",
        ['ア'] = "ｱ", ['イ'] = "ｲ", ['ウ'] = "ｳ", ['エ'] = "ｴ", ['オ'] = "ｵ",
        ['カ'] = "ｶ", ['キ'] = "ｷ", ['ク'] = "ｸ", ['ケ'] = "ｹ", ['コ'] = "ｺ",
        ['サ'] = "ｻ", ['シ'] = "ｼ", ['ス'] = "ｽ", ['セ'] = "ｾ", ['ソ'] = "ｿ",
        ['タ'] = "ﾀ", ['チ'] = "ﾁ", ['ツ'] = "ﾂ", ['テ'] = "ﾃ", ['ト'] = "ﾄ",
        ['ナ'] = "ﾅ", ['ニ'] = "ﾆ", ['ヌ'] = "ﾇ", ['ネ'] = "ﾈ", ['ノ'] = "ﾉ",
        ['ハ'] = "ﾊ", ['ヒ'] = "ﾋ", ['フ'] = "ﾌ", ['ヘ'] = "ﾍ", ['ホ'] = "ﾎ",
        ['マ'] = "ﾏ", ['ミ'] = "ﾐ", ['ム'] = "ﾑ", ['メ'] = "ﾒ", ['モ'] = "ﾓ",
        ['ヤ'] = "ﾔ", ['ユ'] = "ﾕ", ['ヨ'] = "ﾖ",
        ['ラ'] = "ﾗ", ['リ'] = "ﾘ", ['ル'] = "ﾙ", ['レ'] = "ﾚ", ['ロ'] = "ﾛ",
        ['ワ'] = "ﾜ", ['ン'] = "ﾝ", ['゛'] = "ﾞ", ['゜'] = "ﾟ",
        ['ガ'] = "ｶﾞ", ['ギ'] = "ｷﾞ", ['グ'] = "ｸﾞ", ['ゲ'] = "ｹﾞ", ['ゴ'] = "ｺﾞ",
        ['ザ'] = "ｻﾞ", ['ジ'] = "ｼﾞ", ['ズ'] = "ｽﾞ", ['ゼ'] = "ｾﾞ", ['ゾ'] = "ｿﾞ",
        ['ダ'] = "ﾀﾞ", ['ヂ'] = "ﾁﾞ", ['ヅ'] = "ﾂﾞ", ['デ'] = "ﾃﾞ", ['ド'] = "ﾄﾞ",
        ['バ'] = "ﾊﾞ", ['ビ'] = "ﾋﾞ", ['ブ'] = "ﾌﾞ", ['ベ'] = "ﾍﾞ", ['ボ'] = "ﾎﾞ",
        ['パ'] = "ﾊﾟ", ['ピ'] = "ﾋﾟ", ['プ'] = "ﾌﾟ", ['ペ'] = "ﾍﾟ", ['ポ'] = "ﾎﾟ",
        ['ヴ'] = "ｳﾞ"
    };

    private static readonly Dictionary<string, string> HalfWidthKanaToFullWidth =
        FullWidthKanaToHalfWidth.ToDictionary(pair => pair.Value, pair => pair.Key.ToString(), StringComparer.Ordinal);

}
