namespace Ravia.Fx;

/// <summary>
/// Declarative scoped 2.5D SDF lighting container (<c>&lt;LightScene MaxOccluders="64" FollowPointer="true"&gt;</c>)
/// casting soft rounded-box penumbra shadows and specular rim highlights over its children at
/// <c>0 B</c> steady-state GC and <c>0.0%</c> idle CPU when stationary.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="MaxOccluders"/> caps explicit <see cref="SceneOccluder"/> children and <see cref="Occluders"/>
/// array entries (default <c>64</c>, clamped <c>[0, 128]</c>); setting <c>MaxOccluders="0"</c> also clears
/// <see cref="LightSceneFlags.AutoCollectChildOccluders"/>. When <see cref="AutoCollectOccluders"/> is enabled
/// and <c>MaxOccluders &gt; 0</c>, the native <c>light_pass.rs</c> renderer auto-collects descendant occluders
/// up to the ABI ceiling of <see cref="LightSceneDesc.MaxOccludersPerScene"/> (<c>128</c>).
/// </para>
/// <para>
/// When <see cref="FollowPointer"/> is enabled, the pointer light uses pointer-parking semantics (remaining
/// cleanly at the last visited pointer coordinate across child button hovers without flicker) and is
/// automatically disabled under <see cref="AccessibilityPreferences.PrefersReducedMotion"/>,
/// <see cref="AccessibilityPreferences.LowPowerMode"/>, <see cref="FrameBuilder.IsHtmlFallback"/>, or
/// disabled <see cref="RenderCapabilities.SdfLighting"/>.
/// </para>
/// </remarks>
public sealed class LightScene : RaviaComponent
{
    /// <summary>Default explicit occluder cap (<c>64</c>).</summary>
    public const int DefaultMaxOccluders = 64;

    private const uint RootKey = 0x4C54_5343u;           // 'LTSC'
    private const uint TokenCallSiteId = 0x4C54_544Bu;   // 'LTTK'
    private const uint TokenStableKey = 0x4C54_5453u;    // 'LTTS'
    private const ushort PointerSlotId = 1;
    private const float PointerMoveDeadbandPt = 0.25f;

    private readonly LightSceneCollector _collector;
    private readonly LightSceneFrameToken _tokenEven;
    private readonly LightSceneFrameToken _tokenOdd;
    private bool _useOddToken;
    private bool _hasPointer;
    private float _pointerX;
    private float _pointerY;

    /// <summary>Initializes a new <see cref="LightScene"/> with pre-allocated zero-GC collector buffers.</summary>
    public LightScene()
    {
        _collector = new LightSceneCollector();
        _tokenEven = new LightSceneFrameToken(_collector);
        _tokenOdd = new LightSceneFrameToken(_collector);
    }

    /// <summary>
    /// Maximum explicit occluders collected for this scene (<c>[0, 128]</c>, default <c>64</c>).
    /// Setting <c>0</c> disables both explicit occluders and <see cref="LightSceneFlags.AutoCollectChildOccluders"/>.
    /// </summary>
    [Parameter]
    public int MaxOccluders { get; set; } = DefaultMaxOccluders;

    /// <summary>When <c>true</c>, appends an interactive viewport-space point light tracking pointer movement (0% idle CPU when stationary).</summary>
    [Parameter]
    public bool FollowPointer { get; set; }

    /// <summary>Color token for the <see cref="FollowPointer"/> light (defaults to <see cref="ThemeColorId.Accent"/>).</summary>
    [Parameter]
    public ColorToken PointerLightColor { get; set; } = ColorToken.FromTheme(ThemeColorId.Accent);

    /// <summary>Height (<c>Z</c>) of the <see cref="FollowPointer"/> light in logical points (default <c>96 pt</c>).</summary>
    [Parameter]
    public float PointerLightZ { get; set; } = 96f;

    /// <summary>Attenuation radius of the <see cref="FollowPointer"/> light in logical points (default <c>480 pt</c>).</summary>
    [Parameter]
    public float PointerLightRadius { get; set; } = 480f;

    /// <summary>Intensity of the <see cref="FollowPointer"/> light (default <c>0.85</c>).</summary>
    [Parameter]
    public float PointerLightIntensity { get; set; } = 0.85f;

    /// <summary>Attenuation falloff exponent of the <see cref="FollowPointer"/> light (default <c>2.0</c>).</summary>
    [Parameter]
    public float PointerLightFalloff { get; set; } = 2f;

    /// <summary>Whether the <see cref="FollowPointer"/> light casts soft 2.5D SDF shadows (default <c>true</c>).</summary>
    [Parameter]
    public bool PointerLightCastsShadows { get; set; } = true;

    /// <summary>When <c>true</c> (default) and <see cref="MaxOccluders"/> &gt; 0, automatically collects visible descendant boxes as occluders.</summary>
    [Parameter]
    public bool AutoCollectOccluders { get; set; } = true;

    /// <summary>Enables soft 2.5D SDF shadow casting (default <c>true</c>).</summary>
    [Parameter]
    public bool EnableShadows { get; set; } = true;

    /// <summary>Enables post-children additive specular rim highlights (default <c>true</c>).</summary>
    [Parameter]
    public bool EnableSpecular { get; set; } = true;

    /// <summary>Clips lighting output strictly to this container's bounds (default <c>true</c>).</summary>
    [Parameter]
    public bool ClipToSceneBounds { get; set; } = true;

    /// <summary>Ambient scene illumination tint token.</summary>
    [Parameter]
    public ColorToken AmbientColor { get; set; } = ColorToken.FromHexRgba(0x94A3B8FFu);

    /// <summary>Ambient illumination intensity (<c>[0, 2]</c>, default <c>0.12</c>).</summary>
    [Parameter]
    public float AmbientIntensity { get; set; } = 0.12f;

    /// <summary>Soft-shadow penumbra softness factor (default <c>8.0</c>).</summary>
    [Parameter]
    public float ShadowSoftness { get; set; } = 8f;

    /// <summary>2D SDF sphere-trace step budget (<c>1..=32</c>, default <c>16</c>; clamped to <c>8</c> in Low Power Mode by native renderer).</summary>
    [Parameter]
    public ushort MaxSteps { get; set; } = LightSceneDesc.DefaultTraceSteps;

    /// <summary>Default 2.5D occluder elevation scale multiplier (default <c>1.0</c>).</summary>
    [Parameter]
    public float ElevationScale { get; set; } = 1f;

    /// <summary>Optional programmatic <see cref="LightSource"/> array appended alongside declarative <see cref="SceneLight"/> children.</summary>
    [Parameter]
    public LightSource[]? Lights { get; set; }

    /// <summary>Optional programmatic <see cref="LightOccluder"/> array appended alongside declarative <see cref="SceneOccluder"/> children.</summary>
    [Parameter]
    public LightOccluder[]? Occluders { get; set; }

    /// <summary>Optional opaque fallback background used when <see cref="RenderCapabilities.SdfLighting"/> is disabled and background is transparent.</summary>
    [Parameter]
    public ColorToken FallbackBackground { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessibility label attached to the light scene container.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Child content containing <see cref="SceneLight"/>, <see cref="SceneOccluder"/>, and illuminated UI elements.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        FxComponentHelpers.ReadEnvironment(ref b, out AccessibilityPreferences prefs, out RenderCapabilities caps, out bool isHtmlFallback);

        bool hasCap = (caps & RenderCapabilities.SdfLighting) != 0;
        bool highContrast = FxComponentHelpers.IsHighContrast(in prefs);
        bool effectiveHasCap = hasCap && !highContrast;
        float pointerIntensity = float.IsFinite(PointerLightIntensity)
            ? Math.Clamp(PointerLightIntensity, 0f, 8f)
            : 0f;
        bool trackPointer = FollowPointer &&
                            effectiveHasCap &&
                            pointerIntensity > 1e-4f &&
                            !isHtmlFallback &&
                            !prefs.PrefersReducedMotion &&
                            !prefs.LowPowerMode;
        if (!trackPointer)
        {
            _hasPointer = false;
        }

        Style style = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Position = PositionMode.Relative,
        };
        StyleOverride styleOverride = Style;
        if (styleOverride.HasAny)
        {
            styleOverride.ApplyTo(ref style);
        }

        if (!effectiveHasCap && !style.Background.IsVisible)
        {
            style.Background = b.ResolveFallbackFill(
                FallbackBackground,
                ColorToken.Transparent,
                ColorToken.FromTheme(ThemeColorId.Surface));
        }

        FxComponentHelpers.ApplyHighContrastBorder(ref style, in prefs);

        // Never attach InteractionFlags.Hoverable here: child buttons would steal hover and fire
        // spurious PointerLeave on LightScene. PointerMove alone delivers clean pointer-parking.
        InteractionFlags interaction = trackPointer ? InteractionFlags.PointerMove : InteractionFlags.None;
        ushort eventSlotId = trackPointer ? PointerSlotId : ElementNode.NoEventSlot;

        uint sceneNode = FxComponentHelpers.OpenStyledBox(
            ref b,
            ref style,
            in styleOverride,
            selfId.Value,
            RootKey,
            interaction,
            eventSlotId,
            applyFxPatch: effectiveHasCap);
        FxComponentHelpers.ApplyMetadata(ref b, sceneNode, selfId.Value, RootKey, AriaLabel, TestId);

        int clampedMaxOccluders = Math.Clamp(MaxOccluders, 0, LightSceneDesc.MaxOccludersPerScene);
        _collector.BeginFrame(clampedMaxOccluders);

        LightSceneFrameToken activeToken = _useOddToken ? _tokenOdd : _tokenEven;
        _useOddToken = !_useOddToken;

        using (CascadingValueScope<LightSceneFrameToken> scope =
            b.PushCascadingValue(selfId, TokenCallSiteId, TokenStableKey, in activeToken, name: null, isFixed: false))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        b.CloseBox();

        if (!effectiveHasCap || sceneNode == ElementNode.NoneIndex)
        {
            return;
        }

        LightSource[]? extraLights = Lights;
        if (extraLights is not null)
        {
            for (int i = 0; i < extraLights.Length; i++)
            {
                if (!_collector.TryAddLight(in extraLights[i]))
                {
                    break;
                }
            }
        }

        LightOccluder[]? extraOccluders = Occluders;
        if (extraOccluders is not null)
        {
            for (int i = 0; i < extraOccluders.Length; i++)
            {
                if (!_collector.TryAddOccluder(in extraOccluders[i]))
                {
                    break;
                }
            }
        }

        if (trackPointer && _hasPointer)
        {
            ColorToken pColor = PointerLightColor.IsVisible
                ? PointerLightColor
                : ColorToken.FromTheme(ThemeColorId.Accent);
            LightSource pointerLight = LightSource.Point(
                x: _pointerX,
                y: _pointerY,
                color: pColor,
                z: PointerLightZ,
                radius: PointerLightRadius,
                intensity: pointerIntensity,
                falloff: PointerLightFalloff,
                castsShadows: PointerLightCastsShadows,
                sceneLocalCoords: false);
            _ = _collector.TryAddLight(in pointerLight);
        }

        float safeAmbient = float.IsFinite(AmbientIntensity) ? Math.Clamp(AmbientIntensity, 0f, 2f) : 0f;
        if (_collector.LightCount == 0 && safeAmbient <= 1e-4f)
        {
            // Avoid consuming one of the 16 FrameArena light-scene slots for an empty scene (matches emit_m13.rs:519).
            return;
        }

        LightSceneFlags flags = LightSceneFlags.None;
        if (AutoCollectOccluders && clampedMaxOccluders > 0)
        {
            flags |= LightSceneFlags.AutoCollectChildOccluders;
        }

        if (EnableShadows)
        {
            flags |= LightSceneFlags.EnableShadows;
        }

        if (EnableSpecular)
        {
            flags |= LightSceneFlags.EnableSpecular;
        }

        if (ClipToSceneBounds)
        {
            flags |= LightSceneFlags.ClipToSceneBounds;
        }

        LightSceneDesc desc = LightSceneDesc.Default with
        {
            AmbientColor = AmbientColor,
            AmbientIntensity = safeAmbient,
            ShadowSoftness = float.IsFinite(ShadowSoftness) && ShadowSoftness >= 0f ? ShadowSoftness : 8f,
            MaxSteps = MaxSteps == 0 ? LightSceneDesc.DefaultTraceSteps : Math.Min(MaxSteps, LightSceneDesc.MaxTraceSteps),
            Flags = flags,
            ElevationScale = float.IsFinite(ElevationScale) && ElevationScale >= 0f ? ElevationScale : 1f,
        };
        b.AttachLightScene(sceneNode, in desc, _collector.Lights, _collector.Occluders);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != PointerSlotId || e.Kind != UiEventKind.PointerMove)
        {
            return;
        }

        if (!float.IsFinite(e.PointerX) || !float.IsFinite(e.PointerY))
        {
            return;
        }

        if (!_hasPointer ||
            MathF.Abs(e.PointerX - _pointerX) >= PointerMoveDeadbandPt ||
            MathF.Abs(e.PointerY - _pointerY) >= PointerMoveDeadbandPt)
        {
            _pointerX = e.PointerX;
            _pointerY = e.PointerY;
            _hasPointer = true;
            StateHasChanged();
        }
    }
}
