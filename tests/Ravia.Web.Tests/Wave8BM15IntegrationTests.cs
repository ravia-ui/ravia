using System.Buffers.Binary;
using Ravia.Controls;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Post-merge M15 Wave 8B (<c>A8b → B8b → C8b</c>) cross-lane integration tests verifying:
/// <list type="bullet">
/// <item><c>A8b</c> expanded vector <see cref="CanvasScope"/> (<c>State</c>, <c>StableKey</c>, <c>RemainingBudget</c>, clip, transform, gradient, <see cref="CanvasPath"/>, polyline, <c>DrawText</c>) across both <see cref="RaviaWebHost"/> (HTML) and <see cref="RaviaWebGpuHost"/> (WebGPU).</item>
/// <item><c>C8b</c> incrementally ported <see cref="Slider"/> and <see cref="NumericField"/> pilots running under <c>B8b</c>'s owned <see cref="RaviaWebHost"/> scratch fallback and <see cref="RaviaWebGpuHost"/>.</item>
/// <item>Exact <c>0 B</c> steady-state GC across Web and WebGPU render + input loops.</item>
/// </list>
/// </summary>
[Collection("WebZeroGc")]
public sealed class Wave8BM15IntegrationTests
{
    private sealed class Wave8BVectorCanvasControl : RaviaComponent
    {
        public const uint DragCanvasKey = 1u;
        public const uint ClickCanvasKey = 2u;

        private readonly CanvasPath _accentPath = BuildAccentPath();
        private readonly CanvasPoint[] _wavePoints =
        [
            new(12f, 52f),
            new(58f, 34f),
            new(112f, 48f),
            new(168f, 26f),
            new(224f, 44f),
        ];

        private float _fraction = 0.25f;
        private bool _dragging;
        private int _clicks;

        public float Fraction => _fraction;

        public bool IsDragging => _dragging;

        public int Clicks => _clicks;

        public float LastDragWidth { get; private set; }

        public float LastDragHeight { get; private set; }

        public uint LastDragStableKey { get; private set; }

        public InteractionState LastDragState { get; private set; }

        public CanvasBudget LastInitialBudget { get; private set; }

        public CanvasBudget LastRemainingBudget { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(360f),
                Height = Dimension.Px(220f),
                Padding = Edges.All(8f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };

            _ = b.OpenCol(in root, b.OwnerId.Value, 100u);
            try
            {
                Style dragStyle = Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Height = Dimension.Px(96f),
                    BorderRadius = Corners.All(8f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };

                uint dragNode;
                uint dragKey;
                var c = b.Canvas(in dragStyle, InteractionMode.Drag, key: DragCanvasKey);
                try
                {
                    dragNode = c.NodeIndex;
                    dragKey = c.StableKey;
                    LastDragWidth = c.Width;
                    LastDragHeight = c.Height;
                    LastDragStableKey = dragKey;
                    LastDragState = c.State;
                    LastInitialBudget = c.RemainingBudget;

                    if (c.Width > 0f && c.Height > 0f)
                    {
                        GradientSpec bgGrad = GradientSpec.Linear(
                            90f,
                            ColorToken.FromTheme(ThemeColorId.Surface),
                            ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
                        c.PushClipRect(2f, 2f, c.Width - 4f, c.Height - 4f);
                        c.FillRectGradient(2f, 2f, c.Width - 4f, c.Height - 4f, in bgGrad);
                        c.DrawPolyline(_wavePoints, 2f, ColorToken.FromTheme(ThemeColorId.Accent));

                        float markerX = 16f + ((c.Width - 32f) * _fraction);
                        c.PushTransform(CanvasTransform.Translate(markerX, c.Height * 0.5f));
                        c.FillPath(_accentPath, ColorToken.FromTheme(ThemeColorId.Accent));
                        c.PopTransform();

                        int pct = (int)MathF.Round(_fraction * 100f);
                        c.DrawText(10f, 8f, c.Width - 20f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"W8B={pct}%");
                        c.PopClip();
                    }

                    LastRemainingBudget = c.RemainingBudget;
                }
                finally
                {
                    c.Dispose();
                }

                if (dragNode != ElementNode.NoneIndex)
                {
                    _ = b.TryAttachCursorStyle(dragNode, _dragging ? CursorStyle.Grabbing : CursorStyle.Grab);
                    b.SetAccessibilityRole(dragNode, b.OwnerId.Value, dragKey, AccessibilityRole.Slider);
                    b.SetTestId(dragNode, b.OwnerId.Value, dragKey, "w8b-drag-canvas");
                }

                Style clickStyle = Style.Default with
                {
                    Width = Dimension.Px(180f),
                    Height = Dimension.Px(48f),
                    BorderRadius = Corners.All(6f),
                };

                uint clickNode;
                uint clickKey;
                var c2 = b.Canvas(in clickStyle, InteractionMode.Click, key: ClickCanvasKey);
                try
                {
                    clickNode = c2.NodeIndex;
                    clickKey = c2.StableKey;
                    if (c2.Width > 0f && c2.Height > 0f)
                    {
                        c2.FillRect(0f, 0f, c2.Width, c2.Height, ColorToken.FromTheme(ThemeColorId.Accent), radius: 6f);
                        c2.DrawText(8f, 14f, c2.Width - 16f, 12f, ColorToken.FromHexRgba(0xFFFFFFFFu), $"Clicks={_clicks}");
                    }
                }
                finally
                {
                    c2.Dispose();
                }

                if (clickNode != ElementNode.NoneIndex)
                {
                    _ = b.TryAttachCursorStyle(clickNode, CursorStyle.Pointer);
                    b.SetTestId(clickNode, b.OwnerId.Value, clickKey, "w8b-click-canvas");
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == DragCanvasKey)
            {
                switch (e.Kind)
                {
                    case UiEventKind.PointerDown:
                        _dragging = true;
                        UpdateFractionFromPointer(e.PointerX);
                        StateHasChanged();
                        break;
                    case UiEventKind.PointerMove when _dragging:
                        UpdateFractionFromPointer(e.PointerX);
                        StateHasChanged();
                        break;
                    case UiEventKind.PointerUp:
                    case UiEventKind.PointerCancel:
                        if (_dragging)
                        {
                            _dragging = false;
                            StateHasChanged();
                        }

                        break;
                    case UiEventKind.KeyDown when e.KeyCode == (ushort)KeyCode.Right:
                        _fraction = Math.Clamp(_fraction + 0.1f, 0f, 1f);
                        StateHasChanged();
                        break;
                }
            }
            else if (e.StableKey == ClickCanvasKey && e.Kind == UiEventKind.Click)
            {
                _clicks++;
                StateHasChanged();
            }
        }

        private void UpdateFractionFromPointer(float pointerX)
        {
            if (TryGetSettledLayoutBox(out LayoutBox box, DragCanvasKey) && box.Width > 1f)
            {
                _fraction = Math.Clamp((pointerX - box.X) / box.Width, 0f, 1f);
            }
            else
            {
                _fraction = Math.Clamp(pointerX / 320f, 0f, 1f);
            }
        }

        private static CanvasPath BuildAccentPath()
        {
            var path = new CanvasPath();
            path.MoveTo(0f, -10f);
            path.LineTo(10f, 0f);
            path.LineTo(0f, 10f);
            path.LineTo(-10f, 0f);
            path.Close();
            return path;
        }
    }

    private sealed class Wave8BControlsHost : RaviaComponent
    {
        private const uint SliderChildTypeId = 0x5738_4201u;
        private const uint NumericChildTypeId = 0x5738_4202u;

        private static readonly RaviaCallbackDelegate<double> s_onSliderChanged = OnSliderChanged;
        private static readonly RaviaCallbackDelegate<double> s_onNumericChanged = OnNumericChanged;

        private readonly RaviaCallback<double> _onSliderChanged;
        private readonly RaviaCallback<double> _onNumericChanged;

        public Wave8BControlsHost()
        {
            _onSliderChanged = new RaviaCallback<double>(this, s_onSliderChanged);
            _onNumericChanged = new RaviaCallback<double>(this, s_onNumericChanged);
        }

        public double SliderValue { get; private set; } = 40.0;

        public double NumericValue { get; private set; } = 10.0;

        public int SliderChanges { get; private set; }

        public int NumericChanges { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(420f),
                Height = Dimension.Px(220f),
                Padding = Edges.All(12f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };

            _ = b.OpenCol(in root, b.OwnerId.Value, 1u);
            try
            {
                if (!b.TryGetChild(selfId, SliderChildTypeId, 10u, out Slider? slider, out ComponentId sliderId))
                {
                    slider = new Slider();
                    sliderId = b.MountChild(selfId, SliderChildTypeId, 10u, slider);
                }

                slider.Value = SliderValue;
                slider.Min = 0.0;
                slider.Max = 100.0;
                slider.Step = 5.0;
                slider.TestId = "w8b-slider";
                slider.ValueChanged = _onSliderChanged;
                b.RenderChild(slider, sliderId, paramsChanged: true);

                if (!b.TryGetChild(selfId, NumericChildTypeId, 20u, out NumericField? numeric, out ComponentId numericId))
                {
                    numeric = new NumericField();
                    numericId = b.MountChild(selfId, NumericChildTypeId, 20u, numeric);
                }

                numeric.Value = NumericValue;
                numeric.Min = 0.0;
                numeric.Max = 100.0;
                numeric.Step = 2.0;
                numeric.TestId = "w8b-numeric";
                numeric.ValueChanged = _onNumericChanged;
                b.RenderChild(numeric, numericId, paramsChanged: true);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void OnSliderChanged(object receiver, double value)
        {
            var host = (Wave8BControlsHost)receiver;
            host.SliderValue = value;
            host.SliderChanges++;
            host.StateHasChanged();
        }

        private static void OnNumericChanged(object receiver, double value)
        {
            var host = (Wave8BControlsHost)receiver;
            host.NumericValue = value;
            host.NumericChanges++;
            host.StateHasChanged();
        }
    }

    private sealed class SyncCanvasCountingBackend : IRaviaWebDomBackend
    {
        private const int RecordHeaderBytes = 30;
        private readonly InMemoryWebDomBackend _inner = new();

        public InMemoryWebDomBackend Inner => _inner;

        public int SyncCanvasCount { get; private set; }

        public int LastBatchSyncCanvasCount { get; private set; }

        public void ResetBatchCounters() => LastBatchSyncCanvasCount = 0;

        public void MountRootElement(string rootElementId) => _inner.MountRootElement(rootElementId);

        public LayoutBox GetViewportBounds() => _inner.GetViewportBounds();

        public WebViewportSnapshot GetViewportSnapshot() => _inner.GetViewportSnapshot();

        public void SetGeneratedCss(string css) => _inner.SetGeneratedCss(css);

        public void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer)
        {
            LastBatchSyncCanvasCount = 0;
            if (commandBuffer.Length >= 4)
            {
                uint count = BinaryPrimitives.ReadUInt32LittleEndian(commandBuffer.Slice(0, 4));
                int offset = 4;
                for (uint i = 0; i < count && offset + RecordHeaderBytes <= commandBuffer.Length; i++)
                {
                    WebDomPatchOp op = (WebDomPatchOp)commandBuffer[offset];
                    ushort p1Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 22, 2));
                    ushort p2Len = BinaryPrimitives.ReadUInt16LittleEndian(commandBuffer.Slice(offset + 24, 2));
                    offset += RecordHeaderBytes;
                    if (offset + p1Len + p2Len > commandBuffer.Length)
                    {
                        break;
                    }

                    offset += p1Len + p2Len;
                    if (op == WebDomPatchOp.SyncCanvas)
                    {
                        SyncCanvasCount++;
                        LastBatchSyncCanvasCount++;
                    }
                }
            }

            _inner.ApplyBinaryPatches(commandBuffer);
        }

        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public async Task Wave8B_ExpandedCanvasScope_WorksAcrossRaviaWebHostAndRaviaWebGpuHost_WithZeroSteadyStateGc()
    {
        // 1. RaviaWebHost (HTML): vector CanvasScope emits SyncCanvas, routes Drag/Key/Click via SimpleEventSlot, and allocates 0 B in steady state.
        using var htmlBackend = new SyncCanvasCountingBackend();
        using var htmlHost = new RaviaWebHost(htmlBackend);
        var htmlCanvas = new Wave8BVectorCanvasControl();
        ComponentId htmlCompId = htmlHost.MountRoot(htmlCanvas, "w8b-html");

        Assert.Equal(Wave8BVectorCanvasControl.DragCanvasKey, htmlCanvas.LastDragStableKey);
        Assert.True(htmlCanvas.LastRemainingBudget.RemainingCommands < htmlCanvas.LastInitialBudget.RemainingCommands);
        Assert.True(htmlCanvas.LastRemainingBudget.RemainingPoints < htmlCanvas.LastInitialBudget.RemainingPoints);
        Assert.True(htmlCanvas.LastRemainingBudget.RemainingGradients < htmlCanvas.LastInitialBudget.RemainingGradients);
        Assert.True(htmlCanvas.LastRemainingBudget.RemainingUtf8Bytes < htmlCanvas.LastInitialBudget.RemainingUtf8Bytes);
        Assert.Equal(2, htmlBackend.SyncCanvasCount);

        Assert.True(htmlBackend.Inner.TryFindNodeByTestId("w8b-drag-canvas", out uint dragComp, out uint dragKey, out ushort dragSlot));
        Assert.Equal(htmlCompId.Value, dragComp);
        Assert.Equal(Wave8BVectorCanvasControl.DragCanvasKey, dragKey);
        Assert.Equal(ElementNode.SimpleEventSlot, dragSlot);

        Assert.True(htmlBackend.Inner.TryFindNodeByTestId("w8b-click-canvas", out uint clickComp, out uint clickKey, out ushort clickSlot));
        Assert.Equal(htmlCompId.Value, clickComp);
        Assert.Equal(Wave8BVectorCanvasControl.ClickCanvasKey, clickKey);
        Assert.Equal(ElementNode.SimpleEventSlot, clickSlot);

        Assert.True(htmlHost.DispatchLayoutMeasure(dragComp, dragKey, 10f, 20f, 320f, 96f));
        _ = htmlHost.RenderFrame();
        Assert.Equal(320f, htmlCanvas.LastDragWidth);
        Assert.Equal(96f, htmlCanvas.LastDragHeight);

        // Steady-state unchanged re-render emits 0 patches and 0 SyncCanvas patches.
        int syncBeforeSteady = htmlBackend.SyncCanvasCount;
        htmlBackend.ResetBatchCounters();
        htmlCanvas.TriggerRender();
        int steadyPatches = htmlHost.RenderFrame();
        Assert.Equal(0, steadyPatches);
        Assert.Equal(syncBeforeSteady, htmlBackend.SyncCanvasCount);
        Assert.Equal(0, htmlBackend.LastBatchSyncCanvasCount);

        // Drag + KeyDown + Click dispatch via SimpleEventSlot -> OnEvent.
        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(dragComp, dragKey, dragSlot, UiEventKind.PointerDown, pointerX: 250f, pointerY: 50f)));
        Assert.True(htmlCanvas.IsDragging);
        Assert.True(htmlCanvas.Fraction > 0.7f);
        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(dragComp, dragKey, dragSlot, UiEventKind.PointerUp, pointerX: 250f, pointerY: 50f)));
        Assert.False(htmlCanvas.IsDragging);
        _ = htmlHost.RenderFrame();
        Assert.Equal(1, htmlBackend.LastBatchSyncCanvasCount);

        float afterDrag = htmlCanvas.Fraction;
        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(dragComp, dragKey, dragSlot, UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right)));
        Assert.True(htmlCanvas.Fraction > afterDrag);
        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(clickComp, clickKey, clickSlot, UiEventKind.Click)));
        Assert.Equal(1, htmlCanvas.Clicks);
        _ = htmlHost.RenderFrame();

        var clickEvent = new WebInputEvent(clickComp, clickKey, clickSlot, UiEventKind.Click);
        for (int i = 0; i < 6; i++)
        {
            _ = htmlHost.DispatchWebEvent(in clickEvent);
            _ = htmlHost.RenderFrame();
        }

        long htmlBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = htmlHost.DispatchWebEvent(in clickEvent);
            _ = htmlHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - htmlBefore);

        // 2. RaviaWebGpuHost (WebGPU): vector CanvasScope encodes Canvas2D wire bytes, emits standalone surface, handles drag & key, and allocates 0 B in steady state.
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("w8b-gpu", 400f, 260f, 2f));
        var gpuCanvas = new Wave8BVectorCanvasControl();
        _ = gpuHost.MountRoot(gpuCanvas);

        ReadOnlySpan<byte> wire = gpuBackend.LastCanvasEncodedCommandBytes;
        Assert.True(wire.Length > WebGpuCanvas2DEncoder.HeaderBytes);
        Assert.Equal(WebGpuCanvas2DEncoder.WireVersion, wire[0]);
        Assert.Equal(320f, gpuCanvas.LastDragWidth);
        Assert.Equal(96f, gpuCanvas.LastDragHeight);

        bool sawCanvasSurface = false;
        foreach (WebGpuPrimitiveInstance inst in gpuBackend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            uint tier = (inst.PackedMeta >> 24) & 0xFFu;
            if (kind == WebGpuPrimitiveInstance.KindImage && tier == 1u)
            {
                sawCanvasSurface = true;
                break;
            }
        }

        Assert.True(sawCanvasSurface);

        // Drag on the WebGPU canvas (inside 8px padding: x in [8, 328], y in [8, 104]).
        Assert.True(gpuHost.DispatchPointerDown(248f, 56f));
        _ = gpuHost.RenderFrame();
        Assert.True(gpuCanvas.IsDragging);
        Assert.True(gpuCanvas.LastDragState.IsPressed);
        Assert.True(gpuCanvas.Fraction > 0.7f);

        Assert.True(gpuHost.DispatchPointerUp(248f, 56f));
        _ = gpuHost.RenderFrame();
        Assert.False(gpuCanvas.IsDragging);

        float gpuAfterDrag = gpuCanvas.Fraction;
        Assert.True(gpuHost.DispatchKeyDown(KeyCode.Right));
        _ = gpuHost.RenderFrame();
        Assert.True(gpuCanvas.Fraction > gpuAfterDrag);

        for (int i = 0; i < 6; i++)
        {
            gpuCanvas.TriggerRender();
            _ = gpuHost.RenderFrame();
        }

        long gpuBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            gpuCanvas.TriggerRender();
            _ = gpuHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gpuBefore);
    }

    [Fact]
    public async Task Wave8B_PortedSliderAndNumericField_WorkInRaviaWebHostAndRaviaWebGpuHost_WithZeroSteadyStateGc()
    {
        // 1. RaviaWebHost (HTML): Slider (b.GetInteraction + SimpleEventSlot) and NumericField (SimpleEventSlot steppers) run cleanly under RenderOwned.
        using var htmlDom = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(htmlDom);
        var htmlControls = new Wave8BControlsHost();
        _ = htmlHost.MountRoot(htmlControls, "w8b-controls-html");

        Assert.True(htmlDom.TryFindNodeByTestId("w8b-slider", out uint slComp, out uint slKey, out ushort slSlot));
        Assert.Equal(ElementNode.SimpleEventSlot, slSlot);
        Assert.True(htmlHost.DispatchLayoutMeasure(slComp, slKey, x: 12f, y: 12f, width: 396f, height: 32f));
        _ = htmlHost.RenderFrame();

        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(slComp, slKey, slSlot, UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right)));
        Assert.Equal(45.0, htmlControls.SliderValue);
        _ = htmlHost.RenderFrame();

        // NumericField stepper "+" uses SimpleEventSlot + IncBtnKey ('NUMP') on the mounted NumericField component.
        const uint numericIncBtnKey = 0x4E55_4D50u;
        Assert.Contains("aria-label=\"Increase value\"", htmlDom.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.True(htmlDom.TryFindNodeByTestId("w8b-numeric", out uint numComp, out _, out _));
        Assert.True(htmlHost.DispatchWebEvent(new WebInputEvent(numComp, numericIncBtnKey, ElementNode.SimpleEventSlot, UiEventKind.Click)));
        Assert.Equal(12.0, htmlControls.NumericValue);
        _ = htmlHost.RenderFrame();

        var stepRight = new WebInputEvent(slComp, slKey, slSlot, UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right);
        var stepLeft = new WebInputEvent(slComp, slKey, slSlot, UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Left);
        for (int i = 0; i < 6; i++)
        {
            _ = htmlHost.DispatchWebEvent(in stepRight);
            _ = htmlHost.RenderFrame();
            _ = htmlHost.DispatchWebEvent(in stepLeft);
            _ = htmlHost.RenderFrame();
        }

        long htmlBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = htmlHost.DispatchWebEvent(in stepRight);
            _ = htmlHost.RenderFrame();
            _ = htmlHost.DispatchWebEvent(in stepLeft);
            _ = htmlHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - htmlBefore);

        // 2. RaviaWebGpuHost (WebGPU): Slider & NumericField mount and respond to pointer, stepper, keyboard, and text input with 0 B steady-state GC.
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("w8b-controls-gpu", 440f, 240f, 2f));
        var gpuControls = new Wave8BControlsHost();
        _ = gpuHost.MountRoot(gpuControls);

        // Click near right half of the slider (y ~ 28px inside 12px padding) to move value above 40.
        Assert.True(gpuHost.DispatchPointerDown(320f, 28f));
        _ = gpuHost.RenderFrame();
        Assert.True(gpuHost.DispatchPointerUp(320f, 28f));
        _ = gpuHost.RenderFrame();
        Assert.True(gpuControls.SliderValue > 50.0);

        // Activate NumericField '+' stepper via real pointer click in RaviaWebGpuHost (10 -> 12).
        const uint numericInputKey = 0x4E55_4D49u;
        LayoutBox incBtnBox = FindNodeBoxByKey(gpuHost, numericIncBtnKey);
        Assert.True(incBtnBox.Width > 0f && incBtnBox.Height > 0f);
        Assert.True(gpuHost.DispatchPointerClick(incBtnBox.X + (incBtnBox.Width * 0.5f), incBtnBox.Y + (incBtnBox.Height * 0.5f)));
        _ = gpuHost.RenderFrame();
        Assert.Equal(12.0, gpuControls.NumericValue);

        // Focus NumericField input, edit via text input + Enter (12 -> 28), then step via KeyCode.Up (28 -> 30).
        LayoutBox numInputBox = FindNodeBoxByKey(gpuHost, numericInputKey);
        Assert.True(numInputBox.Width > 0f && numInputBox.Height > 0f);
        Assert.True(gpuHost.DispatchPointerClick(numInputBox.X + (numInputBox.Width * 0.5f), numInputBox.Y + (numInputBox.Height * 0.5f)));
        _ = gpuHost.RenderFrame();
        _ = gpuHost.DispatchKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = gpuHost.DispatchTextInput("28"u8);
        _ = gpuHost.DispatchKeyDown(KeyCode.Enter);
        _ = gpuHost.RenderFrame();
        Assert.Equal(28.0, gpuControls.NumericValue);

        _ = gpuHost.DispatchKeyDown(KeyCode.Up);
        _ = gpuHost.RenderFrame();
        Assert.Equal(30.0, gpuControls.NumericValue);

        for (int i = 0; i < 6; i++)
        {
            _ = gpuHost.DispatchKeyDown(KeyCode.Up);
            _ = gpuHost.RenderFrame();
            _ = gpuHost.DispatchKeyDown(KeyCode.Down);
            _ = gpuHost.RenderFrame();
        }

        long gpuBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = gpuHost.DispatchKeyDown(KeyCode.Up);
            _ = gpuHost.RenderFrame();
            _ = gpuHost.DispatchKeyDown(KeyCode.Down);
            _ = gpuHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gpuBefore);
    }

    private static LayoutBox FindNodeBoxByKey(RaviaWebGpuHost host, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        return default;
    }
}
