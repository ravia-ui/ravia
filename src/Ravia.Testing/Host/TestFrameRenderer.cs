using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Lazy, resizable <see cref="IFrameRenderer"/> bridging <see cref="RaviaGpuContext"/> (fast layout-only mode)
/// and <see cref="RaviaHeadlessRenderer"/> (on-demand <c>Rgba8Unorm</c> GPU readback) with a reusable
/// unmanaged <see cref="NativeMemory"/> slab so steady-state GPU frames allocate <c>0 B</c> on the managed heap.
/// </summary>
internal sealed unsafe class TestFrameRenderer : IFrameRenderer, IDisposable
{
    private readonly RaviaGpuContext _context;
    private readonly ulong _maxImageCacheBytes;
    private readonly ulong _maxViewportBytes;
    private readonly ulong _maxVideoBytes;

    private RaviaHeadlessRenderer? _headless;
    private GpuViewportManager? _viewportManager;
    private VideoManager? _videoManager;
    private uint _physicalWidth;
    private uint _physicalHeight;
    private ThemePalette _activePalette;
    private bool _hasPalette;
    private bool _hasValidReadback;
    private bool _disposed;

    private byte* _readbackPtr;
    private int _readbackCapacity;
    private TestFxOverrideState _fxOverride;
    private (float TimeSeconds, float Seed)[]? _fxRestoreScratch;
    private int _lastAppliedFxPatchedCount;
    private float _lastAppliedFxTimeSeconds;
    private float _lastAppliedFxSeed;

    public TestFrameRenderer(
        RaviaGpuContext context,
        uint physicalWidth,
        uint physicalHeight,
        in ThemePalette initialPalette,
        ulong maxImageCacheBytes,
        ulong maxViewportBytes,
        ulong maxVideoBytes)
    {
        _context = context;
        _physicalWidth = Math.Max(1u, physicalWidth);
        _physicalHeight = Math.Max(1u, physicalHeight);
        _activePalette = initialPalette;
        _hasPalette = true;
        _maxImageCacheBytes = maxImageCacheBytes;
        _maxViewportBytes = maxViewportBytes;
        _maxVideoBytes = maxVideoBytes;
    }

    public bool IsGpuActive => _headless is not null;

    public bool HasValidReadback => _hasValidReadback && _headless is not null;

    public uint PhysicalWidth => _physicalWidth;

    public uint PhysicalHeight => _physicalHeight;

    public RaviaHeadlessRenderer? CurrentHeadless => _headless;

    public int LastAppliedFxPatchedCount => _lastAppliedFxPatchedCount;

    public float LastAppliedFxTimeSeconds => _lastAppliedFxTimeSeconds;

    public float LastAppliedFxSeed => _lastAppliedFxSeed;

    public void SetFxOverride(in TestFxOverrideState state) => _fxOverride = state;

    public void ClearFxOverride() => _fxOverride = default;

    public void InvalidateReadback() => _hasValidReadback = false;

    public void AttachResourceManagers(GpuViewportManager? viewports, VideoManager? videos)
    {
        _viewportManager = viewports;
        _videoManager = videos;
    }

    /// <summary>
    /// Dynamically routes GPU image cache trims to whichever <see cref="RaviaHeadlessRenderer"/> is currently active
    /// (safe no-op in layout-only mode; never captures a disposed renderer across resizes).
    /// </summary>
    public void TrimImageCache(bool aggressive)
    {
        if (!_disposed && _headless is not null)
        {
            _headless.TrimImageCache(_context, aggressive);
        }
    }

    /// <summary>
    /// Lazily activates <see cref="RaviaHeadlessRenderer"/> (or recreates it if dimensions changed),
    /// returning <c>true</c> in <paramref name="newlyActivated"/> when the caller must force a dirty full render
    /// to prepare <c>&lt;GpuViewport&gt;</c> and <c>&lt;Video&gt;</c> native handles.
    /// </summary>
    public void EnsureGpuRenderer(out bool newlyActivated)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_headless is not null &&
            _headless.Width == _physicalWidth &&
            _headless.Height == _physicalHeight)
        {
            newlyActivated = false;
            return;
        }

        RecreateHeadlessRenderer(_physicalWidth, _physicalHeight);
        newlyActivated = true;
    }

    public RgbaImage CopyReadbackImage()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_headless is null || !_hasValidReadback || _readbackPtr == null)
        {
            throw new InvalidOperationException("No valid GPU readback frame is available.");
        }

        int byteCount = _headless.RequiredBufferLength;
        byte[] managed = new byte[byteCount];
        new ReadOnlySpan<byte>(_readbackPtr, byteCount).CopyTo(managed);
        return new RgbaImage((int)_headless.Width, (int)_headless.Height, managed);
    }

    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint nextW = Math.Max(1u, physicalWidth);
        uint nextH = Math.Max(1u, physicalHeight);
        if (nextW == _physicalWidth && nextH == _physicalHeight)
        {
            return;
        }

        _physicalWidth = nextW;
        _physicalHeight = nextH;
        _hasValidReadback = false;

        if (_headless is not null)
        {
            RecreateHeadlessRenderer(nextW, nextH);
        }
    }

    public void SetTheme(in ThemePalette palette)
    {
        _activePalette = palette;
        _hasPalette = true;
    }

    public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int restoreCount = ApplyDeterministicFxOverride(arena);
        try
        {
            if (_headless is null)
            {
                _context.ComputeLayout(arena);
                cachedFrameGeneration = 0;
                return new RaviaRenderStats(0u, arena.NodeCount, 0u, 0u);
            }

            Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
            RaviaRenderStats stats = _hasPalette
                ? _headless.RenderFrame(_context, arena, in _activePalette, out cachedFrameGeneration, readback)
                : _headless.RenderFrame(_context, arena, out cachedFrameGeneration, readback);
            _hasValidReadback = true;
            return stats;
        }
        finally
        {
            if (restoreCount > 0)
            {
                RestoreDeterministicFxOverride(arena, restoreCount);
            }
        }
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _activePalette = palette;
        _hasPalette = true;
        return RenderFrame(arena, out cachedFrameGeneration);
    }

    public bool ComputeLayoutOnly(FrameArena arena)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.ComputeLayout(arena);
        return true;
    }

    public RaviaRenderStats RedrawCached()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_headless is null)
        {
            return default;
        }

        Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
        RaviaRenderStats stats = _headless.SetThemeAndRedraw(in _activePalette, readback);
        _hasValidReadback = true;
        return stats;
    }

    public bool TryRedrawCached(out RaviaRenderStats stats) =>
        TryRedrawCachedCore(checkGeneration: false, expectedFrameGeneration: 0, out stats);

    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
        TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, out stats);

    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
    {
        _activePalette = palette;
        _hasPalette = true;
        return TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, out stats);
    }

    public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        physicalWidth = _physicalWidth;
        physicalHeight = _physicalHeight;
    }

    public RaviaStatus TryCaptureRgba8(
        Span<byte> rgbaOutput,
        out uint physicalWidth,
        out uint physicalHeight,
        out RaviaRenderStats stats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureGpuRenderer(out bool newlyActivated);
        physicalWidth = _physicalWidth;
        physicalHeight = _physicalHeight;
        stats = default;

        if (newlyActivated || _headless is null || !_hasValidReadback || _readbackPtr == null)
        {
            return RaviaStatus.CacheInvalidated;
        }

        int required = _headless.RequiredBufferLength;
        if (rgbaOutput.Length < required)
        {
            return RaviaStatus.OutOfMemory;
        }

        new ReadOnlySpan<byte>(_readbackPtr, required).CopyTo(rgbaOutput);
        return RaviaStatus.Ok;
    }

    private bool TryRedrawCachedCore(bool checkGeneration, long expectedFrameGeneration, out RaviaRenderStats stats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_headless is null)
        {
            stats = default;
            return true;
        }

        Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
        bool ok = checkGeneration
            ? _headless.TrySetThemeAndRedraw(in _activePalette, expectedFrameGeneration, out stats, readback)
            : _headless.TrySetThemeAndRedraw(in _activePalette, out stats, readback);
        if (ok)
        {
            _hasValidReadback = true;
        }

        return ok;
    }

    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        if (_disposed || _headless is null)
        {
            stats = default;
            return false;
        }

        stats = _headless.GetImageCacheStats();
        return true;
    }

    private void RecreateHeadlessRenderer(uint width, uint height)
    {
        RaviaHeadlessRenderer? old = _headless;
        RaviaHeadlessRenderer next = new(width, height);
        try
        {
            next.SetImageCacheBudget(_maxImageCacheBytes);
            next.SetViewportBudget(_maxViewportBytes);
            next.SetVideoBudget(_maxVideoBytes);
            _ = GetReadbackSpan(next.RequiredBufferLength);

            _viewportManager?.RebindBackend(next);
            _videoManager?.RebindBackend(next);
            _headless = next;
            _hasValidReadback = false;
        }
        catch
        {
            _viewportManager?.RebindBackend(old);
            _videoManager?.RebindBackend(old);
            next.Dispose();
            throw;
        }

        if (old is not null)
        {
            old.Dispose();
            _viewportManager?.NotifyBackendDisposed(old);
        }
    }

    private int ApplyDeterministicFxOverride(FrameArena arena)
    {
        if (!_fxOverride.Active)
        {
            return 0;
        }

        FramePacket packet = arena.BuildPacket();
        int count = Math.Min((int)packet.FxDescriptorCount, FrameArena.MaxFxDescriptors);
        if (count <= 0 || packet.FxDescriptors == null)
        {
            _lastAppliedFxPatchedCount = 0;
            return 0;
        }

        _fxRestoreScratch ??= new (float TimeSeconds, float Seed)[FrameArena.MaxFxDescriptors];
        int patched = 0;
        for (int i = 0; i < count; i++)
        {
            GpuFxDescriptor* desc = packet.FxDescriptors + i;
            _fxRestoreScratch[i] = (desc->TimeSeconds, desc->Seed);

            bool touched = false;
            if (_fxOverride.OverrideTime &&
                ((desc->Flags & GpuFxFlags.TimeAnimated) != 0 || IsTimeVaryingFxKind(desc->Kind)))
            {
                desc->TimeSeconds = _fxOverride.TimeSeconds;
                touched = true;
            }

            // Preserve Seed on LiquidGlass/FlutedGlass because Seed packs grainIntensity ([0, 1]).
            if (_fxOverride.OverrideSeed &&
                desc->Kind is not (GpuFxKind.None or GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass))
            {
                desc->Seed = _fxOverride.Seed;
                touched = true;
            }

            if (touched)
            {
                patched++;
            }
        }

        _lastAppliedFxPatchedCount = patched;
        _lastAppliedFxTimeSeconds = _fxOverride.TimeSeconds;
        _lastAppliedFxSeed = _fxOverride.Seed;
        return count;
    }

    private void RestoreDeterministicFxOverride(FrameArena arena, int count)
    {
        if (_fxRestoreScratch is null || count <= 0)
        {
            return;
        }

        FramePacket packet = arena.BuildPacket();
        int safeCount = Math.Min(count, Math.Min((int)packet.FxDescriptorCount, _fxRestoreScratch.Length));
        if (packet.FxDescriptors == null)
        {
            return;
        }

        for (int i = 0; i < safeCount; i++)
        {
            GpuFxDescriptor* desc = packet.FxDescriptors + i;
            (float origTime, float origSeed) = _fxRestoreScratch[i];
            desc->TimeSeconds = origTime;
            desc->Seed = origSeed;
        }
    }

    internal static bool IsTimeVaryingFxKind(GpuFxKind kind) =>
        kind is GpuFxKind.Shimmer or GpuFxKind.BorderBeam
        || ((byte)kind >= (byte)GpuFxKind.LiquidMetal
            && (byte)kind <= (byte)GpuFxKind.Sparkles
            && kind is not (GpuFxKind.Halftone or GpuFxKind.Plastic));

    private Span<byte> GetReadbackSpan(int requiredBytes)
    {
        if (_readbackPtr == null || _readbackCapacity < requiredBytes)
        {
            byte* nextPtr = (byte*)NativeMemory.Alloc((nuint)requiredBytes);
            if (_readbackPtr != null)
            {
                NativeMemory.Free(_readbackPtr);
            }

            _readbackPtr = nextPtr;
            _readbackCapacity = requiredBytes;
        }

        return new Span<byte>(_readbackPtr, requiredBytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RaviaHeadlessRenderer? old = _headless;
        _headless = null;
        _hasValidReadback = false;

        try
        {
            _viewportManager?.RebindBackend(null);
            _videoManager?.RebindBackend(null);
        }
        finally
        {
            if (old is not null)
            {
                old.Dispose();
                _viewportManager?.NotifyBackendDisposed(old);
            }

            if (_readbackPtr != null)
            {
                NativeMemory.Free(_readbackPtr);
                _readbackPtr = null;
                _readbackCapacity = 0;
            }
        }
    }
}
