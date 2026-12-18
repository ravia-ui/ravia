using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

namespace Ravia.WebGpu;

public sealed partial class BrowserWebGpuBackend
{
    private readonly byte[] _eventPullStaging = new byte[48];
    private byte[] _imeUtf8Staging = new byte[4096];
    private byte[] _canvasCmdStaging = new byte[8192];
    private Action<string>? _onDeviceLost;
    private Action? _onDeviceRestored;
    private Action<bool>? _onVisibilityChanged;

    /// <inheritdoc />
    public bool TryRasterizeCanvas2D(
        uint surfaceTextureId,
        uint physWidth,
        uint physHeight,
        float dpiScale,
        ReadOnlySpan<byte> encodedCommands,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        result = default;
        if (_disposed || surfaceTextureId == 0 || physWidth == 0 || physHeight == 0 || encodedCommands.IsEmpty)
        {
            return false;
        }

        if (_canvasCmdStaging.Length < encodedCommands.Length)
        {
            _canvasCmdStaging = new byte[Math.Max(encodedCommands.Length, _canvasCmdStaging.Length * 2)];
        }

        Span<byte> slice = _canvasCmdStaging.AsSpan(0, encodedCommands.Length);
        encodedCommands.CopyTo(slice);

        bool ok = RasterizeCanvas2DJs(
            unchecked((int)surfaceTextureId),
            (int)physWidth,
            (int)physHeight,
            dpiScale,
            slice,
            encodedCommands.Length,
            unchecked((int)currentFrame),
            _imageResultStaging);
        if (!ok)
        {
            return false;
        }

        result = MemoryMarshal.Read<WebGpuImageUploadResult>(_imageResultStaging);
        return true;
    }

    /// <inheritdoc />
    public void ReleaseCanvasSurface(uint surfaceTextureId)
    {
        if (!_disposed && surfaceTextureId != 0)
        {
            ReleaseCanvasSurfaceJs(unchecked((int)surfaceTextureId));
        }
    }

    /// <inheritdoc />
    public void PurgeCanvasSurfaces()
    {
        if (!_disposed)
        {
            PurgeCanvasSurfacesJs();
        }
    }

    /// <inheritdoc />
    public void SetCursor(CursorStyle cursor)
    {
        if (!_disposed)
        {
            SetCursorJs((int)cursor);
        }
    }

    /// <inheritdoc />
    public void SyncImeOverlay(in WebGpuImeOverlayState state)
    {
        if (_disposed)
        {
            return;
        }

        SyncImeOverlayJs(
            state.IsVisible,
            state.IsMultiline,
            state.IsPassword,
            state.IsReadOnly,
            state.HasMarkedText,
            unchecked((int)state.ComponentId),
            unchecked((int)state.StableKey),
            state.CaretX,
            state.CaretY,
            state.CaretWidth,
            state.CaretHeight,
            state.FontSizePx);
    }

    /// <inheritdoc />
    public void DiscardImeComposition()
    {
        if (!_disposed)
        {
            DiscardImeCompositionJs();
        }
    }

    /// <inheritdoc />
    public void ScheduleGestureTimer(float delaySeconds)
    {
        if (!_disposed)
        {
            ScheduleGestureTimerJs(delaySeconds);
        }
    }

    /// <inheritdoc />
    public void PurgeEvictableImages(bool aggressive)
    {
        if (!_disposed)
        {
            PurgeEvictableImagesJs(aggressive);
        }
    }

    /// <inheritdoc />
    public void SetLifecycleCallbacks(
        Action<string>? onDeviceLost,
        Action? onDeviceRestored,
        Action<bool>? onVisibilityChanged)
    {
        _onDeviceLost = onDeviceLost;
        _onDeviceRestored = onDeviceRestored;
        _onVisibilityChanged = onVisibilityChanged;
    }

    private void AttachInteractiveCallbacks()
    {
        if (_disposed)
        {
            return;
        }

        SetInteractiveCallbacksJs(
            OnPointerEventFromJs,
            OnWheelEventFromJs,
            OnTouchOrPinchEventFromJs,
            OnKeyOrTimerEventFromJs,
            OnImeEventFromJs,
            OnClipboardCopyOrCutFromJs,
            OnLifecycleEventFromJs);
    }

    private void DisposeInteractiveCallbacks()
    {
        _onDeviceLost = null;
        _onDeviceRestored = null;
        _onVisibilityChanged = null;
    }

    private void OnPointerEventFromJs(int kind, int modifiers, int clickCount)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return;
        }

        _ = ReadPendingEventDataJs(_eventPullStaging, 8);
        float x = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
        float y = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(4, 4));
        var mods = (KeyModifiers)(modifiers & 0xFF);

        switch (kind)
        {
            case 0: _ = host.DispatchPointerDown(x, y, mods, (byte)Math.Clamp(clickCount, 1, 255)); break;
            case 1: _ = host.DispatchPointerMove(x, y, mods); break;
            case 2: _ = host.DispatchPointerUp(x, y, mods); break;
            case 3: _ = host.DispatchPointerCancel(mods); break;
            case 4: _ = host.DispatchPointerLeave(mods); break;
            case 5: _ = host.DispatchSecondaryPointerDown(x, y, mods); break;
            case 6: _ = host.DispatchSecondaryPointerUp(x, y, mods); break;
        }
    }

    private bool OnWheelEventFromJs(int phase, int modifiers, bool precise)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return false;
        }

        _ = ReadPendingEventDataJs(_eventPullStaging, 16);
        float x = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
        float y = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(4, 4));
        float dx = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(8, 4));
        float dy = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(12, 4));
        return host.DispatchWheel(x, y, dx, dy, (KeyModifiers)(modifiers & 0xFF), (ScrollPhase)(phase & 0xFF), precise);
    }

    private bool OnTouchOrPinchEventFromJs(int kind, int phase, int modifiers)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return false;
        }

        if (kind == 0)
        {
            _ = ReadPendingEventDataJs(_eventPullStaging, 16);
            float x = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
            float y = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(4, 4));
            float vx = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(8, 4));
            float vy = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(12, 4));
            return host.DispatchTouchFling(x, y, vx, vy);
        }

        if (kind == 1)
        {
            _ = ReadPendingEventDataJs(_eventPullStaging, 8);
            float x = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
            float y = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(4, 4));
            return host.DispatchTouchDownStopScrollMomentum(x, y);
        }

        if (kind == 2)
        {
            _ = ReadPendingEventDataJs(_eventPullStaging, 24);
            float fx = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
            float fy = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(4, 4));
            float scale = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(8, 4));
            float rot = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(12, 4));
            float dx = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(16, 4));
            float dy = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(20, 4));
            return host.DispatchPinch((GesturePhase)(phase & 0xFF), fx, fy, scale, rot, dx, dy, (KeyModifiers)(modifiers & 0xFF));
        }

        return false;
    }

    private bool OnKeyOrTimerEventFromJs(int kind, int keyCode, int modifiers)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return false;
        }

        var mods = (KeyModifiers)(modifiers & 0xFF);
        switch (kind)
        {
            case 0: return host.DispatchKeyDown((KeyCode)keyCode, mods, isRepeat: false);
            case 1: return host.DispatchKeyDown((KeyCode)keyCode, mods, isRepeat: true);
            case 2: return host.DispatchKeyUp((KeyCode)keyCode, mods);
            case 3: return host.DispatchModifiersChanged(mods);
            case 4: return host.DispatchWindowBlur();
            case 5:
                _ = ReadPendingEventDataJs(_eventPullStaging, 4);
                float dt = BinaryPrimitives.ReadSingleLittleEndian(_eventPullStaging.AsSpan(0, 4));
                return host.TickGestureTimers(dt > 0f ? dt : 0.016f);
            default:
                return false;
        }
    }

    private void OnImeEventFromJs(int kind, int byteLen, int arg0)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return;
        }

        ReadOnlySpan<byte> utf8 = ReadOnlySpan<byte>.Empty;
        if (byteLen > 0)
        {
            if (_imeUtf8Staging.Length < byteLen)
            {
                _imeUtf8Staging = new byte[Math.Max(byteLen, _imeUtf8Staging.Length * 2)];
            }

            int pulled = ReadPendingInputUtf8Js(_imeUtf8Staging.AsSpan(0, byteLen), byteLen);
            if (pulled > 0)
            {
                utf8 = _imeUtf8Staging.AsSpan(0, Math.Min(pulled, byteLen));
            }
        }

        switch (kind)
        {
            case 0: _ = host.DispatchTextInput(utf8); break;
            case 1: _ = host.DispatchImeSetMarkedText(utf8, arg0, 0); break;
            case 2: _ = host.DispatchImeCommitText(utf8); break;
            case 3: _ = host.DispatchImeUnmarkText(); break;
            case 4: _ = host.DispatchImeCancelComposition(); break;
            case 5: _ = host.DispatchImePaste(utf8); break;
            case 6:
                _ = ReadPendingEventDataJs(_eventPullStaging, 8);
                _ = host.DispatchImeBlur(
                    BinaryPrimitives.ReadUInt32LittleEndian(_eventPullStaging.AsSpan(0, 4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(_eventPullStaging.AsSpan(4, 4)));
                break;
            case 7:
                _ = ReadPendingEventDataJs(_eventPullStaging, 8);
                _ = host.DispatchImeSubmit(
                    BinaryPrimitives.ReadUInt32LittleEndian(_eventPullStaging.AsSpan(0, 4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(_eventPullStaging.AsSpan(4, 4)));
                break;
        }
    }

    private int OnClipboardCopyOrCutFromJs(bool isCut)
    {
        if (_disposed || _attachedHost is not { } host)
        {
            return 0;
        }

        // Pre-grow staging buffer only when a > 4 KB selection is active (0 B GC in steady state).
        if (host.Interaction.TryGetImeSelectionUtf16(host.Components, out _, out int selLen) && selLen > 0)
        {
            int worstUtf8Bytes = Math.Min(256 * 1024, selLen * 3);
            if (_imeUtf8Staging.Length < worstUtf8Bytes)
            {
                _imeUtf8Staging = new byte[Math.Max(worstUtf8Bytes, _imeUtf8Staging.Length * 2)];
            }
        }

        bool ok = isCut
            ? host.TryCutFocusedSelectionUtf8(_imeUtf8Staging, out int written)
            : host.TryCopyFocusedSelectionUtf8(_imeUtf8Staging, out written);
        if (!ok || written <= 0)
        {
            return 0;
        }

        WriteClipboardOutputUtf8Js(_imeUtf8Staging.AsSpan(0, written), written);
        return written;
    }

    private void OnLifecycleEventFromJs(int kind, int reasonCode)
    {
        if (_disposed)
        {
            return;
        }

        switch (kind)
        {
            case 0:
                _supportsCompute = false;
                _onDeviceLost?.Invoke(reasonCode == 1 ? "destroyed" : "unknown");
                break;
            case 1:
                _supportsCompute = GetSupportsComputeJs();
                _onDeviceRestored?.Invoke();
                break;
            case 2:
                _onVisibilityChanged?.Invoke(false);
                break;
            case 3:
                _onVisibilityChanged?.Invoke(true);
                break;
        }
    }

    [JSImport("setInteractiveCallbacks", ModuleName)]
    private static partial void SetInteractiveCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onPointer,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Boolean, JSType.Boolean>>] Func<int, int, bool, bool> onWheel,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number, JSType.Boolean>>] Func<int, int, int, bool> onTouchOrPinch,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number, JSType.Boolean>>] Func<int, int, int, bool> onKeyOrTimer,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onIme,
        [JSMarshalAs<JSType.Function<JSType.Boolean, JSType.Number>>] Func<bool, int> onClipboard,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Action<int, int> onLifecycle);

    [JSImport("readPendingEventData", ModuleName)]
    private static partial int ReadPendingEventDataJs([JSMarshalAs<JSType.MemoryView>] Span<byte> outBytes, int byteLen);

    [JSImport("readPendingInputUtf8", ModuleName)]
    private static partial int ReadPendingInputUtf8Js([JSMarshalAs<JSType.MemoryView>] Span<byte> outBytes, int byteLen);

    [JSImport("writeClipboardOutputUtf8", ModuleName)]
    private static partial void WriteClipboardOutputUtf8Js([JSMarshalAs<JSType.MemoryView>] Span<byte> inBytes, int byteLen);

    [JSImport("rasterizeCanvas2D", ModuleName)]
    private static partial bool RasterizeCanvas2DJs(
        int surfaceTextureId,
        int physWidth,
        int physHeight,
        double dpiScale,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> encodedCommands,
        int byteLen,
        int currentFrame,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outResult);

    [JSImport("releaseCanvasSurface", ModuleName)]
    private static partial void ReleaseCanvasSurfaceJs(int surfaceTextureId);

    [JSImport("purgeCanvasSurfaces", ModuleName)]
    private static partial void PurgeCanvasSurfacesJs();

    [JSImport("setCursor", ModuleName)]
    private static partial void SetCursorJs(int cursorStyle);

    [JSImport("syncImeOverlay", ModuleName)]
    private static partial void SyncImeOverlayJs(
        bool isVisible,
        bool isMultiline,
        bool isPassword,
        bool isReadOnly,
        bool hasMarkedText,
        int componentId,
        int stableKey,
        double caretX,
        double caretY,
        double caretWidth,
        double caretHeight,
        double fontSizePx);

    [JSImport("discardImeComposition", ModuleName)]
    private static partial void DiscardImeCompositionJs();

    [JSImport("scheduleGestureTimer", ModuleName)]
    private static partial void ScheduleGestureTimerJs(double delaySeconds);

    [JSImport("purgeEvictableImages", ModuleName)]
    private static partial void PurgeEvictableImagesJs(bool aggressive);
}
