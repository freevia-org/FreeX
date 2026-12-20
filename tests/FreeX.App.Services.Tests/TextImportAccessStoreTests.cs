using FluentAssertions;
using Free.Shared.AppServices;

namespace FreeX.App.Services.Tests;

public sealed class TextImportAccessStoreTests
{
    [Fact]
    public void Remember_RestoresOnlySelectedBookmarksAndReplacesRenewedGrant()
    {
        using var temp = new TestTemporaryDirectory();
        var storePath = Path.Combine(temp.Path, "grants.json");
        var firstPath = Path.Combine(temp.Path, "first.csv");
        var secondPath = Path.Combine(temp.Path, "second.csv");
        var store = new TextImportAccessStore(storePath);
        var first = new WorkbookFileAccessIdentity(firstPath, TextImportAccessStore.MacOsBookmarkKind, "first-token");
        var second = new WorkbookFileAccessIdentity(secondPath, TextImportAccessStore.MacOsBookmarkKind, "second-token");
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        store.Remember(firstId, first).Should().BeTrue();
        store.Remember(secondId, second).Should().BeTrue();
        var renewed = new WorkbookFileAccessIdentity(firstPath, TextImportAccessStore.MacOsBookmarkKind, "renewed-token");
        store.Remember(firstId, renewed).Should().BeTrue();

        var reopened = new TextImportAccessStore(storePath);
        reopened.Find(firstId, Path.Combine(temp.Path, ".", "first.csv")).Should().Be(renewed);
        reopened.Find(secondId, secondPath).Should().Be(second);
        reopened.Find(firstId, secondPath).Should().BeNull();
        reopened.Find(null, firstPath).Should().BeNull();
        reopened.Find(Guid.NewGuid(), firstPath).Should().BeNull();
        reopened.Remember(firstId, WorkbookFileAccessIdentity.FromLocalPath(firstPath)).Should().BeFalse();
        reopened.Remember(firstId, new WorkbookFileAccessIdentity(firstPath, "other-kind", "token")).Should().BeFalse();
        reopened.Find(firstId, firstPath).Should().Be(renewed);
    }

    [Fact]
    public void InvalidSettings_AreNotOverwritten()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "grants.json");
        const string invalid = "{\"Version\":1,\"Grants\":null}";
        File.WriteAllText(path, invalid);
        var store = new TextImportAccessStore(path);
        store.Find(Guid.NewGuid(), Path.Combine(temp.Path, "source.csv")).Should().BeNull();
        store.Remember(Guid.NewGuid(), new WorkbookFileAccessIdentity(Path.Combine(temp.Path, "source.csv"),
            TextImportAccessStore.MacOsBookmarkKind, "token")).Should().BeFalse();
        File.ReadAllText(path).Should().Be(invalid);
    }
}
