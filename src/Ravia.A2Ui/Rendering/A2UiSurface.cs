using System.Runtime.CompilerServices;

namespace Ravia.A2Ui;

/// <summary>
/// Non-boxing keyed event payload dispatched through <see cref="FrameBuilder.BindKeyedEvent{TArg}"/>
/// for all interactive primitives inside <see cref="A2UiSurface"/> (0 B steady-state GC).
/// </summary>
internal readonly struct A2UiDispatchKey
{
    public readonly ulong SlotKey;
    public readonly int ComponentSlot;
    public readonly int SubIndex;
    public readonly int ModalTriggerSlot;
    public readonly ulong ModalTriggerSlotKey;

    public A2UiDispatchKey(
        ulong slotKey,
        int componentSlot,
        int subIndex = 0,
        int modalTriggerSlot = -1,
        ulong modalTriggerSlotKey = 0UL)
    {
        SlotKey = slotKey;
        ComponentSlot = componentSlot;
        SubIndex = subIndex;
        ModalTriggerSlot = modalTriggerSlot;
        ModalTriggerSlotKey = modalTriggerSlotKey;
    }
}

/// <summary>
/// Zero-GC-steady-state Ravia component rendering an A2UI v1.0 surface streamed into an <see cref="A2UiSession"/>.
/// Subscribes to <see cref="A2UiSession.GetSurfaceHandle(string)"/> so it wakes automatically when
/// <c>createSurface</c> arrives after mount and resets cleanly across <c>deleteSurface</c>/recreate cycles.
/// </summary>
public sealed partial class A2UiSurface : RaviaComponent
{
    internal const uint SurfaceRootKey = 0x4132_5254u;

    internal const ushort ButtonEventSlot = 1;
    internal const ushort TabEventSlot = 2;
    internal const ushort ModalTriggerEventSlot = 3;
    internal const ushort ModalCloseEventSlot = 4;
    internal const ushort RichLinkSlotId = 5;
    internal const ushort AudioToggleEventSlot = 6;
    internal const ushort TextFieldEventSlot = 7;
    internal const ushort TextAreaEventSlot = 8;
    internal const ushort ChoiceToggleEventSlot = 9;
    internal const ushort ChoiceFilterEventSlot = 10;
    internal const ushort TimeFieldEventSlot = 11;
    internal const ushort VideoOpenEventSlot = 12;

    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onButtonClick = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleButtonClick(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onTabClick = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleTabClick(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onModalTriggerClick = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleModalTriggerClick(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onModalClose = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleModalClose(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onRichLinkClick = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleRichLinkClick(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onAudioToggle = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleAudioToggle(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onTextFieldChanged = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleTextFieldChanged(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onTextAreaChanged = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleTextAreaChanged(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onChoiceToggle = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleChoiceToggle(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onChoiceFilterChanged = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleChoiceFilterChanged(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onTimeFieldChanged = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleTimeFieldChanged(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onVideoOpenClick = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleVideoOpenClick(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onTabKeyDown = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleTabKeyDown(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onChoiceKeyDown = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleChoiceKeyDown(in key, in e);
    private static readonly KeyedEventThunk<A2UiDispatchKey> s_onModalKeyDown = static (owner, key, in e) =>
        ((A2UiSurface)owner).HandleModalKeyDown(in key, in e);

    private readonly A2UiRenderSlotCache _slotCache = new();
    private A2UiSurfaceHandle? _handle;
    private uint _lastSurfaceGeneration;
    private bool _lastRenderedIsRtl;

    /// <summary>Session owning the authoritative catalog, stream ingestion queue, and surface state.</summary>
    [Parameter]
    public A2UiSession? Session { get; set; }

    /// <summary>Identifier of the A2UI v1.0 surface to render.</summary>
    [Parameter]
    public string SurfaceId { get; set; } = string.Empty;

    /// <summary>Optional root component ID override (defaults to <c>"root"</c>).</summary>
    [Parameter]
    public string RootComponentId { get; set; } = A2UiConstants.DefaultRootComponentId;

    /// <summary>Optional host surface options (URL policy, <c>OpenUrlHandler</c>, <c>MediaAdapter</c>, <c>TestIdPrefix</c>).</summary>
    [Parameter]
    public A2UiSurfaceOptions? Options { get; set; }

    /// <summary>
    /// Optional zero-GC component-level callback invoked when UI interactions on this surface produce
    /// an outgoing <see cref="A2UiClientMessage"/> (bind without <c>@</c> in <c>.ravia</c>, e.g. <c>OnClientMessage="HandleMsg"</c>).
    /// </summary>
    [Parameter]
    public RaviaCallback<A2UiClientMessage> OnClientMessage { get; set; }

    /// <summary>Optional compile-time Tailwind <c>Class="..."</c> or runtime <see cref="StyleOverride"/> applied to the surface root container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessible name attached to the surface root container (<c>aria-label</c> on Web).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional deterministic test identifier attached to the surface root container (<c>data-testid</c> on Web).</summary>
    [Parameter]
    public string? TestId { get; set; }

    private A2UiSurfaceOptions EffectiveOptions => Options ?? Session?.Options ?? A2UiSurfaceOptions.Default;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        A2UiSurfaceHandle? next = Session is not null && !string.IsNullOrWhiteSpace(SurfaceId)
            ? Session.GetSurfaceHandle(SurfaceId)
            : null;
        if (!ReferenceEquals(_handle, next))
        {
            _slotCache.Clear();
            _lastSurfaceGeneration = next?.Generation ?? 0u;
        }

        Observe(ref _handle, next);
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (Session is not null && Session.PendingMessageCount != 0)
        {
            Session.FlushPending(suppressNotifyHandle: _handle);
        }

        A2UiSurfaceHandle? handle = _handle;
        if (handle is not null)
        {
            uint gen = handle.Generation;
            if (gen != _lastSurfaceGeneration)
            {
                _lastSurfaceGeneration = gen;
                _slotCache.Clear();
            }
        }

        _lastRenderedIsRtl = b.IsRtl;

        Style rootStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
        };
        Style.ApplyTo(ref rootStyle);

        uint surfaceRootIdx = b.OpenCol(in rootStyle, selfId.Value, SurfaceRootKey);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityRole(surfaceRootIdx, selfId.Value, SurfaceRootKey, AccessibilityRole.Group);
            b.SetAccessibilityLabel(surfaceRootIdx, selfId.Value, SurfaceRootKey, AriaLabel);
        }

        if (!string.IsNullOrEmpty(TestId))
        {
            b.SetTestId(surfaceRootIdx, selfId.Value, SurfaceRootKey, TestId);
        }

        A2UiSurfaceState? state = handle?.State;
        if (state is not null)
        {
            string rootId = string.IsNullOrEmpty(RootComponentId) ? A2UiConstants.DefaultRootComponentId : RootComponentId;
            if (state.TryGetComponentSlot(rootId, out int rootSlot))
            {
                Span<ulong> visitedBits = stackalloc ulong[32]; // 2,048 component slots, 0 B GC
                visitedBits.Clear();
                RenderComponentBySlot(
                    ref b,
                    selfId,
                    state,
                    rootSlot,
                    scopePrefix: null,
                    scopeStableHash: 0u,
                    renderDepth: 0,
                    visitedBits,
                    modalTriggerSlot: -1,
                    modalTriggerSlotKey: 0UL);
            }
        }

        b.CloseCol();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = InvokeKeyedEvent(slotId, in e);
    }

    internal void RenderComponentById(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        string? componentId,
        string? scopePrefix,
        int renderDepth,
        int modalTriggerSlot,
        ulong modalTriggerSlotKey = 0UL)
    {
        if (string.IsNullOrEmpty(componentId) || !state.TryGetComponentSlot(componentId, out int slot))
        {
            return;
        }

        Span<ulong> visitedBits = stackalloc ulong[32];
        visitedBits.Clear();
        RenderComponentBySlot(
            ref b,
            selfId,
            state,
            slot,
            scopePrefix,
            ComputeScopeHash(scopePrefix),
            renderDepth,
            visitedBits,
            modalTriggerSlot,
            modalTriggerSlotKey);
    }

    internal void RenderComponentBySlot(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        int componentSlot,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        int modalTriggerSlot,
        ulong modalTriggerSlotKey)
    {
        if (renderDepth >= state.Limits.MaxRenderDepth ||
            (uint)componentSlot >= (uint)state.ComponentCount)
        {
            return;
        }

        int wordIdx = componentSlot >> 6;
        ulong bitMask = 1UL << (componentSlot & 63);
        if ((uint)wordIdx < (uint)visitedBits.Length)
        {
            if ((visitedBits[wordIdx] & bitMask) != 0UL)
            {
                // Cycle detected in agent-supplied component graph — abort branch safely.
                return;
            }

            visitedBits[wordIdx] |= bitMask;
        }

        try
        {
            A2UiComponentRecord record = state.GetComponentBySlot(componentSlot);
            ulong slotKey = MakeSlotKey(componentSlot, scopeStableHash);
            uint stableKey = ComputeStableKey(componentSlot, scopeStableHash);
            A2UiSlotEntry slotEntry = _slotCache.GetOrCreate(slotKey);
            slotEntry.ScopePrefix = scopePrefix;

            // Refresh shared TestId / @accessibility / @checks metadata only when surface or component revision changed.
            bool cacheDirty = slotEntry.CachedSurfaceVersion != state.Version ||
                              slotEntry.CachedComponentVersion != record.Version;
            if (cacheDirty)
            {
                RefreshCommonSlotMetadata(state, record, slotEntry, scopePrefix);
            }

            switch (record.BasicKind)
            {
                case A2UiBasicComponentKind.Row:
                    RenderFlex(ref b, selfId, state, record, (A2UiFlexProps)record.Props, slotEntry, isRow: true, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.Column:
                    RenderFlex(ref b, selfId, state, record, (A2UiFlexProps)record.Props, slotEntry, isRow: false, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.List:
                    RenderList(ref b, selfId, state, record, (A2UiListProps)record.Props, slotEntry, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.Card:
                    RenderCard(ref b, selfId, state, record, (A2UiCardProps)record.Props, slotEntry, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.Tabs:
                    RenderTabs(ref b, selfId, state, record, (A2UiTabsProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.Modal:
                    RenderModal(ref b, selfId, state, record, (A2UiModalProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey);
                    break;
                case A2UiBasicComponentKind.Divider:
                    RenderDivider(ref b, selfId, record, (A2UiDividerProps)record.Props, slotEntry, stableKey);
                    break;
                case A2UiBasicComponentKind.Text:
                    RenderText(ref b, selfId, state, record, (A2UiTextProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.Image:
                    RenderImage(ref b, selfId, state, record, (A2UiImageProps)record.Props, slotEntry, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.Icon:
                    RenderIcon(ref b, selfId, state, record, (A2UiIconProps)record.Props, slotEntry, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.Video:
                    RenderVideo(ref b, selfId, state, record, (A2UiVideoProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.AudioPlayer:
                    RenderAudioPlayer(ref b, selfId, state, record, (A2UiAudioPlayerProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.Button:
                    RenderButton(ref b, selfId, state, record, (A2UiButtonProps)record.Props, slotEntry, slotKey, scopePrefix, scopeStableHash, renderDepth, visitedBits, stableKey, modalTriggerSlot, modalTriggerSlotKey);
                    break;
                case A2UiBasicComponentKind.TextField:
                    RenderTextField(ref b, selfId, state, record, (A2UiTextFieldProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.CheckBox:
                    RenderCheckBox(ref b, selfId, state, record, (A2UiCheckBoxProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.ChoicePicker:
                    RenderChoicePicker(ref b, selfId, state, record, (A2UiChoicePickerProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.Slider:
                    RenderSlider(ref b, selfId, state, record, (A2UiSliderProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                case A2UiBasicComponentKind.DateTimeInput:
                    RenderDateTimeInput(ref b, selfId, state, record, (A2UiDateTimeInputProps)record.Props, slotEntry, slotKey, cacheDirty, scopePrefix, stableKey);
                    break;
                default:
                    if (record.Binder is not null)
                    {
                        var ctx = new A2UiRenderContext(
                            this,
                            state,
                            record,
                            EffectiveOptions,
                            _slotCache,
                            slotEntry,
                            selfId,
                            stableKey,
                            scopePrefix,
                            renderDepth,
                            cacheDirty);
                        record.Binder.Render(ref b, ref ctx, record.Props);
                    }

                    break;
            }

            if (cacheDirty)
            {
                slotEntry.CachedSurfaceVersion = state.Version;
                slotEntry.CachedComponentVersion = record.Version;
            }
        }
        finally
        {
            if ((uint)wordIdx < (uint)visitedBits.Length)
            {
                visitedBits[wordIdx] &= ~bitMask;
            }
        }
    }

    private void RefreshCommonSlotMetadata(
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiSlotEntry slotEntry,
        string? scopePrefix)
    {
        A2UiSurfaceOptions opts = EffectiveOptions;
        slotEntry.CachedTestId ??= string.IsNullOrEmpty(opts.TestIdPrefix)
            ? record.Id
            : opts.TestIdPrefix + record.Id;

        var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);

        A2UiAccessibility a11y = record.Accessibility;
        if (a11y.HasAny && !a11y.Hidden)
        {
            string? lbl = !a11y.Label.IsUnset
                ? EvaluateToString(in a11y.Label, in evalCtx)
                : null;
            string? desc = !a11y.Description.IsUnset
                ? EvaluateToString(in a11y.Description, in evalCtx)
                : null;
            slotEntry.CachedA11yLabel = !string.IsNullOrEmpty(lbl) && !string.IsNullOrEmpty(desc)
                ? lbl + " — " + desc
                : !string.IsNullOrEmpty(lbl) ? lbl : desc;
        }
        else
        {
            slotEntry.CachedA11yLabel = null;
        }

        bool valid = A2UiExpressionEvaluator.EvaluateChecks(record.Checks, in evalCtx, out string? errMsg);
        slotEntry.CachedChecksValid = valid;
        slotEntry.CachedCheckError = valid ? null : errMsg;
        A2UiSlotEntry.WriteUtf8(slotEntry.CachedCheckError, ref slotEntry.CachedCheckErrorUtf8, ref slotEntry.CachedCheckErrorUtf8Length);
    }

    internal void ApplyCommonNodeMetadata(
        scoped ref FrameBuilder b,
        uint nodeIndex,
        ComponentId selfId,
        uint stableKey,
        A2UiComponentRecord record,
        A2UiSlotEntry slotEntry,
        AccessibilityStates extraStates = AccessibilityStates.None,
        byte headingLevel = 0,
        string? fallbackLabel = null)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        b.SetTestId(nodeIndex, selfId.Value, stableKey, slotEntry.CachedTestId);
        AccessibilityStates liveState = AccessibilityStates.None;
        byte effectiveHeadingLevel = headingLevel;

        if (!record.Accessibility.Hidden)
        {
            string? effectiveLabel = !string.IsNullOrEmpty(slotEntry.CachedA11yLabel)
                ? slotEntry.CachedA11yLabel
                : fallbackLabel;
            if (!string.IsNullOrEmpty(effectiveLabel))
            {
                b.SetAccessibilityLabel(nodeIndex, selfId.Value, stableKey, effectiveLabel);
            }

            if (record.Accessibility.Live != A2UiAccessibilityLive.Off)
            {
                b.SetAccessibilityRole(nodeIndex, selfId.Value, stableKey, AccessibilityRole.Status);
                effectiveHeadingLevel = 0;
                liveState = record.Accessibility.Live == A2UiAccessibilityLive.Assertive
                    ? AccessibilityStates.LiveAssertive
                    : AccessibilityStates.LivePolite;
            }
        }
        else
        {
            effectiveHeadingLevel = 0;
        }

        AccessibilityStates combinedStates = extraStates | liveState;
        if (combinedStates != AccessibilityStates.None || effectiveHeadingLevel > 0)
        {
            b.SetAccessibilityState(nodeIndex, selfId.Value, stableKey, combinedStates, effectiveHeadingLevel);
        }
    }

    internal void EmitCheckErrorIfInvalid(scoped ref FrameBuilder b, ComponentId selfId, uint stableKey, A2UiSlotEntry slotEntry)
    {
        if (slotEntry.CachedChecksValid || slotEntry.CachedCheckErrorUtf8Length == 0)
        {
            return;
        }

        Style errStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.Danger),
        };
        uint errKey = unchecked(stableKey ^ 0x4552_524Fu);
        uint errIdx = b.Text(in errStyle, slotEntry.CheckErrorUtf8Span, selfId.Value, errKey);
        b.SetAccessibilityRole(errIdx, selfId.Value, errKey, AccessibilityRole.Status);
        b.SetAccessibilityState(errIdx, selfId.Value, errKey, AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid);
    }

    internal A2UiEvalContext CreateEvalContext(A2UiSurfaceState state, string? scopePrefix, A2UiInvocationOrigin origin) =>
        new(state.DataModel, state.Catalog.Functions, state.Limits, EffectiveOptions, scopePrefix, origin, callDepth: 0);

    internal static string EvaluateToString(in A2UiDynamicValue dyn, in A2UiEvalContext ctx)
    {
        if (dyn.IsUnset)
        {
            return string.Empty;
        }

        A2UiFunctionResult res = A2UiExpressionEvaluator.Evaluate(in dyn, in ctx);
        return res.HasError || res.Value.IsNullOrUndefined ? string.Empty : res.Value.ToDisplayString();
    }

    internal uint WriteDataScalarFromUi(string targetPath, in A2UiValue value, string? scopePrefix)
    {
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || string.IsNullOrEmpty(targetPath))
        {
            return 0u;
        }

        if (state.DataModel.TrySetScalar(targetPath, in value, out _, scopePrefix))
        {
            state.BumpVersion();
            uint nextVersion = state.Version;
            Session?.NotifySurfaceChangedFromUi(state.SurfaceId);
            StateHasChanged();
            return nextVersion;
        }

        return 0u;
    }

    internal void ExecuteAction(A2UiSurfaceState state, A2UiComponentRecord record, A2UiAction? action, string? scopePrefix)
    {
        if (action is null)
        {
            return;
        }

        // Passive context for resolving action arguments (never grants UserGesture to nested expressions).
        var passiveCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
        if (action.Kind == A2UiActionKind.Event && !string.IsNullOrEmpty(action.EventName))
        {
            A2UiResolvedProperty[]? resolved = null;
            if (action.ContextArgs.Length > 0)
            {
                resolved = new A2UiResolvedProperty[action.ContextArgs.Length];
                for (int i = 0; i < action.ContextArgs.Length; i++)
                {
                    A2UiDynamicValue argVal = action.ContextArgs[i].Value;
                    A2UiFunctionResult argRes = A2UiExpressionEvaluator.Evaluate(in argVal, in passiveCtx);
                    resolved[i] = new A2UiResolvedProperty(
                        action.ContextArgs[i].Name,
                        argRes.HasError ? A2UiValue.Undefined : argRes.Value);
                }
            }

            A2UiDynamicValue userMsgDyn = action.UserMessage;
            string? userMessage = !userMsgDyn.IsUnset
                ? EvaluateToString(in userMsgDyn, in passiveCtx)
                : null;
            byte[]? snapshot = state.SendDataModel
                ? A2UiProtocolSerializer.SerializeDataModelUtf8(state.DataModel)
                : null;

            var msg = A2UiClientMessage.CreateAction(
                state.SurfaceId,
                record.Id,
                action.EventName,
                DateTimeOffset.UtcNow.ToString("O"),
                resolved,
                userMessage,
                snapshot);
            EmitSurfaceClientMessage(in msg);
        }
        else if (action.Kind == A2UiActionKind.FunctionCall && action.FunctionCall is { } call)
        {
            if (state.Catalog.Functions.TryResolve(call.CatalogId, call.Name, out IA2UiFunction? fn) &&
                fn is not null &&
                fn.Metadata.AllowedCallers != A2UiAllowedCallers.AgentOnly)
            {
                // Reserve UserGesture strictly for the top-level local action function call.
                var gestureCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.UserGesture);
                A2UiFunctionResult res = A2UiExpressionEvaluator.EvaluateCall(call, in gestureCtx);
                if (res.HasError)
                {
                    var errMsg = A2UiClientMessage.CreateError(res.Error with { SurfaceId = state.SurfaceId });
                    EmitSurfaceClientMessage(in errMsg);
                }
            }
            else if (Session is not null)
            {
                A2UiResolvedProperty[]? resolvedArgs = null;
                if (call.Args.Length > 0)
                {
                    resolvedArgs = new A2UiResolvedProperty[call.Args.Length];
                    for (int i = 0; i < call.Args.Length; i++)
                    {
                        A2UiDynamicValue argVal = call.Args[i].Value;
                        A2UiFunctionResult r = A2UiExpressionEvaluator.Evaluate(in argVal, in passiveCtx);
                        resolvedArgs[i] = new A2UiResolvedProperty(call.Args[i].Name, r.HasError ? A2UiValue.Undefined : r.Value);
                    }
                }

                _ = Session.CallAgentFunctionFromSurfaceAsync(state.SurfaceId, call, resolvedArgs, out A2UiClientMessage? emitted);
                if (emitted.HasValue)
                {
                    OnClientMessage.Invoke(emitted.Value);
                }
            }
        }
    }

    internal void EmitSurfaceClientMessage(in A2UiClientMessage message)
    {
        Session?.EmitClientMessage(in message);
        OnClientMessage.Invoke(message);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong MakeSlotKey(int componentSlot, uint scopeStableHash) =>
        ((ulong)(uint)componentSlot << 32) | scopeStableHash;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint ComputeStableKey(int componentSlot, uint scopeStableHash, uint salt = 0u)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)(componentSlot + 1)) * 16777619u;
            h = (h ^ scopeStableHash) * 16777619u;
            if (salt != 0u)
            {
                h = (h ^ salt) * 16777619u;
            }

            return h == 0u ? 1u : h;
        }
    }

    internal static uint ComputeScopeHash(string? scopePrefix)
    {
        if (string.IsNullOrEmpty(scopePrefix))
        {
            return 0u;
        }

        unchecked
        {
            uint h = 2166136261u;
            for (int i = 0; i < scopePrefix.Length; i++)
            {
                h = (h ^ scopePrefix[i]) * 16777619u;
            }

            return h == 0u ? 1u : h;
        }
    }

    internal static void ApplyWeight(ref Style style, float? weight)
    {
        if (weight.HasValue && weight.Value > 0f && float.IsFinite(weight.Value))
        {
            style.FlexGrow = weight.Value;
        }
    }
}
