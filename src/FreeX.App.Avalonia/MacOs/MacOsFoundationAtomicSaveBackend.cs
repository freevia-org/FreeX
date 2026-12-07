using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Free.Shared.AppServices;

namespace FreeX.App.Avalonia;

/// <summary>Foundation's item replacement API, used while the document's item scope is held.</summary>
[SupportedOSPlatform("macos")]
internal sealed partial class MacOsFoundationAtomicSaveBackend : IMacOsAtomicSaveBackend
{
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
    private const nuint ItemReplacementDirectory = 99;
    private const nuint UserDomain = 1;
    private const nuint WritingForReplacing = 8;
    private static readonly AccessorCallback Accessor = InvokeAccessor;
    private static readonly nint StackBlockClass = NativeLibrary.GetExport(
        NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteStackBlock");

    static MacOsFoundationAtomicSaveBackend() =>
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");

    public IMacOsReplacementDirectory CreateReplacementDirectory(string destinationPath)
    {
        using var pool = new AutoreleasePool();
        var target = FileUrl(destinationPath);
        var url = ReplacementDirectory(
            Send(GetClass("NSFileManager"), Selector("defaultManager")),
            Selector("URLForDirectory:inDomain:appropriateForURL:create:error:"),
            ItemReplacementDirectory, UserDomain, target, 1, out var error);
        if (url == 0)
            throw NativeError(error, "Could not obtain a safe replacement directory for the selected document.");

        var path = UrlPath(url);
        // Never allow cleanup of the destination itself or one of its ancestor directories.
        var relative = Path.GetRelativePath(path, destinationPath);
        if (!Path.IsPathFullyQualified(path) || relative == "." ||
            (!Path.IsPathRooted(relative) && relative != ".." &&
             !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new IOException("Foundation returned an invalid item replacement directory.");

        return new ReplacementDirectoryLease(Send(url, Selector("retain")), path);
    }

    public void CoordinateReplacement(string destinationPath, Action publish)
    {
        ArgumentNullException.ThrowIfNull(publish);
        using var pool = new AutoreleasePool();
        var state = new AccessorState(destinationPath, publish);
        GCHandle handle = default;
        nint signature = 0;
        nint descriptor = 0;
        nint block = 0;
        nint coordinator = 0;
        try
        {
            handle = GCHandle.Alloc(state);
            signature = Marshal.StringToHGlobalAnsi("v16@?0@8");
            descriptor = Marshal.AllocHGlobal(Marshal.SizeOf<BlockDescriptor>());
            block = Marshal.AllocHGlobal(Marshal.SizeOf<AccessorBlock>());
            coordinator = SendObject(Send(GetClass("NSFileCoordinator"), Selector("alloc")),
                Selector("initWithFilePresenter:"), 0);
            if (coordinator == 0)
                throw new IOException("Could not coordinate a safe save of the selected document.");
            Marshal.StructureToPtr(new BlockDescriptor
            {
                Size = (nuint)Marshal.SizeOf<AccessorBlock>(),
                Signature = signature
            }, descriptor, false);
            Marshal.StructureToPtr(new AccessorBlock
            {
                Isa = StackBlockClass,
                Flags = 1 << 30, // BLOCK_HAS_SIGNATURE; no owned native objects in the block capture.
                Invoke = Marshal.GetFunctionPointerForDelegate(Accessor),
                Descriptor = descriptor,
                Context = GCHandle.ToIntPtr(handle)
            }, block, false);

            // This public API executes the accessor synchronously before returning. Its block
            // capture and descriptor remain alive until the coordinator has released its work.
            Coordinate(coordinator, Selector("coordinateWritingItemAtURL:options:error:byAccessor:"),
                FileUrl(destinationPath), WritingForReplacing, out var error, block);
            state.Error?.Throw();
            if (error != 0)
                throw NativeError(error, "Could not coordinate a safe save of the selected document.");
            if (!state.Invoked)
                throw new IOException("File coordination did not grant access to the selected document.");
        }
        finally
        {
            if (coordinator != 0)
                SendVoid(coordinator, Selector("release"));
            Marshal.FreeHGlobal(block);
            Marshal.FreeHGlobal(descriptor);
            Marshal.FreeHGlobal(signature);
            if (handle.IsAllocated)
                handle.Free();
            GC.KeepAlive(Accessor);
        }
    }

    public void Publish(string stagedPath, string destinationPath, bool replaceExisting)
    {
        using var pool = new AutoreleasePool();
        var manager = Send(GetClass("NSFileManager"), Selector("defaultManager"));
        var staged = FileUrl(stagedPath);
        var destination = FileUrl(destinationPath);
        nint error;
        if (replaceExisting)
        {
            // options=0 preserves the original permissions and other supported metadata.
            // No backup sibling, delete-then-move, truncation or unsupported-replace fallback.
            if (Replace(manager,
                    Selector("replaceItemAtURL:withItemAtURL:backupItemName:options:resultingItemURL:error:"),
                    destination, staged, 0, 0, out _, out error) == 0)
                throw NativeError(error, "Could not safely replace the selected document.");
        }
        else if (Move(manager, Selector("moveItemAtURL:toURL:error:"), staged, destination, out error) == 0)
        {
            throw NativeError(error, "Could not publish the new document.");
        }
    }

    private static void InvokeAccessor(nint block, nint coordinatedUrl)
    {
        var capture = Marshal.PtrToStructure<AccessorBlock>(block);
        var state = (AccessorState)GCHandle.FromIntPtr(capture.Context).Target!;
        try
        {
            if (state.Invoked)
                throw new IOException("File coordination invoked the save operation more than once.");
            state.Invoked = true;
            if (coordinatedUrl == 0 || !PlatformPathIdentityComparer.Current.Equals(
                    Path.GetFullPath(UrlPath(coordinatedUrl)), state.Destination))
                throw new IOException("The selected document moved before its save could be coordinated.");
            state.Publish();
        }
        catch (Exception exception)
        {
            // A managed exception must never cross an Objective-C block invocation.
            state.Error = ExceptionDispatchInfo.Capture(exception);
        }
    }

    private sealed class AccessorState(string destination, Action publish)
    {
        public string Destination { get; } = destination;
        public Action Publish { get; } = publish;
        public bool Invoked { get; set; }
        public ExceptionDispatchInfo? Error { get; set; }
    }

    private sealed class ReplacementDirectoryLease(nint url, string path) : IMacOsReplacementDirectory
    {
        private readonly bool _accessStarted = SendBool(url, Selector("startAccessingSecurityScopedResource")) != 0;
        private int _disposed;
        private bool _preserve;

        public string Path { get; } = path;

        public void PreserveForRecovery() => _preserve = true;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            using var pool = new AutoreleasePool();
            try
            {
                if (!_preserve)
                {
                    // This is the unique directory created by URLForDirectory, never the
                    // selected item's parent. Failed native replacement data is retained.
                    Remove(Send(GetClass("NSFileManager"), Selector("defaultManager")),
                        Selector("removeItemAtURL:error:"), url, out _);
                }
            }
            finally
            {
                if (_accessStarted)
                    SendVoid(url, Selector("stopAccessingSecurityScopedResource"));
                SendVoid(url, Selector("release"));
            }
        }
    }

    private sealed class AutoreleasePool : IDisposable
    {
        private readonly nint _pool = Send(GetClass("NSAutoreleasePool"), Selector("new"));
        public void Dispose() => SendVoid(_pool, Selector("drain"));
    }

    private static nint FileUrl(string path) => SendObject(GetClass("NSURL"), Selector("fileURLWithPath:"),
        SendUtf8(GetClass("NSString"), Selector("stringWithUTF8String:"), path));

    private static string UrlPath(nint url) => StringValue(Send(url, Selector("path")));

    private static string StringValue(nint value) => value == 0
        ? string.Empty
        : Marshal.PtrToStringUTF8(Send(value, Selector("UTF8String"))) ?? string.Empty;

    private static IOException NativeError(nint error, string message)
    {
        var description = error == 0 ? string.Empty : StringValue(Send(error, Selector("localizedDescription")));
        if (error != 0)
        {
            var userInfo = Send(error, Selector("userInfo"));
            // NSFileManager documents this literal userInfo key; it is not an exported constant.
            var key = SendUtf8(GetClass("NSString"), Selector("stringWithUTF8String:"),
                "NSFileOriginalItemLocationKey");
            var original = SendObject(userInfo, Selector("objectForKey:"), key);
            if (original != 0 && RespondsTo(original, Selector("respondsToSelector:"), Selector("path")) != 0)
                description += " Original content was retained at " + UrlPath(original) + ".";
        }
        return new IOException(string.IsNullOrWhiteSpace(description) ? message : message + " " + description);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AccessorCallback(nint block, nint coordinatedUrl);

    // Public Clang Blocks ABI. No private Foundation selectors or dynamically generated classes.
    [StructLayout(LayoutKind.Sequential)]
    private struct AccessorBlock
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public nint Descriptor;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
        public nint Signature;
    }

    [LibraryImport(ObjectiveC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);
    [LibraryImport(ObjectiveC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Selector(string name);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid(nint receiver, nint selector);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(nint receiver, nint selector);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial byte RespondsTo(nint receiver, nint selector, nint argument);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial nint SendObject(nint receiver, nint selector, nint argument);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SendUtf8(nint receiver, nint selector, string argument);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial nint ReplacementDirectory(nint receiver, nint selector, nuint directory,
        nuint domain, nint appropriateForUrl, byte create, out nint error);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial void Coordinate(nint receiver, nint selector, nint url, nuint options,
        out nint error, nint accessor);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial byte Replace(nint receiver, nint selector, nint original, nint replacement,
        nint backupName, nuint options, out nint resultingUrl, out nint error);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial byte Move(nint receiver, nint selector, nint source, nint destination, out nint error);
    [LibraryImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static partial byte Remove(nint receiver, nint selector, nint url, out nint error);
}
