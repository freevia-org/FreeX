using System.Text;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>A string with optional formatting runs (character index, font index).</summary>
internal sealed record XlsbRichString(string Text, IReadOnlyList<(int Start, int FontIndex)> Runs);

/// <summary>Builds the shared string table (sharedStrings.bin) from sharedStrings.xml plus inline strings.</summary>
internal sealed class XlsbSharedStringTable
{
    private readonly List<XlsbRichString> _items = [];
    private readonly Dictionary<string, int> _plainIndex = new(StringComparer.Ordinal);

    public int Count => _items.Count;

    public int TotalReferences { get; set; }

    /// <summary>The text of the string at <paramref name="index"/>; empty when there is none.</summary>
    public string Text(int index) => index >= 0 && index < _items.Count ? _items[index].Text : string.Empty;

    public static XlsbSharedStringTable FromXml(XDocument? document, XlsbStylesWriter styles)
    {
        var table = new XlsbSharedStringTable();
        foreach (var si in document?.Root?.Elements(M("si")) ?? [])
            table._items.Add(ReadRichString(si, styles));
        for (var i = 0; i < table._items.Count; i++)
        {
            if (table._items[i].Runs.Count == 0)
                table._plainIndex.TryAdd(table._items[i].Text, i);
        }
        return table;
    }

    /// <summary>Reads &lt;si&gt;/&lt;is&gt;/&lt;text&gt; content: plain &lt;t&gt; or formatted &lt;r&gt; runs (phonetic runs are dropped).</summary>
    public static XlsbRichString ReadRichString(XElement container, XlsbStylesWriter styles)
    {
        var runs = container.Elements(M("r")).ToList();
        if (runs.Count == 0)
            return new XlsbRichString(container.Element(M("t"))?.Value ?? string.Empty, []);

        var text = new StringBuilder();
        var formatting = new List<(int Start, int FontIndex)>();
        // Leading plain text before the first run keeps the cell's font (no StrRun).
        if (container.Element(M("t")) is { } leading)
            text.Append(leading.Value);
        foreach (var run in runs)
        {
            var value = run.Element(M("t"))?.Value ?? string.Empty;
            if (value.Length == 0)
                continue;
            var properties = run.Element(M("rPr"));
            // Text before the first run that has its own properties takes the cell's font, in
            // .xlsx and in .xlsb alike: Excel writes no StrRun for it. Writing one with font 0 would
            // replace the cell's font there, which lost a bold or italic first word.
            if (properties is null && formatting.Count == 0)
            {
                text.Append(value);
                continue;
            }
            var font = styles.GetRunFontIndex(properties);
            if (formatting.Count > 0 && formatting[^1].Start == text.Length)
                formatting[^1] = (text.Length, font);
            else
                formatting.Add((text.Length, font));
            text.Append(value);
        }
        return new XlsbRichString(text.ToString(), formatting);
    }

    public int Add(XlsbRichString value)
    {
        if (value.Runs.Count == 0 && _plainIndex.TryGetValue(value.Text, out var existing))
            return existing;
        _items.Add(value);
        if (value.Runs.Count == 0)
            _plainIndex[value.Text] = _items.Count - 1;
        return _items.Count - 1;
    }

    public byte[] Write()
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();
        writer.Write(XlsbRecordType.BeginSst, b.I32(Math.Max(TotalReferences, _items.Count)).I32(_items.Count));
        foreach (var item in _items)
        {
            WriteRichString(b.Clear(), item);
            writer.Write(XlsbRecordType.SstItem, b);
        }
        writer.Write(XlsbRecordType.EndSst);
        return stream.ToArray();
    }

    /// <summary>RichStr: flags (fRichStr), XLWideString, then StrRun[] when formatted.</summary>
    public static void WriteRichString(XlsbRecordBuilder b, XlsbRichString item)
    {
        var rich = item.Runs.Count > 0;
        b.U8(rich ? 0x01 : 0x00).WideString(item.Text);
        if (!rich)
            return;
        b.I32(item.Runs.Count);
        foreach (var (start, font) in item.Runs)
            b.U16(start).U16(font);
    }
}
