using FluentAssertions;
using Free.Shared.AppServices;

namespace FreeX.App.Services.Tests;

public sealed class PersonalTemplatesLocationStoreTests
{
    [Fact]
    public void Location_RoundTripsNormalizedFolderAndUnmodifiedOpaqueBookmark()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "templates", ".", "child", "..");
        const string bookmark = " opaque-synthetic-bookmark ";
        PersonalTemplatesLocation.TryCreate(path, bookmark, out var location).Should().BeTrue();
        var store = new PersonalTemplatesLocationStore(Path.Combine(temp.Path, "location.json"));
        store.Save(location!).Should().BeTrue();

        var restored = store.Load(out var unavailable);

        unavailable.Should().BeFalse();
        restored!.LocalPath.Should().Be(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        restored.BookmarkPayload.Should().Be(bookmark, "bookmark bytes are opaque, not whitespace-normalized paths");
    }

    [Fact]
    public void Location_RejectsEmptyBookmarkWithoutPersisting()
    {
        using var temp = new TestTemporaryDirectory();
        PersonalTemplatesLocation.TryCreate(temp.Path, "", out var location).Should().BeFalse();
        location.Should().BeNull();
        Directory.GetFiles(temp.Path).Should().BeEmpty();
    }

    [Fact]
    public void MalformedStoredIdentity_IsUnavailableAndOriginalRecordIsNotOverwritten()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "location.json");
        const string malformed = "{\"Version\":1,\"LocalPath\":null,\"BookmarkPayload\":{}}";
        File.WriteAllText(path, malformed);
        var store = new PersonalTemplatesLocationStore(path);

        store.Load(out var unavailable).Should().BeNull();

        unavailable.Should().BeTrue();
        File.ReadAllText(path).Should().Be(malformed);
    }

    [Fact]
    public void StoreWriteFailure_IsReportedWithoutDestroyingExistingDirectory()
    {
        using var temp = new TestTemporaryDirectory();
        var blocked = Path.Combine(temp.Path, "directory-instead-of-settings-file");
        Directory.CreateDirectory(blocked);
        var store = new PersonalTemplatesLocationStore(blocked);
        PersonalTemplatesLocation.TryCreate(temp.Path, "opaque-synthetic-bookmark", out var location).Should().BeTrue();

        store.Save(location!).Should().BeFalse();

        Directory.Exists(blocked).Should().BeTrue();
        Directory.GetFileSystemEntries(blocked).Should().BeEmpty();
    }
    [Fact]
    public void Location_RejectsRelativeFolderInsteadOfBindingItToTheWorkingDirectory()
    {
        PersonalTemplatesLocation.TryCreate("relative-templates", "opaque-synthetic-bookmark", out var location)
            .Should().BeFalse();
        location.Should().BeNull();
    }

    [Fact]
    public void UnknownStoredVersion_IsUnavailableEvenWhenLocationFieldsAreAbsent()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "location.json");
        const string unsupported = "{\"Version\":2}";
        File.WriteAllText(path, unsupported);
        var store = new PersonalTemplatesLocationStore(path);

        store.Load(out var unavailable).Should().BeNull();

        unavailable.Should().BeTrue();
        File.ReadAllText(path).Should().Be(unsupported);
    }

    [Fact]
    public void Location_PreservesSignificantFolderWhitespaceAndOpaqueBookmarkData()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "templates ");
        var bookmark = " " + new string('b', 70000) + " ";
        PersonalTemplatesLocation.TryCreate(path, bookmark, out var location).Should().BeTrue();
        var store = new PersonalTemplatesLocationStore(Path.Combine(temp.Path, "location.json"));
        store.Save(location!).Should().BeTrue();

        var restored = store.Load(out var unavailable);

        unavailable.Should().BeFalse();
        restored!.LocalPath.Should().Be(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        restored.BookmarkPayload.Should().Be(bookmark);
    }

}
