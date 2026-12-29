using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;

namespace FreeP.App.Recording;

/// <summary>Appends selectable ISO timed-text tracks without rewriting media samples.</summary>
public static class NativeMp4CaptionMuxer
{
    private sealed record Cue(long Start, long End, byte[] Text);
    private sealed record Sample(uint Duration, byte[] Bytes);
    private sealed record Box(string Type, long Offset, long Size, int Header);

    public static bool CanPrepare(PresentationVideoMediaMuxPlan plan, out string? reason)
    {
        try
        {
            foreach (var track in plan.CaptionTracks)
                ReadSamples(track, plan.VideoDuration);
            reason = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or FormatException or OverflowException or ArgumentException)
        {
            reason = ex.Message;
            return false;
        }
    }

    public static void Mux(string path, PresentationVideoMediaMuxPlan plan, CancellationToken token)
    {
        var tracks = plan.CaptionTracks.Select(t => ReadSamples(t, plan.VideoDuration)).ToArray();
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var boxes = ReadTopLevel(file);
        var movie = boxes.SingleOrDefault(b => b.Type == "moov") ?? throw new InvalidDataException("Missing movie box.");
        if (boxes.Any(b => b.Type == "moof") || movie.Size > 64 * 1024 * 1024 || movie.Header != 8)
            throw new InvalidDataException("Fragmented or oversized MP4 is not supported.");
        file.Position = movie.Offset;
        var original = new byte[checked((int)movie.Size)];
        file.ReadExactly(original);
        var children = ReadChildren(original, 8, original.Length).ToArray();
        if (children.Any(b => b.Type == "mvex"))
            throw new InvalidDataException("Fragmented MP4 is not supported.");
        var mvhd = children.SingleOrDefault(b => b.Type == "mvhd") ?? throw new InvalidDataException("Missing movie header.");
        var header = checked((int)mvhd.Offset + 8);
        var version = original[header];
        if (version > 1 || mvhd.Size < (version == 0 ? 108 : 120))
            throw new InvalidDataException("Unsupported movie header.");
        var scale = BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(header + (version == 0 ? 12 : 20)));
        if (scale == 0) throw new InvalidDataException("Invalid movie timescale.");
        uint maxId = 0;
        foreach (var track in children.Where(b => b.Type == "trak"))
        {
            var tkhd = ReadChildren(original, checked((int)track.Offset + 8), checked((int)(track.Offset + track.Size)))
                .SingleOrDefault(b => b.Type == "tkhd") ?? throw new InvalidDataException("Missing track header.");
            var pos = checked((int)tkhd.Offset + 8);
            if (original[pos] > 1 || tkhd.Size < 36) throw new InvalidDataException("Invalid track header.");
            maxId = Math.Max(maxId, BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(pos + (original[pos] == 0 ? 12 : 20))));
        }

        // Build every box before modifying the file. Existing chunk offsets remain valid.
        var newTracks = new List<byte[]>();
        long offset = checked(file.Length + 8);
        foreach (var samples in tracks)
        {
            var id = checked(++maxId);
            newTracks.Add(BuildTrack(id, scale, samples, checked((ulong)offset)));
            offset = checked(offset + samples.Sum(s => (long)s.Bytes.Length));
        }
        var dataSize = checked((uint)(offset - file.Length));
        BinaryPrimitives.WriteUInt32BigEndian(original.AsSpan(checked((int)(mvhd.Offset + mvhd.Size - 4))), checked(maxId + 1));
        var rebuilt = BoxBytes("moov", original.AsSpan(8).ToArray().Concat(newTracks.SelectMany(t => t)).ToArray());
        file.Position = file.Length;
        WriteU32(file, dataSize);
        file.Write("mdat"u8);
        foreach (var samples in tracks)
            foreach (var sample in samples)
            {
                token.ThrowIfCancellationRequested();
                file.Write(sample.Bytes);
            }
        file.Write(rebuilt);
        file.Position = movie.Offset + 4;
        file.Write("free"u8);
    }

    private static Sample[] ReadSamples(PresentationVideoMediaCaptionTrack track, TimeSpan videoDuration)
    {
        var text = File.ReadAllText(track.Path, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimStart('\uFEFF');
        var blocks = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (blocks.Length < 2 || blocks[0].Trim() != "WEBVTT")
            throw new FormatException("Only plain WebVTT captions are supported by native muxing.");
        var cues = new List<Cue>();
        var offset = Math.Max(0, (long)Math.Round(track.StartTime.TotalMilliseconds));
        var limit = videoDuration > TimeSpan.Zero ? (long)Math.Floor(videoDuration.TotalMilliseconds) : long.MaxValue;
        if (track.Duration > TimeSpan.Zero)
            limit = Math.Min(limit, checked(offset + (long)Math.Floor(track.Duration.TotalMilliseconds)));
        foreach (var block in blocks.Skip(1))
        {
            var lines = block.Split('\n');
            var timing = lines[0].Contains(" --> ", StringComparison.Ordinal) ? 0 : 1;
            if (timing >= lines.Length - 1) throw new FormatException("Invalid WebVTT cue.");
            var times = lines[timing].Split(" --> ", StringSplitOptions.None);
            if (times.Length != 2) throw new FormatException("Invalid WebVTT timing.");
            var start = checked(offset + ParseTime(times[0]));
            var end = Math.Min(limit, checked(offset + ParseTime(times[1])));
            var content = string.Join('\n', lines.Skip(timing + 1));
            if (content.Contains('<')) throw new FormatException("WebVTT markup is not supported by native muxing.");
            var bytes = Encoding.UTF8.GetBytes(WebUtility.HtmlDecode(content));
            if (bytes.Length > ushort.MaxValue) throw new FormatException("Caption exceeds timed-text sample size.");
            if (end <= start) continue;
            if (cues.Count > 0 && start < cues[^1].End) throw new FormatException("Overlapping captions require the fallback encoder.");
            cues.Add(new Cue(start, end, bytes));
        }
        if (cues.Count == 0) throw new FormatException("No caption cues within the video duration.");
        var samples = new List<Sample>();
        long position = 0;
        foreach (var cue in cues)
        {
            if (cue.Start > position) samples.Add(new Sample(checked((uint)(cue.Start - position)), [0, 0]));
            var bytes = new byte[cue.Text.Length + 2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)cue.Text.Length);
            cue.Text.CopyTo(bytes, 2);
            samples.Add(new Sample(checked((uint)(cue.End - cue.Start)), bytes));
            position = cue.End;
        }
        return samples.ToArray();
    }

    private static long ParseTime(string value)
    {
        if (!TimeSpan.TryParseExact(value, [@"mm\:ss\.fff", @"hh\:mm\:ss\.fff"], CultureInfo.InvariantCulture, out var time))
            throw new FormatException("Unsupported WebVTT timestamp or cue settings.");
        return checked((long)time.TotalMilliseconds);
    }

    private static byte[] BuildTrack(uint id, uint movieScale, Sample[] samples, ulong offset)
    {
        var duration = checked((uint)samples.Sum(s => (long)s.Duration));
        var movieDuration = checked((uint)Math.Ceiling(duration * (double)movieScale / 1000));
        var tkhd = FullBox("tkhd", 7, w =>
        {
            w.U32(0); w.U32(0); w.U32(id); w.U32(0); w.U32(movieDuration);
            w.Zeros(8); w.U16(0); w.U16(0); w.U16(0); w.U16(0); w.Matrix(); w.Zeros(8);
        });
        var mdhd = FullBox("mdhd", 0, w => { w.U32(0); w.U32(0); w.U32(1000); w.U32(duration); w.U16(0x55C4); w.U16(0); });
        var hdlr = FullBox("hdlr", 0, w => { w.U32(0); w.Type("sbtl"); w.Zeros(12); w.Raw("FreeP captions\0"u8); });
        var stsd = FullBox("stsd", 0, w =>
        {
            w.U32(1);
            w.Raw(BoxBytes("tx3g", Bytes(x =>
            {
                x.Zeros(6); x.U16(1); x.U32(0); x.Raw([0, 0]); x.Raw([0, 0, 0, 255]);
                x.Zeros(8); x.U16(0); x.U16(0); x.U16(1); x.Raw([0, 18, 255, 255, 255, 255]);
                x.Raw(BoxBytes("ftab", Bytes(f => { f.U16(1); f.U16(1); f.Raw([5]); f.Raw("Arial"u8); })));
            })));
        });
        var stts = FullBox("stts", 0, w => { w.U32((uint)samples.Length); foreach (var s in samples) { w.U32(1); w.U32(s.Duration); } });
        var stsc = FullBox("stsc", 0, w => { w.U32(1); w.U32(1); w.U32((uint)samples.Length); w.U32(1); });
        var stsz = FullBox("stsz", 0, w => { w.U32(0); w.U32((uint)samples.Length); foreach (var s in samples) w.U32((uint)s.Bytes.Length); });
        var co64 = FullBox("co64", 0, w => { w.U32(1); w.U64(offset); });
        var dinf = BoxBytes("dinf", FullBox("dref", 0, w => { w.U32(1); w.Raw(FullBox("url ", 1, _ => { })); }));
        var minf = BoxBytes("minf", FullBox("nmhd", 0, _ => { }).Concat(dinf)
            .Concat(BoxBytes("stbl", stsd.Concat(stts).Concat(stsc).Concat(stsz).Concat(co64).ToArray())).ToArray());
        return BoxBytes("trak", tkhd.Concat(BoxBytes("mdia", mdhd.Concat(hdlr).Concat(minf).ToArray())).ToArray());
    }

    private static List<Box> ReadTopLevel(Stream stream)
    {
        var result = new List<Box>();
        var header = new byte[16];
        long pos = 0;
        while (pos < stream.Length)
        {
            stream.Position = pos;
            stream.ReadExactly(header.AsSpan(0, 8));
            var size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header, 4, 4);
            long length = size;
            var head = 8;
            if (size == 1) { stream.ReadExactly(header.AsSpan(8, 8)); length = checked((long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8))); head = 16; }
            if (size == 0 || length < head || length > stream.Length - pos)
                throw new InvalidDataException("Unsupported MP4 box size.");
            result.Add(new Box(type, pos, length, head));
            pos += length;
        }
        return result;
    }

    private static IEnumerable<Box> ReadChildren(byte[] data, int start, int end)
    {
        for (var pos = start; pos < end;)
        {
            if (end - pos < 8) throw new InvalidDataException("Truncated MP4 box.");
            var size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
            if (size < 8 || size > end - pos) throw new InvalidDataException("Unsupported MP4 child box.");
            yield return new Box(Encoding.ASCII.GetString(data, pos + 4, 4), pos, size, 8);
            pos = checked(pos + (int)size);
        }
    }

    private static byte[] BoxBytes(string type, byte[] payload) => Bytes(w => { w.U32(checked((uint)payload.Length + 8)); w.Type(type); w.Raw(payload); });
    private static byte[] FullBox(string type, uint flags, Action<Writer> body) => BoxBytes(type, Bytes(w => { w.U32(flags); body(w); }));
    private static byte[] Bytes(Action<Writer> body) { using var stream = new MemoryStream(); body(new Writer(stream)); return stream.ToArray(); }
    private static void WriteU32(Stream stream, uint value) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, value); stream.Write(b); }

    private sealed class Writer(Stream stream)
    {
        public void U16(ushort value) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, value); stream.Write(b); }
        public void U32(uint value) => WriteU32(stream, value);
        public void U64(ulong value) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, value); stream.Write(b); }
        public void Type(string value) => Raw(Encoding.ASCII.GetBytes(value));
        public void Raw(ReadOnlySpan<byte> bytes) => stream.Write(bytes);
        public void Zeros(int count) => Raw(new byte[count]);
        public void Matrix() { U32(0x10000); U32(0); U32(0); U32(0); U32(0x10000); U32(0); U32(0); U32(0); U32(0x40000000); }
    }
}
