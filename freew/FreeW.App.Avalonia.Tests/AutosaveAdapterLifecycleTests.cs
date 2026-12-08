using Avalonia.Headless;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class AutosaveAdapterLifecycleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Dispose_RemovesTheAdapterFromEmergencyFanOut()
    {
        AutosaveAdapter? adapter = null;
        var before = AutosaveAdapter.ActiveAdapterCountForTests;

        try
        {
            await Session.Dispatch(() =>
            {
                var editor = new DocumentView();
                editor.LoadDocument(TextDocument.CreateEmpty());
                var workflow = new FileCommandWorkflow(
                    maxRecentEntries: () => 10,
                    onChanged: () => { },
                    promptSaveChanges: _ => SaveChangesPrompt.DontSave,
                    save: () => true,
                    loadRecentFilesStore: () => RecentFilesStore.Load(
                        Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json")));
                adapter = new AutosaveAdapter(
                    editor,
                    workflow,
                    ports => new FreeWAutosaveSession(ports));
            }, CancellationToken.None);

            AutosaveAdapter.ActiveAdapterCountForTests.Should().Be(before + 1);
            adapter!.Dispose();
            adapter = null;

            AutosaveAdapter.ActiveAdapterCountForTests.Should().Be(before);
        }
        finally
        {
            adapter?.Dispose();
        }
    }

    [Fact]
    public void MainWindow_DisposesItsAdapterWhileTheCanonicalSessionOwnsLastWindowCleanExit()
    {
        var window = TestWorkspaceFileLocator.ReadAllText(
            "freew", "FreeW.App.Avalonia", "MainWindow.cs").ReplaceLineEndings("\n");
        var binding = TestWorkspaceFileLocator.ReadAllText(
            "freew", "FreeW.App.Avalonia", "MainWindow.DocumentSession.cs").ReplaceLineEndings("\n");
        var owner = TestWorkspaceFileLocator.ReadAllText(
            "freew", "FreeW.App.Presentation", "Shell", "OpenDocumentFileSession.cs").ReplaceLineEndings("\n");

        // Closing one peer must not stop/delete the shared document's autosave. The window
        // disposes its chooser/adapter on Closed; the guarded last-window close owns clean exit.
        window.Should().Contain("Closing += OnWindowClosing;")
            .And.Contain("Closed += (_, _) => ReleaseNativeDocumentHost();")
            .And.Contain("_closeCoordinator = new SisterAvaloniaAsyncWindowCloseCoordinator(\n"
                + "            confirmCloseAllowedAsync: ConfirmCloseAllowedAndStopAutosaveAsync,")
            .And.Contain("private Task<bool> ConfirmCloseAllowedAndStopAutosaveAsync() =>\n"
                + "        ConfirmCloseAllowedAndStopAutosaveCoreAsync();");
        MethodBody(window, "private void OnWindowClosing(")
            .Should().Contain("e.Cancel = _closeCoordinator.ShouldCancelClosing();");
        MethodBody(window, "private Task<bool> ConfirmCloseAllowedAndStopAutosaveCoreAsync()")
            .Should().Contain("var invocation = CaptureFileInvocation();")
            .And.Contain("!IsFileInvocationCurrent(invocation)")
            .And.Contain("invocation.Owner.CloseAsync(CreateDocumentOperationHost(invocation))")
            .And.NotContain("_autosave.StopAsync()")
            .And.NotContain("_autosave.Dispose()");

        MethodBody(binding, "private void ReleaseNativeDocumentHost()")
            .Should().Contain("if (_documentHostClosed) return; _documentHostClosed = true;")
            .And.Contain("_documentObservation?.Dispose();")
            .And.Contain("_documentSession?.AbandonRetiredWindow(membership)")
            .And.Contain("_editor.Dispose(); _autosave.Dispose();")
            .And.NotContain("_documentSession?.Dispose()");
        MethodBody(owner, "public async Task<bool> CloseAsync(")
            .Should().Contain("if (!Current(host)) return false;")
            .And.Contain("if (!await ConfirmDepartureCoreAsync(host, cancellationToken)) return false;")
            .And.Contain("Release(host.Window);")
            .And.Contain("if (_windows.Count == 0) DisposeCore(cleanExit: true);");
        MethodBody(owner, "public void AbandonRetiredWindow(")
            .Should().Contain("if (_windows.Count == 1) TryEmergencySnapshot();")
            .And.Contain("Release(window);")
            .And.Contain("if (_windows.Count == 0) DisposeCore(cleanExit: false);");
        MethodBody(owner, "private void DisposeCore(bool cleanExit)")
            .Should().Contain("_autosaveRegistration?.Dispose();")
            .And.Contain("if (cleanExit) _autosave.CompleteCleanExit();");
    }

    private static string MethodBody(string source, string declaration)
    {
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the lifecycle route must remain declared");
        var opening = source.IndexOf('{', start);
        opening.Should().BeGreaterThan(start);
        var depth = 0;
        for (var index = opening; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            if (source[index] == '}' && --depth == 0) return source[opening..(index + 1)];
        }
        throw new InvalidOperationException("The lifecycle method body is incomplete: " + declaration);
    }
}
