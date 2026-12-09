using FreeW.App.Presentation.QuickParts;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartLibraryCacheTests
{
    [Fact]
    public void SeparatelyLoadedLibrariesSavingDistinctNamesRetainBothEntries()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var first = QuickPartLibrary.LoadFromPath(path);
        var second = QuickPartLibrary.LoadFromPath(path);
        first.IsEmpty.Should().BeTrue(); second.IsEmpty.Should().BeTrue();

        first.Save(new QuickPart("Alpha", ["first", "second"], "AutoText", "Letters", "First block"));
        second.Save(new QuickPart("Beta", ["other"], "Quick Parts", "General", "Second block"));

        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Names.Should().Equal("Alpha", "Beta");
        var alpha = fresh.Get("alpha"); alpha.Should().NotBeNull();
        alpha!.Lines.Should().Equal("first", "second"); alpha.Gallery.Should().Be("AutoText");
        alpha.Category.Should().Be("Letters"); alpha.Description.Should().Be("First block");
        fresh.Get("Beta")!.Text.Should().Be("other");
    }

    [Fact]
    public void StaleRemovalKeepsOtherEntriesAndTheirLatestValues()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var seed = QuickPartLibrary.LoadFromPath(path);
        seed.Save(new QuickPart("Keep", ["old"], "AutoText", "General", "Old description"));
        seed.Save(new QuickPart("Remove", ["remove this"]));
        var stale = QuickPartLibrary.LoadFromPath(path);
        var writer = QuickPartLibrary.LoadFromPath(path);
        writer.Save(new QuickPart("Keep", ["latest"], "AutoText", "Updated", "Latest description"));
        writer.Save(new QuickPart("Later", ["added after the other library loaded"]));

        stale.Remove(" REMOVE ");

        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Names.Should().Equal("Keep", "Later"); fresh.Get("Remove").Should().BeNull();
        var keep = fresh.Get("Keep"); keep.Should().NotBeNull();
        keep!.Text.Should().Be("latest"); keep.Category.Should().Be("Updated");
        keep.Description.Should().Be("Latest description");
        fresh.Get("Later")!.Text.Should().Be("added after the other library loaded");
    }

    [Fact]
    public void LegacySameNameSaveStillOverwritesPlainContentAndMetadataCaseInsensitively()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var first = QuickPartLibrary.LoadFromPath(path);
        var stale = QuickPartLibrary.LoadFromPath(path);
        first.Save(new QuickPart(" Signature ", ["old"], "Quick Parts", "General", "Old description"));

        stale.Save(new QuickPart("signature", ["new", "value"], " AutoText ", " Closings ", " Updated description "));

        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Names.Should().Equal("signature");
        var part = fresh.Get(" SIGNATURE "); part.Should().NotBeNull();
        part!.Lines.Should().Equal("new", "value"); part.Text.Should().Be("new\nvalue");
        part.Gallery.Should().Be("AutoText"); part.Category.Should().Be("Closings");
        part.Description.Should().Be("Updated description");
        first.Remove("SIGNATURE");
        QuickPartLibrary.LoadFromPath(path).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ConcurrentDistinctWritersRetainBothSavedEntries()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var first = QuickPartLibrary.LoadFromPath(path);
        var second = QuickPartLibrary.LoadFromPath(path);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var one = Task.Run(async () =>
        {
            await start.Task.WaitAsync(TimeSpan.FromSeconds(10));
            first.Save(new QuickPart("Alpha", ["parallel first"], "AutoText", "General", "First"));
        });
        var two = Task.Run(async () =>
        {
            await start.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second.Save(new QuickPart("Beta", ["parallel second"], "AutoText", "General", "Second"));
        });
        start.SetResult();
        // Exactly two in-process writers; this is not a cross-process locking proof.
        await Task.WhenAll(one, two);

        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Names.Should().Equal("Alpha", "Beta");
        fresh.Get("Alpha")!.Text.Should().Be("parallel first");
        fresh.Get("Beta")!.Text.Should().Be("parallel second");
    }
    [Fact]
    public void HeldSiblingLockRefusesTheWriteWithoutChangingCacheOrDiskAndCanRecover()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        library.Save(new QuickPart("Keep", ["original"]));
        var before = File.ReadAllBytes(path);
        using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate,
                   FileAccess.ReadWrite, FileShare.None))
        {
            library.TrySave(new QuickPart("Refused", ["not accepted"])).Should().BeFalse();
            library.LastError.Should().NotBeNullOrWhiteSpace();
            library.Names.Should().Equal("Keep");
            File.ReadAllBytes(path).Should().Equal(before);
        }
        library.TrySave(new QuickPart("Accepted", ["after release"])).Should().BeTrue();
        library.LastError.Should().BeNull();
        QuickPartLibrary.LoadFromPath(path).Names.Should().Equal("Accepted", "Keep");
    }

    [Fact]
    public void CorruptLibraryIsRescuedOnceAndStaleRecoveryPreservesNewEntries()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string corrupt = "[{ broken original";
        File.WriteAllText(path, corrupt);
        var first = QuickPartLibrary.LoadFromPath(path);
        var stale = QuickPartLibrary.LoadFromPath(path);
        first.LastError.Should().NotBeNullOrWhiteSpace();
        stale.LastError.Should().NotBeNullOrWhiteSpace();
        first.TrySave(new QuickPart("Alpha", ["first"])).Should().BeTrue();
        stale.TrySave(new QuickPart("Beta", ["second"])).Should().BeTrue();
        File.ReadAllText(path + ".unreadable").Should().Be(corrupt);
        QuickPartLibrary.LoadFromPath(path).Names.Should().Equal("Alpha", "Beta");
        first.LastError.Should().BeNull(); stale.LastError.Should().BeNull();
    }

    [Fact]
    public void FailedCorruptFileRescueRefusesOverwriteAndRemoval()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string corrupt = "unreadable original";
        File.WriteAllText(path, corrupt);
        Directory.CreateDirectory(path + ".unreadable");
        var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySave(new QuickPart("Refused", ["not accepted"])).Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace(); library.IsEmpty.Should().BeTrue();
        library.TryRemove("Missing").Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace();
        File.ReadAllText(path).Should().Be(corrupt);
        Directory.Delete(path + ".unreadable");
        library.TrySave(new QuickPart("Accepted", ["rescued"])).Should().BeTrue();
        File.ReadAllText(path + ".unreadable").Should().Be(corrupt);
        QuickPartLibrary.LoadFromPath(path).Names.Should().Equal("Accepted");
    }

    [Fact]
    public void FailedDirectoryStoreDoesNotPublishTheIntendedCacheChange()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        library.Save(new QuickPart("Keep", ["cached original"]));
        File.Delete(path);
        Directory.CreateDirectory(path);
        library.TrySave(new QuickPart("Refused", ["not accepted"])).Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace();
        library.Names.Should().Equal("Keep"); library.Get("Keep")!.Text.Should().Be("cached original");
        Directory.Exists(path).Should().BeTrue();
        Directory.Delete(path);
        library.TrySave(new QuickPart("Accepted", ["latest disk was empty"])).Should().BeTrue();
        library.LastError.Should().BeNull();
        QuickPartLibrary.LoadFromPath(path).Names.Should().Equal("Accepted");
    }
    [Fact]
    public void EarlierDifferentRescueDoesNotAuthorizeOverwritingNewCorruptBytes()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-cache-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string earlier = "earlier unreadable original";
        const string current = "different current unreadable original";
        File.WriteAllText(path + ".unreadable", earlier);
        File.WriteAllText(path, current);
        var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySave(new QuickPart("Refused", ["not accepted"])).Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace(); library.IsEmpty.Should().BeTrue();
        File.ReadAllText(path).Should().Be(current);
        File.ReadAllText(path + ".unreadable").Should().Be(earlier);
        // Matching the already rescued bytes permits recovery without replacing the first rescue.
        File.WriteAllText(path, earlier);
        library.TrySave(new QuickPart("Accepted", ["recovered"])).Should().BeTrue();
        File.ReadAllText(path + ".unreadable").Should().Be(earlier);
        QuickPartLibrary.LoadFromPath(path).Names.Should().Equal("Accepted");
    }
}
