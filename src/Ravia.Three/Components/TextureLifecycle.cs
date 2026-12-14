namespace Ravia.Three;

/// <summary>
/// App lifecycle and memory pressure handling of 3D textures (plan m10b F2b D9/D10), shared by
/// <see cref="ThreeView"/> (and through it <c>&lt;ThreeCanvas&gt;</c>). UI thread.
/// </summary>
internal static class TextureLifecycle
{
    /// <summary>
    /// Background → purge the renderer's GPU textures (no frame while backgrounded); Active → redraw when a purge left
    /// textures to re-upload, and retry failed re-fetches once.
    /// </summary>
    internal static void OnLifecycleChanged(WebGPURenderer? renderer, AppLifecycleState state)
    {
        switch (state)
        {
            case AppLifecycleState.Background:
                renderer?.PurgeTextures(redraw: false);
                break;
            case AppLifecycleState.Active:
                bool purged = renderer is { PurgedWithoutRedraw: true };
                if (renderer is not null)
                {
                    renderer.PurgedWithoutRedraw = false;
                }

                // RetryFailed redraws every renderer that drew a failed texture (not only this view's).
                _ = DecodeScheduler.RetryFailed();
                if (purged)
                {
                    renderer!.RequestRedraw();
                }

                break;
        }
    }

    /// <summary>Critical → purge + free unclaimed decoded images; Warning → evict idle textures + free unclaimed images.</summary>
    internal static void OnMemoryPressure(WebGPURenderer? renderer, MemoryPressureLevel level)
    {
        switch (level)
        {
            case MemoryPressureLevel.Critical:
                // No frame: re-uploading at once would undo the relief; the textures return at the next frame.
                renderer?.PurgeTextures(redraw: false);
                _ = DecodeScheduler.ReleaseUnclaimed();
                break;
            case MemoryPressureLevel.Warning:
                _ = TextureBudget.EvictIdle();
                _ = DecodeScheduler.ReleaseUnclaimed();
                break;
        }
    }
}
