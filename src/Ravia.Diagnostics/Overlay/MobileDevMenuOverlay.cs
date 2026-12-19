using System.Globalization;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Zero-GC (<c>0 B</c> steady-state allocation) in-engine renderer for the floating live Perf Pill
/// and interactive Mobile Dev Menu drawer inside <see cref="ArenaOverlayCheckpoint"/>.
/// Pins all chrome to <see cref="TextDirection.Ltr"/>, <see cref="NodeExtFlags.IgnoreTextScale"/>,
/// and explicit absolute <c>(X, Y, W, H)</c> boxes matching <see cref="MobileDevMenuState"/> hit regions.
/// </summary>
internal static class MobileDevMenuOverlay
{
    private static readonly ColorToken PillBg = ColorToken.FromRgba(15, 23, 42, 238);
    private static readonly ColorToken PillBorder = ColorToken.FromRgba(56, 189, 248, 224);
    private static readonly ColorToken DrawerBg = ColorToken.FromRgba(11, 17, 30, 244);
    private static readonly ColorToken DrawerBorder = ColorToken.FromRgba(71, 85, 105, 230);
    private static readonly ColorToken ButtonBg = ColorToken.FromRgba(30, 41, 59, 240);
    private static readonly ColorToken ButtonActiveBg = ColorToken.FromRgba(2, 132, 199, 235);
    private static readonly ColorToken ButtonBorder = ColorToken.FromRgba(71, 85, 105, 220);
    private static readonly ColorToken ButtonActiveBorder = ColorToken.FromRgba(125, 211, 252, 245);
    private static readonly ColorToken CloseBg = ColorToken.FromRgba(127, 29, 29, 230);
    private static readonly ColorToken RowBg = ColorToken.FromRgba(22, 30, 46, 224);
    private static readonly ColorToken TextPrimary = ColorToken.FromRgba(248, 250, 252, 255);
    private static readonly ColorToken TextMuted = ColorToken.FromRgba(148, 163, 184, 255);
    private static readonly ColorToken TextSuccess = ColorToken.FromRgba(52, 211, 153, 255);
    private static readonly ColorToken TextDanger = ColorToken.FromRgba(248, 113, 113, 255);

    public static void AppendOverlay(
        scoped ref FrameBuilder b,
        uint sid,
        FrameLoopController controller,
        FrameArena arena,
        DiagnosticsOverlayOptions options,
        MobileDevMenuState state,
        DiagnosticsProfilerCollector profiler,
        int totalErrorCount,
        ReadOnlySpan<RuntimeErrorRecord?> latestErrors,
        long totalNetworkCount,
        ReadOnlySpan<DiagnosticsHttpRecord?> latestNetwork)
    {
        state.ResetHitRegions();
        float vpW = arena.LogicalWidth;
        float vpH = arena.LogicalHeight;
        if (vpW <= 1f || vpH <= 1f)
        {
            return;
        }

        SafeAreaInsets safe = controller.CurrentMetrics.SafeArea;
        NodeExt ignoreScale = new() { Flags = NodeExtFlags.IgnoreTextScale };
        using DirectionScope ltrScope = b.PushDirection(TextDirection.Ltr);

        RaviaRendererInfo rendererInfo = controller.RendererInfo;

        if (options.ShowPerfPill)
        {
            AppendPerfPill(ref b, sid, vpW, in safe, in ignoreScale, state, profiler, rendererInfo.ActiveBackend);
        }

        if (options.ShowDevMenu)
        {
            AppendDevMenuDrawer(
                ref b,
                sid,
                vpW,
                vpH,
                in safe,
                in ignoreScale,
                controller,
                arena,
                options,
                state,
                in rendererInfo,
                totalErrorCount,
                latestErrors,
                totalNetworkCount,
                latestNetwork);
        }
    }

    private static void AppendPerfPill(
        scoped ref FrameBuilder b,
        uint sid,
        float vpW,
        in SafeAreaInsets safe,
        in NodeExt ignoreScale,
        MobileDevMenuState state,
        DiagnosticsProfilerCollector profiler,
        RaviaRendererBackendKind activeBackend)
    {
        int fps = (int)Math.Round(profiler.CurrentFps);
        double totalMs = profiler.LastTotalMs;
        long allocBytes = profiler.LastAllocBytes;
        double mib = profiler.GetOrRefreshFootprintBytesZeroGc() / (1024.0 * 1024.0);
        uint draws = profiler.LastDrawCalls;
        uint fxPasses = profiler.LastFxPassCount;
        uint blurPasses = profiler.LastBackdropBlurCount;
        uint lightScenes = profiler.LastLightSceneCount;
        uint computeDispatches = profiler.LastComputeDispatchCount;

        bool hasFxTelemetry = fxPasses > 0u || blurPasses > 0u || lightScenes > 0u || computeDispatches > 0u;
        bool hasNonHardwareBackend = activeBackend is RaviaRendererBackendKind.BuiltInCpu or RaviaRendererBackendKind.SystemSoftwareGpu;
        float maxAllowedW = MathF.Max(120f, vpW - safe.Left - safe.Right - 16f);
        float pillW;
        const float pillH = 26f;

        if (!hasFxTelemetry && !hasNonHardwareBackend)
        {
            pillW = MathF.Min(292f, MathF.Max(150f, maxAllowedW));
            float pillX = MathF.Max(safe.Left + 8f, vpW - safe.Right - pillW - 8f);
            float pillY = MathF.Max(8f, safe.Top + 8f);

            state.AddHitRegion(pillX, pillY, pillW, pillH, DevMenuAction.ToggleDevMenu);

            Style boxStyle = BuildPerfPillBoxStyle(pillX, pillY, pillW, pillH);
            Style textStyle = BuildPerfPillTextStyle();

            _ = b.OpenRow(in boxStyle, sid);
            _ = b.Text(
                in textStyle,
                in ignoreScale,
                $"{fps} fps \u00B7 {totalMs:F1} ms \u00B7 {allocBytes} B GC \u00B7 {mib:F1} MiB \u00B7 {draws}d",
                sid);
            b.CloseRow();
            return;
        }

        Span<byte> utf8Buf = stackalloc byte[224];
        int written = FormatPerfPillWithFxZeroGc(
            utf8Buf,
            fps,
            totalMs,
            allocBytes,
            mib,
            draws,
            fxPasses,
            blurPasses,
            lightScenes,
            computeDispatches,
            activeBackend);

        float desiredW = MathF.Max(292f, (written * 6.4f) + 20f);
        pillW = MathF.Min(desiredW, maxAllowedW);
        float fxPillX = MathF.Max(safe.Left + 8f, vpW - safe.Right - pillW - 8f);
        float fxPillY = MathF.Max(8f, safe.Top + 8f);

        state.AddHitRegion(fxPillX, fxPillY, pillW, pillH, DevMenuAction.ToggleDevMenu);

        Style fxBoxStyle = BuildPerfPillBoxStyle(fxPillX, fxPillY, pillW, pillH);
        Style fxTextStyle = BuildPerfPillTextStyle();

        _ = b.OpenRow(in fxBoxStyle, sid);
        _ = b.Text(in fxTextStyle, in ignoreScale, utf8Buf[..written], sid);
        b.CloseRow();
    }

    private static Style BuildPerfPillBoxStyle(float x, float y, float w, float h) =>
        Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(w),
            Height = Dimension.Px(h),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = new Edges(0f, 8f, 0f, 8f),
            Overflow = OverflowMode.Clip,
            BorderRadius = Corners.All(13f),
            BorderWidth = 1f,
            Background = PillBg,
            BorderColor = PillBorder,
        };

    private static Style BuildPerfPillTextStyle() =>
        Style.Default with
        {
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = TextPrimary,
            Flags = StyleFlags.TextNoWrap,
        };

    internal static int FormatPerfPillWithFxZeroGc(
        Span<byte> destination,
        int fps,
        double totalMs,
        long allocBytes,
        double mib,
        uint draws,
        uint fxPasses,
        uint blurPasses,
        uint lightScenes,
        uint computeDispatches,
        RaviaRendererBackendKind activeBackend = RaviaRendererBackendKind.HardwareGpu)
    {
        int pos = 0;
        if (!TryWriteInt(destination, ref pos, fps) ||
            !TryWriteBytes(destination, ref pos, " fps \u00B7 "u8) ||
            !TryWriteDoubleF1(destination, ref pos, totalMs) ||
            !TryWriteBytes(destination, ref pos, " ms \u00B7 "u8) ||
            !TryWriteLong(destination, ref pos, allocBytes) ||
            !TryWriteBytes(destination, ref pos, " B GC \u00B7 "u8) ||
            !TryWriteDoubleF1(destination, ref pos, mib) ||
            !TryWriteBytes(destination, ref pos, " MiB \u00B7 "u8) ||
            !TryWriteUInt(destination, ref pos, draws) ||
            !TryWriteBytes(destination, ref pos, "d"u8))
        {
            return 0;
        }

        if (activeBackend == RaviaRendererBackendKind.BuiltInCpu)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 CPU"u8))
            {
                pos = mark;
            }
        }
        else if (activeBackend == RaviaRendererBackendKind.SystemSoftwareGpu)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 SW-GPU"u8))
            {
                pos = mark;
            }
        }

        if (fxPasses > 0u)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 fx "u8) || !TryWriteUInt(destination, ref pos, fxPasses))
            {
                pos = mark;
            }
        }

        if (blurPasses > 0u)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 blr "u8) || !TryWriteUInt(destination, ref pos, blurPasses))
            {
                pos = mark;
            }
        }

        if (lightScenes > 0u)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 lgt "u8) || !TryWriteUInt(destination, ref pos, lightScenes))
            {
                pos = mark;
            }
        }

        if (computeDispatches > 0u)
        {
            int mark = pos;
            if (!TryWriteBytes(destination, ref pos, " \u00B7 cmp "u8) || !TryWriteUInt(destination, ref pos, computeDispatches))
            {
                pos = mark;
            }
        }

        return pos;
    }

    internal static int FormatRendererStripZeroGc(Span<byte> destination, in RaviaRendererInfo rendererInfo)
    {
        int pos = 0;
        ReadOnlySpan<byte> backendLabel = rendererInfo.ActiveBackend switch
        {
            RaviaRendererBackendKind.BuiltInCpu => "BuiltInCpu"u8,
            RaviaRendererBackendKind.SystemSoftwareGpu => "SystemSoftwareGpu"u8,
            RaviaRendererBackendKind.HardwareGpu => "HardwareGpu"u8,
            _ => "Unknown"u8,
        };

        if (!TryWriteBytes(destination, ref pos, "Renderer: "u8) ||
            !TryWriteBytes(destination, ref pos, backendLabel) ||
            !TryWriteBytes(destination, ref pos, " \u00B7 Caps: 0x"u8) ||
            !TryWriteUIntHex(destination, ref pos, (uint)rendererInfo.ActiveCapabilities))
        {
            return 0;
        }

        return pos;
    }

    private static bool TryWriteBytes(Span<byte> dest, ref int pos, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > dest.Length - pos)
        {
            return false;
        }

        bytes.CopyTo(dest[pos..]);
        pos += bytes.Length;
        return true;
    }

    private static bool TryWriteInt(Span<byte> dest, ref int pos, int value)
    {
        if (!value.TryFormat(dest[pos..], out int written, default, CultureInfo.InvariantCulture))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static bool TryWriteUInt(Span<byte> dest, ref int pos, uint value)
    {
        if (!value.TryFormat(dest[pos..], out int written, default, CultureInfo.InvariantCulture))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static bool TryWriteUIntHex(Span<byte> dest, ref int pos, uint value)
    {
        if (!value.TryFormat(dest[pos..], out int written, "X", CultureInfo.InvariantCulture))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static bool TryWriteLong(Span<byte> dest, ref int pos, long value)
    {
        if (!value.TryFormat(dest[pos..], out int written, default, CultureInfo.InvariantCulture))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static bool TryWriteDoubleF1(Span<byte> dest, ref int pos, double value)
    {
        if (!value.TryFormat(dest[pos..], out int written, "F1", CultureInfo.InvariantCulture))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static void AppendDevMenuDrawer(
        scoped ref FrameBuilder b,
        uint sid,
        float vpW,
        float vpH,
        in SafeAreaInsets safe,
        in NodeExt ignoreScale,
        FrameLoopController controller,
        FrameArena arena,
        DiagnosticsOverlayOptions options,
        MobileDevMenuState state,
        in RaviaRendererInfo rendererInfo,
        int totalErrorCount,
        ReadOnlySpan<RuntimeErrorRecord?> latestErrors,
        long totalNetworkCount,
        ReadOnlySpan<DiagnosticsHttpRecord?> latestNetwork)
    {
        bool showLanStrip = state.IsLanEnabled && !state.LanLabelUtf8.IsEmpty;
        bool showRendererStrip = rendererInfo.ActiveBackend is RaviaRendererBackendKind.BuiltInCpu or RaviaRendererBackendKind.SystemSoftwareGpu;
        float extraStripsH = (showLanStrip ? 28f : 0f) + (showRendererStrip ? 24f : 0f);
        float minDrawerH = 210f + extraStripsH;
        float maxDrawerH = 296f + extraStripsH;
        float drawerW = MathF.Min(340f, MathF.Max(220f, vpW - 16f));
        float availableVpH = MathF.Max(180f, vpH - 16f);
        float targetDrawerH = MathF.Min(maxDrawerH, MathF.Max(minDrawerH, vpH - safe.Top - 52f));
        float drawerH = MathF.Min(availableVpH, targetDrawerH);
        float drawerX = MathF.Max(8f, (vpW - drawerW) * 0.5f);
        float preferredY = safe.Top + 42f;
        float maxY = MathF.Max(8f, vpH - drawerH - 8f);
        float drawerY = Math.Clamp(preferredY, 8f, maxY);

        state.SetDrawerBounds(drawerX, drawerY, drawerW, drawerH);

        Style drawerStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(drawerY, float.NaN, float.NaN, drawerX),
            Width = Dimension.Px(drawerW),
            Height = Dimension.Px(drawerH),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            Background = DrawerBg,
            BorderColor = DrawerBorder,
        };
        _ = b.Box(in drawerStyle, sid);

        // Header tab strip (explicit absolute buttons matching exact hit regions).
        const float pad = 10f;
        const float gap = 6f;
        const float headerH = 28f;
        const float closeW = 30f;
        float tabY = drawerY + pad;
        float availTabW = drawerW - (pad * 2f) - closeW - (gap * 3f);
        float tabW = MathF.Max(52f, availTabW / 3f);

        float tab0X = drawerX + pad;
        float tab1X = tab0X + tabW + gap;
        float tab2X = tab1X + tabW + gap;
        float closeX = drawerX + drawerW - pad - closeW;

        EmitButton(ref b, sid, in ignoreScale, state, tab0X, tabY, tabW, headerH, DevMenuAction.TabControls, state.ActiveTab == DevMenuTab.Controls, "Controls"u8);
        EmitTabWithCount(ref b, sid, in ignoreScale, state, tab1X, tabY, tabW, headerH, DevMenuAction.TabErrors, state.ActiveTab == DevMenuTab.Errors, "Err", totalErrorCount);
        EmitTabWithCount(ref b, sid, in ignoreScale, state, tab2X, tabY, tabW, headerH, DevMenuAction.TabNetwork, state.ActiveTab == DevMenuTab.Network, "Net", (int)Math.Min(999L, totalNetworkCount));
        EmitCloseButton(ref b, sid, in ignoreScale, state, closeX, tabY, closeW, headerH);

        float bodyX = drawerX + pad;
        float bodyW = drawerW - (pad * 2f);
        float bodyY = tabY + headerH + 10f;

        if (showLanStrip)
        {
            const float lanH = 18f;
            float lanY = tabY + headerH + 4f;
            Style lanRowStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(lanY, float.NaN, float.NaN, bodyX),
                Width = Dimension.Px(bodyW),
                Height = Dimension.Px(lanH),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Padding = new Edges(0f, 6f, 0f, 6f),
                BorderRadius = Corners.All(4f),
                Background = RowBg,
            };
            Style lanTextStyle = Style.Default with
            {
                FontSize = 10f,
                LineHeight = 13f,
                FontWeight = 600,
                TextColor = TextSuccess,
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.OpenRow(in lanRowStyle, sid);
            _ = b.Text(in lanTextStyle, in ignoreScale, state.LanLabelUtf8, sid);
            b.CloseRow();
            bodyY = lanY + lanH + 6f;
        }

        if (showRendererStrip)
        {
            const float stripH = 18f;
            float stripY = showLanStrip ? bodyY : tabY + headerH + 4f;
            Span<byte> rendererBuf = stackalloc byte[96];
            int stripLen = FormatRendererStripZeroGc(rendererBuf, in rendererInfo);
            if (stripLen > 0)
            {
                Style stripRowStyle = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(stripY, float.NaN, float.NaN, bodyX),
                    Width = Dimension.Px(bodyW),
                    Height = Dimension.Px(stripH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Padding = new Edges(0f, 6f, 0f, 6f),
                    BorderRadius = Corners.All(4f),
                    Background = RowBg,
                };
                Style stripTextStyle = Style.Default with
                {
                    FontSize = 10f,
                    LineHeight = 13f,
                    FontWeight = 600,
                    TextColor = TextMuted,
                    Flags = StyleFlags.TextNoWrap,
                };
                _ = b.OpenRow(in stripRowStyle, sid);
                _ = b.Text(in stripTextStyle, in ignoreScale, rendererBuf[..stripLen], sid);
                b.CloseRow();
                bodyY = stripY + stripH + 6f;
            }
        }

        float bodyMaxH = MathF.Max(80f, (drawerY + drawerH - 6f) - bodyY);

        switch (state.ActiveTab)
        {
            case DevMenuTab.Controls:
                AppendControlsTab(ref b, sid, bodyX, bodyY, bodyW, bodyMaxH, in ignoreScale, controller, arena, options, state);
                break;

            case DevMenuTab.Errors:
                AppendErrorsTab(ref b, sid, bodyX, bodyY, bodyW, in ignoreScale, totalErrorCount, latestErrors);
                break;

            case DevMenuTab.Network:
                AppendNetworkTab(ref b, sid, bodyX, bodyY, bodyW, in ignoreScale, totalNetworkCount, latestNetwork);
                break;
        }
    }

    private static void AppendControlsTab(
        scoped ref FrameBuilder b,
        uint sid,
        float x,
        float y,
        float width,
        float availableHeight,
        in NodeExt ignoreScale,
        FrameLoopController controller,
        FrameArena arena,
        DiagnosticsOverlayOptions options,
        MobileDevMenuState state)
    {
        const float colGap = 8f;
        float rowGap = availableHeight >= 160f ? 8f : 4f;
        float btnH = MathF.Min(34f, MathF.Max(20f, MathF.Floor((availableHeight - (rowGap * 3f)) / 4f)));
        float colW = (width - colGap) * 0.5f;
        float col1X = x + colW + colGap;

        float row0Y = y;
        float row1Y = row0Y + btnH + rowGap;
        float row2Y = row1Y + btnH + rowGap;
        float row3Y = row2Y + btnH + rowGap;

        EmitButton(ref b, sid, in ignoreScale, state, x, row0Y, colW, btnH, DevMenuAction.ToggleBoxModel, options.ShowBoxModel, options.ShowBoxModel ? "Box Model: On"u8 : "Box Model: Off"u8);
        EmitButton(ref b, sid, in ignoreScale, state, col1X, row0Y, colW, btnH, DevMenuAction.TogglePickMode, options.PickMode, options.PickMode ? "Tap Pick: On"u8 : "Tap Pick: Off"u8);

        EmitButton(ref b, sid, in ignoreScale, state, x, row1Y, colW, btnH, DevMenuAction.ToggleMemoFlash, options.ShowMemoizationFlash, options.ShowMemoizationFlash ? "Memo Flash: On"u8 : "Memo Flash: Off"u8);
        EmitButton(ref b, sid, in ignoreScale, state, col1X, row1Y, colW, btnH, DevMenuAction.CycleTheme, state.ThemePreset != DevMenuThemePreset.AppBaseline, FormatThemeLabelUtf8(state.ThemePreset));

        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        bool isRtl = host is not null && host.ResolveEffectiveRootRtl(arena.DefaultRtl);
        EmitButton(ref b, sid, in ignoreScale, state, x, row2Y, colW, btnH, DevMenuAction.ToggleDirection, isRtl, isRtl ? "Dir: RTL"u8 : "Dir: LTR"u8);

        float textScale = controller.AccessibilityPreferences.OsTextScale;
        EmitScaleButton(ref b, sid, in ignoreScale, state, col1X, row2Y, colW, btnH, textScale);

        EmitButton(ref b, sid, in ignoreScale, state, x, row3Y, width, btnH, DevMenuAction.TogglePerfPill, options.ShowPerfPill, options.ShowPerfPill ? "Perf Pill: Visible"u8 : "Perf Pill: Hidden"u8);
    }

    private static void AppendErrorsTab(
        scoped ref FrameBuilder b,
        uint sid,
        float x,
        float y,
        float width,
        in NodeExt ignoreScale,
        int totalErrorCount,
        ReadOnlySpan<RuntimeErrorRecord?> latestErrors)
    {
        Style headerStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = TextMuted,
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in headerStyle, in ignoreScale, $"Runtime Errors ({totalErrorCount})", sid);

        if (latestErrors.IsEmpty)
        {
            Style emptyStyle = headerStyle with
            {
                Inset = new Edges(y + 24f, float.NaN, float.NaN, x),
                TextColor = TextSuccess,
            };
            _ = b.Text(in emptyStyle, in ignoreScale, "No runtime exceptions recorded."u8, sid);
            return;
        }

        const float rowH = 34f;
        const float rowGap = 6f;
        for (int i = 0; i < latestErrors.Length; i++)
        {
            RuntimeErrorRecord? err = latestErrors[i];
            if (err is null)
            {
                continue;
            }

            float rowY = y + 20f + (i * (rowH + rowGap));
            EmitListRowBox(ref b, sid, x, rowY, width, rowH);

            Style rowTextStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(rowY + 9f, float.NaN, float.NaN, x + 8f),
                FontSize = 11f,
                LineHeight = 14f,
                FontWeight = 500,
                TextColor = TextDanger,
                Flags = StyleFlags.TextNoWrap,
            };
            ReadOnlySpan<char> msgSpan = err.Message.AsSpan();
            if (msgSpan.Length > 40)
            {
                msgSpan = msgSpan[..40];
            }

            _ = b.Text(in rowTextStyle, in ignoreScale, $"{msgSpan}", sid);
        }
    }

    private static void AppendNetworkTab(
        scoped ref FrameBuilder b,
        uint sid,
        float x,
        float y,
        float width,
        in NodeExt ignoreScale,
        long totalNetworkCount,
        ReadOnlySpan<DiagnosticsHttpRecord?> latestNetwork)
    {
        Style headerStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = TextMuted,
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in headerStyle, in ignoreScale, $"Recent HTTP Requests ({totalNetworkCount})", sid);

        if (latestNetwork.IsEmpty)
        {
            Style emptyStyle = headerStyle with
            {
                Inset = new Edges(y + 24f, float.NaN, float.NaN, x),
                TextColor = TextMuted,
            };
            _ = b.Text(in emptyStyle, in ignoreScale, "No HTTP requests captured yet."u8, sid);
            return;
        }

        const float rowH = 34f;
        const float rowGap = 6f;
        for (int i = 0; i < latestNetwork.Length; i++)
        {
            DiagnosticsHttpRecord? req = latestNetwork[i];
            if (req is null)
            {
                continue;
            }

            float rowY = y + 20f + (i * (rowH + rowGap));
            EmitListRowBox(ref b, sid, x, rowY, width, rowH);

            Style rowTextStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(rowY + 9f, float.NaN, float.NaN, x + 8f),
                FontSize = 11f,
                LineHeight = 14f,
                FontWeight = 500,
                TextColor = req.IsSuccess ? TextSuccess : TextDanger,
                Flags = StyleFlags.TextNoWrap,
            };
            ReadOnlySpan<char> methodSpan = req.Method.AsSpan();
            ReadOnlySpan<char> pathSpan = req.DisplayPath.AsSpan();
            if (pathSpan.Length > 26)
            {
                pathSpan = pathSpan[..26];
            }

            _ = b.Text(
                in rowTextStyle,
                in ignoreScale,
                $"{methodSpan} {req.StatusCode} {req.DurationMs:F0}ms {pathSpan}",
                sid);
        }
    }

    private static void EmitListRowBox(scoped ref FrameBuilder b, uint sid, float x, float y, float w, float h)
    {
        Style s = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(w),
            Height = Dimension.Px(h),
            BorderRadius = Corners.All(6f),
            Background = RowBg,
        };
        _ = b.Box(in s, sid);
    }

    private static void EmitButton(
        scoped ref FrameBuilder b,
        uint sid,
        in NodeExt ignoreScale,
        MobileDevMenuState state,
        float x,
        float y,
        float w,
        float h,
        DevMenuAction action,
        bool active,
        ReadOnlySpan<byte> labelUtf8)
    {
        state.AddHitRegion(x, y, w, h, action);
        Style boxStyle = BuildButtonBoxStyle(x, y, w, h, active);
        Style textStyle = BuildButtonTextStyle();
        _ = b.OpenRow(in boxStyle, sid);
        _ = b.Text(in textStyle, in ignoreScale, labelUtf8, sid);
        b.CloseRow();
    }

    private static void EmitTabWithCount(
        scoped ref FrameBuilder b,
        uint sid,
        in NodeExt ignoreScale,
        MobileDevMenuState state,
        float x,
        float y,
        float w,
        float h,
        DevMenuAction action,
        bool active,
        string prefix,
        int count)
    {
        state.AddHitRegion(x, y, w, h, action);
        Style boxStyle = BuildButtonBoxStyle(x, y, w, h, active);
        Style textStyle = BuildButtonTextStyle();
        _ = b.OpenRow(in boxStyle, sid);
        _ = b.Text(in textStyle, in ignoreScale, $"{prefix} ({count})", sid);
        b.CloseRow();
    }

    private static void EmitScaleButton(
        scoped ref FrameBuilder b,
        uint sid,
        in NodeExt ignoreScale,
        MobileDevMenuState state,
        float x,
        float y,
        float w,
        float h,
        float textScale)
    {
        state.AddHitRegion(x, y, w, h, DevMenuAction.CycleTextScale);
        Style boxStyle = BuildButtonBoxStyle(x, y, w, h, MathF.Abs(textScale - 1.0f) > 0.05f);
        Style textStyle = BuildButtonTextStyle();
        _ = b.OpenRow(in boxStyle, sid);
        _ = b.Text(in textStyle, in ignoreScale, $"Scale: {textScale:F2}x", sid);
        b.CloseRow();
    }

    private static void EmitCloseButton(
        scoped ref FrameBuilder b,
        uint sid,
        in NodeExt ignoreScale,
        MobileDevMenuState state,
        float x,
        float y,
        float w,
        float h)
    {
        state.AddHitRegion(x, y, w, h, DevMenuAction.CloseDevMenu);
        Style boxStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(w),
            Height = Dimension.Px(h),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            Background = CloseBg,
            BorderColor = TextDanger,
        };
        Style textStyle = BuildButtonTextStyle();
        _ = b.OpenRow(in boxStyle, sid);
        _ = b.Text(in textStyle, in ignoreScale, "X"u8, sid);
        b.CloseRow();
    }

    private static Style BuildButtonBoxStyle(float x, float y, float w, float h, bool active) =>
        Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(w),
            Height = Dimension.Px(h),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = new Edges(0f, 6f, 0f, 6f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            Background = active ? ButtonActiveBg : ButtonBg,
            BorderColor = active ? ButtonActiveBorder : ButtonBorder,
        };

    private static Style BuildButtonTextStyle() =>
        Style.Default with
        {
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = TextPrimary,
            Flags = StyleFlags.TextNoWrap,
        };

    private static ReadOnlySpan<byte> FormatThemeLabelUtf8(DevMenuThemePreset preset) => preset switch
    {
        DevMenuThemePreset.Light => "Theme: Light"u8,
        DevMenuThemePreset.Dark => "Theme: Dark"u8,
        DevMenuThemePreset.HighContrastDark => "Theme: HC Dark"u8,
        DevMenuThemePreset.HighContrastLight => "Theme: HC Light"u8,
        _ => "Theme: App"u8,
    };
}
