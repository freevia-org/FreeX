namespace Free.Shared.AppServices.Tests;

public sealed class AtomicFileWriterAsyncTests
{
    [Fact]
    public async Task WriteAllBytesAsync_AtomicallyReplacesTargetAndCleansTempArtifact()
    {
        using var temporaryDirectory = new TestTemporaryDirectory("FreeX.AtomicFileWriter.");
        var root = temporaryDirectory.Path;
        var path = Path.Combine(root, "exports", "deck.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [1, 2, 3]);

        await AtomicFileWriter.WriteAllBytesAsync(path, [4, 5]);

        (await File.ReadAllBytesAsync(path)).Should().Equal(4, 5);
        Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task WriteAllBytesAsync_WhenCanceledPreservesTargetAndCleansTempArtifact()
    {
        using var temporaryDirectory = new TestTemporaryDirectory("FreeX.AtomicFileWriter.");
        var root = temporaryDirectory.Path;
        var path = Path.Combine(root, "deck.pdf");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var act = () => AtomicFileWriter.WriteAllBytesAsync(path, [4, 5], cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        (await File.ReadAllBytesAsync(path)).Should().Equal(1, 2, 3);
        Directory.EnumerateFileSystemEntries(root, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task WriteAllBytesAsync_WhenReplaceFailsCleansTempArtifact()
    {
        using var temporaryDirectory = new TestTemporaryDirectory("FreeX.AtomicFileWriter.");
        var root = temporaryDirectory.Path;
        var blockedPath = Path.Combine(root, "deck.pdf");
        Directory.CreateDirectory(blockedPath);

        var act = () => AtomicFileWriter.WriteAllBytesAsync(blockedPath, [1, 2, 3]);

        await act.Should().ThrowAsync<Exception>();
        Directory.Exists(blockedPath).Should().BeTrue();
        Directory.EnumerateFileSystemEntries(root, "*.tmp").Should().BeEmpty();
    }
}
