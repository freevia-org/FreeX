using System.Reflection;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeX.App.Services.Ribbon;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaQuickAccessCustomizationAccessTests
{
    [Fact]
    public async Task Import_ReadsAndAdoptsCustomizationBeforeReleasingSelectedAccess()
    {
        using var directory = new TestTemporaryDirectory("freex-qat-import-");
        var path = Path.Combine(directory.Path, "customization.json");
        var session = new QuickAccessToolbarOptionsSession(null, false);
        await File.WriteAllTextAsync(path, QuickAccessToolbarCustomizationFile.Serialize(
            session.CommandIds, true, true, true));
        var (item, provider) = CreateStorage();
        var adoptedAtRelease = false;
        var access = new QuickAccessRecordingFileAccess(item, provider, path, () =>
            adoptedAtRelease = session.QuickAccessToolbarBelowRibbon && session.ShowCommandLabels);

        var result = await AvaloniaQuickAccessCustomizationFiles.ImportAsync(access, provider, item, path, session);

        result.Success.Should().BeTrue();
        access.ReleaseCount.Should().Be(1);
        adoptedAtRelease.Should().BeTrue();
    }

    [Fact]
    public async Task Export_PublishesValidCustomizationBeforeReleasingSelectedAccess()
    {
        using var directory = new TestTemporaryDirectory("freex-qat-export-");
        var path = Path.Combine(directory.Path, "customization.json");
        var session = new QuickAccessToolbarOptionsSession(null, true, true, true);
        var (item, provider) = CreateStorage();
        var validAtRelease = false;
        var access = new QuickAccessRecordingFileAccess(item, provider, path, () =>
        {
            validAtRelease = File.Exists(path) && QuickAccessToolbarCustomizationFile.TryLoad(path)
                .Customization is { QuickAccessToolbarBelowRibbon: true, ShowCommandLabels: true };
        });

        await AvaloniaQuickAccessCustomizationFiles.ExportAsync(access, provider, item, path, session);

        access.ReleaseCount.Should().Be(1);
        validAtRelease.Should().BeTrue();
        Directory.GetFiles(directory.Path).Should().ContainSingle().Which.Should().Be(path);
    }

    [Fact]
    public async Task Export_InvalidDestinationReleasesSelectedAccess()
    {
        using var directory = new TestTemporaryDirectory("freex-qat-export-failure-");
        var path = Path.Combine(directory.Path, "destination");
        Directory.CreateDirectory(path);
        var (item, provider) = CreateStorage();
        var access = new QuickAccessRecordingFileAccess(item, provider, path, () => { });

        Func<Task> export = () => AvaloniaQuickAccessCustomizationFiles.ExportAsync(
            access, provider, item, path, new QuickAccessToolbarOptionsSession(null, false));
        await export.Should().ThrowAsync<IOException>();
        access.ReleaseCount.Should().Be(1);
    }

    private sealed class QuickAccessRecordingFileAccess(IStorageItem item, IStorageProvider provider, string path, Action onRelease)
        : IWorkbookFileAccessService
    {
        public int ReleaseCount { get; private set; }

        public Task<WorkbookFileAccessIdentity> CreateIdentityAsync(string localPath,
            IStorageItem? storageItem = null, WorkbookFileAccessIdentity? existingIdentity = null)
        {
            localPath.Should().Be(path);
            storageItem.Should().BeSameAs(item);
            return Task.FromResult(CreateIdentity(localPath));
        }

        public WorkbookFileAccessIdentity CreateIdentity(string localPath,
            WorkbookFileAccessIdentity? existingIdentity = null) =>
            WorkbookFileAccessIdentity.FromLocalPath(localPath);

        public Task<WorkbookFileAccessScope> BeginAccessAsync(IStorageProvider storageProvider,
            WorkbookFileAccessIdentity? identity)
        {
            storageProvider.Should().BeSameAs(provider);
            identity!.LocalPath.Should().Be(path);
            return Task.FromResult(WorkbookFileAccessScope.FromDisposable(new MemoryStream(), () =>
            {
                ReleaseCount++;
                onRelease();
            }));
        }
    }

    private static (IStorageItem Item, IStorageProvider Provider) CreateStorage() =>
        (DispatchProxy.Create<IStorageItem, QuickAccessStorageProxy>(), DispatchProxy.Create<IStorageProvider, QuickAccessStorageProxy>());

    public class QuickAccessStorageProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException(targetMethod?.Name);
    }
}
