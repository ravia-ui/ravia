using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsEmbeddedMetalView
{
    private const ulong NsUtf8StringEncoding = 4UL;

    private nint _clsNSArray;
    private nint _clsNSString;
    private nint _clsNSAttributedString;
    private nint _selArrayWithObject;
    private nint _selInterpretKeyEvents;
    private nint _selInputContext;
    private nint _selDiscardMarkedText;
    private nint _selIsKindOfClass;
    private nint _selString;
    private nint _selConvertRectToView;
    private nint _selConvertRectToScreen;
    private nint _selAlloc;
    private nint _selInitWithBytesLenEnc;
    private nint _selInitWithString;
    private nint _selAutorelease;
    private nint _emptyNSArray;

    private IImeHostTarget? _imeTarget;
    private bool _imeDidMutateText;
    private bool _imeDidInvokeDoCommand;

    private void InitializeImeSelectors()
    {
        _clsNSArray = ObjCRuntime.GetClass("NSArray");
        _clsNSString = ObjCRuntime.GetClass("NSString");
        _clsNSAttributedString = ObjCRuntime.GetClass("NSAttributedString");
        _selArrayWithObject = ObjCRuntime.RegisterSelector("arrayWithObject:");
        _selInterpretKeyEvents = ObjCRuntime.RegisterSelector("interpretKeyEvents:");
        _selInputContext = ObjCRuntime.RegisterSelector("inputContext");
        _selDiscardMarkedText = ObjCRuntime.RegisterSelector("discardMarkedText");
        _selIsKindOfClass = ObjCRuntime.RegisterSelector("isKindOfClass:");
        _selString = ObjCRuntime.RegisterSelector("string");
        _selConvertRectToView = ObjCRuntime.RegisterSelector("convertRect:toView:");
        _selConvertRectToScreen = ObjCRuntime.RegisterSelector("convertRectToScreen:");
        _selAlloc = ObjCRuntime.RegisterSelector("alloc");
        _selInitWithBytesLenEnc = ObjCRuntime.RegisterSelector("initWithBytes:length:encoding:");
        _selInitWithString = ObjCRuntime.RegisterSelector("initWithString:");
        _selAutorelease = ObjCRuntime.RegisterSelector("autorelease");

        nint arr = ObjCRuntime.MsgSend_IntPtr(_clsNSArray, ObjCRuntime.RegisterSelector("array"));
        _emptyNSArray = arr != 0 ? ObjCRuntime.MsgSend_IntPtr(arr, ObjCRuntime.RegisterSelector("retain")) : 0;
    }

    private void ReleaseImeResources()
    {
        if (_emptyNSArray != 0)
        {
            ObjCRuntime.MsgSend_Void(_emptyNSArray, ObjCRuntime.RegisterSelector("release"));
            _emptyNSArray = 0;
        }
    }

    public void DiscardImeMarkedText()
    {
        if (_view == 0 || _selInputContext == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint inputCtx = ObjCRuntime.MsgSend_IntPtr(_view, _selInputContext);
            if (inputCtx != 0)
            {
                ObjCRuntime.MsgSend_Void(inputCtx, _selDiscardMarkedText);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static void RegisterImeProtocolAndMethods(nint viewCls)
    {
        nint proto = ObjCRuntime.GetProtocol("NSTextInputClient");
        if (proto != 0)
        {
            _ = ObjCRuntime.AddProtocol(viewCls, proto);
        }

        delegate* unmanaged[Cdecl]<nint, nint, nint, ObjCRuntime.NSRange, void> insertTextImp = &InsertTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, ObjCRuntime.NSRange, ObjCRuntime.NSRange, void> setMarkedImp = &SetMarkedTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, void> unmarkImp = &UnmarkTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange> selectedRangeImp = &SelectedRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange> markedRangeImp = &MarkedRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> hasMarkedImp = &HasMarkedTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange, ObjCRuntime.NSRange*, nint> attrSubstrImp = &AttributedSubstringImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> validAttrsImp = &ValidAttributesForMarkedTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange, ObjCRuntime.NSRange*, ObjCRuntime.CGRect> firstRectImp = &FirstRectForCharacterRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGPoint, ulong> charIndexImp = &CharacterIndexForPointImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> doCommandImp = &DoCommandBySelectorImp;

        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("insertText:replacementRange:"), (nint)insertTextImp, "v@:@{_NSRange=QQ}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("setMarkedText:selectedRange:replacementRange:"), (nint)setMarkedImp, "v@:@{_NSRange=QQ}{_NSRange=QQ}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("unmarkText"), (nint)unmarkImp, "v@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("selectedRange"), (nint)selectedRangeImp, "{_NSRange=QQ}@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("markedRange"), (nint)markedRangeImp, "{_NSRange=QQ}@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("hasMarkedText"), (nint)hasMarkedImp, "B@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("attributedSubstringForProposedRange:actualRange:"), (nint)attrSubstrImp, "@@:{_NSRange=QQ}^{_NSRange=QQ}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("validAttributesForMarkedText"), (nint)validAttrsImp, "@@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("firstRectForCharacterRange:actualRange:"), (nint)firstRectImp, "{CGRect={CGPoint=dd}{CGSize=dd}}@:{_NSRange=QQ}^{_NSRange=QQ}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("characterIndexForPoint:"), (nint)charIndexImp, "Q@:{CGPoint=dd}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("doCommandBySelector:"), (nint)doCommandImp, "v@::");
    }

    private bool HandleImeKeyEvent(nint ev)
    {
        if (_imeTarget is null || _view == 0 || _clsNSArray == 0)
        {
            return false;
        }

        ImeFocusState state = _imeTarget.GetImeFocusState();
        if (!state.IsFocused || state.IsPassword || state.IsReadOnly)
        {
            return false;
        }

        _imeDidMutateText = false;
        _imeDidInvokeDoCommand = false;

        nint evArray = ObjCRuntime.MsgSend_IntPtr_IntPtr(_clsNSArray, _selArrayWithObject, ev);
        if (evArray != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_view, _selInterpretKeyEvents, evArray);
        }

        return _imeDidMutateText || !_imeDidInvokeDoCommand;
    }

    private void ForwardPlainKeyText(nint ev)
    {
        nint nsChars = ObjCRuntime.MsgSend_IntPtr(ev, _selCharacters);
        if (nsChars == 0)
        {
            return;
        }

        byte* utf8Ptr = ObjCRuntime.MsgSend_BytePtr(nsChars, _selUtf8String);
        if (utf8Ptr == null)
        {
            return;
        }

        int len = 0;
        while (len < 128 && utf8Ptr[len] != 0)
        {
            len++;
        }

        if (len == 0)
        {
            return;
        }

        ReadOnlySpan<byte> raw = new(utf8Ptr, len);
        Span<byte> filtered = stackalloc byte[128];
        int outLen = 0;
        int pos = 0;
        while (pos < raw.Length)
        {
            System.Buffers.OperationStatus status = System.Text.Rune.DecodeFromUtf8(raw[pos..], out System.Text.Rune rune, out int consumed);
            if (status != System.Buffers.OperationStatus.Done || consumed <= 0)
            {
                break;
            }

            int scalar = rune.Value;
            if (scalar >= 0x20 && scalar != 0x7F && (scalar < 0xF700 || scalar > 0xF8FF) && outLen + consumed <= filtered.Length)
            {
                raw.Slice(pos, consumed).CopyTo(filtered.Slice(outLen, consumed));
                outLen += consumed;
            }

            pos += consumed;
        }

        if (outLen > 0 && _controller is not null)
        {
            _ = _controller.HandleTextInput(filtered[..outLen]);
        }
    }

    private ReadOnlySpan<byte> ExtractUtf8FromNsStringOrAttributed(nint nsObj)
    {
        if (nsObj == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        nint nsStr = nsObj;
        if (_clsNSAttributedString != 0 &&
            ObjCRuntime.MsgSend_Bool_IntPtr(nsObj, _selIsKindOfClass, _clsNSAttributedString))
        {
            nsStr = ObjCRuntime.MsgSend_IntPtr(nsObj, _selString);
        }

        if (nsStr == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        byte* utf8Ptr = ObjCRuntime.MsgSend_BytePtr(nsStr, _selUtf8String);
        if (utf8Ptr == null)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        int len = 0;
        while (len < 2048 && utf8Ptr[len] != 0)
        {
            len++;
        }

        if (len == 2048 && utf8Ptr[len] != 0)
        {
            while (len > 0 && (utf8Ptr[len] & 0xC0) == 0x80)
            {
                len--;
            }
        }

        return len > 0 ? new ReadOnlySpan<byte>(utf8Ptr, len) : ReadOnlySpan<byte>.Empty;
    }

    private ObjCRuntime.CGRect ComputeScreenImeRect(ObjCRuntime.NSRange range, ObjCRuntime.NSRange* actualRange)
    {
        if (actualRange != null)
        {
            *actualRange = range;
        }

        nint window = WindowHandle;
        if (_imeTarget is null || _view == 0 || window == 0)
        {
            return default;
        }

        if (!_imeTarget.TryGetImeCaretRect(out float rx, out float ry, out float rw, out float rh))
        {
            return default;
        }

        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        double appKitY = bounds.Size.Height - (ry + rh);
        var viewRect = new ObjCRuntime.CGRect(rx, appKitY, rw, rh);
        ObjCRuntime.CGRect windowRect = ObjCRuntime.MsgSend_CGRect_CGRect_IntPtr(_view, _selConvertRectToView, viewRect, 0);
        return ObjCRuntime.MsgSend_CGRect_CGRect(window, _selConvertRectToScreen, windowRect);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void InsertTextImp(nint self, nint cmd, nint aString, ObjCRuntime.NSRange replacementRange)
    {
        try
        {
            if (!MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) || inst._imeTarget is null or FrameLoopController { InputBlocked: true })
            {
                return;
            }

            ReadOnlySpan<byte> utf8 = inst.ExtractUtf8FromNsStringOrAttributed(aString);
            int repLoc = replacementRange.IsNotFound ? -1 : (int)Math.Min(replacementRange.Location, int.MaxValue);
            int repLen = replacementRange.IsNotFound ? 0 : (int)Math.Min(replacementRange.Length, int.MaxValue);
            if (inst._imeTarget.HandleImeCommitText(utf8, repLoc, repLen))
            {
                inst._imeDidMutateText = true;
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetMarkedTextImp(
        nint self,
        nint cmd,
        nint aString,
        ObjCRuntime.NSRange selectedRange,
        ObjCRuntime.NSRange replacementRange)
    {
        try
        {
            if (!MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) || inst._imeTarget is null or FrameLoopController { InputBlocked: true })
            {
                return;
            }

            ReadOnlySpan<byte> utf8 = inst.ExtractUtf8FromNsStringOrAttributed(aString);
            int selLoc = selectedRange.IsNotFound ? 0 : (int)Math.Min(selectedRange.Location, int.MaxValue);
            int selLen = selectedRange.IsNotFound ? 0 : (int)Math.Min(selectedRange.Length, int.MaxValue);
            int repLoc = replacementRange.IsNotFound ? -1 : (int)Math.Min(replacementRange.Location, int.MaxValue);
            int repLen = replacementRange.IsNotFound ? 0 : (int)Math.Min(replacementRange.Length, int.MaxValue);
            if (inst._imeTarget.HandleImeSetMarkedText(utf8, selLoc, selLen, repLoc, repLen))
            {
                inst._imeDidMutateText = true;
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void UnmarkTextImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) && inst._imeTarget is not null and not FrameLoopController { InputBlocked: true })
            {
                if (inst._imeTarget.HandleImeUnmarkText())
                {
                    inst._imeDidMutateText = true;
                }
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ObjCRuntime.NSRange SelectedRangeImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) &&
                inst._imeTarget is not null and not FrameLoopController { InputBlocked: true } &&
                inst._imeTarget.TryGetImeSelectionUtf16(out int loc, out int len))
            {
                return new ObjCRuntime.NSRange((ulong)Math.Max(0, loc), (ulong)Math.Max(0, len));
            }
        }
        catch
        {
        }

        return ObjCRuntime.NSRange.EmptyNotFound;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ObjCRuntime.NSRange MarkedRangeImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) &&
                inst._imeTarget is not null and not FrameLoopController { InputBlocked: true } &&
                inst._imeTarget.TryGetImeMarkedRangeUtf16(out int loc, out int len))
            {
                return new ObjCRuntime.NSRange((ulong)Math.Max(0, loc), (ulong)Math.Max(0, len));
            }
        }
        catch
        {
        }

        return ObjCRuntime.NSRange.EmptyNotFound;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte HasMarkedTextImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) && inst._imeTarget is not null and not FrameLoopController { InputBlocked: true })
            {
                ImeFocusState state = inst._imeTarget.GetImeFocusState();
                return (byte)(state.IsFocused && state.HasMarkedText ? 1 : 0);
            }
        }
        catch
        {
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AttributedSubstringImp(
        nint self,
        nint cmd,
        ObjCRuntime.NSRange range,
        ObjCRuntime.NSRange* actualRange)
    {
        try
        {
            if (!MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst) ||
                inst._imeTarget is null or FrameLoopController { InputBlocked: true } ||
                range.IsNotFound)
            {
                return 0;
            }

            Span<byte> buf = stackalloc byte[512];
            int reqLoc = (int)Math.Min(range.Location, int.MaxValue);
            int reqLen = (int)Math.Min(range.Length, 256);
            if (!inst._imeTarget.TryCopyImeSubstringUtf8(reqLoc, reqLen, buf, out int written, out int actualLoc, out int actualLen))
            {
                return 0;
            }

            if (actualRange != null)
            {
                *actualRange = new ObjCRuntime.NSRange((ulong)Math.Max(0, actualLoc), (ulong)Math.Max(0, actualLen));
            }

            if (written <= 0)
            {
                return 0;
            }

            fixed (byte* p = buf)
            {
                nint strAlloc = ObjCRuntime.MsgSend_IntPtr(inst._clsNSString, inst._selAlloc);
                nint nsStr = ObjCRuntime.MsgSend_IntPtr_Bytes_Nuint_Ulong(strAlloc, inst._selInitWithBytesLenEnc, p, (nuint)written, NsUtf8StringEncoding);
                if (nsStr == 0)
                {
                    return 0;
                }

                nint attrAlloc = ObjCRuntime.MsgSend_IntPtr(inst._clsNSAttributedString, inst._selAlloc);
                nint attrStr = ObjCRuntime.MsgSend_IntPtr_IntPtr(attrAlloc, inst._selInitWithString, nsStr);
                ObjCRuntime.MsgSend_Void(nsStr, ObjCRuntime.RegisterSelector("release"));
                return attrStr != 0 ? ObjCRuntime.MsgSend_IntPtr(attrStr, inst._selAutorelease) : 0;
            }
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ValidAttributesForMarkedTextImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst))
            {
                return inst._emptyNSArray;
            }
        }
        catch
        {
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ObjCRuntime.CGRect FirstRectForCharacterRangeImp(
        nint self,
        nint cmd,
        ObjCRuntime.NSRange range,
        ObjCRuntime.NSRange* actualRange)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst))
            {
                return inst.ComputeScreenImeRect(range, actualRange);
            }
        }
        catch
        {
        }

        return default;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ulong CharacterIndexForPointImp(nint self, nint cmd, ObjCRuntime.CGPoint point) =>
        ObjCRuntime.NSRange.NotFound;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DoCommandBySelectorImp(nint self, nint cmd, nint selector)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? inst))
            {
                inst._imeDidInvokeDoCommand = true;
            }
        }
        catch
        {
        }
    }
}
