using Ravia.Three.Interop;

namespace Ravia.Three;

internal sealed unsafe partial class ResourceTracker
{
    // One entry per live dynamic slot. Slots hold texture and renderer only weakly.
    private sealed class DynamicSlot(TextureSlot slot)
    {
        internal readonly TextureSlot Slot = slot;
        internal long Scratch;
        internal long Candidate;
        internal TexturePixels Pixels;
        internal int Index = -1;
        internal int Version;
        internal bool Imported;
        internal bool Retry;
        internal bool Active;
        internal bool AttachedThisFrame;
        internal int Intent;
        internal int StagedSeek;
        internal int FailedDraw = -1;
    }

    private readonly List<DynamicSlot> _dynamic = [];
    private DynamicBridgeHandle? _bridge;
    private CanvasTextureBridge? _canvas;
    private uint _serial;
    private long _canvasBytes;
    private int _rawWidth;
    private int _rawHeight;
    private long _pathBytes;
    private long _inputBytes;
    private bool _tickets;

    internal bool WantsVideoTick
    {
        get
        {
            foreach (DynamicSlot d in _dynamic)
                if (d.Active && d.Slot.Target is VideoTexture { WantsTick: true }) return true;
            return false;
        }
    }

    internal bool TickVideo(float delta)
    {
        bool changed = false;
        foreach (DynamicSlot d in _dynamic)
            if (d.Active && d.Slot.Target is VideoTexture v) changed |= v.Tick(delta);
        return changed;
    }

    internal void SuspendVideo()
    {
        foreach (DynamicSlot d in _dynamic)
        {
            if (d.Active && d.Slot.Target is VideoTexture video) video.Suspend();
            d.Active = false;
        }
    }

    private DynamicSlot FindDynamic(TextureSlot slot)
    {
        foreach (DynamicSlot d in _dynamic)
            if (ReferenceEquals(d.Slot, slot)) return d;
        var added = new DynamicSlot(slot);
        _dynamic.Add(added);
        return added;
    }

    private void PrepareDynamic(TextureSlot slot, Texture texture, DrawListWriter writer)
    {
        if (texture.IsDisposed || Renderer is not { DeviceReady: true, DynamicHandle: { } handle } renderer) return;
        var video = texture as VideoTexture;
        var canvas = texture as CanvasTexture;
        if (texture.Format != ThreeConstants.RGBAFormat || texture.Type != ThreeConstants.UnsignedByteType ||
            !IsWrap(texture.WrapS) || !IsWrap(texture.WrapT) || !IsFilter(texture.MinFilter) || !IsFilter(texture.MagFilter) ||
            (video is not null && (video.GenerateMipmaps || !video.Attach(renderer))))
        {
            FrameErrors++;
            return;
        }
        DynamicSlot d = FindDynamic(slot);
        d.AttachedThisFrame = !d.Active;
        d.Active = true;
        if (!slot.Resident || slot.Version != texture.Version) video?.RestoreFile();
        if (video is not null && (video.FileClosed || video.WaitForFile()))
        {
            if (slot.Resident) slot.AvailableFrame = Frame;
            return;
        }
        if (video is not null && d.Intent != video.Intent)
        {
            d.Intent = video.Intent;
            d.Retry = false;
        }
        if (video is null && d.FailedDraw == texture.Version)
        {
            TexturesOverBudget = true;
            return;
        }
        if (slot.Resident && slot.Version == texture.Version && (video is null || !video.Player.HasNewFrame))
        {
            slot.AvailableFrame = Frame;
            return;
        }
        if (slot.OverBudget && slot.OverBudgetEpoch == TextureBudget.FreedEpoch &&
            slot.Rejected.Version == texture.Version && TextureBudget.RenderCounter < slot.RetryAt)
        {
            TexturesOverBudget = true;
            return;
        }

        int w = canvas?.Width ?? (int)video!.Player.VideoWidth;
        int h = canvas?.Height ?? (int)video!.Player.VideoHeight;
        if (video is not null && (w == 0 || h == 0)) (w, h) = (1920, 1080);
        int limit = Math.Min(MaxTextureDimension, WebGPURenderer.IsMobilePlatform ? 2048 : 4096);
        if (w < 1 || h < 1 || w > limit || h > limit ||
            (video is not null && w * h > (WebGPURenderer.IsMobilePlatform ? 1920 * 1080 : 3840 * 2160)))
        {
            FrameErrors++;
            return;
        }

        var request = new DynamicRequest
        {
            Slot = slot.Id,
            Serial = ++_serial == 0 ? ++_serial : _serial,
            Epoch = ResyncEpoch,
            Width = (uint)w,
            Height = (uint)h,
            Flags = (texture.FlipY ? 1u : 0) | (texture.ColorSpace == ColorSpace.SRGB ? 2u : 0)
                | (texture.PremultiplyAlpha ? 4u : 0) | (texture.GenerateMipmaps ? 8u : 0)
        };
        bool srgb = (request.Flags & 2) != 0;
        uint flags = (texture.FlipY ? ThreeAbi.TexfFlipY : 0) | (texture.GenerateMipmaps ? ThreeAbi.TexfGenerateMipmaps : 0)
            | (texture.PremultiplyAlpha ? ThreeAbi.TexfPremultiplyAlpha : 0);
        var pixels = new TexturePixels(w, h, ThreeAbi.TexRgba8, srgb ? ThreeAbi.TexColorSpaceSrgb : ThreeAbi.TexColorSpaceLinear, flags);
        long color = 4L * w * h;
        d.Version = texture.Version;
        FramePacket packet = default;
        if (canvas is not null)
        {
            _canvas ??= new CanvasTextureBridge();
            if (!_canvas.Record(canvas, out packet, out bool paths) || texture.Version != d.Version)
            {
                FrameErrors++;
                return;
            }
            if (paths) request.Flags |= 16;
        }

        // Admit the entire transaction together. A refused draw cannot strand a partial
        // scratch reservation or evict the last valid image of this slot.
        int width = canvas is null ? _rawWidth : Math.Max(w, _rawWidth);
        int height = canvas is null ? _rawHeight : Math.Max(h, _rawHeight);
        long raw = canvas is null ? _canvasBytes : (16L << 20) + 4L * width * height;
        long pathsBytes = (request.Flags & 16) != 0 ? 16L << 20 : _pathBytes;
        long input = video is null ? _inputBytes : Math.Max(_inputBytes, 3 * (2L * w * h + 4L * ((w + 1) / 2) * ((h + 1) / 2)));
        long scratch = Math.Max(color, d.Scratch);
        long candidate = slot.Resident && slot.Pixels == pixels ? 0 : TextureBudget.BytesOf(w, h, 4, texture.GenerateMipmaps);
        long incremental = raw - _canvasBytes + pathsBytes - _pathBytes + input - _inputBytes + scratch - d.Scratch + candidate;
        if (incremental > 0 && !TryReserveWork(slot, incremental, writer))
        {
            RejectBudget(slot, texture);
            return;
        }
        // Keep orphaned work discoverable even while the first decoded video frame is pending.
        if (!slot.BytesCounted) TextureBudget.Count(slot, 0);
        (_rawWidth, _rawHeight, _canvasBytes, _pathBytes, _inputBytes) = (width, height, raw, pathsBytes, input);
        d.Scratch = scratch;
        d.Candidate = candidate;
        _bridge ??= DynamicBridgeHandle.Create(handle);
        if (_bridge is null)
        {
            FrameErrors++;
            return;
        }

        bool held = false;
        ThreeNativeStatus status;
        try
        {
            _bridge.DangerousAddRef(ref held);
            nint token = _bridge.DangerousGetHandle();
            _tickets = true;
            if (canvas is not null)
            {
                fixed (ThemePalette* palette = &canvas.Palette)
                {
                    status = ThreeNative.DynamicCanvas(token, ref request, &packet, palette);
                }
            }
            else
            {
                d.StagedSeek = video!.SeekVersion;
                status = video.Backend.Submit(token, ref request, video.Player);
            }
        }
        finally
        {
            if (held) _bridge.DangerousRelease();
        }

        if (status != ThreeNativeStatus.Ok)
        {
            if (status == ThreeNativeStatus.BudgetExceeded)
            {
                TexturesOverBudget = true;
                // Vector overflow is deterministic for this drawing. A new dirty callback can retry.
                if (canvas is not null) d.FailedDraw = d.Version;
            }
            if (status != ThreeNativeStatus.Unsupported) FrameErrors++;
            return;
        }
        if (request.Width != w || request.Height != h)
        {
            if (candidate == 0)
            {
                long actual = 4L * request.Width * request.Height;
                if (!TryReserveWork(slot, actual, writer))
                {
                    video?.Player.NotifySurfacePurged();
                    RejectBudget(slot, texture);
                    return;
                }
                d.Candidate = actual;
            }
            pixels = pixels with { Width = (int)request.Width, Height = (int)request.Height };
        }
        var record = new RaviaThreeEnvironmentRecord
        {
            Kind = 6,
            Slot = slot.Id,
            Flags = canvas is not null ? 1u : 2u,
            A = request.Width,
            B = request.Height,
            C = request.Serial,
            D = request.Ordinal
        };
        var descriptor = new RaviaThreeTexture
        {
            Slot = slot.Id,
            Version = request.Serial,
            Width = request.Width,
            Height = request.Height,
            Format = pixels.Format,
            ColorSpace = pixels.ColorSpace,
            Flags = flags,
            WrapS = (uint)texture.WrapS,
            WrapT = (uint)texture.WrapT,
            MagFilter = (uint)texture.MagFilter,
            MinFilter = (uint)texture.MinFilter,
            Anisotropy = (uint)Math.Clamp(texture.Anisotropy, 1, ThreeAbi.MaxAnisotropy)
        };
        d.Imported = request.StatusBits != 0;
        d.Pixels = pixels;
        d.Index = writer.AddDynamic(in record, in descriptor);
        slot.AvailableFrame = Frame;
    }

    private void RejectBudget(TextureSlot slot, Texture texture)
    {
        if (!slot.OverBudget || slot.Rejected.Version != texture.Version) FrameErrors++;
        slot.OverBudget = true;
        slot.OverBudgetEpoch = TextureBudget.FreedEpoch;
        slot.RetryAt = TextureBudget.EarliestIdleRender();
        slot.Rejected = (texture.Version, -1, -1);
    }

    internal void EndDynamic(bool success)
    {
        if (_tickets && _bridge is { IsClosed: false } bridge)
        {
            bool held = false;
            try
            {
                bridge.DangerousAddRef(ref held);
                _ = ThreeNative.DynamicClear(bridge.DangerousGetHandle());
            }
            finally
            {
                if (held) bridge.DangerousRelease();
            }
        }
        _tickets = false;
        bool retire = false;
        foreach (DynamicSlot d in _dynamic)
        {
            TextureSlot slot = d.Slot;
            if (d.Candidate > 0)
            {
                ReleaseWork(d.Candidate, notify: false);
                d.Candidate = 0;
            }
            if (d.Index >= 0)
            {
                if (success && Renderer?.Writer.EnvironmentResult(d.Index) == 1)
                {
                    TextureBudget.Count(slot, TextureBudget.BytesOf(d.Pixels.Width, d.Pixels.Height, 4, (d.Pixels.Flags & ThreeAbi.TexfGenerateMipmaps) != 0));
                    slot.Resident = true;
                    slot.Version = d.Version;
                    slot.Pixels = d.Pixels;
                    slot.OverBudget = false;
                    d.Retry = false;
                    if (slot.Target is VideoTexture video)
                    {
                        video.OnFramePublished(d.StagedSeek);
                        if (d.Imported) video.ZeroCopyImportCount++;
                        if (video.Width != d.Pixels.Width || video.Height != d.Pixels.Height)
                            video.Image = new TextureImage(d.Pixels.Width, d.Pixels.Height);
                    }
                }
                else if (slot.Target is VideoTexture { IsDisposed: false } pending)
                {
                    if (!d.Retry && !(d.AttachedThisFrame && !success))
                    {
                        d.Retry = true;
                        pending.Player.NotifySurfacePurged();
                        if (Renderer?.View?.FrameLoop != FrameLoop.Never) RequestRedraw();
                    }
                }
                d.Index = -1;
            }
            if (d.Active && (success ? slot.FrameStamp != Frame : d.AttachedThisFrame))
            {
                if (slot.Target is VideoTexture removed) removed.Suspend();
                // A failed first stage has work bytes but no resident image for ordinary LRU eviction.
                retire |= !slot.Resident && d.Scratch != 0;
                d.Active = false;
            }
            d.AttachedThisFrame = false;
            retire |= slot.LiveIndex < 0 || slot.Target is null or { IsDisposed: true };
        }
        if (retire) RetireBridge();
    }

    private void RetireBridge()
    {
        _bridge?.Dispose();
        _bridge = null;
        _canvas?.Dispose();
        _canvas = null;
        ReleaseWork(_canvasBytes + _pathBytes + _inputBytes);
        _canvasBytes = _pathBytes = _inputBytes = 0;
        _rawWidth = _rawHeight = 0;
        for (int i = _dynamic.Count - 1; i >= 0; --i)
        {
            DynamicSlot d = _dynamic[i];
            ReleaseWork(d.Scratch + d.Candidate);
            d.Scratch = d.Candidate = 0;
            if (d.Slot.LiveIndex < 0 || d.Slot.Target is null or { IsDisposed: true })
            {
                if (d.Active && d.Slot.Target is VideoTexture video) video.Suspend();
                _dynamic.RemoveAt(i);
            }
        }
    }

    internal void PurgeDynamic()
    {
        if (_dynamic.Count == 0 && _bridge is null) return;
        SuspendVideo();
        RetireBridge();
        _dynamic.Clear();
        _tickets = false;
    }
}
