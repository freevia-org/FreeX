using System.Buffers.Binary;
using System.Text;
using FreeP.Core.Model;

namespace FreeP.App.Recording.Tests;

public sealed class NativeMp4CaptionMuxerTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporaryDirectory = new("freep-caption-test-");

    private string _directory => _temporaryDirectory.Path;

    public void Dispose() => _temporaryDirectory.Dispose();

    [Fact]
    public void Mux_AppendsTimedTextWithoutMovingExistingMedia()
    {
        var path = Path.Combine(_directory, "video.mp4");
        var captions = Path.Combine(_directory, "captions.vtt");
        File.WriteAllText(captions, "WEBVTT\n\n00:00.100 --> 00:00.500\nHello\n\n00:00.700 --> 00:01.500\nWorld\n");
        var mvhd = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(12), 1000);
        var original = Box("ftyp", [1, 2, 3, 4]).Concat(Box("mdat", [9, 8, 7]))
            .Concat(Box("moov", Box("mvhd", mvhd))).ToArray();
        File.WriteAllBytes(path, original);
        var plan = Plan(captions);
        NativeMp4CaptionMuxer.CanPrepare(plan, out var reason).Should().BeTrue(reason);
        NativeMp4CaptionMuxer.Mux(path, plan, CancellationToken.None);
        var output = File.ReadAllBytes(path);
        output.AsSpan(0, 23).ToArray().Should().Equal(original.AsSpan(0, 23).ToArray());
        var movie = FindBox(output, "moov");
        var track = FindBox(movie, "trak");
        var mdia = FindBox(track, "mdia");
        var stbl = FindBox(FindBox(mdia, "minf"), "stbl");
        var stts = FindBox(stbl, "stts");
        var durations = Enumerable.Range(0, 4)
            .Select(i => BinaryPrimitives.ReadUInt32BigEndian(stts.AsSpan(12 + i * 8))).ToArray();
        durations.Should().Equal(100u, 400u, 200u, 300u);
        var co64 = FindBox(stbl, "co64");
        var offset = checked((int)BinaryPrimitives.ReadUInt64BigEndian(co64.AsSpan(8)));
        output.AsSpan(offset, 2).ToArray().Should().Equal((byte)0, (byte)0);
        Encoding.UTF8.GetString(output, offset + 4, 5).Should().Be("Hello");
        Encoding.UTF8.GetString(output, offset + 13, 5).Should().Be("World");
    }

    [Theory]
    [InlineData("WEBVTT\n\n00:00.100 --> 00:00.500\n<v Speaker>Hello</v>")]
    [InlineData("WEBVTT\n\n00:00.100 --> 00:00.500 position:20%\nHello")]
    [InlineData("WEBVTT\n\nSTYLE\n::cue { color: red }\n\n00:00.100 --> 00:00.500\nHello")]
    [InlineData("WEBVTT\n\n00:00.100 --> 00:00.500\n<b><i>Hello</b></i>")]
    [InlineData("WEBVTT\n\n00:00.100 --> 00:00.500\nA\n\n00:00.300 --> 00:00.600\nB")]
    public void Prepare_RejectsUnsupportedCaptions(string text)
    {
        var path = Path.Combine(_directory, "captions.vtt");
        File.WriteAllText(path, text);
        NativeMp4CaptionMuxer.CanPrepare(Plan(path), out var reason).Should().BeFalse();
        reason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Mux_PreservesInlineStylesAndDecodedText()
    {
        var path = Path.Combine(_directory, "video.mp4");
        var captions = Path.Combine(_directory, "captions.vtt");
        File.WriteAllText(captions, "WEBVTT\n\n00:00.000 --> 00:00.900\nA<b>B<i>é</i></b><u>&amp;</u>\nZ\n");
        var mvhd = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(12), 1000);
        File.WriteAllBytes(path, Box("moov", Box("mvhd", mvhd)));
        NativeMp4CaptionMuxer.CanPrepare(Plan(captions), out var reason).Should().BeTrue(reason);
        NativeMp4CaptionMuxer.Mux(path, Plan(captions), CancellationToken.None);
        var output = File.ReadAllBytes(path);
        var stbl = FindBox(FindBox(FindBox(FindBox(FindBox(output, "moov"), "trak"), "mdia"), "minf"), "stbl");
        var offset = checked((int)BinaryPrimitives.ReadUInt64BigEndian(FindBox(stbl, "co64").AsSpan(8)));
        var length = BinaryPrimitives.ReadUInt16BigEndian(output.AsSpan(offset));
        Encoding.UTF8.GetString(output, offset + 2, length).Should().Be("ABé&\nZ");
        var styl = output.AsSpan(offset + 2 + length);
        Encoding.ASCII.GetString(styl.Slice(4, 4)).Should().Be("styl");
        BinaryPrimitives.ReadUInt16BigEndian(styl[8..]).Should().Be(3);
        var expected = new[] { (1, 2, 1), (2, 3, 3), (3, 4, 4) };
        for (var i = 0; i < expected.Length; i++)
        {
            var record = styl.Slice(10 + 12 * i, 12);
            BinaryPrimitives.ReadUInt16BigEndian(record).Should().Be((ushort)expected[i].Item1);
            BinaryPrimitives.ReadUInt16BigEndian(record[2..]).Should().Be((ushort)expected[i].Item2);
            record[6].Should().Be((byte)expected[i].Item3);
        }
    }

    private static PresentationVideoMediaMuxPlan Plan(string path) => new([], [],
        [new PresentationVideoMediaCaptionTrack(PresentationRecordingMediaArtifactKind.NarrationCaption,
            path, TimeSpan.Zero, TimeSpan.Zero)], TimeSpan.FromSeconds(1));

    private static byte[] Box(string type, byte[] payload)
    {
        var result = new byte[payload.Length + 8];
        BinaryPrimitives.WriteUInt32BigEndian(result, (uint)result.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(result, 4);
        payload.CopyTo(result, 8);
        return result;
    }

    private static byte[] FindBox(byte[] data, string type)
    {
        for (var pos = 0; pos < data.Length;)
        {
            var size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos)));
            if (Encoding.ASCII.GetString(data, pos + 4, 4) == type)
                return data.AsSpan(pos + 8, size - 8).ToArray();
            pos += size;
        }
        throw new InvalidDataException($"Missing {type} box.");
    }
}
