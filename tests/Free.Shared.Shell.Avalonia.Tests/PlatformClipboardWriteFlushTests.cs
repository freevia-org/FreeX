using System.Reflection;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;

namespace Free.Shared.Shell.Avalonia.Tests;

public sealed class PlatformClipboardWriteFlushTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FileAndFallbackWrites_RespectFlushOption(bool files, bool flush)
    {
        await Session.Dispatch(async () =>
        {
            var clipboard = DispatchProxy.Create<IClipboard, WriteProxy>();
            var proxy = (WriteProxy)(object)clipboard;
            proxy.FailFirstWrite = !files;
            var file = DispatchProxy.Create<IStorageItem, WriteProxy>();
            var adapter = new AvaloniaPlatformClipboard(
                () => clipboard,
                new AvaloniaPlatformClipboardOptions(FlushAfterWrite: flush, FallBackToText: true),
                (_, _) => ValueTask.FromResult<IStorageItem?>(file));

            var result = await adapter.WriteAsync(files
                ? new PlatformClipboardContent(FilePaths: ["example.xlsx"])
                : new PlatformClipboardContent(Text: "example"));

            result.Status.Should().Be(PlatformClipboardWriteStatus.Success);
            proxy.FlushCalls.Should().Be(flush ? 1 : 0);
            return true;
        }, CancellationToken.None);
    }

    public class WriteProxy : DispatchProxy
    {
        public bool FailFirstWrite { get; set; }
        public int FlushCalls { get; private set; }
        private int _writes;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "FlushAsync")
                FlushCalls++;
            else if (method.Name == "SetDataAsync" && ++_writes == 1 && FailFirstWrite)
                throw new NotSupportedException("Rich clipboard unavailable.");

            return method.ReturnType == typeof(ValueTask) ? ValueTask.CompletedTask : Task.CompletedTask;
        }
    }
}
