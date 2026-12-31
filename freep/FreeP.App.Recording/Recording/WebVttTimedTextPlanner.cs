using System.Buffers.Binary;
using System.Text;

namespace FreeP.App.Recording;

/// <summary>Strict WebVTT inline formatting to 3GPP timed-text samples.</summary>
internal static class WebVttTimedTextPlanner
{
    private sealed record StyleRun(ushort Start, ushort End, byte Face);

    public static byte[] BuildSample(string markup)
    {
        var text = new StringBuilder();
        var runs = new List<StyleRun>();
        var stack = new Stack<char>();
        byte face = 0;
        var runStart = 0;
        for (var i = 0; i < markup.Length;)
        {
            if (markup[i] == '<')
            {
                var end = markup.IndexOf('>', i + 1);
                if (end < 0) throw new FormatException("Unterminated WebVTT tag.");
                var tag = markup.Substring(i + 1, end - i - 1);
                var closing = tag.StartsWith('/');
                var name = closing ? tag[1..] : tag;
                var bit = name switch { "b" => 1, "i" => 2, "u" => 4, _ => 0 };
                if (bit == 0) throw new FormatException("Unsupported WebVTT tag: " + tag);
                FlushRun();
                if (closing)
                {
                    if (stack.Count == 0 || stack.Pop() != name[0])
                        throw new FormatException("Mismatched WebVTT tags.");
                }
                else stack.Push(name[0]);
                face = 0;
                foreach (var active in stack)
                    face |= (byte)(active == 'b' ? 1 : active == 'i' ? 2 : 4);
                i = end + 1;
            }
            else if (markup[i] == '&')
            {
                var end = markup.IndexOf(';', i + 1);
                if (end < 0) throw new FormatException("Unsupported WebVTT character reference.");
                text.Append(markup.Substring(i, end - i + 1) switch
                {
                    "&amp;" => "&", "&lt;" => "<", "&gt;" => ">",
                    "&nbsp;" => "\u00a0", "&lrm;" => "\u200e", "&rlm;" => "\u200f",
                    _ => throw new FormatException("Unsupported WebVTT character reference.")
                });
                i = end + 1;
            }
            else text.Append(markup[i++]);
        }
        if (stack.Count != 0) throw new FormatException("Unclosed WebVTT tag.");
        FlushRun();
        var utf8 = Encoding.UTF8.GetBytes(text.ToString());
        if (utf8.Length > ushort.MaxValue || runs.Count > ushort.MaxValue)
            throw new FormatException("Caption exceeds timed-text sample size.");
        var size = runs.Count == 0 ? 0 : checked(10 + 12 * runs.Count);
        var sample = new byte[checked(2 + utf8.Length + size)];
        BinaryPrimitives.WriteUInt16BigEndian(sample, (ushort)utf8.Length);
        utf8.CopyTo(sample, 2);
        if (size != 0)
        {
            var styl = sample.AsSpan(2 + utf8.Length);
            BinaryPrimitives.WriteUInt32BigEndian(styl, (uint)size);
            "styl"u8.CopyTo(styl[4..]);
            BinaryPrimitives.WriteUInt16BigEndian(styl[8..], (ushort)runs.Count);
            for (var n = 0; n < runs.Count; n++)
            {
                var record = styl.Slice(10 + 12 * n, 12);
                BinaryPrimitives.WriteUInt16BigEndian(record, runs[n].Start);
                BinaryPrimitives.WriteUInt16BigEndian(record[2..], runs[n].End);
                BinaryPrimitives.WriteUInt16BigEndian(record[4..], 1); // Arial in the sample description
                record[6] = runs[n].Face;
                record[7] = 18;
                record[8..12].Fill(255);
            }
        }
        return sample;

        void FlushRun()
        {
            if (face != 0 && text.Length > runStart)
            {
                if (text.Length > ushort.MaxValue) throw new FormatException("Caption exceeds timed-text character range.");
                runs.Add(new StyleRun((ushort)runStart, (ushort)text.Length, face));
            }
            runStart = text.Length;
        }
    }
}
