using System.Reflection;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NativeFileActivationTests
{
    [Fact]
    public async Task Opens_file_through_document_workflow_and_keeps_access_until_close()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NativeActivation-");
        var path = Path.Combine(temp.Path, "opened.docx");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Opened from Finder"));
        DocxWriter.Write(document, path);
        var item = DispatchProxy.Create<IStorageFile, TestStorageFile>();
        var access = (TestStorageFile)(object)item;
        access.FilePath = path;

        var ran = await HeadlessUiThread.RunAsync(async () =>
        {
            var window = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                suppressStartupRecoveryOffer: true);
            window.Show();
            try
            {
                await window.OpenNativeFileAsync(item);
                Assert.Contains(window.BodyEditorForNotesTest.Document.Blocks.OfType<Paragraph>(),
                    paragraph => paragraph.PlainText == "Opened from Finder");
                Assert.False(access.Disposed);
            }
            finally
            {
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            Assert.True(access.Disposed);
        });
        Assert.True(ran);
    }

    public class TestStorageFile : DispatchProxy
    {
        public string FilePath { get; set; } = "";
        public bool Disposed { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "get_Path" => new Uri(FilePath),
            "get_Name" => Path.GetFileName(FilePath),
            "Dispose" => DisposeAccess(),
            _ => throw new NotSupportedException(method?.Name)
        };

        private object? DisposeAccess()
        {
            Disposed = true;
            return null;
        }
    }
}
