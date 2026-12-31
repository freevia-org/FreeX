using System.Reflection;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Free.Shared.Shell.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentFileDropTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Duplicate_drop_activates_existing_document_without_replacing_dirty_receiver(bool sameWindow)
    {
        using var temp = new TestTemporaryDirectory("FreeW.DropDuplicate-");
        var path = Path.Combine(temp.Path, "opened.docx");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Original"));
        DocxWriter.Write(document, path);
        IStorageFile FileItem()
        {
            var item = DispatchProxy.Create<IStorageFile, NativeFileActivationTests.TestStorageFile>();
            ((NativeFileActivationTests.TestStorageFile)(object)item).FilePath = path;
            return item;
        }
        var original = FileItem();
        var duplicate = FileItem();
        var ran = await HeadlessUiThread.RunAsync(async () =>
        {
            var store = ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json"));
            MainWindow NewWindow() => new([], new FreeWOptions(), store,
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            var owner = NewWindow();
            var receiver = sameWindow ? owner : NewWindow();
            owner.Show();
            if (!sameWindow) receiver.Show();
            try
            {
                Assert.True(await owner.OpenNativeFileAsync(original));
                receiver.Editor.InsertText("Draft ");
                Assert.True(receiver.SharedWindowIsDirty);
                var previousPath = receiver.SharedWindowPath;
                var previousText = receiver.Editor.Document.Blocks.OfType<Paragraph>().First().PlainText;
                Assert.True(await receiver.OpenDroppedNativeFilesAsync([duplicate], [receiver, owner]));
                Assert.Equal(previousPath, receiver.SharedWindowPath);
                Assert.True(receiver.SharedWindowIsDirty);
                Assert.Equal(previousText, receiver.Editor.Document.Blocks.OfType<Paragraph>().First().PlainText);
                Assert.Equal(1, ((NativeFileActivationTests.TestStorageFile)(object)duplicate).DisposeCount);
                Assert.Equal(0, ((NativeFileActivationTests.TestStorageFile)(object)original).DisposeCount);
            }
            finally
            {
                foreach (var window in sameWindow ? new[] { owner } : new[] { receiver, owner })
                {
                    var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    window.Closed += (_, _) => closed.TrySetResult();
                    window.Close();
                    await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
            Assert.Equal(1, ((NativeFileActivationTests.TestStorageFile)(object)original).DisposeCount);
            Assert.Equal(1, ((NativeFileActivationTests.TestStorageFile)(object)duplicate).DisposeCount);
        });
        Assert.True(ran);
    }

    [Fact]
    public void Selects_first_existing_supported_local_path()
    {
        var existing = typeof(DocumentFileDropTests).Assembly.Location;
        var other = typeof(MainWindow).Assembly.Location;
        var selected = MainWindow.SelectDroppedDocumentPath(
            [null, "", existing + ".missing", other, existing],
            path => path == existing);
        Assert.Equal(existing, selected);
    }

    [Fact]
    public void Rejects_nonlocal_missing_and_unsupported_paths()
    {
        var existing = typeof(DocumentFileDropTests).Assembly.Location;
        Assert.Null(MainWindow.SelectDroppedDocumentPath(
            [null, "https://example.test/document.docx", existing + ".missing", existing],
            _ => false));
    }
    [Fact]
    public async Task Native_drop_retains_selected_file_access_until_window_closes()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NativeDrop-");
        var path = Path.Combine(temp.Path, "dropped.docx");
        var unsupportedPath = Path.Combine(temp.Path, "unsupported.invalidformat");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Dropped from Finder"));
        DocxWriter.Write(document, path);
        File.WriteAllText(unsupportedPath, "unsupported");
        var unsupported = DispatchProxy.Create<IStorageFile, NativeFileActivationTests.TestStorageFile>();
        var supported = DispatchProxy.Create<IStorageFile, NativeFileActivationTests.TestStorageFile>();
        var unsupportedAccess = (NativeFileActivationTests.TestStorageFile)(object)unsupported;
        var supportedAccess = (NativeFileActivationTests.TestStorageFile)(object)supported;
        unsupportedAccess.FilePath = unsupportedPath;
        supportedAccess.FilePath = path;

        var ran = await HeadlessUiThread.RunAsync(async () =>
        {
            var window = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                suppressStartupRecoveryOffer: true);
            window.Show();
            try
            {
                Assert.True(await window.OpenDroppedNativeFilesAsync([unsupported, supported]));
                Assert.True(unsupportedAccess.Disposed);
                Assert.False(supportedAccess.Disposed);
                Assert.Contains(window.BodyEditorForNotesTest.Document.Blocks.OfType<Paragraph>(),
                    paragraph => paragraph.PlainText == "Dropped from Finder");
            }
            finally
            {
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            Assert.True(supportedAccess.Disposed);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Native_drop_without_a_supported_file_releases_items()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NativeDropInvalid-");
        var item = DispatchProxy.Create<IStorageFile, NativeFileActivationTests.TestStorageFile>();
        var access = (NativeFileActivationTests.TestStorageFile)(object)item;
        access.FilePath = Path.Combine(temp.Path, "missing.docx");
        var ran = await HeadlessUiThread.RunAsync(async () =>
        {
            var window = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                suppressStartupRecoveryOffer: true);
            Assert.False(await window.OpenDroppedNativeFilesAsync([item]));
            Assert.True(access.Disposed);
        });
        Assert.True(ran);
    }
}
