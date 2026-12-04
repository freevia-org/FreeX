using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using FluentAssertions;
using FreeX.App.Host;
using FreeX.App.Services;

namespace FreeX.App.Host.Tests;

public sealed class BackstageRecentFileListPlannerTests
{
    [Fact]
    public void Build_SplitsPinnedAndUnpinnedItemsAfterFiltering()
    {
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\Budget.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\Forecast.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\Notes.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true }
        };

        var plan = BackstageRecentFileListPlanner.Build(entries, "cast");

        plan.AllItems.Select(item => item.FileName).Should().Equal("Forecast.xlsx");
        plan.RecentItems.Should().BeEmpty();
        plan.PinnedItems.Select(item => item.FileName).Should().Equal("Forecast.xlsx");
    }

    [Fact]
    public void Build_FiltersByFileNameAndDirectoryCaseInsensitively()
    {
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Finance\Budget.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Ops\Runbook.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false }
        };

        var plan = BackstageRecentFileListPlanner.Build(entries, "finance");

        plan.RecentItems.Select(item => item.FileName).Should().Equal("Budget.xlsx");
    }

    [Fact]
    public void Build_CompactsDeepDisplayDirectoryButKeepsFullDirectorySearchable()
    {
        const string path = @"C:\Users\quinn\Documents\GitHub\FreeX\.worktrees\ux-parity-foreground-20260823\tools\ux-parity-runs\20260831-160540\freex-workbook.xlsx";
        var entries = new[]
        {
            new RecentFileEntry { Path = path, LastOpened = DateTimeOffset.UtcNow }
        };

        var item = BackstageRecentFileListPlanner.Build(entries, filter: null).RecentItems.Single();

        item.Directory.Should().Be(Path.GetDirectoryName(path));
        item.DisplayDirectory.Should().Be(@"C:\…\tools\ux-parity-runs\20260831-160540");
        BackstageRecentFileListPlanner.Build(entries, "ux-parity-foreground-20260823")
            .RecentItems.Should().ContainSingle("filtering must continue to use the unabridged directory");
    }

    [Fact]
    public void Build_CompactsDeepUncDisplayDirectoryWithoutHidingServerAndShare()
    {
        const string path = @"\\fileserver\workbooks\Finance\Forecasting\Quarterly\North America\FY2026\forecast.xlsx";

        var item = BackstageRecentFileListPlanner.Build(
            [new RecentFileEntry { Path = path, LastOpened = DateTimeOffset.UtcNow }],
            filter: null).RecentItems.Single();

        item.DisplayDirectory.Should().Be(@"\\fileserver\workbooks\…\Quarterly\North America\FY2026");
    }

    [Fact]
    public void Build_LeavesShortDisplayDirectoryUnchanged()
    {
        var item = BackstageRecentFileListPlanner.Build(
            [new RecentFileEntry { Path = @"C:\Work\Budget.xlsx", LastOpened = DateTimeOffset.UtcNow }],
            filter: null).RecentItems.Single();

        item.DisplayDirectory.Should().Be(@"C:\Work");
    }

    [Fact]
    public void Build_SortsRecentAndPinnedItemsNewestFirst()
    {
        var now = DateTimeOffset.UtcNow;
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\OldRecent.xlsx", LastOpened = now.AddDays(-4), IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\NewPinned.xlsx", LastOpened = now.AddMinutes(-5), IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\NewRecent.xlsx", LastOpened = now.AddMinutes(-10), IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\OldPinned.xlsx", LastOpened = now.AddDays(-3), IsPinned = true }
        };

        var plan = BackstageRecentFileListPlanner.Build(entries, filter: null);

        plan.AllItems.Select(item => item.FileName)
            .Should()
            .Equal("NewPinned.xlsx", "NewRecent.xlsx", "OldPinned.xlsx", "OldRecent.xlsx");
        plan.RecentItems.Select(item => item.FileName).Should().Equal("NewRecent.xlsx", "OldRecent.xlsx");
        plan.PinnedItems.Select(item => item.FileName).Should().Equal("NewPinned.xlsx", "OldPinned.xlsx");
    }

    [Fact]
    public void SelectPinnedFirst_ComposesCappedLiveBackstageRows()
    {
        var now = DateTimeOffset.UtcNow;
        var plan = BackstageRecentFileListPlanner.Build(
            new[]
            {
                new RecentFileEntry { Path = @"C:\Work\Recent.xlsx", LastOpened = now },
                new RecentFileEntry { Path = @"C:\Work\OlderPinned.xlsx", LastOpened = now.AddDays(-2), IsPinned = true },
                new RecentFileEntry { Path = @"C:\Work\NewerPinned.xlsx", LastOpened = now.AddDays(-1), IsPinned = true },
            },
            filter: null);

        var rows = BackstageRecentFileListPlanner.SelectPinnedFirst(plan, maximumCount: 2);

        rows.Select(item => item.FileName).Should().Equal("NewerPinned.xlsx", "OlderPinned.xlsx");
    }

    [Fact]
    public void Build_PreservesPortableFileAccessIdentityForRendererOpenAction()
    {
        var identity = new WorkbookFileAccessIdentity(
            @"C:\Work\Budget.xlsx",
            bookmarkKind: "security-scoped",
            bookmarkPayload: "bookmark");
        var plan = BackstageRecentFileListPlanner.Build(
            [new RecentFileEntry { Path = identity.LocalPath, FileAccessIdentity = identity }],
            filter: null);

        plan.AllItems.Single().FileAccessIdentity.Should().BeSameAs(identity);
    }

    [Fact]
    public void Build_RemovesMissingUnpinnedFilesButKeepsMissingRecentFilteredOut()
    {
        // Sibling/no-regression test: an unpinned entry whose file has moved/been deleted must
        // still be excluded from every returned list -- only the pinned exemption below changes.
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\ExistingPinned.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\MissingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\ExistingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false }
        };

        var plan = BackstageRecentFileListPlanner.Build(
            entries,
            filter: null,
            pathExists: path => !path.Contains("Missing", StringComparison.OrdinalIgnoreCase));

        plan.AllItems.Select(item => item.FileName).Should().NotContain("MissingRecent.xlsx");
        plan.RecentItems.Select(item => item.FileName).Should().Equal("ExistingRecent.xlsx");
    }

    // --- R168 shared-recent-and-mru F1 (MED, shared/Free.Shared.Shell/BackstageRecentFileListPlanner.cs):
    // Build's existence filter used to discard a pinned entry whose file had moved/been deleted
    // before a RecentFileViewModel was ever created for it. Since RecentFilesStore.LimitForPersistence
    // never evicts pinned entries on its own, the dead pinned entry was retained in recent.json
    // forever while being permanently invisible on every surface (Backstage Home/Pinned in both
    // shells, the search filter, and Open-Recent) -- with no row ever rendered, there was no
    // Unpin/Remove context menu that could ever reach it again. Fixed by exempting pinned entries
    // from the existence filter, so a missing-but-pinned entry keeps surfacing (and stays
    // searchable) until the user explicitly unpins or removes it. ---

    [Fact]
    public void Build_KeepsMissingPinnedFileReachableForUnpinOrRemove()
    {
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\MissingPinned.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\ExistingPinned.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\MissingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\ExistingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false }
        };

        var plan = BackstageRecentFileListPlanner.Build(
            entries,
            filter: null,
            pathExists: path => !path.Contains("Missing", StringComparison.OrdinalIgnoreCase));

        // The missing-but-pinned entry must still produce a RecentFileViewModel -- that view model
        // is exactly what the WPF SsPinnedList / Avalonia Home-pane rows are bound to, and what
        // Pin/Unpin/Remove read their DataContext from (MainWindow.Backstage.cs, GetContextMenuViewModel).
        plan.AllItems.Select(item => item.FileName).Should().Contain("MissingPinned.xlsx");
        plan.PinnedItems.Select(item => item.FileName).Should().Contain("MissingPinned.xlsx");

        // It must also still be reachable via the search box the finding says it must survive.
        var searched = BackstageRecentFileListPlanner.Build(
            entries,
            filter: "MissingPinned",
            pathExists: path => !path.Contains("Missing", StringComparison.OrdinalIgnoreCase));
        searched.PinnedItems.Select(item => item.FileName).Should().Equal("MissingPinned.xlsx");

        // A missing entry that is NOT pinned must remain excluded -- the exemption is pin-scoped.
        plan.AllItems.Select(item => item.FileName).Should().NotContain("MissingRecent.xlsx");
        plan.RecentItems.Should().NotContain(item => item.FileName == "MissingRecent.xlsx");
    }

    [Fact]
    public void Build_AvoidsLinqPipelinesForRecentFileHotPath()
    {
        var source = File.ReadAllText(WorkspaceFileLocator.Find("shared", "Free.Shared.Shell", "BackstageRecentFileListPlanner.cs"));

        source.Should().NotContain(".Where(");
        source.Should().NotContain(".OrderByDescending(");
        source.Should().NotContain(".Select(");
        source.Should().NotContain(".ToList(");
    }

    [Fact]
    public void Build_ProvidesUiAutomationTextForRecentPinnedAndRemoveCommands()
    {
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\Budget.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\Forecast.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = true }
        };

        var plan = BackstageRecentFileListPlanner.Build(entries, filter: null);

        var recent = plan.RecentItems.Single();
        recent.OpenAutomationName.Should().Be(UiText.Format("Backstage_Recent_OpenRecentFileAutomationName", "Budget.xlsx"));
        recent.OpenAutomationHelpText.Should().Be(UiText.Format("Backstage_Recent_OpenAutomationHelpText", @"C:\Work\Budget.xlsx"));
        recent.PinAutomationName.Should().Be(UiText.Format("Backstage_Recent_PinAutomationName", "Budget.xlsx"));
        recent.PinAutomationHelpText.Should().Be(UiText.Get("Backstage_Recent_PinHelpText"));
        recent.RemoveAutomationName.Should().Be(UiText.Format("Backstage_Recent_RemoveAutomationName", "Budget.xlsx"));
        recent.RemoveAutomationHelpText.Should().Be(UiText.Get("Backstage_Recent_RemoveAutomationHelpText"));

        var pinned = plan.PinnedItems.Single();
        pinned.OpenAutomationName.Should().Be(UiText.Format("Backstage_Recent_OpenPinnedFileAutomationName", "Forecast.xlsx"));
        pinned.PinAutomationName.Should().Be(UiText.Format("Backstage_Recent_UnpinAutomationName", "Forecast.xlsx"));
        pinned.PinAutomationHelpText.Should().Be(UiText.Get("Backstage_Recent_UnpinHelpText"));
    }

    [Fact]
    public void RecentFileEntry_SerializesLastOpenedWithUtcOffset()
    {
        var entry = new RecentFileEntry
        {
            Path = @"C:\Work\Budget.xlsx",
            LastOpened = new DateTimeOffset(2026, 5, 28, 12, 34, 56, TimeSpan.Zero)
        };

        var json = JsonSerializer.Serialize(entry);

        json.Should().Contain(@"""LastOpened"":""2026-05-28T12:34:56+00:00""");
    }

    [Fact]
    public void RecentFilesStore_UsesUtcClockForPersistedTimestamps()
    {
        var source = File.ReadAllText(WorkspaceFileLocator.Find("shared", "Free.Shared.AppServices", "RecentFilesStore.cs"));

        source.Should().Contain("DateTimeOffset.UtcNow");
        source.Should().Contain("LastOpened = _clock()");
        source.Should().NotContain("LastOpened = DateTime.Now");
    }

    [Fact]
    public void RecentFilesStore_LimitForPersistence_PreservesPinnedFilesBeyondRecentLimit()
    {
        var entries = Enumerable.Range(0, RecentFilesStore.MaxRecentEntries)
            .Select(index => new RecentFileEntry
            {
                Path = $@"C:\Work\Recent{index:00}.xlsx",
                LastOpened = DateTimeOffset.UtcNow.AddMinutes(-index)
            })
            .Append(new RecentFileEntry
            {
                Path = @"C:\Work\PinnedOld.xlsx",
                LastOpened = DateTimeOffset.UtcNow.AddDays(-30),
                IsPinned = true
            })
            .Append(new RecentFileEntry
            {
                Path = @"C:\Work\DroppedOld.xlsx",
                LastOpened = DateTimeOffset.UtcNow.AddDays(-31)
            });

        var limited = RecentFilesStore.LimitForPersistence(entries);

        limited.Select(entry => entry.Path).Should().Contain(@"C:\Work\PinnedOld.xlsx");
        limited.Select(entry => entry.Path).Should().NotContain(@"C:\Work\DroppedOld.xlsx");
        limited.Count(entry => !entry.IsPinned).Should().Be(RecentFilesStore.MaxRecentEntries);
    }

    [Fact]
    public void RecentFilesStore_LimitForPersistence_PreservesEntryOrder()
    {
        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\New.xlsx" },
            new RecentFileEntry { Path = @"C:\Work\Pinned.xlsx", IsPinned = true },
            new RecentFileEntry { Path = @"C:\Work\Old.xlsx" }
        };

        var limited = RecentFilesStore.LimitForPersistence(entries, maxRecentEntries: 1);

        limited.Select(entry => entry.Path).Should().Equal(@"C:\Work\New.xlsx", @"C:\Work\Pinned.xlsx");
    }

    // --- R139 recent-files-1 (HIGH, shared/Free.Shared.Shell/BackstageRecentFileListPlanner.cs):
    // the Recent-files search box re-runs BackstageRecentFileListPlanner.Build's existence probe on
    // every keystroke. A raw File.Exists against an unreachable UNC/network recent entry blocks for
    // the SMB/TCP connect timeout (20+ seconds) on the UI thread, per character typed. Fixed by
    // routing existence checks through RecentFilePathExistenceCache, which never runs the underlying
    // probe on the calling thread. ---

    [Fact]
    public void RecentFilePathExistenceCache_Exists_NeverBlocksCallerOnSlowProbe()
    {
        using var probeStarted = new ManualResetEventSlim(false);
        using var releaseProbe = new ManualResetEventSlim(false);
        var cache = new RecentFilePathExistenceCache(probe: _ =>
        {
            probeStarted.Set();
            // Simulate an unreachable UNC path: a File.Exists probe that takes a long time to
            // resolve. If RecentFilePathExistenceCache.Exists ran this synchronously (the pre-fix
            // shape when a raw File.Exists was passed as pathExists), this call would block the
            // stopwatch below for the full wait.
            releaseProbe.Wait(TimeSpan.FromSeconds(10));
            return true;
        });

        var stopwatch = Stopwatch.StartNew();
        var result = cache.Exists(@"\\unreachable-nas\share\Budget.xlsx");
        stopwatch.Stop();

        result.Should().BeTrue("an unresolved path must be optimistically treated as existing, never hidden just because it hasn't been checked yet");
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2), "Exists must return immediately instead of blocking on the underlying filesystem probe");

        probeStarted.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue("the probe should still run, just off the calling thread");
        releaseProbe.Set();
    }

    [Fact]
    public void RecentFilePathExistenceCache_Exists_CachesResolvedResultAndProbesEachPathOnlyOnce()
    {
        var probeCallCounts = new ConcurrentDictionary<string, int>();
        var probeCompleted = new ManualResetEventSlim(false);
        var cache = new RecentFilePathExistenceCache(
            probe: path =>
            {
                probeCallCounts.AddOrUpdate(path, 1, (_, count) => count + 1);
                return path != @"C:\Work\Missing.xlsx";
            },
            onProbed: _ => probeCompleted.Set());

        // First call: optimistic default before the background probe resolves.
        cache.Exists(@"C:\Work\Missing.xlsx").Should().BeTrue();

        probeCompleted.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue("the background probe should complete quickly for a fast in-test probe");

        // Simulate repeated keystrokes re-checking the same path: none of these should re-invoke
        // the underlying probe, and all should now report the real (missing) result.
        for (var i = 0; i < 5; i++)
            cache.Exists(@"C:\Work\Missing.xlsx").Should().BeFalse();

        probeCallCounts[@"C:\Work\Missing.xlsx"].Should().Be(1, "the filesystem probe must run at most once per path, not once per keystroke");
    }

    [Fact]
    public void RecentFilePathExistenceCache_UsedAsPathExists_StillFiltersMissingFilesOnceResolved()
    {
        // Sibling/neighbour test: proves the cache-backed pathExists delegate still produces
        // correct BackstageRecentFileListPlanner filtering once probes resolve — the fix for
        // recent-files-1 must not silently make every entry "exist forever".
        var probeCompleted = new CountdownEvent(2);
        var cache = new RecentFilePathExistenceCache(
            probe: path => !path.Contains("Missing", StringComparison.OrdinalIgnoreCase),
            onProbed: _ => probeCompleted.Signal());

        var entries = new[]
        {
            new RecentFileEntry { Path = @"C:\Work\ExistingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false },
            new RecentFileEntry { Path = @"C:\Work\MissingRecent.xlsx", LastOpened = DateTimeOffset.UtcNow, IsPinned = false }
        };

        // Prime the cache (first pass uses the optimistic default and kicks off both probes).
        BackstageRecentFileListPlanner.Build(entries, filter: null, cache.Exists);
        probeCompleted.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

        var plan = BackstageRecentFileListPlanner.Build(entries, filter: null, cache.Exists);

        plan.AllItems.Select(item => item.FileName).Should().Equal("ExistingRecent.xlsx");
    }

    [Fact]
    public void MainWindow_Backstage_RoutesRecentFileExistenceThroughNonBlockingCache()
    {
        var source = File.ReadAllText(WorkspaceFileLocator.Find(
            "src", "FreeX.App.Host", "MainWindow.Backstage.cs"));
        var method = SourceMethodExtractor.ExtractMethodSource(
            source,
            "private void UpdateSsRecentList(string filter = \"\")");

        method.Should().NotContain(
            "System.IO.File.Exists);",
            "UpdateSsRecentList re-runs on every Recent-files search-box keystroke; passing a raw " +
            "File.Exists as BackstageRecentFileListPlanner.Build's pathExists delegate there blocks " +
            "the UI thread for the SMB/TCP timeout on an unreachable UNC/network recent entry, once " +
            "per character typed");
        method.Should().Contain(
            "_recentFilePathExistenceCache.Exists);",
            "existence checks must be passed to Build via the non-blocking cache instead");
    }

    // --- Round 152 shared-recent-files F2 (MED, shared/Free.Shared.Shell/RecentFilePathExistenceCache.cs):
    // the cache's backing dictionaries were constructed with a hardcoded StringComparer.OrdinalIgnoreCase
    // instead of PlatformPathIdentityComparer.Current (the identity semantics RecentFilesStore itself
    // uses), so the cache's notion of "same path" silently diverged from the store's. On Windows this is
    // observable because PlatformPathIdentityComparer.Windows also normalizes '/' vs '\' before comparing,
    // while a raw StringComparer.OrdinalIgnoreCase does not: two path strings that RecentFilesStore (and
    // every other PlatformPathIdentityComparer.Current consumer in this codebase) treats as the SAME file
    // were probed and cached as two independent entries. On a case-sensitive filesystem (Linux/macOS) the
    // same mismatch runs the other way: two genuinely distinct case-differing recent files collide onto
    // one cache slot. Fixed by using PlatformPathIdentityComparer.Current for both dictionaries. ---

    [Fact]
    public void RecentFilePathExistenceCache_Exists_UsesPlatformPathIdentityComparer_NotHardcodedOrdinalIgnoreCase()
    {
        var probeCallCounts = new ConcurrentDictionary<string, int>();
        var probeCompleted = new ManualResetEventSlim(false);
        var cache = new RecentFilePathExistenceCache(
            probe: path =>
            {
                probeCallCounts.AddOrUpdate(path, 1, (_, count) => count + 1);
                return true;
            },
            onProbed: _ => probeCompleted.Set());

        // Same underlying file, expressed with a forward slash instead of a backslash.
        // PlatformPathIdentityComparer.Windows normalizes '/' to '\' before comparing (see
        // PlatformPathIdentityComparer.cs), matching how RecentFilesStore treats these paths as
        // identical. A raw StringComparer.OrdinalIgnoreCase (the pre-fix shape) does no such
        // normalization, so it would see two distinct dictionary keys here.
        const string backslashPath = @"C:\Work\Report.xlsx";
        const string forwardSlashPath = "C:/Work/Report.xlsx";

        cache.Exists(backslashPath).Should().BeTrue("optimistic default before the probe resolves");
        probeCompleted.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue("the background probe should complete quickly for a fast in-test probe");

        // Re-probing the same file via its slash-normalized spelling must hit the already-resolved
        // cache entry, not kick off (or optimistically default for) a second, independent probe.
        cache.Exists(forwardSlashPath).Should().BeTrue();

        // A second, independent probe (the pre-fix, buggy shape) would be kicked off via Task.Run
        // and would not necessarily have recorded itself in probeCallCounts yet at this exact point.
        // Give it a bounded window to happen and register itself before asserting, so this test
        // can't pass merely by racing an in-flight background task that hasn't run yet.
        SpinWait.SpinUntil(() => probeCallCounts.Values.Sum() >= 2, TimeSpan.FromMilliseconds(500));

        probeCallCounts.Keys.Should().ContainSingle(
            "the cache must recognize both spellings as the same path identity RecentFilesStore uses, " +
            "so the underlying probe runs exactly once for what is really one file");
    }

    [Fact]
    public void RecentFilePathExistenceCache_Exists_StillTracksGenuinelyDistinctPathsIndependently()
    {
        // Sibling/no-regression test: the comparer fix must not over-correct into treating every path
        // as the same identity. Two different files in different folders must still be probed and
        // resolved independently, keeping their own (possibly different) existence results.
        var probeCompleted = new CountdownEvent(2);
        var cache = new RecentFilePathExistenceCache(
            probe: path => !path.Contains("Missing", StringComparison.OrdinalIgnoreCase),
            onProbed: _ => probeCompleted.Signal());

        const string existingPath = @"C:\Work\ExistingRecent.xlsx";
        const string missingPath = @"C:\Other\MissingRecent.xlsx";

        cache.Exists(existingPath);
        cache.Exists(missingPath);
        probeCompleted.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

        cache.Exists(existingPath).Should().BeTrue("this path's own probe result must not be shadowed by an unrelated path's result");
        cache.Exists(missingPath).Should().BeFalse("this path's own probe result must not be shadowed by an unrelated path's result");
    }

    // --- R139 recent-files-2 (MED, src/FreeX.App.Avalonia/MainWindow.LiveBackstage.cs): the
    // Avalonia in-app Home pane's Recent list never filtered out moved/deleted files at all,
    // unlike WPF's backstage and this app's own native Open-Recent menu. Fixed by passing the
    // (non-blocking, cached) existence probe into BackstageRecentFileListPlanner.Build. ---

    [Fact]
    public void AvaloniaLiveBackstage_HomePane_FiltersRecentFilesByExistenceLikeWpfAndNativeMenu()
    {
        var source = File.ReadAllText(WorkspaceFileLocator.Find(
            "src", "FreeX.App.Avalonia", "MainWindow.LiveBackstage.cs"));
        var method = SourceMethodExtractor.ExtractMethodSource(
            source,
            "private Control BuildLiveBackstageHomePane()");

        method.Should().Contain("CreateRecentFileAvailabilityProbe(recentEntries)",
            "Home must retain bookmark-unknown entries while filtering ordinary missing paths");
        SourceMethodExtractor.ExtractMethodSource(source, "private Control BuildLiveBackstageOpenPane()")
            .Should().Contain("CreateRecentFileAvailabilityProbe(recentEntries)");

        var windowSource = File.ReadAllText(WorkspaceFileLocator.Find(
            "src", "FreeX.App.Avalonia", "MainWindow.cs"));
        SourceMethodExtractor.ExtractMethodSource(windowSource, "private NativeMenu CreateNativeOpenRecentMenu(bool isIdle)")
            .Should().Contain("CreateRecentFileAvailabilityProbe(recentEntries)");
        var probe = SourceMethodExtractor.ExtractMethodSource(windowSource,
            "private Func<string, bool> CreateRecentFileAvailabilityProbe(IEnumerable<RecentFileEntry> entries)");
        probe.Should().Contain("entry.FileAccessIdentity?.HasBookmark == true")
            .And.Contain("bookmarkedPaths.Contains(")
            .And.Contain("_recentFilePathExistenceCache.Exists(path)",
                "path-only checks must retain the non-blocking cache instead of raw filesystem I/O")
            .And.NotContain("File.Exists(");
    }

    [Fact]
    public void RecentFilesStore_AddOrUpdate_DoesNotEvictPinnedEntriesWhenTrimming()
    {
        using var temp = new TestTemporaryDirectory();
        var storePath = Path.Combine(temp.Path, "recent.json");
        var timestamp = new DateTimeOffset(2026, 6, 8, 12, 0, 0, TimeSpan.Zero);
        var store = new RecentFilesStore(storePath, () => timestamp);
        var pinnedPath = @"C:\Work\Recent00.xlsx";

        for (var i = 0; i < RecentFilesStore.MaxRecentEntries; i++)
        {
            timestamp = timestamp.AddMinutes(1);
            store.AddOrUpdate($@"C:\Work\Recent{i:00}.xlsx");
        }

        store.Pin(pinnedPath);

        for (var i = RecentFilesStore.MaxRecentEntries; i < RecentFilesStore.MaxRecentEntries + 6; i++)
        {
            timestamp = timestamp.AddMinutes(1);
            store.AddOrUpdate($@"C:\Work\Recent{i:00}.xlsx");
        }

        store.Entries.Count(entry => !entry.IsPinned).Should().Be(RecentFilesStore.MaxRecentEntries);
        store.Entries.Should().Contain(entry => entry.Path == pinnedPath && entry.IsPinned);
        store.Entries.Should().NotContain(entry => entry.Path == @"C:\Work\Recent01.xlsx");

        var reloaded = RecentFilesStore.Load(storePath);
        reloaded.Entries.Should().Contain(entry => entry.Path == pinnedPath && entry.IsPinned);
    }

    [Fact]
    public void RecentFilesStore_Load_TrimsOverflowWithoutDroppingPinnedEntries()
    {
        using var temp = new TestTemporaryDirectory();
        var storePath = Path.Combine(temp.Path, "recent.json");
        var entries = new List<RecentFileEntry>();
        var timestamp = new DateTimeOffset(2026, 6, 8, 12, 0, 0, TimeSpan.Zero);
        var pinnedPath = @"C:\Work\Pinned.xlsx";
        entries.Add(new RecentFileEntry { Path = pinnedPath, LastOpened = timestamp, IsPinned = true });
        for (var i = 0; i < RecentFilesStore.MaxRecentEntries + 5; i++)
        {
            entries.Add(new RecentFileEntry
            {
                Path = $@"C:\Work\Recent{i:00}.xlsx",
                LastOpened = timestamp.AddMinutes(i + 1),
                IsPinned = false
            });
        }

        File.WriteAllText(storePath, JsonSerializer.Serialize(entries));

        var store = RecentFilesStore.Load(storePath);

        store.Entries.Count(entry => !entry.IsPinned).Should().Be(RecentFilesStore.MaxRecentEntries);
        store.Entries.Should().Contain(entry => entry.Path == pinnedPath && entry.IsPinned);
        store.Entries.Should().NotContain(entry => entry.Path == @"C:\Work\Recent25.xlsx");
    }
}
