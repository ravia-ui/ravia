namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Maximum number of <see cref="GpuFxDescriptor"/> entries per half-arena (<c>256 × 64 B = 16,384 B</c>).</summary>
    public const int MaxFxDescriptors = 256;

    /// <summary>Maximum number of <see cref="InnerShadow"/> entries per half-arena (<c>256 × 24 B = 6,144 B</c>).</summary>
    public const int MaxInnerShadows = 256;

    /// <summary>Maximum number of <see cref="LightSceneDesc"/> entries per half-arena (<c>16 × 32 B = 512 B</c>).</summary>
    public const int MaxLightScenes = 16;

    /// <summary>Maximum number of <see cref="LightSource"/> entries per half-arena (<c>64 × 48 B = 3,072 B</c>).</summary>
    public const int MaxLightSources = 64;

    /// <summary>Maximum number of <see cref="LightOccluder"/> entries per half-arena (<c>256 × 32 B = 8,192 B</c>).</summary>
    public const int MaxLightOccluders = 256;

    /// <summary>Byte offset of <see cref="GpuFxDescriptor"/> storage (<c>1,744,384</c>, 64 B aligned).</summary>
    public const int FxDescriptorsSectionOffset = NodeLayoutExtsSectionOffset + NodeLayoutExtsSectionBytes;

    /// <summary>Reserved byte span of <see cref="GpuFxDescriptor"/> storage (<c>16,384 B</c>, 64 B aligned).</summary>
    public const int FxDescriptorsSectionBytes = MaxFxDescriptors * 64;

    /// <summary>Byte offset of <see cref="InnerShadow"/> storage (<c>1,760,768</c>, 64 B aligned).</summary>
    public const int InnerShadowsSectionOffset = FxDescriptorsSectionOffset + FxDescriptorsSectionBytes;

    /// <summary>Reserved byte span of <see cref="InnerShadow"/> storage (<c>6,144 B</c>, 64 B aligned).</summary>
    public const int InnerShadowsSectionBytes = MaxInnerShadows * 24;

    /// <summary>Byte offset of <see cref="LightSceneDesc"/> storage (<c>1,766,912</c>, 64 B aligned).</summary>
    public const int LightScenesSectionOffset = InnerShadowsSectionOffset + InnerShadowsSectionBytes;

    /// <summary>Reserved byte span of <see cref="LightSceneDesc"/> storage (<c>512 B</c>, 64 B aligned).</summary>
    public const int LightScenesSectionBytes = MaxLightScenes * 32;

    /// <summary>Byte offset of <see cref="LightSource"/> storage (<c>1,767,424</c>, 64 B aligned).</summary>
    public const int LightSourcesSectionOffset = LightScenesSectionOffset + LightScenesSectionBytes;

    /// <summary>Reserved byte span of <see cref="LightSource"/> storage (<c>3,072 B</c>, 64 B aligned).</summary>
    public const int LightSourcesSectionBytes = MaxLightSources * 48;

    /// <summary>Byte offset of <see cref="LightOccluder"/> storage (<c>1,770,496</c>, 64 B aligned).</summary>
    public const int LightOccludersSectionOffset = LightSourcesSectionOffset + LightSourcesSectionBytes;

    /// <summary>Reserved byte span of <see cref="LightOccluder"/> storage (<c>8,192 B</c>, 64 B aligned).</summary>
    public const int LightOccludersSectionBytes = MaxLightOccluders * 32;

    private uint _fxDescriptorCount;
    private uint _innerShadowCount;
    private uint _lightSceneCount;
    private uint _lightSourceCount;
    private uint _lightOccluderCount;

    private uint _previousFxDescriptorCount;
    private uint _previousInnerShadowCount;
    private uint _previousLightSceneCount;
    private uint _previousLightSourceCount;
    private uint _previousLightOccluderCount;

    private RenderCapabilities _activeCapabilities = RenderCapabilities.AllGpu;
    private uint _capabilitiesEpoch = 1u;

    /// <summary>Number of populated <see cref="GpuFxDescriptor"/> entries in the active frame.</summary>
    public uint FxDescriptorCount => _fxDescriptorCount;

    /// <summary>Number of populated <see cref="InnerShadow"/> entries in the active frame.</summary>
    public uint InnerShadowCount => _innerShadowCount;

    /// <summary>Number of populated <see cref="LightSceneDesc"/> entries in the active frame.</summary>
    public uint LightSceneCount => _lightSceneCount;

    /// <summary>Number of populated <see cref="LightSource"/> entries in the active frame.</summary>
    public uint LightSourceCount => _lightSourceCount;

    /// <summary>Number of populated <see cref="LightOccluder"/> entries in the active frame.</summary>
    public uint LightOccluderCount => _lightOccluderCount;

    /// <summary>Number of <see cref="GpuFxDescriptor"/> entries preserved in the previous half-arena.</summary>
    public uint PreviousFxDescriptorCount => _previousFxDescriptorCount;

    /// <summary>Number of <see cref="InnerShadow"/> entries preserved in the previous half-arena.</summary>
    public uint PreviousInnerShadowCount => _previousInnerShadowCount;

    /// <summary>Number of <see cref="LightSceneDesc"/> entries preserved in the previous half-arena.</summary>
    public uint PreviousLightSceneCount => _previousLightSceneCount;

    /// <summary>Number of <see cref="LightSource"/> entries preserved in the previous half-arena.</summary>
    public uint PreviousLightSourceCount => _previousLightSourceCount;

    /// <summary>Number of <see cref="LightOccluder"/> entries preserved in the previous half-arena.</summary>
    public uint PreviousLightOccluderCount => _previousLightOccluderCount;

    /// <summary>Active GPU/host rendering capabilities reported for this arena (defaults to <see cref="RenderCapabilities.AllGpu"/>).</summary>
    public RenderCapabilities ActiveCapabilities => _activeCapabilities;

    /// <summary>Monotonic non-zero epoch incremented whenever <see cref="ActiveCapabilities"/> changes (invalidates memoized FX/material subtrees).</summary>
    public uint CapabilitiesEpoch => _capabilitiesEpoch;

    /// <summary>
    /// Updates <see cref="ActiveCapabilities"/> and bumps <see cref="CapabilitiesEpoch"/> when changed (0 B GC).
    /// </summary>
    /// <remarks>
    /// In demand-driven hosted apps, prefer <c>FrameLoopController.SetRenderCapabilities</c> so an idle
    /// frame loop is marked dirty and schedules a re-render automatically.
    /// </remarks>
    public void SetRenderCapabilities(RenderCapabilities capabilities)
    {
        RenderCapabilities sanitized = capabilities & RenderCapabilities.AllGpu;
        if (_activeCapabilities == sanitized)
        {
            return;
        }

        _activeCapabilities = sanitized;
        _capabilitiesEpoch = NextNonZeroEpoch(_capabilitiesEpoch);
    }

    /// <summary>Read-only span over active <see cref="GpuFxDescriptor"/> entries.</summary>
    public ReadOnlySpan<GpuFxDescriptor> ActiveFxDescriptors
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<GpuFxDescriptor>(GetActiveFxDescriptorsPointer(), (int)_fxDescriptorCount);
        }
    }

    /// <summary>Read-only span over active <see cref="InnerShadow"/> entries.</summary>
    public ReadOnlySpan<InnerShadow> ActiveInnerShadows
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<InnerShadow>(GetActiveInnerShadowsPointer(), (int)_innerShadowCount);
        }
    }

    /// <summary>Read-only span over active <see cref="LightSceneDesc"/> entries.</summary>
    public ReadOnlySpan<LightSceneDesc> ActiveLightScenes
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<LightSceneDesc>(GetActiveLightScenesPointer(), (int)_lightSceneCount);
        }
    }

    /// <summary>Read-only span over active <see cref="LightSource"/> entries.</summary>
    public ReadOnlySpan<LightSource> ActiveLightSources
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<LightSource>(GetActiveLightSourcesPointer(), (int)_lightSourceCount);
        }
    }

    /// <summary>Read-only span over active <see cref="LightOccluder"/> entries.</summary>
    public ReadOnlySpan<LightOccluder> ActiveLightOccluders
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<LightOccluder>(GetActiveLightOccludersPointer(), (int)_lightOccluderCount);
        }
    }

    /// <summary>Reads the contiguous <see cref="GpuFxDescriptor"/> slice attached to <paramref name="nodeIndex"/> (<c>O(1)</c>, 0 B GC).</summary>
    public ReadOnlySpan<GpuFxDescriptor> GetNodeFxDescriptors(uint nodeIndex)
    {
        if (!TryGetNodeEffect(nodeIndex, out NodeEffectExt fx) ||
            fx.FxDescriptorCount == 0 ||
            (uint)fx.FxDescriptorStart + fx.FxDescriptorCount > _fxDescriptorCount)
        {
            return ReadOnlySpan<GpuFxDescriptor>.Empty;
        }

        return new ReadOnlySpan<GpuFxDescriptor>(GetActiveFxDescriptorsPointer() + fx.FxDescriptorStart, fx.FxDescriptorCount);
    }

    /// <summary>Reads the contiguous <see cref="InnerShadow"/> slice attached to <paramref name="nodeIndex"/> (<c>O(1)</c>, 0 B GC).</summary>
    public ReadOnlySpan<InnerShadow> GetNodeInnerShadows(uint nodeIndex)
    {
        if (!TryGetNodeEffect(nodeIndex, out NodeEffectExt fx) ||
            fx.InnerShadowCount == 0 ||
            (uint)fx.InnerShadowStart + fx.InnerShadowCount > _innerShadowCount)
        {
            return ReadOnlySpan<InnerShadow>.Empty;
        }

        return new ReadOnlySpan<InnerShadow>(GetActiveInnerShadowsPointer() + fx.InnerShadowStart, fx.InnerShadowCount);
    }

    /// <summary>Reads the optional <see cref="LightSceneDesc"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>, 0 B GC).</summary>
    public bool TryGetNodeLightScene(uint nodeIndex, out LightSceneDesc scene)
    {
        if (!TryGetNodeEffect(nodeIndex, out NodeEffectExt fx) ||
            fx.LightSceneIndex == 0 ||
            fx.LightSceneIndex > _lightSceneCount)
        {
            scene = default;
            return false;
        }

        scene = GetActiveLightScenesPointer()[fx.LightSceneIndex - 1];
        return true;
    }

    internal GpuFxDescriptor* GetActiveFxDescriptorsPointer() => (GpuFxDescriptor*)(GetActiveHalfBase() + FxDescriptorsSectionOffset);
    internal GpuFxDescriptor* GetPreviousFxDescriptorsPointer() => (GpuFxDescriptor*)(GetPreviousHalfBase() + FxDescriptorsSectionOffset);
    internal InnerShadow* GetActiveInnerShadowsPointer() => (InnerShadow*)(GetActiveHalfBase() + InnerShadowsSectionOffset);
    internal InnerShadow* GetPreviousInnerShadowsPointer() => (InnerShadow*)(GetPreviousHalfBase() + InnerShadowsSectionOffset);
    internal LightSceneDesc* GetActiveLightScenesPointer() => (LightSceneDesc*)(GetActiveHalfBase() + LightScenesSectionOffset);
    internal LightSceneDesc* GetPreviousLightScenesPointer() => (LightSceneDesc*)(GetPreviousHalfBase() + LightScenesSectionOffset);
    internal LightSource* GetActiveLightSourcesPointer() => (LightSource*)(GetActiveHalfBase() + LightSourcesSectionOffset);
    internal LightSource* GetPreviousLightSourcesPointer() => (LightSource*)(GetPreviousHalfBase() + LightSourcesSectionOffset);
    internal LightOccluder* GetActiveLightOccludersPointer() => (LightOccluder*)(GetActiveHalfBase() + LightOccludersSectionOffset);
    internal LightOccluder* GetPreviousLightOccludersPointer() => (LightOccluder*)(GetPreviousHalfBase() + LightOccludersSectionOffset);

    internal void SyncM13Counts(
        uint fxDescriptorCount,
        uint innerShadowCount,
        uint lightSceneCount,
        uint lightSourceCount,
        uint lightOccluderCount)
    {
        _fxDescriptorCount = fxDescriptorCount;
        _innerShadowCount = innerShadowCount;
        _lightSceneCount = lightSceneCount;
        _lightSourceCount = lightSourceCount;
        _lightOccluderCount = lightOccluderCount;
    }
}
