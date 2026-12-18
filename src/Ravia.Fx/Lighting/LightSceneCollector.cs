namespace Ravia.Fx;

/// <summary>
/// Per-<see cref="LightScene"/> pre-allocated zero-GC collector accumulating up to
/// <see cref="LightSceneDesc.MaxLightsPerScene"/> (<c>8</c>) lights and
/// <see cref="LightSceneDesc.MaxOccludersPerScene"/> (<c>128</c>) explicit occluders per render pass.
/// </summary>
internal sealed class LightSceneCollector
{
    private readonly LightSource[] _lights = new LightSource[LightSceneDesc.MaxLightsPerScene];
    private readonly LightOccluder[] _occluders = new LightOccluder[LightSceneDesc.MaxOccludersPerScene];
    private int _lightCount;
    private int _occluderCount;
    private int _maxOccluders = LightScene.DefaultMaxOccluders;

    internal int LightCount => _lightCount;

    internal int OccluderCount => _occluderCount;

    internal ReadOnlySpan<LightSource> Lights => _lights.AsSpan(0, _lightCount);

    internal ReadOnlySpan<LightOccluder> Occluders => _occluders.AsSpan(0, _occluderCount);

    internal void BeginFrame(int maxOccluders)
    {
        _lightCount = 0;
        _occluderCount = 0;
        _maxOccluders = Math.Clamp(maxOccluders, 0, LightSceneDesc.MaxOccludersPerScene);
    }

    internal bool TryAddLight(in LightSource source)
    {
        if (_lightCount >= LightSceneDesc.MaxLightsPerScene)
        {
            return false;
        }

        _lights[_lightCount++] = source;
        return true;
    }

    internal bool TryAddOccluder(in LightOccluder occluder)
    {
        if (_occluderCount >= _maxOccluders)
        {
            return false;
        }

        _occluders[_occluderCount++] = occluder;
        return true;
    }
}

/// <summary>
/// Reference-type cascading frame token alternated (<c>_tokenEven</c> / <c>_tokenOdd</c>) on each
/// <see cref="LightScene"/> render so declarative <see cref="SceneLight"/> and <see cref="SceneOccluder"/>
/// children re-register cleanly with <c>0</c> ghost frames, <c>0</c> Mono WASM boxing, and full
/// memoization preserved for sibling UI cards.
/// </summary>
internal sealed class LightSceneFrameToken
{
    internal LightSceneFrameToken(LightSceneCollector collector)
    {
        Collector = collector;
    }

    internal LightSceneCollector Collector { get; }
}
