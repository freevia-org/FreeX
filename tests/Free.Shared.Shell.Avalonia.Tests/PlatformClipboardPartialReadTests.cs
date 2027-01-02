using System.Reflection;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;

namespace Free.Shared.Shell.Avalonia.Tests;

public sealed class PlatformClipboardPartialReadTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellHeadlessApp).Assembly);

    [Fact]
    public async Task NativePngMimeFlavor_PreservesEncodedImageWithoutBitmap()
    {
        await Session.Dispatch(async () =>
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            using var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(AvaloniaPlatformClipboard.PngMimeFormat, png));
            var result = await AvaloniaPlatformClipboard.ReadDataTransferAsync(
                transfer, new PlatformClipboardReadRequest(IncludeImage: true));
            result.Status.Should().Be(PlatformClipboardReadStatus.Success);
            result.Value!.Image!.PngBytes.Should().Equal(png);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BitmapFailure_PreservesEncodedImage()
    {
        await Session.Dispatch(async () =>
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            using var source = AvaloniaPlatformClipboard.BuildDataTransfer(
                new PlatformClipboardContent(Image: new PlatformClipboardImage(png)), out var bitmap);
            using (bitmap)
            {
                var sourceItem = ((IAsyncDataTransfer)source).Items.Single();
                var item = DispatchProxy.Create<IAsyncDataTransferItem, TransferItemProxy>();
                ((TransferItemProxy)(object)item).Source = sourceItem;
                var transfer = DispatchProxy.Create<IAsyncDataTransfer, TransferProxy>();
                ((TransferProxy)(object)transfer).Source = (IAsyncDataTransfer)source;
                ((TransferProxy)(object)transfer).Item = item;
                var result = await AvaloniaPlatformClipboard.ReadDataTransferAsync(
                    transfer, new PlatformClipboardReadRequest(IncludeImage: true));
                result.Status.Should().Be(PlatformClipboardReadStatus.Success);
                result.Value!.Image!.PngBytes.Should().Equal(png);
            }
            return true;
        }, CancellationToken.None);
    }

    public class TransferItemProxy : DispatchProxy
    {
        public IAsyncDataTransferItem Source { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "TryGetRawAsync" && Equals(args![0], DataFormat.Bitmap))
                throw new InvalidOperationException("Native bitmap unavailable");
            return method.Invoke(Source, args);
        }
    }

    public class TransferProxy : DispatchProxy
    {
        public IAsyncDataTransfer Source { get; set; } = null!;
        public IAsyncDataTransferItem Item { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == "get_Items" ? new[] { Item } : method.Invoke(Source, args);
    }

    [Fact]
    public async Task FilePathFailure_DoesNotDiscardText()
    {
        await Session.Dispatch(async () =>
        {
            var file = DispatchProxy.Create<IStorageItem, CallbackProxy>();
            ((CallbackProxy)(object)file).Handler = _ => throw new NotSupportedException("File path unavailable");
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(file));
            transfer.Add(DataTransferItem.CreateText("usable text"));
            var reads = 0;
            var clipboard = CreateClipboard(method =>
            {
                method.Name.Should().Be("TryGetDataAsync");
                reads++;
                return Completed(method, transfer);
            });
            var result = await new AvaloniaPlatformClipboard(() => clipboard).ReadAsync(
                new PlatformClipboardReadRequest(IncludeText: true, IncludeFiles: true));
            result.Status.Should().Be(PlatformClipboardReadStatus.Success);
            result.Value!.Text.Should().Be("usable text");
            reads.Should().Be(1);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MissingText_DoesNotDiscardFiles()
    {
        await Session.Dispatch(async () =>
        {
            var file = DispatchProxy.Create<IStorageItem, CallbackProxy>();
            ((CallbackProxy)(object)file).Handler = method => method.Name == "get_Path"
                ? new Uri("file:///example.xlsx") : throw new InvalidOperationException(method.Name);
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(file));
            // A transfer without a text flavor still returns its files.
            var clipboard = CreateClipboard(method => Completed(method, transfer));
            var result = await new AvaloniaPlatformClipboard(() => clipboard).ReadAsync(
                new PlatformClipboardReadRequest(IncludeText: true, IncludeFiles: true));
            result.Status.Should().Be(PlatformClipboardReadStatus.Success);
            result.Value!.FilePaths.Should().Equal("/example.xlsx");
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NoUsableFormats_ReportsFailureAndPropagatesCancellation()
    {
        await Session.Dispatch(async () =>
        {
            var unavailable = CreateClipboard(_ => throw new NotSupportedException("Unavailable"));
            var result = await new AvaloniaPlatformClipboard(() => unavailable).ReadAsync(
                new PlatformClipboardReadRequest(IncludeText: true, IncludeFiles: true));
            result.Status.Should().Be(PlatformClipboardReadStatus.Unsupported);
            var canceled = CreateClipboard(_ => throw new OperationCanceledException());
            var read = async () => await new AvaloniaPlatformClipboard(() => canceled).ReadAsync(
                new PlatformClipboardReadRequest(IncludeText: true, IncludeFiles: true));
            await read.Should().ThrowAsync<OperationCanceledException>();
            return true;
        }, CancellationToken.None);
    }

    private static IClipboard CreateClipboard(Func<MethodInfo, object?> handler)
    {
        var clipboard = DispatchProxy.Create<IClipboard, CallbackProxy>();
        ((CallbackProxy)(object)clipboard).Handler = handler;
        return clipboard;
    }

    private static object Completed(MethodInfo method, object value)
    {
        var type = method.ReturnType;
        var resultType = type.GenericTypeArguments.Single();
        if (type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            return Activator.CreateInstance(type, value)!;
        return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType)
            .Invoke(null, [value])!;
    }

    // DispatchProxy generates a derived type.
    public class CallbackProxy : DispatchProxy
    {
        public Func<MethodInfo, object?> Handler { get; set; } = _ => null;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!);
    }
}
