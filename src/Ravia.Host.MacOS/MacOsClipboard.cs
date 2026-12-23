using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

/// <summary>
/// NativeAOT-safe macOS <c>NSPasteboard</c> implementation of <see cref="IClipboard"/>
/// wrapped in explicit Objective-C autorelease pools, releasing its retained pasteboard type token on disposal.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class MacOsClipboard : IClipboard, IDisposable
{
    private readonly nint _clsPasteboard;
    private readonly nint _clsNSString;
    private readonly nint _selGeneralPasteboard;
    private readonly nint _selStringForType;
    private readonly nint _selClearContents;
    private readonly nint _selSetStringForType;
    private readonly nint _selUtf8String;
    private readonly nint _selStringWithUtf8String;
    private nint _pbTypeString;
    private int _disposed;

    public MacOsClipboard()
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _clsPasteboard = ObjCRuntime.GetClass("NSPasteboard");
            _clsNSString = ObjCRuntime.GetClass("NSString");
            _selGeneralPasteboard = ObjCRuntime.RegisterSelector("generalPasteboard");
            _selStringForType = ObjCRuntime.RegisterSelector("stringForType:");
            _selClearContents = ObjCRuntime.RegisterSelector("clearContents");
            _selSetStringForType = ObjCRuntime.RegisterSelector("setString:forType:");
            _selUtf8String = ObjCRuntime.RegisterSelector("UTF8String");
            _selStringWithUtf8String = ObjCRuntime.RegisterSelector("stringWithUTF8String:");
            _pbTypeString = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.CreateNSString("public.utf8-plain-text"),
                ObjCRuntime.RegisterSelector("retain"));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        if (Volatile.Read(ref _disposed) != 0 || destination.IsEmpty || _clsPasteboard == 0 || _pbTypeString == 0)
        {
            return false;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint pb = ObjCRuntime.MsgSend_IntPtr(_clsPasteboard, _selGeneralPasteboard);
            if (pb == 0)
            {
                return false;
            }

            nint nsStr = ObjCRuntime.MsgSend_IntPtr_IntPtr(pb, _selStringForType, _pbTypeString);
            if (nsStr == 0)
            {
                return false;
            }

            byte* utf8Ptr = ObjCRuntime.MsgSend_BytePtr(nsStr, _selUtf8String);
            if (utf8Ptr == null)
            {
                return false;
            }

            int len = 0;
            while (len < destination.Length && utf8Ptr[len] != 0)
            {
                len++;
            }

            // Clamp to a valid UTF-8 scalar boundary if truncated.
            if (len == destination.Length && utf8Ptr[len] != 0)
            {
                while (len > 0 && (utf8Ptr[len] & 0xC0) == 0x80)
                {
                    len--;
                }
            }

            if (len == 0)
            {
                return false;
            }

            new ReadOnlySpan<byte>(utf8Ptr, len).CopyTo(destination);
            bytesWritten = len;
            return true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void WriteUtf8(ReadOnlySpan<byte> utf8)
    {
        if (Volatile.Read(ref _disposed) != 0 || _clsPasteboard == 0 || _pbTypeString == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint pb = ObjCRuntime.MsgSend_IntPtr(_clsPasteboard, _selGeneralPasteboard);
            if (pb == 0)
            {
                return;
            }

            _ = ObjCRuntime.MsgSend_IntPtr(pb, _selClearContents);
            int needed = utf8.Length + 1;
            if (needed <= 512)
            {
                Span<byte> stackBuf = stackalloc byte[needed];
                utf8.CopyTo(stackBuf);
                stackBuf[utf8.Length] = 0;
                fixed (byte* ptr = stackBuf)
                {
                    nint nsStr = ObjCRuntime.MsgSend_IntPtr_Utf8(_clsNSString, _selStringWithUtf8String, ptr);
                    if (nsStr != 0)
                    {
                        _ = ObjCRuntime.MsgSend_Bool_IntPtr_IntPtr(pb, _selSetStringForType, nsStr, _pbTypeString);
                    }
                }
            }
            else
            {
                byte* unmanaged = (byte*)NativeMemory.Alloc((nuint)needed);
                try
                {
                    utf8.CopyTo(new Span<byte>(unmanaged, utf8.Length));
                    unmanaged[utf8.Length] = 0;
                    nint nsStr = ObjCRuntime.MsgSend_IntPtr_Utf8(_clsNSString, _selStringWithUtf8String, unmanaged);
                    if (nsStr != 0)
                    {
                        _ = ObjCRuntime.MsgSend_Bool_IntPtr_IntPtr(pb, _selSetStringForType, nsStr, _pbTypeString);
                    }
                }
                finally
                {
                    NativeMemory.Free(unmanaged);
                }
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public string? GetText()
    {
        if (Volatile.Read(ref _disposed) != 0 || _clsPasteboard == 0 || _pbTypeString == 0)
        {
            return null;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint pb = ObjCRuntime.MsgSend_IntPtr(_clsPasteboard, _selGeneralPasteboard);
            if (pb == 0)
            {
                return null;
            }

            nint nsStr = ObjCRuntime.MsgSend_IntPtr_IntPtr(pb, _selStringForType, _pbTypeString);
            return ObjCRuntime.ReadNSString(nsStr);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            WriteUtf8(ReadOnlySpan<byte>.Empty);
            return;
        }

        int byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount <= 512)
        {
            Span<byte> buf = stackalloc byte[byteCount];
            int written = Encoding.UTF8.GetBytes(text, buf);
            WriteUtf8(buf[..written]);
            return;
        }

        byte* unmanaged = (byte*)NativeMemory.Alloc((nuint)byteCount);
        try
        {
            int written = Encoding.UTF8.GetBytes(text, new Span<byte>(unmanaged, byteCount));
            WriteUtf8(new ReadOnlySpan<byte>(unmanaged, written));
        }
        finally
        {
            NativeMemory.Free(unmanaged);
        }
    }

    public bool Clear()
    {
        if (Volatile.Read(ref _disposed) != 0 || _clsPasteboard == 0)
        {
            return false;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint pb = ObjCRuntime.MsgSend_IntPtr(_clsPasteboard, _selGeneralPasteboard);
            if (pb == 0)
            {
                return false;
            }

            _ = ObjCRuntime.MsgSend_IntPtr(pb, _selClearContents);
            return true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        nint token = Interlocked.Exchange(ref _pbTypeString, 0);
        if (token != 0)
        {
            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                ObjCRuntime.MsgSend_Void(token, ObjCRuntime.RegisterSelector("release"));
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }
}
