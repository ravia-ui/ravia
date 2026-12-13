namespace Ravia.Host.Diagnostics;

/// <summary>
/// Zero-GC per-frame CPU phase timing breakdown captured by <see cref="FrameLoopController"/> when
/// <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c> and a diagnostics session is attached.
/// </summary>
public readonly struct FramePhaseTimings : IEquatable<FramePhaseTimings>
{
    /// <summary>Elapsed milliseconds spent building the declarative component tree into <see cref="FrameArena"/>.</summary>
    public readonly double BuildMs;

    /// <summary>Elapsed milliseconds spent in pre-render Flexbox layout passes (<c>ComputeLayoutOnly</c>).</summary>
    public readonly double LayoutMs;

    /// <summary>Elapsed milliseconds spent submitting the GPU frame (<c>RenderFrame</c> or <c>TryRedrawCached</c>).</summary>
    public readonly double GpuMs;

    /// <summary>Total elapsed wall-clock CPU milliseconds for the frame step.</summary>
    public readonly double TotalMs;

    /// <summary>
    /// <c>true</c> when Flexbox layout ran inside <c>RenderFrame</c> rather than in a separate pre-render
    /// <c>ComputeLayoutOnly</c> pass (so <see cref="GpuMs"/> includes layout cost to avoid 2x layout cache thrash).
    /// </summary>
    public readonly bool LayoutIncludedInGpu;

    /// <summary>Classification of the executed frame step.</summary>
    public readonly FrameStepKind StepKind;

    /// <summary>Number of child component subtrees served from ping-pong memoization on this frame.</summary>
    public readonly int MemoHits;

    /// <summary>Number of child component subtrees that missed ping-pong memoization on this frame.</summary>
    public readonly int MemoMisses;

    /// <summary>Creates a <see cref="FramePhaseTimings"/> snapshot.</summary>
    public FramePhaseTimings(
        double buildMs,
        double layoutMs,
        double gpuMs,
        double totalMs,
        bool layoutIncludedInGpu,
        FrameStepKind stepKind,
        int memoHits,
        int memoMisses)
    {
        BuildMs = buildMs;
        LayoutMs = layoutMs;
        GpuMs = gpuMs;
        TotalMs = totalMs;
        LayoutIncludedInGpu = layoutIncludedInGpu;
        StepKind = stepKind;
        MemoHits = memoHits;
        MemoMisses = memoMisses;
    }

    /// <inheritdoc />
    public bool Equals(FramePhaseTimings other) =>
        BuildMs.Equals(other.BuildMs) &&
        LayoutMs.Equals(other.LayoutMs) &&
        GpuMs.Equals(other.GpuMs) &&
        TotalMs.Equals(other.TotalMs) &&
        LayoutIncludedInGpu == other.LayoutIncludedInGpu &&
        StepKind == other.StepKind &&
        MemoHits == other.MemoHits &&
        MemoMisses == other.MemoMisses;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FramePhaseTimings other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(BuildMs, LayoutMs, GpuMs, TotalMs, LayoutIncludedInGpu, StepKind, MemoHits, MemoMisses);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(FramePhaseTimings left, FramePhaseTimings right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(FramePhaseTimings left, FramePhaseTimings right) => !left.Equals(right);
}
