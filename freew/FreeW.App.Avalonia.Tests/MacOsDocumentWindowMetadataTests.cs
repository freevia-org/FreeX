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

    private sealed class Scheduled(Action action) : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Fire() => action();
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void RetriesMissingHandleAndReadsLatestStateWhenNativeWindowBecomesAvailable()
    {
        var sink = new Sink();
        var scheduled = new List<Scheduled>();
        nint handle = 0;
        string? path = null;
        var refresh = new MacOsDocumentWindowMetadataRefresh(new(sink),
            () => ("NSView", handle, path, true),
            action => { var timer = new Scheduled(action); scheduled.Add(timer); return timer; });

        refresh.Refresh();
        scheduled.Should().HaveCount(1);
        refresh.Refresh();
        scheduled.Should().HaveCount(1);
        handle = 42;
        path = Path.Combine(Path.GetTempPath(), "new # file.docx");
        scheduled[0].Fire();

        scheduled[0].Disposed.Should().BeTrue();
        sink.Calls.Should().Equal(("NSView", (nint)42, path, true));
        scheduled.Should().HaveCount(1);
        refresh.Close();
    }

    [Fact]
    public void FailedNativeApplyStopsAtBoundAndCloseCancelsPendingCallbacks()
    {
        var sink = new Sink { Available = false };
        var scheduled = new List<Scheduled>();
        var refresh = new MacOsDocumentWindowMetadataRefresh(new(sink),
            () => ("NSWindow", (nint)1, null, false),
            action => { var timer = new Scheduled(action); scheduled.Add(timer); return timer; });

        refresh.Refresh();
        for (var i = 0; i < MacOsDocumentWindowMetadataRefresh.MaximumRetries; i++)
            scheduled[i].Fire();
        scheduled.Should().HaveCount(MacOsDocumentWindowMetadataRefresh.MaximumRetries);
        sink.Calls.Should().HaveCount(MacOsDocumentWindowMetadataRefresh.MaximumRetries + 1);

        refresh.Refresh();
        var pending = scheduled.Last();
        refresh.Close();
        pending.Disposed.Should().BeTrue();
        var count = sink.Calls.Count;
        pending.Fire(); // A callback already queued before disposal must be harmless.
        refresh.Refresh();
        sink.Calls.Should().HaveCount(count);
    }

    [Fact]
    public void SuccessfulRefreshCancelsOlderScheduledCallback()
    {
        var sink = new Sink { Available = false };
        var scheduled = new List<Scheduled>();
        var refresh = new MacOsDocumentWindowMetadataRefresh(new(sink),
            () => ("NSWindow", (nint)1, null, true),
            action => { var timer = new Scheduled(action); scheduled.Add(timer); return timer; });
        refresh.Refresh();
        sink.Available = true;
        refresh.Refresh();
        scheduled[0].Disposed.Should().BeTrue();
        scheduled[0].Fire();
        sink.Calls.Should().HaveCount(2);
        refresh.Close();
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
