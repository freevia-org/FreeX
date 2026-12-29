using FreeW.App.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsDocumentWindowMetadataTests
{
    private sealed class Sink : IMacOsDocumentWindowMetadataSink
    {
        public readonly List<(string Descriptor, nint Handle, string? Path, bool Edited)> Calls = [];
        public bool Available = true;

        public bool TryApply(string descriptor, nint handle, string? path, bool edited)
        {
            Calls.Add((descriptor, handle, path, edited));
            return Available;
        }
    }

    [Fact]
    public void UpdatesRepresentedFileAndEditedStateAcrossDocumentLifecycle()
    {
        var sink = new Sink();
        var metadata = new MacOsDocumentWindowMetadata(sink);
        var path = Path.Combine(Path.GetTempPath(), "Résumé # 50%.docx");
        var saveAs = Path.Combine(Path.GetTempPath(), "Other.docx");

        metadata.Update("NSWindow", 1, null, false);
        metadata.Update("NSWindow", 1, null, true);
        metadata.Update("NSWindow", 1, path, false);
        metadata.Update("NSWindow", 1, path, true);
        metadata.Update("NSWindow", 1, saveAs, false);
        metadata.Update("NSWindow", 1, saveAs, false);
        metadata.Update("NSWindow", 1, null, false);

        sink.Calls.Should().Equal(
            ("NSWindow", (nint)1, null, false),
            ("NSWindow", (nint)1, null, true),
            ("NSWindow", (nint)1, path, false),
            ("NSWindow", (nint)1, path, true),
            ("NSWindow", (nint)1, saveAs, false),
            ("NSWindow", (nint)1, null, false));
    }

    [Fact]
    public void RejectsUnknownHandlesAndRetriesUnavailableSinkUntilClosed()
    {
        var sink = new Sink { Available = false };
        var metadata = new MacOsDocumentWindowMetadata(sink);
        metadata.Update(null, 0, null, false);
        metadata.Update("X11", 1, null, false);
        metadata.Update("NSWindow", 0, null, false);
        sink.Calls.Should().BeEmpty();

        metadata.Update("NSView", 2, null, true);
        sink.Available = true;
        metadata.Update("NSView", 2, null, true);
        metadata.Update("NSView", 2, null, true);
        sink.Calls.Should().HaveCount(2);

        metadata.Close();
        metadata.Update("NSWindow", 3, null, false);
        sink.Calls.Should().HaveCount(2);
    }

    [Fact]
    public void OnlyAbsoluteFilesystemPathsArePassedWithoutUrlPreEncoding()
    {
        var sink = new Sink();
        var metadata = new MacOsDocumentWindowMetadata(sink);
        var path = Path.Combine(Path.GetTempPath(), "é#%25.docx");

        metadata.Update("NSWindow", 1, "relative.docx", false);
        metadata.Update("NSWindow", 1, "/invalid\0path", false);
        metadata.Update("NSWindow", 1, path, false);

        sink.Calls[0].Path.Should().BeNull();
        sink.Calls[1].Path.Should().Be(path);
        if (!OperatingSystem.IsMacOS())
            new MacOsDocumentWindowMetadataSink().TryApply("NSWindow", 1, path, true).Should().BeFalse();
    }
}
