using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

/// <summary>
/// Minimal NativeAOT-safe Objective-C Block ABI helper (<c>Block_literal_1</c> +
/// <c>Block_descriptor_1</c> with <c>BLOCK_HAS_COPY_DISPOSE</c>) supporting heap promotion
/// via <c>_Block_copy</c> / <c>_Block_release</c> so completion handlers passed across Apple XPC
/// boundaries (e.g., <c>UNUserNotificationCenter</c>) never leak or double-free <see cref="GCHandle"/>s.
/// </summary>
internal static unsafe partial class ObjCBlock
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const int BlockHasCopyDispose = 1 << 25;

    private static readonly Lock s_initLock = new();
    private static nint s_stackBlockIsa;
    private static bool s_isaResolved;
    private static BlockDescriptor* s_descriptor;

    [StructLayout(LayoutKind.Sequential)]
    internal struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
        public nint CopyHelper;
        public nint DisposeHelper;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BlockLiteral
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public BlockDescriptor* Descriptor;
        public nint ContextHandle;
    }

    [LibraryImport(LibSystem, EntryPoint = "_Block_copy")]
    internal static partial nint BlockCopy(nint block);

    [LibraryImport(LibSystem, EntryPoint = "_Block_release")]
    internal static partial void BlockRelease(nint block);

    /// <summary>
    /// Creates a heap-promoted Objective-C block (<c>_Block_copy</c>) wrapping <paramref name="context"/>
    /// and unmanaged <paramref name="invokePointer"/>. Caller owns one retain count and must release via
    /// <see cref="BlockRelease"/> once passed to Objective-C (ObjC retains independently if it escapes).
    /// </summary>
    internal static nint CreateHeapBlock(nint invokePointer, object context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!OperatingSystem.IsMacOS())
        {
            return 0;
        }

        EnsureInitialized();
        if (s_stackBlockIsa == 0 || s_descriptor == null)
        {
            return 0;
        }

        GCHandle handle = GCHandle.Alloc(context);
        nint rawHandle = GCHandle.ToIntPtr(handle);
        var stackBlock = new BlockLiteral
        {
            Isa = s_stackBlockIsa,
            Flags = BlockHasCopyDispose,
            Reserved = 0,
            Invoke = invokePointer,
            Descriptor = s_descriptor,
            ContextHandle = rawHandle,
        };

        nint heapBlock = BlockCopy((nint)(&stackBlock));
        if (heapBlock == 0)
        {
            nint remaining = Interlocked.Exchange(ref stackBlock.ContextHandle, 0);
            if (remaining != 0)
            {
                GCHandle.FromIntPtr(remaining).Free();
            }

            return 0;
        }

        // If runtime copied without calling copy_helper (defensive), ensure stack slot is cleared.
        stackBlock.ContextHandle = 0;
        return heapBlock;
    }

    /// <summary>
    /// Extracts the managed context object stored in <paramref name="blockPtr"/> (or <c>null</c> if already disposed).
    /// </summary>
    internal static T? TryGetContext<T>(nint blockPtr)
        where T : class
    {
        if (blockPtr == 0)
        {
            return null;
        }

        var literal = (BlockLiteral*)blockPtr;
        nint rawHandle = Volatile.Read(ref literal->ContextHandle);
        if (rawHandle == 0)
        {
            return null;
        }

        return GCHandle.FromIntPtr(rawHandle).Target as T;
    }

    private static void EnsureInitialized()
    {
        if (Volatile.Read(ref s_isaResolved))
        {
            return;
        }

        lock (s_initLock)
        {
            if (Volatile.Read(ref s_isaResolved))
            {
                return;
            }

            if (NativeLibrary.TryLoad(LibSystem, out nint lib) &&
                NativeLibrary.TryGetExport(lib, "_NSConcreteStackBlock", out nint isa))
            {
                BlockDescriptor* desc = (BlockDescriptor*)NativeMemory.Alloc((nuint)sizeof(BlockDescriptor));
                delegate* unmanaged[Cdecl]<nint, nint, void> copyFn = &CopyHelperImp;
                delegate* unmanaged[Cdecl]<nint, void> disposeFn = &DisposeHelperImp;
                desc->Reserved = 0;
                desc->Size = (nuint)sizeof(BlockLiteral);
                desc->CopyHelper = (nint)copyFn;
                desc->DisposeHelper = (nint)disposeFn;
                s_descriptor = desc;
                s_stackBlockIsa = isa;
            }

            Volatile.Write(ref s_isaResolved, true);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CopyHelperImp(nint dst, nint src)
    {
        if (dst == 0 || src == 0)
        {
            return;
        }

        var dstBlock = (BlockLiteral*)dst;
        var srcBlock = (BlockLiteral*)src;
        // Transfer GCHandle ownership atomically from the stack block to the heap block.
        nint handle = Interlocked.Exchange(ref srcBlock->ContextHandle, 0);
        Volatile.Write(ref dstBlock->ContextHandle, handle);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DisposeHelperImp(nint src)
    {
        if (src == 0)
        {
            return;
        }

        try
        {
            var block = (BlockLiteral*)src;
            nint handle = Interlocked.Exchange(ref block->ContextHandle, 0);
            if (handle != 0)
            {
                GCHandle.FromIntPtr(handle).Free();
            }
        }
        catch
        {
            // Never unwind managed exceptions into libBlocksRuntime.
        }
    }
}
