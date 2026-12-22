using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private async Task<byte[]?> ProcessJsonRpcMessageAsync(ClientSession client, ReadOnlyMemory<byte> utf8Payload, CancellationToken ct)
    {
        JsonRpcRequestEnvelope? req;
        try
        {
            req = JsonSerializer.Deserialize(utf8Payload.Span, RaviaDiagnosticsJsonContext.Default.JsonRpcRequestEnvelope);
        }
        catch (JsonException ex)
        {
            return SerializeErrorResponse(null, DiagnosticsRpcErrorCodes.ParseError, "Invalid JSON: " + ex.Message);
        }

        if (req is null || string.IsNullOrWhiteSpace(req.Method))
        {
            return SerializeErrorResponse(req?.Id, DiagnosticsRpcErrorCodes.InvalidRequest, "Missing JSON-RPC 'method'.");
        }

        // JSON-RPC 2.0 notifications have no 'id' member and produce no reply.
        bool isNotification = req.Id is null;

        // Subscribe / unsubscribe do not touch the UI thread and bypass _rpcLock so long-running
        // driver gestures or waitForSettled calls from another client never block IDE event subscriptions.
        if (string.Equals(req.Method, "diagnostics.subscribe", StringComparison.Ordinal) ||
            string.Equals(req.Method, "diagnostics.unsubscribe", StringComparison.Ordinal))
        {
            try
            {
                JsonElement subResult = string.Equals(req.Method, "diagnostics.subscribe", StringComparison.Ordinal)
                    ? HandleSubscribeRpc(client, req.Params)
                    : HandleUnsubscribeRpc(client, req.Params);
                if (isNotification)
                {
                    return null;
                }

                var subResp = new JsonRpcResponseEnvelope { Id = req.Id, Result = subResult };
                return JsonSerializer.SerializeToUtf8Bytes(subResp, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
            }
            catch (RaviaRpcDispatchException rpcEx)
            {
                return isNotification ? null : SerializeErrorResponse(req.Id, rpcEx.Code, rpcEx.Message);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.InvalidParams, ex.Message);
            }
        }

        // Frame timing and network request ring-buffer reads are lock-protected and served directly
        // off the UI thread so IDE polling never contends with UI frames or long-running driver calls.
        try
        {
            if (TryHandleOffUiProfilerOrNetworkRpc(req.Method, req.Params, out JsonElement offUiResult))
            {
                if (isNotification)
                {
                    return null;
                }

                var fastResp = new JsonRpcResponseEnvelope { Id = req.Id, Result = offUiResult };
                return JsonSerializer.SerializeToUtf8Bytes(fastResp, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.InvalidParams, ex.Message);
        }

        await _rpcLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            JsonElement resultElement = await DispatchRpcMethodAsync(req.Method, req.Params, ct).ConfigureAwait(false);
            if (isNotification)
            {
                return null;
            }

            var response = new JsonRpcResponseEnvelope
            {
                Id = req.Id,
                Result = resultElement,
            };
            return JsonSerializer.SerializeToUtf8Bytes(response, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
        }
        catch (RaviaRpcDispatchException rpcEx)
        {
            return isNotification ? null : SerializeErrorResponse(req.Id, rpcEx.Code, rpcEx.Message);
        }
        catch (RaviaAssertionException assertEx)
        {
            return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.AssertionFailed, assertEx.Message);
        }
        catch (NotSupportedException notSupEx)
        {
            return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.NotSupported, notSupEx.Message);
        }
        catch (ArgumentException argEx)
        {
            return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.InvalidParams, argEx.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RecordRuntimeError(ex, req.Method);
            return isNotification ? null : SerializeErrorResponse(req.Id, DiagnosticsRpcErrorCodes.InternalError, ex.Message);
        }
        finally
        {
            _rpcLock.Release();
        }
    }

    private async Task<JsonElement> DispatchRpcMethodAsync(string method, JsonElement? rawParams, CancellationToken ct)
    {
        switch (method)
        {
            case "diagnostics.getServerInfo":
                return await RunOnUiAsync(() => ToElement(BuildServerInfo(), RaviaDiagnosticsJsonContext.Default.DiagnosticsServerInfo), ct).ConfigureAwait(false);

            case "diagnostics.inspectElement":
                {
                    RpcTargetParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcTargetParams);
                    DiagnosticsElementInspection? info = await RunOnUiAsync(() => InspectElementOnUi(p.Target), ct).ConfigureAwait(false);
                    return ToNullableElement(info, RaviaDiagnosticsJsonContext.Default.DiagnosticsElementInspection);
                }

            case "diagnostics.getDuplicateTarget":
                return await HandleGetDuplicateTargetRpcAsync(ct).ConfigureAwait(false);

            case "diagnostics.setOverlay":
                {
                    DiagnosticsOverlayOptions opts = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.DiagnosticsOverlayOptions);
                    bool preservePerfPill = rawParams is not { ValueKind: JsonValueKind.Object } pObj ||
                        !pObj.TryGetProperty("showPerfPill", out JsonElement ppEl) ||
                        ppEl.ValueKind == JsonValueKind.Null;
                    bool preserveDevMenu = rawParams is not { ValueKind: JsonValueKind.Object } dObj ||
                        !dObj.TryGetProperty("showDevMenu", out JsonElement dmEl) ||
                        dmEl.ValueKind == JsonValueKind.Null;
                    await RunOnUiAsync(() => ApplyOverlayOptionsOnUi(opts, preservePerfPill, preserveDevMenu), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "diagnostics.setStyleOverride":
                {
                    RpcSetStyleOverrideParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcSetStyleOverrideParams);
                    if (!TailwindStylePatchParser.TryParse(p.Patch, out StyleOverride styleOverride, out string? parseError))
                    {
                        throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, parseError ?? "Invalid style patch.");
                    }

                    await RunOnUiAsync(() => ApplyStyleOverrideOnUi(p.Target, p.Patch, in styleOverride), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "diagnostics.clearStyleOverride":
                {
                    RpcTargetParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcTargetParams);
                    await RunOnUiAsync(() => ClearStyleOverrideOnUi(p.Target), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "diagnostics.clearAllStyleOverrides":
                {
                    int cleared = await RunOnUiAsync(ClearAllStyleOverridesOnUi, ct).ConfigureAwait(false);
                    return ToElement(new RpcClearStyleOverridesResult(cleared), RaviaDiagnosticsJsonContext.Default.RpcClearStyleOverridesResult);
                }

            case "diagnostics.listActiveOverrides":
                {
                    DiagnosticsActiveOverrideInfo[] list = await RunOnUiAsync(ListActiveOverridesOnUi, ct).ConfigureAwait(false);
                    return ToElement(new RpcListActiveOverridesResult(list), RaviaDiagnosticsJsonContext.Default.RpcListActiveOverridesResult);
                }

            case "diagnostics.getHotReloadStatus":
                return await HandleGetHotReloadStatusRpcAsync(ct).ConfigureAwait(false);

            case "diagnostics.triggerHotReload":
                return await HandleTriggerHotReloadRpcAsync(ct).ConfigureAwait(false);

            case "diagnostics.applyMetadataDelta":
                return await HandleApplyMetadataDeltaRpcAsync(rawParams, ct).ConfigureAwait(false);

            case "diagnostics.applySourceStylePatch":
                return await HandleApplySourceStylePatchRpcAsync(rawParams, ct).ConfigureAwait(false);

            case "profiler.getMemoMisses":
                return await HandleGetMemoMissesRpcAsync(rawParams, ct).ConfigureAwait(false);

            case "profiler.getVram":
                return await HandleGetVramRpcAsync(ct).ConfigureAwait(false);

            case "profiler.reset":
                return await HandleProfilerResetRpcAsync(ct).ConfigureAwait(false);

            case "network.clear":
                return HandleNetworkClearRpc();

            case "driver.getTree":
                {
                    UiTreeSnapshot tree = await RunOnUiAsync(ProjectCurrentTreeOnUi, ct).ConfigureAwait(false);
                    return ToElement(tree, RaviaDiagnosticsJsonContext.Default.UiTreeSnapshot);
                }

            case "driver.findByKey":
                {
                    RpcFindByKeyParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByKeyParams);
                    ArgumentException.ThrowIfNullOrEmpty(p.Key);
                    UiElementRef? found = await RunOnUiAsync(() => SelectTopmost(FindAllByKeyOnUi(p.Key)), ct).ConfigureAwait(false);
                    return ToNullableElement(found, RaviaDiagnosticsJsonContext.Default.UiElementRef);
                }

            case "driver.findAllByKey":
                {
                    RpcFindByKeyParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByKeyParams);
                    ArgumentException.ThrowIfNullOrEmpty(p.Key);
                    UiElementRef[] all = await RunOnUiAsync(() => FindAllByKeyOnUi(p.Key).ToArray(), ct).ConfigureAwait(false);
                    return ToElement(all, RaviaDiagnosticsJsonContext.Default.UiElementRefArray);
                }

            case "driver.findByText":
                {
                    RpcFindByTextParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByTextParams);
                    ArgumentException.ThrowIfNullOrEmpty(p.Text);
                    UiElementRef? found = await RunOnUiAsync(() => SelectTopmost(FindAllByTextOnUi(p.Text, p.MatchMode)), ct).ConfigureAwait(false);
                    return ToNullableElement(found, RaviaDiagnosticsJsonContext.Default.UiElementRef);
                }

            case "driver.findAllByText":
                {
                    RpcFindByTextParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByTextParams);
                    ArgumentException.ThrowIfNullOrEmpty(p.Text);
                    UiElementRef[] all = await RunOnUiAsync(() => FindAllByTextOnUi(p.Text, p.MatchMode).ToArray(), ct).ConfigureAwait(false);
                    return ToElement(all, RaviaDiagnosticsJsonContext.Default.UiElementRefArray);
                }

            case "driver.findByAriaLabel":
                {
                    RpcFindByAriaLabelParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByAriaLabelParams);
                    ArgumentException.ThrowIfNullOrEmpty(p.Label);
                    UiElementRef? found = await RunOnUiAsync(() => FindByAriaLabelOnUi(p.Label), ct).ConfigureAwait(false);
                    return ToNullableElement(found, RaviaDiagnosticsJsonContext.Default.UiElementRef);
                }

            case "driver.findByRole":
                {
                    RpcFindByRoleParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcFindByRoleParams);
                    UiElementRef? found = await RunOnUiAsync(() => FindByRoleOnUi(p.Role, p.Label), ct).ConfigureAwait(false);
                    return ToNullableElement(found, RaviaDiagnosticsJsonContext.Default.UiElementRef);
                }

            case "driver.tap":
                {
                    RpcTargetParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcTargetParams);
                    await RunOnUiAsync(() =>
                    {
                        UiPoint pt = ResolveInteractionPointOnUi(p.Target, out _);
                        DispatchTapOnUi(pt.X, pt.Y, clickCount: 1);
                    }, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.doubleTap":
                {
                    RpcTargetParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcTargetParams);
                    UiPoint pt = await RunOnUiAsync(() =>
                    {
                        UiPoint resolved = ResolveInteractionPointOnUi(p.Target, out _);
                        DispatchTapOnUi(resolved.X, resolved.Y, clickCount: 1);
                        return resolved;
                    }, ct).ConfigureAwait(false);

                    if (_dispatcher.IsLiveClockHost)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(45), ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await RunOnUiAsync(() => StepVirtualTimeOnUi(0.05f), ct).ConfigureAwait(false);
                    }

                    await RunOnUiAsync(() => DispatchTapOnUi(pt.X, pt.Y, clickCount: 2), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.longPress":
                {
                    RpcLongPressParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcLongPressParams);
                    await ExecuteLongPressRpcAsync(p.Target, p.DurationSeconds, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.contextMenu":
                {
                    RpcTargetParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcTargetParams);
                    await RunOnUiAsync(() =>
                    {
                        UiPoint pt = ResolveInteractionPointOnUi(p.Target, out _);
                        ExecuteGuardedUiDispatch(() =>
                        {
                            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, pt.X, pt.Y, modality: _currentModality));
                            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, pt.X, pt.Y, PointerButton.Secondary, clickCount: 1, modality: _currentModality));
                            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, pt.X, pt.Y, PointerButton.Secondary, clickCount: 1, modality: _currentModality));
                            StepIfManualClockOnUi();
                        });
                    }, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.drag":
                {
                    RpcDragParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcDragParams);
                    await ExecuteDragRpcAsync(p.From, p.To, p.Steps, p.DurationSeconds, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.pinch":
                {
                    RpcPinchParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcPinchParams);
                    await ExecutePinchRpcAsync(p.FocalPoint, p.ScaleDelta, p.Steps, p.DurationSeconds, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.scrollUntilVisible":
                {
                    RpcScrollUntilVisibleParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcScrollUntilVisibleParams);
                    UiElementRef found = await ExecuteScrollUntilVisibleRpcAsync(p, ct).ConfigureAwait(false);
                    return ToElement(found, RaviaDiagnosticsJsonContext.Default.UiElementRef);
                }

            case "driver.enterText":
                {
                    RpcEnterTextParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcEnterTextParams);
                    ArgumentNullException.ThrowIfNull(p.Text);
                    await RunOnUiAsync(() => ExecuteEnterTextOnUi(p.Target, p.Text, p.ClearExisting), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.sendKey":
                {
                    RpcSendKeyParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcSendKeyParams);
                    await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                    {
                        _ = _controller.HandleKeyDown(p.Key, p.Modifiers);
                        StepIfManualClockOnUi();
                    }), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.back":
                {
                    bool handled = await RunOnUiAsync(() =>
                    {
                        bool res = false;
                        ExecuteGuardedUiDispatch(() =>
                        {
                            res = _controller.HandleBack();
                            StepIfManualClockOnUi();
                        });
                        return res;
                    }, ct).ConfigureAwait(false);
                    return ToElement(new RpcBackResult(handled), RaviaDiagnosticsJsonContext.Default.RpcBackResult);
                }

            case "driver.setViewport":
                {
                    RpcSetViewportParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcSetViewportParams);
                    await RunOnUiAsync(() => ExecuteSetViewportOnUi(p), ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.setTheme":
                {
                    RpcSetThemeParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcSetThemeParams);
                    await RunOnUiAsync(() =>
                    {
                        ThemePalette palette = p.Mode == RaviaThemeMode.Light ? ThemePalettes.Light : ThemePalettes.Dark;
                        _controller.SwapThemePalette(in palette);
                        StepIfManualClockOnUi();
                    }, ct).ConfigureAwait(false);
                    return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
                }

            case "driver.waitForSettled":
                {
                    SettleOptions opts = rawParams is { ValueKind: JsonValueKind.Object } el
                        ? JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.SettleOptions) ?? SettleOptions.Default
                        : SettleOptions.Default;
                    SettleResult res = await ExecuteWaitForSettledRpcAsync(opts, ct).ConfigureAwait(false);
                    return ToElement(res, RaviaDiagnosticsJsonContext.Default.SettleResult);
                }

            case "diagnostics.clearRuntimeErrors":
                ClearRuntimeErrors();
                return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);

            case "driver.getRuntimeErrors":
                {
                    RuntimeErrorRecord[] errors;
                    lock (_errorLock)
                    {
                        errors = _runtimeErrors.Count == 0 ? Array.Empty<RuntimeErrorRecord>() : _runtimeErrors.ToArray();
                    }

                    return ToElement(errors, RaviaDiagnosticsJsonContext.Default.RuntimeErrorRecordArray);
                }

            case "driver.getFrameMetrics":
                {
                    FrameMetricsSnapshot metrics = await RunOnUiAsync(BuildFrameMetricsOnUi, ct).ConfigureAwait(false);
                    return ToElement(metrics, RaviaDiagnosticsJsonContext.Default.FrameMetricsSnapshot);
                }

            case "driver.capturePng":
                {
                    (byte[] rgba, int width, int height) = await RunOnUiAsync(() =>
                    {
                        if (!_controller.TryCaptureScreenshotRgba8(out byte[] bytes, out int w, out int h))
                        {
                            throw new RaviaRpcDispatchException(
                                DiagnosticsRpcErrorCodes.SurfaceUnavailable,
                                "Screenshot capture unavailable because the GPU surface is detached, backgrounded, or zero-sized.");
                        }

                        return (bytes, w, h);
                    }, ct).ConfigureAwait(false);

                    byte[] pngBytes = PngCodec.EncodeRgba8(new RgbaImage(width, height, rgba));
                    var capRes = new RpcCapturePngResult(Convert.ToBase64String(pngBytes), width, height);
                    return ToElement(capRes, RaviaDiagnosticsJsonContext.Default.RpcCapturePngResult);
                }

            default:
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.MethodNotFound,
                    $"Unknown JSON-RPC method '{method}'.");
        }
    }

    private DiagnosticsElementInspection? InspectElementOnUi(UiTarget target)
    {
        EnsureFreshFrameIfDirtyOnUi();
        PruneStaleOverridePatchesOnUi();
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        UiTreeNode? node = target.Kind == UiTargetKind.Point
            ? ResolvePointNodeOnUi(target.Point, tree)
            : ResolveTargetNode(target, tree, includeHiddenOrOccluded: target.Kind == UiTargetKind.Element);
        if (target.Kind == UiTargetKind.Element && target.ComponentId != 0 && target.StableKey != 0)
        {
            if (node is null)
            {
                node = TryBuildHiddenArenaNode(target.ComponentId, target.StableKey, _controller.Arena.ActiveNodes, target.NodeIndex);
            }
            else if (target.NodeIndex != ElementNode.NoneIndex && node.NodeIndex != target.NodeIndex)
            {
                ReadOnlySpan<ElementNode> activeNodes = _controller.Arena.ActiveNodes;
                if (target.NodeIndex < (uint)activeNodes.Length)
                {
                    ref readonly ElementNode exactRaw = ref activeNodes[(int)target.NodeIndex];
                    if (exactRaw.ComponentId == target.ComponentId && exactRaw.StableKey == target.StableKey)
                    {
                        node = BuildHiddenArenaNode(target.NodeIndex, in exactRaw);
                    }
                }
            }
        }

        if (node is null)
        {
            return null;
        }

        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        ReadOnlySpan<ElementNode> arenaNodes = _controller.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> arenaBoxes = _controller.Arena.ActiveLayoutBoxes;
        ThemePalette palette = _controller.ActivePalette;

        ResolveOwnerIdentity(tree, node, out uint ownerComp, out uint ownerKey, out ushort ownerEventSlot);
        uint cursor = node.NodeIndex;
        DiagnosticsComputedStyle? computedStyle = BuildComputedStyle(cursor, arenaNodes, in palette);

        // If an anonymous child (e.g., bare inline text inside <Button> or <Row>) was matched, walk parent nodes
        // in the projected tree to resolve the owning component / element source location cleanly.
        if (host is not null)
        {
            string? compType = null;
            RaviaSourceLocation? elemSrc = null;
            RaviaSourceLocation? callSrc = null;
            UiTreeNode? walk = node;
            while (walk is not null)
            {
                if (walk.ComponentId != 0)
                {
                    _ = host.TryResolveNodeSource(walk.ComponentId, walk.StableKey, out string? ct, out RaviaSourceLocation? es, out RaviaSourceLocation? cs);
                    compType ??= ct;
                    if (es.HasValue || cs.HasValue)
                    {
                        elemSrc = es;
                        callSrc = cs;
                        break;
                    }
                }

                walk = walk.ParentNodeIndex.HasValue ? FindNodeByIndex(tree, walk.ParentNodeIndex.Value) : null;
            }

            var stateSink = new StateListSink();
            if (ownerComp != 0 &&
                host.TryInspectComponentState(new ComponentId(ownerComp), stateSink, out string? inspectedType) &&
                !string.IsNullOrEmpty(inspectedType))
            {
                compType = inspectedType;
            }

            bool hasOverride = ownerComp != 0 && ownerKey != 0 && host.TryGetDiagnosticsStyleOverride(ownerComp, ownerKey, out _);
            StyleOverridePatch? activePatch = hasOverride && _activeOverridePatches.TryGetValue((ownerComp, ownerKey), out StyleOverridePatch? trackedPatch)
                ? trackedPatch
                : null;
            bool isMemoized = IsComponentMemoized(host, ownerComp);
            DiagnosticsBoxModel boxModel = BuildBoxModel(node, cursor, arenaNodes, arenaBoxes);
            DiagnosticsSourceInfo? primarySource = elemSrc.HasValue
                ? DiagnosticsSourceInfo.FromCore(elemSrc.Value)
                : callSrc.HasValue
                    ? DiagnosticsSourceInfo.FromCore(callSrc.Value)
                    : null;
            DiagnosticsSourceInfo? callSiteInfo = callSrc.HasValue ? DiagnosticsSourceInfo.FromCore(callSrc.Value) : null;

            return new DiagnosticsElementInspection
            {
                Element = node,
                ComponentTypeName = compType,
                Source = primarySource,
                CallSiteSource = callSiteInfo,
                BoxModel = boxModel,
                ComputedStyle = computedStyle,
                ActiveStyleOverridePatch = activePatch,
                ComponentState = stateSink.Entries,
                HasStyleOverride = hasOverride,
                IsSubtreeMemoized = isMemoized,
                OwnerComponentId = ownerComp,
                OwnerStableKey = ownerKey,
                OwnerEventSlotId = ownerEventSlot,
            };
        }

        return new DiagnosticsElementInspection
        {
            Element = node,
            BoxModel = BuildBoxModel(node, cursor, arenaNodes, arenaBoxes),
            ComputedStyle = computedStyle,
            ComponentState = Array.Empty<DiagnosticsStateEntry>(),
            OwnerComponentId = ownerComp,
            OwnerStableKey = ownerKey,
            OwnerEventSlotId = ownerEventSlot,
        };
    }

    private static void ResolveOwnerIdentity(
        UiTreeSnapshot tree,
        UiTreeNode node,
        out uint ownerComp,
        out uint ownerKey,
        out ushort ownerEventSlot)
    {
        uint fallbackComp = 0u;
        uint fallbackKey = 0u;
        ushort fallbackSlot = node.EventSlotId;

        UiTreeNode? walk = node;
        while (walk is not null)
        {
            if (walk.ComponentId != 0u)
            {
                if (walk.StableKey != 0u)
                {
                    ownerComp = walk.ComponentId;
                    ownerKey = walk.StableKey;
                    ownerEventSlot = walk.EventSlotId;
                    return;
                }

                if (fallbackComp == 0u)
                {
                    fallbackComp = walk.ComponentId;
                    fallbackKey = walk.StableKey;
                    fallbackSlot = walk.EventSlotId;
                }
            }

            walk = walk.ParentNodeIndex.HasValue ? FindNodeByIndex(tree, walk.ParentNodeIndex.Value) : null;
        }

        ownerComp = fallbackComp;
        ownerKey = fallbackKey;
        ownerEventSlot = fallbackSlot;
    }

    private static DiagnosticsBoxModel BuildBoxModel(
        UiTreeNode projected,
        uint nodeIndex,
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes)
    {
        if (nodeIndex >= (uint)nodes.Length || nodeIndex >= (uint)boxes.Length)
        {
            return new DiagnosticsBoxModel(
                projected.Bounds, projected.ClippedBounds, projected.Bounds,
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
        }

        ref readonly Style s = ref nodes[(int)nodeIndex].Style;
        float pt = CleanFinite(s.Padding.Top);
        float pr = CleanFinite(s.Padding.Right);
        float pb = CleanFinite(s.Padding.Bottom);
        float pl = CleanFinite(s.Padding.Left);
        float mt = CleanFinite(s.Margin.Top);
        float mr = CleanFinite(s.Margin.Right);
        float mb = CleanFinite(s.Margin.Bottom);
        float ml = CleanFinite(s.Margin.Left);
        float bw = CleanFinite(s.BorderWidth);

        UiRect b = projected.Bounds;
        var content = new UiRect(
            b.X + bw + pl,
            b.Y + bw + pt,
            MathF.Max(0f, b.Width - (bw * 2f) - pl - pr),
            MathF.Max(0f, b.Height - (bw * 2f) - pt - pb));

        return new DiagnosticsBoxModel(
            b,
            projected.ClippedBounds,
            content,
            pt, pr, pb, pl,
            mt, mr, mb, ml,
            bw,
            CleanFinite(s.BorderRadius.TopLeft),
            CleanFinite(s.BorderRadius.TopRight),
            CleanFinite(s.BorderRadius.BottomRight),
            CleanFinite(s.BorderRadius.BottomLeft));
    }

    private static bool IsComponentMemoized(ComponentHost host, uint componentId) =>
        componentId != 0 && host.IsComponentSubtreeMemoized(new ComponentId(componentId));

    private void ApplyOverlayOptionsOnUi(
        DiagnosticsOverlayOptions opts,
        bool preservePerfPill = false,
        bool preserveDevMenu = false)
    {
        _overlayOptions = opts with
        {
            ShowPerfPill = preservePerfPill ? _overlayOptions.ShowPerfPill : opts.ShowPerfPill,
            ShowDevMenu = preserveDevMenu ? _overlayOptions.ShowDevMenu : opts.ShowDevMenu,
        };
        if (opts.InspectedTarget is { } target)
        {
            if (target.Kind == UiTargetKind.Point)
            {
                EnsureFreshFrameIfDirtyOnUi();
                _hasInspectedPoint = true;
                _inspectedPoint = target.Point;
                DiagnosticsHitMatch hit = HitTester.HitTestAnyVisibleNode(_controller.Arena, target.Point.X, target.Point.Y);
                _inspectedNodeIndex = hit.IsMatch ? hit.OwnerNodeIndex : ElementNode.NoneIndex;
                _inspectedOwnerCompId = hit.IsMatch ? hit.ComponentId : 0u;
                _inspectedOwnerStableKey = hit.IsMatch ? hit.StableKey : 0u;
            }
            else
            {
                _hasInspectedPoint = false;
                UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
                UiTreeNode? resolved = ResolveTargetNode(target, tree, includeHiddenOrOccluded: target.Kind == UiTargetKind.Element);
                if (resolved is not null)
                {
                    ResolveOwnerIdentity(tree, resolved, out uint ownerComp, out uint ownerKey, out _);
                    _inspectedNodeIndex = resolved.NodeIndex;
                    _inspectedOwnerCompId = ownerComp;
                    _inspectedOwnerStableKey = ownerKey;
                }
                else
                {
                    _inspectedNodeIndex = ElementNode.NoneIndex;
                    _inspectedOwnerCompId = 0;
                    _inspectedOwnerStableKey = 0;
                }
            }
        }
        else
        {
            _hasInspectedPoint = false;
            if (!opts.ShowBoxModel && !opts.PickMode)
            {
                _inspectedNodeIndex = ElementNode.NoneIndex;
                _inspectedOwnerCompId = 0;
                _inspectedOwnerStableKey = 0;
            }
        }

        SyncComponentHostAttachment(_controller);
        _controller.MarkDirty();
        StepIfManualClockOnUi();
    }

    private void RefreshInspectedNodeIndexZeroGc(FrameArena arena, uint preOverlayNodeCount)
    {
        if (_hasInspectedPoint)
        {
            DiagnosticsHitMatch hit = HitTester.HitTestAnyVisibleNode(arena, _inspectedPoint.X, _inspectedPoint.Y);
            _inspectedNodeIndex = hit.IsMatch ? hit.OwnerNodeIndex : ElementNode.NoneIndex;
            _inspectedOwnerCompId = hit.IsMatch ? hit.ComponentId : 0u;
            _inspectedOwnerStableKey = hit.IsMatch ? hit.StableKey : 0u;
            return;
        }

        if (_inspectedOwnerCompId == 0 || _inspectedOwnerStableKey == 0)
        {
            if (_inspectedNodeIndex >= preOverlayNodeCount)
            {
                _inspectedNodeIndex = ElementNode.NoneIndex;
            }

            return;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int limit = (int)Math.Min(preOverlayNodeCount, (uint)nodes.Length);
        if (_inspectedNodeIndex < (uint)limit)
        {
            ref readonly ElementNode cur = ref nodes[(int)_inspectedNodeIndex];
            if ((cur.Style.Flags & StyleFlags.DisplayNone) == 0 &&
                cur.ComponentId == _inspectedOwnerCompId &&
                cur.StableKey == _inspectedOwnerStableKey)
            {
                return;
            }
        }

        for (int i = 0; i < limit; i++)
        {
            ref readonly ElementNode candidate = ref nodes[i];
            if ((candidate.Style.Flags & StyleFlags.DisplayNone) == 0 &&
                candidate.ComponentId == _inspectedOwnerCompId &&
                candidate.StableKey == _inspectedOwnerStableKey)
            {
                _inspectedNodeIndex = (uint)i;
                return;
            }
        }

        _inspectedNodeIndex = ElementNode.NoneIndex;
    }

    private void ApplyStyleOverrideOnUi(UiTarget target, StyleOverridePatch wirePatch, in StyleOverride patch)
    {
        ComponentHost host = RequireComponentHostOnUi();
        (uint compId, uint stableKey) = ResolveStyleTargetIdentityOnUi(target, host, allowUnmountedClear: false);
        host.SetDiagnosticsStyleOverride(new ComponentId(compId), stableKey, in patch);
        bool hasOverride = patch.HasAny;
        if (hasOverride)
        {
            _activeOverridePatches[(compId, stableKey)] = wirePatch;
        }
        else
        {
            _ = _activeOverridePatches.Remove((compId, stableKey));
        }

        _controller.MarkDirty();
        StepIfManualClockOnUi();
        PublishStyleOverrideChanged(compId, stableKey, clearedAll: false, hasOverride, hasOverride ? wirePatch : null);
    }

    private void ClearStyleOverrideOnUi(UiTarget target)
    {
        ComponentHost host = RequireComponentHostOnUi();
        (uint compId, uint stableKey) = ResolveStyleTargetIdentityOnUi(target, host, allowUnmountedClear: true);
        bool removedHost = host.ClearDiagnosticsStyleOverride(new ComponentId(compId), stableKey);
        bool removedTracked = _activeOverridePatches.Remove((compId, stableKey));
        _controller.MarkDirty();
        StepIfManualClockOnUi();
        if (removedHost || removedTracked)
        {
            PublishStyleOverrideChanged(compId, stableKey, clearedAll: false, hasOverride: false, patch: null);
        }
    }

    private int ClearAllStyleOverridesOnUi()
    {
        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        if (host is null)
        {
            _activeOverridePatches.Clear();
            return 0;
        }

        int cleared = host.ClearAllDiagnosticsStyleOverrides();
        bool hadTracked = _activeOverridePatches.Count > 0;
        _activeOverridePatches.Clear();
        if (cleared > 0)
        {
            _controller.MarkDirty();
            StepIfManualClockOnUi();
        }

        if (cleared > 0 || hadTracked)
        {
            PublishStyleOverrideChanged(0u, 0u, clearedAll: true, hasOverride: false, patch: null);
        }

        return cleared;
    }

    private (uint CompId, uint StableKey) ResolveStyleTargetIdentityOnUi(
        UiTarget target,
        ComponentHost host,
        bool allowUnmountedClear)
    {
        EnsureFreshFrameIfDirtyOnUi();
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        UiTreeNode? node = target.Kind == UiTargetKind.Point
            ? ResolvePointNodeOnUi(target.Point, tree)
            : ResolveTargetNode(target, tree, includeHiddenOrOccluded: target.Kind == UiTargetKind.Element);
        if (node is null)
        {
            // When DisplayNone = true hides an element from UiTreeProjector, allow direct (ComponentId, StableKey)
            // addressing only for elements that still exist in FrameArena or already carry an active override
            // (preventing ghost overrides for unmounted components), while keeping clear operations lenient.
            if (target.Kind == UiTargetKind.Element &&
                target.ComponentId != 0 &&
                target.StableKey != 0 &&
                (allowUnmountedClear ||
                 host.TryGetDiagnosticsStyleOverride(target.ComponentId, target.StableKey, out _) ||
                 TryBuildHiddenArenaNode(target.ComponentId, target.StableKey, _controller.Arena.ActiveNodes, target.NodeIndex) is not null))
            {
                return (target.ComponentId, target.StableKey);
            }

            throw new RaviaAssertionException($"Style override target {target.Describe()} was not found in the active UI tree.");
        }

        UiTreeNode? walk = node;
        while (walk is not null)
        {
            if (walk.ComponentId != 0 && walk.StableKey != 0)
            {
                return (walk.ComponentId, walk.StableKey);
            }

            walk = walk.ParentNodeIndex.HasValue ? FindNodeByIndex(tree, walk.ParentNodeIndex.Value) : null;
        }

        throw new RaviaAssertionException($"Target {target.Describe()} does not carry an addressable (ComponentId, StableKey) pair.");
    }

    private ComponentHost RequireComponentHostOnUi() =>
        _controller.Scene.DiagnosticsComponentHost
        ?? throw new RaviaAssertionException("Hosted IRaviaScene does not expose a ComponentHost.");

    private static float CleanFinite(float v) => float.IsFinite(v) ? v : 0f;

    private static T ReadParams<T>(JsonElement? raw, JsonTypeInfo<T> typeInfo)
    {
        if (raw is not { ValueKind: JsonValueKind.Object } el)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Expected JSON object 'params'.");
        }

        return JsonSerializer.Deserialize(el, typeInfo)
            ?? throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Failed to deserialize RPC parameters.");
    }

    private static JsonElement ToElement<T>(T value, JsonTypeInfo<T> typeInfo) =>
        JsonSerializer.SerializeToElement(value, typeInfo);

    private static JsonElement ToNullableElement<T>(T? value, JsonTypeInfo<T> typeInfo)
        where T : class
    {
        if (value is null)
        {
            using JsonDocument doc = JsonDocument.Parse("null");
            return doc.RootElement.Clone();
        }

        return JsonSerializer.SerializeToElement(value, typeInfo);
    }

    private static byte[] SerializeErrorResponse(JsonElement? id, int code, string message)
    {
        var resp = new JsonRpcResponseEnvelope
        {
            Id = id,
            Error = new JsonRpcErrorDetail(code, message),
        };
        return JsonSerializer.SerializeToUtf8Bytes(resp, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
    }

    private sealed class RaviaRpcDispatchException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }

    private sealed class StateListSink : IDiagnosticsStateSink
    {
        public List<DiagnosticsStateEntry> Entries { get; } = new();

        public void AddBool(string name, DiagnosticsMemberKind kind, string typeName, bool value) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, BoolValue = value, DisplayValue = value ? "true" : "false" });

        public void AddInt64(string name, DiagnosticsMemberKind kind, string typeName, long value) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, IntValue = value, DisplayValue = value.ToString(System.Globalization.CultureInfo.InvariantCulture) });

        public void AddDouble(string name, DiagnosticsMemberKind kind, string typeName, double value) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, DoubleValue = value, DisplayValue = value.ToString("G", System.Globalization.CultureInfo.InvariantCulture) });

        public void AddString(string name, DiagnosticsMemberKind kind, string typeName, string? value, bool isMasked = false) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, StringValue = value, DisplayValue = value, IsMasked = isMasked });

        public void AddCollection(string name, DiagnosticsMemberKind kind, string typeName, int count) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, CollectionCount = count, DisplayValue = $"Count = {count}" });

        public void AddSummary(string name, DiagnosticsMemberKind kind, string typeName, string? displayValue) =>
            Entries.Add(new DiagnosticsStateEntry { Name = name, Kind = kind, TypeName = typeName, DisplayValue = displayValue });
    }
}
