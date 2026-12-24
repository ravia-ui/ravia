// Ported from three.js r186 (src/renderers/common/Renderer.js getMaxAnisotropy), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia additions (plan m10b F2b D7/D10): the process texture budget, purge and the texture-ready redraw.
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    /// <summary>
    /// Process-wide cap on the GPU bytes of all renderers' textures (plan F2b D10, Ravia addition). Default 256 MiB,
    /// 96 MiB on iOS/Android; last write wins. Before an upload that would exceed it, the least recently used
    /// textures not drawn for 120 renders are released (in any renderer); if still over, the upload is skipped and
    /// the texture samples a 1 × 1 default (<see cref="RendererMemoryInfo.TexturesOverBudget"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public static long MaxTextureBytes
    {
        get => TextureBudget.MaxBytes;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            TextureBudget.MaxBytes = value;
        }
    }

    /// <summary>Raised on the UI thread when a texture this renderer drew while loading became ready (plan D7).</summary>
    internal event Action<WebGPURenderer>? TextureReady;

    /// <summary>The highest anisotropy the renderer applies (three.js <c>getMaxAnisotropy</c>; 16 on WebGPU).</summary>
    /// <returns>16.</returns>
    public int GetMaxAnisotropy() => ThreeAbi.MaxAnisotropy;

    /// <summary>
    /// Drops every GPU texture of this renderer (Ravia addition, plan F2b D10) and asks for a frame, so a
    /// <c>Demand</c> <c>&lt;ThreeCanvas&gt;</c> renders again and the drawn textures re-upload lazily: data textures re-stage
    /// their array, loaded textures re-read and re-decode their image. <c>&lt;ThreeCanvas&gt;</c> and <c>&lt;ThreeView&gt;</c>
    /// also purge when the app is backgrounded or memory is critical, without a frame then (the textures come back at
    /// the next frame, or when the app returns to <see cref="AppLifecycleState.Active"/>).
    /// </summary>
    public void PurgeTextures() => PurgeTextures(redraw: true);

    /// <summary>
    /// Whether a lifecycle / memory purge dropped textures without asking for a frame (cleared by the redraw on
    /// <see cref="AppLifecycleState.Active"/>).
    /// </summary>
    internal bool PurgedWithoutRedraw { get; set; }

    /// <summary>Purges every GPU texture; <paramref name="redraw"/> asks for a frame (explicit calls only).</summary>
    internal void PurgeTextures(bool redraw)
    {
        RequireOutsideRender();
        if (_disposed)
        {
            return;
        }

        if (_native?.PurgeTextures() == ThreeNativeStatus.Ok) RefreshRenderInfo();
        _tracker.PurgeDynamic();
        _tracker.PurgeGenerated();
        _tracker.PurgeTextures();
        Info.Memory.Textures = 0;
        Info.Memory.TextureBytes = 0;
        Info.Memory.TextureWorkBytes = _tracker.WorkBytes;
        PurgedWithoutRedraw = !redraw;
        CancelReopenWake(suspend: !redraw);
        if (redraw)
        {
            RequestRedraw();
        }
    }

    /// <summary>
    /// Raised on the UI thread when the renderer must render again for its textures (another renderer evicted one of
    /// them, or budget bytes were freed for a skipped upload). <c>&lt;ThreeCanvas&gt;</c> forwards it to <c>Invalidate</c>.
    /// </summary>
    internal event Action<WebGPURenderer>? RedrawRequested;

    /// <summary>Asks the canvas state (or the view) to render again: cross-renderer eviction, freed budget, purge.</summary>
    internal void RequestRedraw()
    {
        if (_disposed)
        {
            return;
        }

        if (RedrawRequested is { } handler)
        {
            handler(this);
        }
        else
        {
            View?.Invalidate();
        }
    }

    /// <summary>One weak reference for everything that waits on this renderer (UI thread).</summary>
    internal WeakReference<WebGPURenderer> Weak => field ??= new(this);

    /// <summary>
    /// A decode this renderer waits on finished without a UI-thread context (any thread): wakes the view, which
    /// re-renders the last scene at its next frame; that render applies the result and raises the texture-ready redraw.
    /// </summary>
    internal void WakeFromAnyThread()
    {
        if (!_disposed)
        {
            View?.InvalidateFromAnyThread();
        }
    }

    /// <summary>A texture this renderer drew while loading is ready: raise <see cref="TextureReady"/> or redraw the view.</summary>
    internal void OnTextureReady()
    {
        if (_disposed)
        {
            return;
        }

        if (TextureReady is { } handler)
        {
            handler(this);
        }
        else
        {
            // A plain <ThreeView>: re-render the last scene at its next frame.
            View?.Invalidate();
        }
    }

    private void ApplyTextureState(in RaviaThreeInfo info)
    {
        Info.Memory.TextureWorkBytes = _tracker.WorkBytes;
        bool overBudget = _tracker.TexturesOverBudget;
        Info.Memory.TexturesOverBudget = overBudget;
        Info.Flags = info.Flags | (overBudget ? ThreeAbi.InfoTexturesOverBudget : 0);
    }
}
