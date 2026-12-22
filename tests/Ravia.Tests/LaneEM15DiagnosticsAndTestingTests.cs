using System.Globalization;
using System.Text;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneE;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEM15DiagnosticsAndTestingTests
{
    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class LocalStepper : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;

        public int Value { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style row = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
            };
            _ = b.OpenRow(in row, selfId.Value, 10u);
            try
            {
                _ = b.Button("Down"u8, key: DownKey);
                _ = b.Button("Up"u8, key: UpKey);
            }
            finally
            {
                b.CloseRow();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == DownKey)
            {
                Value--;
                StateHasChanged();
            }
            else if (e.StableKey == UpKey)
            {
                Value++;
                StateHasChanged();
            }
        }
    }

    private sealed class DualStepperHostPage : RaviaComponent
    {
        private const uint StepperTypeId = 1u;

        public uint SecondInstanceKey { get; set; } = 2u;
        public bool MountLeadingFiller { get; set; }
        public LocalStepper? First { get; private set; }
        public LocalStepper? Second { get; private set; }
        public ComponentId FirstId { get; private set; }
        public ComponentId SecondId { get; private set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in col, selfId.Value, 100u);
            try
            {
                if (MountLeadingFiller)
                {
                    if (!b.TryGetChild(selfId, 99u, 1u, out PassiveUnkeyedChild? filler, out ComponentId fillerId))
                    {
                        filler = new PassiveUnkeyedChild();
                        fillerId = b.MountChild(selfId, 99u, 1u, filler);
                    }

                    b.RenderChild(filler, fillerId, paramsChanged: false, forceRender: true);
                }

                if (!b.TryGetChild(selfId, StepperTypeId, 1u, out LocalStepper? first, out ComponentId firstId))
                {
                    first = new LocalStepper();
                    firstId = b.MountChild(selfId, StepperTypeId, 1u, first);
                }

                if (!b.TryGetChild(selfId, StepperTypeId, SecondInstanceKey, out LocalStepper? second, out ComponentId secondId))
                {
                    second = new LocalStepper();
                    secondId = b.MountChild(selfId, StepperTypeId, SecondInstanceKey, second);
                }

                First = first;
                Second = second;
                FirstId = firstId;
                SecondId = secondId;
                b.RenderChild(first, firstId, paramsChanged: false, forceRender: true);
                b.RenderChild(second, secondId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class ParityAndCollisionScene : RaviaComponent
    {
        public const uint CollidingButtonKey = 77u;

        public bool ShowOverlay { get; set; }
        public bool HideCollidingPair { get; set; }
        public bool HideSecondCollidingOnly { get; set; }
        public int ClickCount { get; private set; }
        public int Slot12PointerDownCount { get; private set; }
        public uint LastClickedNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public float LastClickPointerY { get; private set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style boxStyle = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                Flags = HideCollidingPair ? StyleFlags.DisplayNone : StyleFlags.None,
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            try
            {
                _ = b.Text(in labelStyle, "Repeated"u8, selfId.Value, 10u);
                _ = b.Text(in labelStyle, "Repeated"u8, selfId.Value, 11u);

                // Two colliding nodes sharing (selfId, CollidingButtonKey) with distinct bounds & EventSlotIds.
                uint first = b.OpenButton(in boxStyle, selfId.Value, CollidingButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                b.SetTestId(first, selfId.Value, CollidingButtonKey, "collide-first");
                _ = b.Text(in labelStyle, "Collide A"u8);
                b.CloseButton();

                Style secondBoxStyle = HideSecondCollidingOnly
                    ? boxStyle with { Flags = StyleFlags.DisplayNone }
                    : boxStyle;
                uint second = b.OpenButton(in secondBoxStyle, selfId.Value, CollidingButtonKey, InteractionPresets.Click, eventSlotId: 12);
                b.SetTestId(second, selfId.Value, CollidingButtonKey, "collide-second");
                _ = b.Text(in labelStyle, "Collide B"u8);
                b.CloseButton();

                if (ShowOverlay)
                {
                    Style overlayStyle = Style.Default with
                    {
                        Width = Dimension.Px(200f),
                        Height = Dimension.Px(80f),
                        Direction = FlexDirection.Column,
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    };
                    _ = b.OpenOverlay(in overlayStyle, OverlayPlacement.ViewportCenter, 0, false, false, false, selfId.Value, 50u);
                    _ = b.Text(in labelStyle, "Repeated"u8, selfId.Value, 51u);
                    _ = b.Text(in labelStyle, "Repeated"u8, selfId.Value, 52u);
                    b.CloseOverlay();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == CollidingButtonKey)
            {
                ClickCount++;
                LastClickedNodeIndex = e.NodeIndex;
                LastClickPointerY = e.PointerY;
                StateHasChanged();
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 12)
            {
                if (e.Kind == UiEventKind.PointerDown)
                {
                    Slot12PointerDownCount++;
                }
                else if (e.Kind == UiEventKind.Click)
                {
                    ClickCount++;
                    LastClickedNodeIndex = e.NodeIndex;
                    LastClickPointerY = e.PointerY;
                    StateHasChanged();
                }

                return;
            }

            base.DispatchEvent(slotId, in e);
        }
    }

    private sealed class PassiveUnkeyedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.OpenBox(Style.Default, selfId.Value, 0u);
            _ = b.Text(in labelStyle, "Cross-Boundary Child Text"u8);
            b.CloseBox();
        }
    }

    private sealed class OwnerResolutionComponent : RaviaComponent
    {
        public const uint NestedButtonKey = 31u;
        public const uint GeneratedButtonKey = 32u;
        public const uint CrossBoundaryButtonKey = 33u;

        private readonly PassiveUnkeyedChild _passiveChild = new();

        public string OwnerMarker { get; } = "parent-owner-state";

        public override void InspectState(IDiagnosticsStateSink sink)
        {
            sink.AddString(nameof(OwnerMarker), DiagnosticsMemberKind.Property, "string", OwnerMarker);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            try
            {
                // Passive <Text> nested inside an intermediate unkeyed (selfId, 0, 0) box inside a SimpleEventSlot button.
                _ = b.OpenButton(in btnStyle, selfId.Value, NestedButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                _ = b.OpenBox(Style.Default, selfId.Value, 0u);
                _ = b.Text(in labelStyle, "Nested Passive Text"u8);
                b.CloseBox();
                b.CloseButton();

                // Generated slot button (slot = 7).
                _ = b.OpenButton(in btnStyle, selfId.Value, GeneratedButtonKey, InteractionPresets.Click, eventSlotId: 7);
                _ = b.Text(in labelStyle, "Generated Slot Text"u8);
                b.CloseButton();

                // Passive child component with unkeyed root (childId, 0) nested inside parent-owned button (selfId, CrossBoundaryButtonKey).
                _ = b.OpenButton(in btnStyle, selfId.Value, CrossBoundaryButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                if (!b.TryGetChild(selfId, 100u, 1u, out PassiveUnkeyedChild? passiveChild, out ComponentId passiveChildId))
                {
                    passiveChild = _passiveChild;
                    passiveChildId = b.MountChild(selfId, 100u, 1u, passiveChild);
                }

                b.RenderChild(passiveChild, passiveChildId, paramsChanged: false, forceRender: true);
                b.CloseButton();
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class LayoutOnlyFrameRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return default;
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class HostlessButtonScene : IRaviaScene
    {
        public const uint RawOwnerId = 42u;
        public const uint RawButtonKey = 7u;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public ComponentHost? DiagnosticsComponentHost => null;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style btn = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style txt = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, RawOwnerId, 1u);
            _ = b.OpenButton(in btn, RawOwnerId, RawButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            _ = b.OpenBox(Style.Default, RawOwnerId, 0u);
            _ = b.Text(in txt, "Hostless Label"u8);
            b.CloseBox();
            b.CloseButton();
            b.CloseCol();
        }
    }

    private sealed class DuplicateScenariosComponent : RaviaComponent
    {
        public bool EmitHoverableOffscreenDuplicate { get; set; }
        public bool EmitCanvasMixedDuplicate { get; set; }
        public bool EmitDisplayNoneDuplicate { get; set; }
        public bool EmitTwoDistinctDuplicatePairs { get; set; }
        public bool EmitThreeWayCollision { get; set; }
        public bool EmitUnprojectedArenaOnlyCollision { get; set; }
        public bool EmitUnprojectedPasswordInputCollision { get; set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Direction = FlexDirection.Column,
                Overflow = OverflowMode.Clip,
                Padding = Edges.All(8f),
                GapRow = 6f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style item = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(32f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style hiddenParent = Style.Default with
            {
                Direction = FlexDirection.Column,
                Flags = StyleFlags.DisplayNone,
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            try
            {
                if (EmitHoverableOffscreenDuplicate)
                {
                    // Hoverable-only (not Clickable/Focusable/KeyInput) + pushed off-screen via large top margin.
                    uint h1 = b.Box(in item, selfId.Value, 101u, InteractionFlags.Hoverable, ElementNode.NoEventSlot);
                    b.SetTestId(h1, selfId.Value, 101u, "hover-first");

                    Style offscreen = item with { Margin = new Edges(500f, 0f, 0f, 0f) };
                    uint h2 = b.Box(in offscreen, selfId.Value, 101u, InteractionFlags.Hoverable, ElementNode.NoEventSlot);
                    b.SetTestId(h2, selfId.Value, 101u, "hover-second");
                }

                if (EmitCanvasMixedDuplicate)
                {
                    // Mixed Container button + passive ElementKind.Canvas sharing key 202.
                    uint btn = b.Button("Mixed"u8, key: 202u);
                    b.SetTestId(btn, selfId.Value, 202u, "mixed-btn");

                    Style canvasStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
                    var c = b.Canvas(in canvasStyle, InteractionMode.None, key: 202u);
                    uint canvasIdx = c.NodeIndex;
                    c.Dispose();
                    if (canvasIdx != ElementNode.NoneIndex)
                    {
                        b.SetTestId(canvasIdx, selfId.Value, 202u, "mixed-canvas");
                    }
                }

                if (EmitDisplayNoneDuplicate)
                {
                    _ = b.Button("Visible One"u8, key: 303u);

                    // Nested inside a DisplayNone container — must be ignored by both DuplicateTargetDiagnostics and VisualLinter.
                    _ = b.OpenCol(in hiddenParent, selfId.Value, 304u);
                    _ = b.Button("Hidden Duplicate"u8, key: 303u);
                    b.CloseCol();
                }

                if (EmitTwoDistinctDuplicatePairs)
                {
                    uint a1 = b.Button("PairA-1"u8, key: 401u);
                    b.SetTestId(a1, selfId.Value, 401u, "pair-a-1");
                    uint a2 = b.Button("PairA-2"u8, key: 401u);
                    b.SetTestId(a2, selfId.Value, 401u, "pair-a-2");

                    uint b1 = b.Button("PairB-1"u8, key: 402u);
                    b.SetTestId(b1, selfId.Value, 402u, "pair-b-1");
                    uint b2 = b.Button("PairB-2"u8, key: 402u);
                    b.SetTestId(b2, selfId.Value, 402u, "pair-b-2");
                }

                if (EmitThreeWayCollision)
                {
                    uint t1 = b.Button("Tri-1"u8, key: 403u);
                    b.SetTestId(t1, selfId.Value, 403u, "tri-1");
                    uint t2 = b.Button("Tri-2"u8, key: 403u);
                    b.SetTestId(t2, selfId.Value, 403u, "tri-2");
                    uint t3 = b.Button("Tri-3"u8, key: 403u);
                    b.SetTestId(t3, selfId.Value, 403u, "tri-3");
                }

                if (EmitUnprojectedArenaOnlyCollision)
                {
                    // An overlay inside an Opacity=0 container is omitted from UiTreeProjector (projected == null),
                    // while remaining an active non-DisplayNone arena node scanned by VisualLinter.
                    VisualEffect invisibleFx = VisualEffect.Identity with { Opacity = 0f };
                    Style invisibleContainer = Style.Default with
                    {
                        Direction = FlexDirection.Column,
                    };
                    b.AttachVisualEffect(ref invisibleContainer, in invisibleFx);
                    _ = b.OpenCol(in invisibleContainer, selfId.Value, 410u);
                    _ = b.OpenOverlay(Style.Default, OverlayPlacement.ViewportCenter, 0, false, false, false, selfId.Value, 411u);
                    uint u1 = b.Button("ArenaOnly-1"u8, key: 404u);
                    b.SetTestId(u1, selfId.Value, 404u, "arena-only-1");
                    uint u2 = b.Button("ArenaOnly-2"u8, key: 404u);
                    b.SetTestId(u2, selfId.Value, 404u, "arena-only-2");
                    b.CloseOverlay();
                    b.CloseCol();
                }

                if (EmitUnprojectedPasswordInputCollision)
                {
                    VisualEffect invisibleFx = VisualEffect.Identity with { Opacity = 0f };
                    Style invisibleContainer = Style.Default with
                    {
                        Direction = FlexDirection.Column,
                    };
                    b.AttachVisualEffect(ref invisibleContainer, in invisibleFx);
                    _ = b.OpenCol(in invisibleContainer, selfId.Value, 420u);
                    _ = b.OpenOverlay(Style.Default, OverlayPlacement.ViewportCenter, 0, false, false, false, selfId.Value, 421u);
                    _ = b.TextInput(
                        in item,
                        value: "s3cr3t",
                        hasControlledValue: true,
                        isPassword: true,
                        isReadOnly: true,
                        componentId: selfId.Value,
                        stableKey: 405u);
                    _ = b.TextInput(
                        in item,
                        value: "s3cr3t",
                        hasControlledValue: true,
                        isPassword: true,
                        isReadOnly: true,
                        componentId: selfId.Value,
                        stableKey: 405u);
                    b.CloseOverlay();
                    b.CloseCol();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    [Fact]
    public void E8a_MF1_UiTargetByIdentityAndTestHostLookups_ValidateZeroContractsAndDescribe()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(0u, 1u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(1u, 0u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(ComponentId.None, 1u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(new ComponentId(5u), 0u));

        // Raw ComponentId (without generation) is accepted so standalone raw-ID scenes work.
        UiTarget rawTarget = UiTarget.ByIdentity(new ComponentId(42u), 7u);
        Assert.Equal(UiTargetKind.Element, rawTarget.Kind);
        Assert.Equal(42u, rawTarget.ComponentId);
        Assert.Equal(7u, rawTarget.StableKey);
        Assert.Equal(ElementNode.NoneIndex, rawTarget.NodeIndex);
        Assert.Equal("Identity(comp=42, key=7)", rawTarget.Describe());

        using RaviaTestHost<DualStepperHostPage> host = RaviaTestHost.Create(new DualStepperHostPage());
        host.PumpAndSettle();

        Assert.Null(host.FindByIdentity(0u, LocalStepper.UpKey));
        Assert.Null(host.FindByIdentity(host.Root.FirstId, 0u));
        Assert.Null(host.FindByIdentity(ComponentId.None, LocalStepper.UpKey));
        Assert.Empty(host.FindAllByStableKey(0u));
    }

    [Fact]
    public async Task E8a_MF1_DualStepper_ClickKeyboardAssistiveAndStaleRemount_WorkAcrossHostAndRemoteDriver()
    {
        using RaviaTestHost<DualStepperHostPage> host = RaviaTestHost.Create(new DualStepperHostPage());
        host.PumpAndSettle();

        IReadOnlyList<UiElementRef> upButtons = host.FindAllByStableKey(LocalStepper.UpKey);
        Assert.Equal(2, upButtons.Count);
        Assert.NotEqual(upButtons[0].ComponentId, upButtons[1].ComponentId);
        Assert.Equal(LocalStepper.UpKey, upButtons[1].StableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, upButtons[1].EventSlotId);

        UiElementRef? secondFound = host.FindByIdentity(host.Root.SecondId, LocalStepper.UpKey);
        Assert.NotNull(secondFound);
        Assert.Equal(upButtons[1].ComponentId, secondFound.ComponentId);
        Assert.Equal(ElementNode.SimpleEventSlot, secondFound.EventSlotId);

        UiTarget secondUpTarget = UiTarget.ByIdentity(host.Root.SecondId, LocalStepper.UpKey);

        // 1. Click activation via RaviaTestHost.
        await host.TapAsync(secondUpTarget);
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.Root.First!.Value);
        Assert.Equal(1, host.Root.Second!.Value);

        // 2. Keyboard activation (focused from tap -> Space activates Stepper #2).
        await host.SendKeyAsync(KeyCode.Space);
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.Root.First.Value);
        Assert.Equal(2, host.Root.Second.Value);

        // 3. Assistive activation via FrameLoopController.PerformAccessibilityPress.
        bool assistiveHandled = host.Controller.PerformAccessibilityPress(
            secondFound.ComponentId,
            secondFound.StableKey,
            secondFound.EventSlotId);
        Assert.True(assistiveHandled);
        host.PumpAndSettle();
        Assert.Equal(0, host.Root.First.Value);
        Assert.Equal(3, host.Root.Second.Value);

        // 4. Remote driver click activation by UiTarget.ByIdentity.
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("E8a-MF1", Port: 0));
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        await remote.TapAsync(secondUpTarget);
        await remote.WaitForSettledAsync();
        Assert.Equal(0, host.Root.First.Value);
        Assert.Equal(4, host.Root.Second.Value);

        // 5. Remount Stepper #2 under a new child key -> old ComponentId is invalidated.
        ComponentId staleSecondId = host.Root.SecondId;
        host.Root.SecondInstanceKey = 3u;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        Assert.NotEqual(staleSecondId.Value, host.Root.SecondId.Value);
        Assert.Equal(0, host.Root.Second.Value);
        Assert.Null(host.FindByIdentity(staleSecondId, LocalStepper.UpKey));

        bool stalePress = host.Controller.PerformAccessibilityPress(
            staleSecondId.Value,
            LocalStepper.UpKey,
            ElementNode.SimpleEventSlot);
        Assert.False(stalePress);
        host.PumpAndSettle();
        Assert.Equal(0, host.Root.First.Value);
        Assert.Equal(0, host.Root.Second.Value);
    }

    [Fact]
    public async Task E8a_MF2_HostAndRemoteDriver_ParityOnRepeatedLabelsAndCollidingNodeIndexTieBreak()
    {
        await using DiagnosticsLoopbackRig<ParityAndCollisionScene> rig = await DiagnosticsLoopbackRig<ParityAndCollisionScene>.StartAsync(
            static () => new ParityAndCollisionScene());
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // 1. Repeated label parity in base layer (first match wins on both host and remote driver).
        UiElementRef? hostBase = await rig.InvokeOnUiAsync(static h => h.FindByTextAsync("Repeated").GetAwaiter().GetResult());
        UiElementRef? remoteBase = await remote.FindByTextAsync("Repeated");
        Assert.NotNull(hostBase);
        Assert.NotNull(remoteBase);
        Assert.Equal(hostBase.NodeIndex, remoteBase.NodeIndex);
        Assert.Equal(10u, hostBase.StableKey);

        // 2. Repeated label parity with active OverlayPortal (first match in highest overlay layer wins on both).
        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.ShowOverlay = true;
            h.Root.TriggerRerender();
            h.PumpAndSettle();
        });
        UiElementRef? hostOv = await rig.InvokeOnUiAsync(static h => h.FindByTextAsync("Repeated").GetAwaiter().GetResult());
        UiElementRef? remoteOv = await remote.FindByTextAsync("Repeated");
        Assert.NotNull(hostOv);
        Assert.NotNull(remoteOv);
        Assert.Equal(hostOv.NodeIndex, remoteOv.NodeIndex);
        Assert.Equal(51u, hostOv.StableKey);
        Assert.True(hostOv.OverlayLayer > 0);

        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.ShowOverlay = false;
            h.Root.TriggerRerender();
            h.PumpAndSettle();
        });

        // 3. Colliding (ComponentId, StableKey) NodeIndex tie-break via UiTarget.FromElement(second).
        IReadOnlyList<UiElementRef> colliding = await rig.InvokeOnUiAsync(static h => h.FindAllByStableKey(ParityAndCollisionScene.CollidingButtonKey));
        Assert.Equal(2, colliding.Count);
        Assert.Equal(colliding[0].ComponentId, colliding[1].ComponentId);
        Assert.Equal(colliding[0].StableKey, colliding[1].StableKey);
        Assert.NotEqual(colliding[0].NodeIndex, colliding[1].NodeIndex);
        Assert.Equal(ElementNode.SimpleEventSlot, colliding[0].EventSlotId);
        Assert.Equal((ushort)12, colliding[1].EventSlotId);

        UiTarget secondCollidingTarget = UiTarget.FromElement(colliding[1]);

        // Host tap on secondCollidingTarget hits colliding[1] (exact NodeIndex tie-break -> PointerDown on slot 12 & Click at colliding[1].NodeIndex).
        await rig.InvokeOnUiAsync(h =>
        {
            h.TapAsync(secondCollidingTarget).GetAwaiter().GetResult();
            h.PumpAndSettle();
        });
        (int afterHostClicks, int afterHostSlot12Downs, uint afterHostNode, float afterHostY) = await rig.InvokeOnUiAsync(
            static h => (h.Root.ClickCount, h.Root.Slot12PointerDownCount, h.Root.LastClickedNodeIndex, h.Root.LastClickPointerY));
        Assert.Equal(1, afterHostClicks);
        Assert.Equal(1, afterHostSlot12Downs);
        Assert.Equal(colliding[1].NodeIndex, afterHostNode);
        Assert.InRange(MathF.Abs(afterHostY - colliding[1].ClippedBounds.CenterY), 0f, 0.5f);

        // Remote driver inspect, FindByKey (non-zero EventSlotId wire round-trip), & tap on secondCollidingTarget also hit colliding[1].
        UiElementRef? remoteSecond = await remote.FindByKeyAsync("collide-second");
        Assert.NotNull(remoteSecond);
        Assert.Equal(colliding[1].NodeIndex, remoteSecond.NodeIndex);
        Assert.Equal((ushort)12, remoteSecond.EventSlotId);

        DiagnosticsElementInspection? visibleInspect = await remote.InspectElementAsync(secondCollidingTarget);
        Assert.NotNull(visibleInspect);
        Assert.Equal(colliding[1].NodeIndex, visibleInspect.Element.NodeIndex);
        Assert.Equal((ushort)12, visibleInspect.Element.EventSlotId);

        // When NodeIndex has shifted/is stale, cross-frame (ComponentId, StableKey) fallback resolves colliding[0].
        DiagnosticsElementInspection? shiftedInspect = await remote.InspectElementAsync(secondCollidingTarget with { NodeIndex = 9999u });
        Assert.NotNull(shiftedInspect);
        Assert.Equal(colliding[0].NodeIndex, shiftedInspect.Element.NodeIndex);

        await remote.TapAsync(secondCollidingTarget);
        await remote.WaitForSettledAsync();
        (int afterRemoteClicks, int afterRemoteSlot12Downs, uint afterRemoteNode, float afterRemoteY) = await rig.InvokeOnUiAsync(
            static h => (h.Root.ClickCount, h.Root.Slot12PointerDownCount, h.Root.LastClickedNodeIndex, h.Root.LastClickPointerY));
        Assert.Equal(2, afterRemoteClicks);
        Assert.Equal(2, afterRemoteSlot12Downs);
        Assert.Equal(colliding[1].NodeIndex, afterRemoteNode);
        Assert.InRange(MathF.Abs(afterRemoteY - colliding[1].ClippedBounds.CenterY), 0f, 0.5f);

        // 4. Hiding ONLY the second colliding button still honors exact target.NodeIndex (does not fall back to visible sibling #1).
        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.HideSecondCollidingOnly = true;
            h.Root.TriggerRerender();
            h.PumpAndSettle();
        });

        DiagnosticsElementInspection? hiddenSecondOnly = await remote.InspectElementAsync(secondCollidingTarget);
        Assert.NotNull(hiddenSecondOnly);
        Assert.False(hiddenSecondOnly.Element.IsVisible);
        Assert.Equal(colliding[1].NodeIndex, hiddenSecondOnly.Element.NodeIndex);
        Assert.Equal((ushort)12, hiddenSecondOnly.Element.EventSlotId);
        Assert.Equal(colliding[1].ComponentId, hiddenSecondOnly.OwnerComponentId);
        Assert.Equal(colliding[1].StableKey, hiddenSecondOnly.OwnerStableKey);
        Assert.Equal((ushort)12, hiddenSecondOnly.OwnerEventSlotId);

        // Stale NodeIndex still falls back cleanly to the remaining visible colliding sibling.
        DiagnosticsElementInspection? staleWhileSecondHidden = await remote.InspectElementAsync(secondCollidingTarget with { NodeIndex = 9999u });
        Assert.NotNull(staleWhileSecondHidden);
        Assert.True(staleWhileSecondHidden.Element.IsVisible);
        Assert.Equal(colliding[0].NodeIndex, staleWhileSecondHidden.Element.NodeIndex);
        Assert.Equal(ElementNode.SimpleEventSlot, staleWhileSecondHidden.Element.EventSlotId);

        // 5. Hidden (DisplayNone) colliding pair also honors target.NodeIndex and EventSlotId via TryBuildHiddenArenaNode.
        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.HideSecondCollidingOnly = false;
            h.Root.HideCollidingPair = true;
            h.Root.TriggerRerender();
            h.PumpAndSettle();
        });

        DiagnosticsElementInspection? hiddenSecond = await remote.InspectElementAsync(secondCollidingTarget);
        Assert.NotNull(hiddenSecond);
        Assert.False(hiddenSecond.Element.IsVisible);
        Assert.Equal(colliding[1].NodeIndex, hiddenSecond.Element.NodeIndex);
        Assert.Equal((ushort)12, hiddenSecond.Element.EventSlotId);
        Assert.Equal(colliding[1].ComponentId, hiddenSecond.OwnerComponentId);
        Assert.Equal(colliding[1].StableKey, hiddenSecond.OwnerStableKey);
        Assert.Equal((ushort)12, hiddenSecond.OwnerEventSlotId);
    }

    [Fact]
    public async Task E8a_MF3_EventSlotIdLayoutJsonAndOwnerInspection_WorkAcrossFragmentsReorderAndHostlessScenes()
    {
        // 1. Mounted component: passive <Text> under intermediate (C, 0, 0) box inside SimpleEventSlot button + generated slot button.
        await using (DiagnosticsLoopbackRig<OwnerResolutionComponent> rig = await DiagnosticsLoopbackRig<OwnerResolutionComponent>.StartAsync(
            static () => new OwnerResolutionComponent()))
        await using (RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint))
        {
            uint rootCompId = await rig.InvokeOnUiAsync(static h => h.RootId.Value);

            UiElementRef? nestedText = await remote.FindByTextAsync("Nested Passive Text");
            Assert.NotNull(nestedText);
            Assert.Equal(0u, nestedText.ComponentId);
            Assert.Equal(0u, nestedText.StableKey);
            Assert.Equal(ElementNode.NoEventSlot, nestedText.EventSlotId);

            DiagnosticsElementInspection? nestedInspect = await remote.InspectElementAsync(nestedText);
            Assert.NotNull(nestedInspect);
            Assert.Equal(rootCompId, nestedInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.NestedButtonKey, nestedInspect.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, nestedInspect.OwnerEventSlotId);

            UiElementRef? genText = await remote.FindByTextAsync("Generated Slot Text");
            Assert.NotNull(genText);
            DiagnosticsElementInspection? genInspect = await remote.InspectElementAsync(genText);
            Assert.NotNull(genInspect);
            Assert.Equal(rootCompId, genInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.GeneratedButtonKey, genInspect.OwnerStableKey);
            Assert.Equal((ushort)7, genInspect.OwnerEventSlotId);

            // Cross-component boundary: passive child with unkeyed root (B, 0) inside parent-owned button (A, CrossBoundaryButtonKey).
            // Both InspectElementAsync (including ComponentTypeName & ComponentState) and SetStyleOverrideAsync must resolve to (A, CrossBoundaryButtonKey, SimpleEventSlot).
            UiElementRef? crossText = await remote.FindByTextAsync("Cross-Boundary Child Text");
            Assert.NotNull(crossText);
            DiagnosticsElementInspection? crossInspect = await remote.InspectElementAsync(crossText);
            Assert.NotNull(crossInspect);
            Assert.Equal(rootCompId, crossInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.CrossBoundaryButtonKey, crossInspect.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, crossInspect.OwnerEventSlotId);
            Assert.NotNull(crossInspect.ComponentTypeName);
            Assert.Contains(nameof(OwnerResolutionComponent), crossInspect.ComponentTypeName, StringComparison.Ordinal);
            Assert.DoesNotContain(nameof(PassiveUnkeyedChild), crossInspect.ComponentTypeName, StringComparison.Ordinal);
            Assert.Contains(crossInspect.ComponentState, e => e.Name == nameof(OwnerResolutionComponent.OwnerMarker) && e.StringValue == "parent-owner-state");

            await remote.SetStyleOverrideAsync(crossText, "opacity-50");
            DiagnosticsElementInspection? crossAfterOverride = await remote.InspectElementAsync(crossText);
            Assert.NotNull(crossAfterOverride);
            Assert.True(crossAfterOverride.HasStyleOverride);
            Assert.Equal(rootCompId, crossAfterOverride.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.CrossBoundaryButtonKey, crossAfterOverride.OwnerStableKey);
            _ = await remote.ClearStyleOverridesAsync();

            // LayoutGeometryJson round-trip preserves EventSlotId cleanly under NativeAOT source-generated JSON.
            string json = await rig.InvokeOnUiAsync(static h => h.DumpLayoutJson(indented: false));
            UiTreeSnapshot roundTripped = LayoutGeometryJson.Deserialize(json);
            UiTreeNode? foundSimple = null;
            UiTreeNode? foundGen = null;
            RaviaTestHost.VisitAll(roundTripped, n =>
            {
                if (n.StableKey == OwnerResolutionComponent.NestedButtonKey) foundSimple = n;
                if (n.StableKey == OwnerResolutionComponent.GeneratedButtonKey) foundGen = n;
            });
            Assert.NotNull(foundSimple);
            Assert.NotNull(foundGen);
            Assert.Equal(ElementNode.SimpleEventSlot, foundSimple.EventSlotId);
            Assert.Equal((ushort)7, foundGen.EventSlotId);
        }

        // 2. Reorderable RenderFragment<T> inside LaneEShowcasePage preserves owner identity & EventSlotId across Swap Rows.
        await using (DiagnosticsLoopbackRig<LaneEShowcasePage> rig = await DiagnosticsLoopbackRig<LaneEShowcasePage>.StartAsync(
            static () => new LaneEShowcasePage(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f }))
        await using (RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint))
        {
            uint pageId = await rig.InvokeOnUiAsync(static h => h.RootId.Value);

            DiagnosticsElementInspection? beforeSwap = await remote.InspectElementAsync(UiTarget.ByText("Ping #101"));
            Assert.NotNull(beforeSwap);
            Assert.Equal(pageId, beforeSwap.OwnerComponentId);
            Assert.Equal(LaneEShowcasePage.Item101ActionKey, beforeSwap.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, beforeSwap.OwnerEventSlotId);

            await remote.TapAsync(UiTarget.ByIdentity(pageId, LaneEShowcasePage.SwapRowsKey));
            await remote.WaitForSettledAsync();

            uint firstAfterSwap = await rig.InvokeOnUiAsync(static h => h.Root.FirstItemId);
            Assert.Equal(102u, firstAfterSwap);

            DiagnosticsElementInspection? afterSwap = await remote.InspectElementAsync(UiTarget.ByText("Ping #101"));
            Assert.NotNull(afterSwap);
            Assert.Equal(pageId, afterSwap.OwnerComponentId);
            Assert.Equal(LaneEShowcasePage.Item101ActionKey, afterSwap.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, afterSwap.OwnerEventSlotId);
        }

        // 3. Hostless standalone IRaviaScene still resolves OwnerComponentId/OwnerStableKey/OwnerEventSlotId.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var hostlessScene = new HostlessButtonScene();
        var controller = new FrameLoopController(
            hostlessScene,
            arena,
            new LayoutOnlyFrameRenderer(gpu),
            ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent hostlessAgent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("Hostless", Port: 0));
        await using RaviaRemoteDriver hostlessRemote = await RaviaRemoteDriver.ConnectAsync(hostlessAgent.BoundEndpoint);

        DiagnosticsElementInspection? hostlessInfo = await hostlessRemote.InspectElementAsync(UiTarget.ByText("Hostless Label"));
        Assert.NotNull(hostlessInfo);
        Assert.Null(hostlessInfo.ComponentTypeName);
        Assert.Equal(HostlessButtonScene.RawOwnerId, hostlessInfo.OwnerComponentId);
        Assert.Equal(HostlessButtonScene.RawButtonKey, hostlessInfo.OwnerStableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, hostlessInfo.OwnerEventSlotId);
    }

    [Fact]
    public async Task E8a_MF4_DuplicateTargets_AcrossHostVisualLinterRedlineAndRemoteRpc()
    {
        using RaviaTestHost<DuplicateScenariosComponent> host = RaviaTestHost.Create(
            new DuplicateScenariosComponent(),
            new RaviaTestHostOptions { LogicalWidth = 320f, LogicalHeight = 200f });
        host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("E8a-MF4", Port: 0));
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // 1. Clean baseline + DisplayNone duplicate ignored + active diagnostics overlay sentinel ignored.
        host.Root.EmitDisplayNoneDuplicate = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        await remote.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions { ShowHud = true, ShowSafeAreas = true });
        host.PumpAndSettle();

        Assert.False(host.TryFindDuplicateTarget(out _));
        host.AssertNoDuplicateTargets();
        Assert.Null(await remote.GetDuplicateTargetAsync());
        VisualLintReport cleanLint = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
        Assert.False(cleanLint.HasViolations);

        // Directly verify retained DiagnosticsOverlayIds.SentinelComponentId nodes are ignored by both scanners.
        using (var sentinelArena = new FrameArena())
        {
            InteractionSnapshot emptySnap = default;
            FrameBuilder sb = sentinelArena.BeginFrame(200f, 100f, 1f, in emptySnap, componentHost: null);
            Style rowStyle = Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(40f) };
            Style btnStyle = Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) };
            _ = sb.OpenRow(in rowStyle);
            _ = sb.Box(in btnStyle, DiagnosticsOverlayIds.SentinelComponentId, 7u, InteractionPresets.Button, ElementNode.SimpleEventSlot);
            _ = sb.Box(in btnStyle, DiagnosticsOverlayIds.SentinelComponentId, 7u, InteractionPresets.Button, ElementNode.SimpleEventSlot);
            sb.CloseRow();
            Assert.False(DuplicateTargetDiagnostics.TryFind(sentinelArena.ActiveNodes, out _));
            var emptyTree = new UiTreeSnapshot
            {
                LogicalWidth = 200f,
                LogicalHeight = 100f,
                DpiScale = 1f,
                Roots = Array.Empty<UiTreeNode>(),
            };
            ThemePalette darkPalette = host.Controller.ActivePalette;
            VisualLintReport sentinelLint = VisualLinter.Analyze(
                emptyTree,
                sentinelArena,
                host: null,
                textMetrics: null,
                in darkPalette,
                new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
            Assert.False(sentinelLint.HasViolations);
        }

        // 2. Hoverable-only & off-screen duplicate detected by host, VisualLinter (Path A), and RPC.
        host.Root.EmitDisplayNoneDuplicate = false;
        host.Root.EmitHoverableOffscreenDuplicate = true;
        host.Root.TriggerRerender();
        // Leave dirty to verify GetDuplicateTargetAsync calls EnsureFreshFrameIfDirtyOnUi()!
        DiagnosticsDuplicateTargetInfo? hoverRpc = await remote.GetDuplicateTargetAsync();
        Assert.NotNull(hoverRpc);
        Assert.Equal(host.RootId.Value, hoverRpc.ComponentId);
        Assert.Equal(101u, hoverRpc.StableKey);
        Assert.Equal(ElementKind.Container, hoverRpc.FirstKind);
        Assert.Equal(ElementKind.Container, hoverRpc.DuplicateKind);

        VisualLintReport hoverLint = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
        Assert.Single(hoverLint.Violations);
        Assert.Equal(VisualLintRule.DuplicateTarget, hoverLint.Violations[0].Rule);

        // IgnoredTestIds filters out the off-screen colliding node so collision clears.
        VisualLintReport ignoredHoverLint = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoredTestIds = new HashSet<string>(StringComparer.Ordinal) { "hover-second" },
        });
        Assert.False(ignoredHoverLint.HasViolations);

        // 3. Mixed Container + passive ElementKind.Canvas collision reports exact FirstKind/DuplicateKind & throws RaviaAssertionException.
        host.Root.EmitHoverableOffscreenDuplicate = false;
        host.Root.EmitCanvasMixedDuplicate = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        Assert.True(host.TryFindDuplicateTarget(out DuplicateTargetDiagnostic mixedDiag));
        Assert.Equal(202u, mixedDiag.StableKey);
        Assert.Equal(ElementKind.Container, mixedDiag.FirstKind);
        Assert.Equal(ElementKind.Canvas, mixedDiag.DuplicateKind);

        RaviaAssertionException ex = Assert.Throws<RaviaAssertionException>(() => host.AssertNoDuplicateTargets());
        Assert.Contains(host.RootId.Value.ToString(CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        Assert.Contains("202", ex.Message, StringComparison.Ordinal);
        Assert.Contains(mixedDiag.FirstNodeIndex.ToString(CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        Assert.Contains(mixedDiag.DuplicateNodeIndex.ToString(CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        Assert.Contains("Container", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Canvas", ex.Message, StringComparison.Ordinal);

        DiagnosticsDuplicateTargetInfo? mixedRpc = await remote.GetDuplicateTargetAsync();
        Assert.NotNull(mixedRpc);
        Assert.Equal(ElementKind.Container, mixedRpc.FirstKind);
        Assert.Equal(ElementKind.Canvas, mixedRpc.DuplicateKind);

        // 4. VisualLintRule.All keeps the original 5 rules unchanged; opt-in DuplicateTarget reports ALL pairs & PreviewRedlineRenderer paints DUPKEY.
        host.Root.EmitCanvasMixedDuplicate = false;
        host.Root.EmitTwoDistinctDuplicatePairs = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        Assert.Equal(VisualLintRule.None, VisualLintRule.All & VisualLintRule.DuplicateTarget);
        VisualLintReport defaultAllReport = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All });
        Assert.Empty(defaultAllReport.Filter(VisualLintRule.DuplicateTarget));

        VisualLintReport bothPairs = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
        Assert.Equal(2, bothPairs.Violations.Count);
        Assert.Contains(bothPairs.Violations, v => v.TestId == "pair-a-2" && v.RelatedNodeIndex.HasValue && v.RelatedNodeIndex.Value != v.NodeIndex);
        Assert.Contains(bothPairs.Violations, v => v.TestId == "pair-b-2" && v.RelatedNodeIndex.HasValue && v.RelatedNodeIndex.Value != v.NodeIndex);

        // IgnoreNode filters out Pair B.
        VisualLintReport ignoreNodeReport = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.TestId == "pair-b-2",
        });
        Assert.Single(ignoreNodeReport.Violations);
        Assert.Equal("pair-a-2", ignoreNodeReport.Violations[0].TestId);

        // 5. Three targets sharing one identity emit all 3 distinct unordered collision pairs; ignoring one leaves 1 pair.
        host.Root.EmitTwoDistinctDuplicatePairs = false;
        host.Root.EmitThreeWayCollision = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        VisualLintReport threeWayReport = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
        Assert.Equal(3, threeWayReport.Violations.Count);
        HashSet<(uint Lo, uint Hi)> unorderedPairs = new();
        foreach (VisualLintViolation v in threeWayReport.Violations)
        {
            Assert.True(v.RelatedNodeIndex.HasValue);
            uint a = Math.Min(v.NodeIndex, v.RelatedNodeIndex.Value);
            uint bIdx = Math.Max(v.NodeIndex, v.RelatedNodeIndex.Value);
            Assert.True(unorderedPairs.Add((a, bIdx)), $"Expected distinct unordered pair, duplicate ({a}, {bIdx}).");
        }

        Assert.Equal(3, unorderedPairs.Count);

        uint tri1Node = threeWayReport.Violations[0].RelatedNodeIndex!.Value;
        uint tri2Node = threeWayReport.Violations[0].NodeIndex;
        uint tri3Node = threeWayReport.Violations[1].NodeIndex;
        VisualLintReport threeWayOneIgnored = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = n => n.NodeIndex == tri2Node,
        });
        Assert.Single(threeWayOneIgnored.Violations);
        Assert.Equal(tri3Node, threeWayOneIgnored.Violations[0].NodeIndex);
        Assert.Equal(tri1Node, threeWayOneIgnored.Violations[0].RelatedNodeIndex);

        // 6. Arena-only targets absent from the projected UiTreeSnapshot still honor IgnoreNode.
        host.Root.EmitThreeWayCollision = false;
        host.Root.EmitUnprojectedArenaOnlyCollision = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        Assert.Null(await host.FindByKeyAsync("arena-only-1"));
        Assert.Null(await host.FindByKeyAsync("arena-only-2"));
        VisualLintReport arenaOnlyReport = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });
        Assert.Single(arenaOnlyReport.Violations);
        Assert.Equal("arena-only-2", arenaOnlyReport.Violations[0].TestId);

        VisualLintReport arenaOnlyIgnored = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.TestId == "arena-only-2",
        });
        Assert.Empty(arenaOnlyIgnored.Violations);

        // Arena-only fallback node preserves semantic Role (AccessibilityRole.Button) and IsInteractive parity with UiTreeProjector.
        VisualLintReport arenaOnlyIgnoredByRole = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.Role == AccessibilityRole.Button,
        });
        Assert.Empty(arenaOnlyIgnoredByRole.Violations);

        VisualLintReport arenaOnlyIgnoredByInteractive = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.IsInteractive,
        });
        Assert.Empty(arenaOnlyIgnoredByInteractive.Violations);

        VisualLintReport arenaOnlyNonMatchingRole = host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.Role == AccessibilityRole.Image,
        });
        Assert.Single(arenaOnlyNonMatchingRole.Violations);

        // 7. Arena-only password TextInput fallback preserves IsTextInput, IsPassword, IsReadOnly, InteractionFlags, StyleFlags, and masked text.
        host.Root.EmitUnprojectedArenaOnlyCollision = false;
        host.Root.EmitUnprojectedPasswordInputCollision = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();

        Assert.Single(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget }).Violations);
        Assert.Empty(host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.DuplicateTarget,
            IgnoreNode = static n => n.IsTextInput && n.IsPassword && n.IsReadOnly &&
                n.Role == AccessibilityRole.SecureTextInput &&
                (n.InteractionFlags & InteractionFlags.KeyInput) != 0 &&
                (n.StyleFlags & StyleFlags.RoleTextInput) != 0 &&
                n.Text == "\u2022\u2022\u2022\u2022\u2022\u2022",
        }).Violations);

        // Restore two-pair state for PreviewRedlineRenderer verification.
        host.Root.EmitUnprojectedPasswordInputCollision = false;
        host.Root.EmitTwoDistinctDuplicatePairs = true;
        host.Root.TriggerRerender();
        host.PumpAndSettle();
        bothPairs = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.DuplicateTarget });

        // PreviewRedlineRenderer draws high-severity red overlay for DuplicateTarget without throwing.
        byte[] blank = new byte[320 * 200 * 4];
        RgbaImage baseImg = new(320, 200, blank);
        RgbaImage redlined = PreviewRedlineRenderer.Render(baseImg, host.GetTree(), bothPairs);
        bool hasRedErrorPixel = false;
        for (int i = 0; i < redlined.Pixels.Length; i += 4)
        {
            if (redlined.Pixels[i] >= 220 && redlined.Pixels[i + 1] <= 80 && redlined.Pixels[i + 2] <= 80)
            {
                hasRedErrorPixel = true;
                break;
            }
        }

        Assert.True(hasRedErrorPixel);
    }

    [Fact]
    public async Task E8a_MF5_MF6_CanvasOverlayBadge_ShowcaseVisualLintZeroGcAndZeroIdleRenders()
    {
        using RaviaTestHost<LaneEShowcasePage> host = RaviaTestHost.Create(
            new LaneEShowcasePage(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f, DpiScale = 1f });
        host.PumpAndSettle();

        Assert.False(host.Root.InjectDuplicateTarget);
        Assert.False(host.Root.LastHadDuplicateTarget);
        host.AssertNoDuplicateTargets();

        // 1. VisualLinter (All | DuplicateTarget) clean in both Dark and Light themes.
        var lintOptions = new VisualLintOptions { Rules = VisualLintRule.All | VisualLintRule.DuplicateTarget };
        host.AssertNoVisualIssues(lintOptions);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        host.PumpAndSettle();
        host.AssertNoVisualIssues(lintOptions);

        await host.SetThemeAsync(RaviaThemeMode.Dark);
        host.PumpAndSettle();
        host.AssertNoVisualIssues(lintOptions);

        // 2. E8a-MF6: 0 idle renders / wakeups once settled.
        FrameMetricsSnapshot settledMetrics = host.GetFrameMetrics();
        for (int i = 0; i < 6; i++)
        {
            FrameStepResult idleStep = host.Pump();
            Assert.Equal(FrameStepKind.Idle, idleStep.Kind);
        }

        FrameMetricsSnapshot afterIdleMetrics = host.GetFrameMetrics();
        Assert.Equal(settledMetrics.FullRenderCount, afterIdleMetrics.FullRenderCount);
        Assert.Equal(settledMetrics.CachedRedrawCount, afterIdleMetrics.CachedRedrawCount);

        // 3. E8a-MF5: DiagnosticsOverlayRenderer formats ElementKind.Canvas as "<Canvas>".
        UiElementRef? passiveCanvas = host.FindByIdentity(host.RootId, LaneEShowcasePage.PassiveCanvasKey);
        Assert.NotNull(passiveCanvas);
        Assert.Equal(ElementKind.Canvas, passiveCanvas.Kind);

        using (var overlayArena = new FrameArena())
        {
            InteractionSnapshot emptySnap = default;
            FrameBuilder ob = overlayArena.BeginFrame(960f, 620f, 1f, in emptySnap);
            DiagnosticsOverlayRenderer.AppendOverlay(
                ref ob,
                host.Controller,
                host.Arena,
                new DiagnosticsOverlayOptions { ShowBoxModel = true },
                inspectedNodeIndex: passiveCanvas.NodeIndex,
                inspectedOwnerComponentId: passiveCanvas.ComponentId,
                inspectedOwnerStableKey: passiveCanvas.StableKey,
                preOverlayNodeCount: host.Arena.NodeCount,
                lastFrameAllocatedBytes: 0L);

            bool foundCanvasBadge = false;
            ReadOnlySpan<ElementNode> overlayNodes = overlayArena.ActiveNodes;
            for (int i = 0; i < overlayNodes.Length; i++)
            {
                if (overlayNodes[i].Kind == ElementKind.Text)
                {
                    string txt = Encoding.UTF8.GetString(overlayArena.GetNodeUtf8Text(in overlayNodes[i]));
                    if (txt.StartsWith("<Canvas>", StringComparison.Ordinal))
                    {
                        foundCanvasBadge = true;
                        break;
                    }
                }
            }

            Assert.True(foundCanvasBadge, "Expected DiagnosticsOverlayRenderer to emit a '<Canvas> WxH' badge.");
        }

        // 4. Functional LaneEShowcasePage interactions (dual steppers, interactive canvas, duplicate toggle).
        await host.TapAsync(UiTarget.ByIdentity(host.Root.StepperBId, LaneEShowcasePage.LaneEStepper.UpKey));
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.Root.StepperAValue);
        Assert.Equal(1, host.Root.StepperBValue);

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.InteractiveCanvasKey));
        await host.WaitForSettledAsync();
        Assert.Equal(1, host.Root.InteractiveCanvasClicks);

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.ToggleDuplicateKey));
        await host.WaitForSettledAsync();
        Assert.True(host.Root.InjectDuplicateTarget);
        Assert.True(host.Root.LastHadDuplicateTarget);
        Assert.True(host.TryFindDuplicateTarget(out _));

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.ToggleDuplicateKey));
        await host.WaitForSettledAsync();
        Assert.False(host.Root.InjectDuplicateTarget);
        Assert.False(host.Root.LastHadDuplicateTarget);
        host.AssertNoDuplicateTargets();

        // 5. 0 B steady-state GC over warmed frames & dispatch (detached + active diagnostics overlay).
        UiElementRef? interactiveCanvas = host.FindByIdentity(host.RootId, LaneEShowcasePage.InteractiveCanvasKey);
        Assert.NotNull(interactiveCanvas);
        float cx = interactiveCanvas.ClippedBounds.CenterX;
        float cy = interactiveCanvas.ClippedBounds.CenterY;

        for (int w = 0; w < 4; w++)
        {
            _ = host.StepFrame();
        }

        long detachedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, cx, cy));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, cx, cy, PointerButton.Primary, clickCount: 1));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, cx, cy, PointerButton.Primary, clickCount: 1));
            _ = host.StepFrame();
        }

        long detachedDelta = GC.GetAllocatedBytesForCurrentThread() - detachedBefore;
        Assert.Equal(0L, detachedDelta);

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("E8a-MF5", Port: 0));
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        await remote.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowBoxModel = true,
            ShowHud = true,
            InspectedTarget = UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.PassiveCanvasKey),
        });

        for (int w = 0; w < 4; w++)
        {
            _ = host.StepFrame();
        }

        long overlayBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = host.StepFrame();
        }

        long overlayDelta = GC.GetAllocatedBytesForCurrentThread() - overlayBefore;
        Assert.Equal(0L, overlayDelta);
    }

    // Regression test for Wave 8C review P3 #7:
    // Resolving identities from the remote host's own UI tree works even when local and remote mount orders allocate different ComponentIds.
    [Fact]
    public async Task E8a_Review_RemoteInspectionResolvesOwnHostIdentities_WhenMountOrdersDiffer()
    {
        using RaviaTestHost<DualStepperHostPage> localHost = RaviaTestHost.Create(new DualStepperHostPage());
        localHost.PumpAndSettle();
        IReadOnlyList<UiElementRef> localUpButtons = localHost.FindAllByStableKey(LocalStepper.UpKey);
        Assert.Equal(2, localUpButtons.Count);

        await using DiagnosticsLoopbackRig<DualStepperHostPage> remoteRig = await DiagnosticsLoopbackRig<DualStepperHostPage>.StartAsync(
            static () => new DualStepperHostPage { MountLeadingFiller = true });
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(remoteRig.Endpoint);

        uint remoteSecondCompId = await remoteRig.InvokeOnUiAsync(static h => h.Root.SecondId.Value);
        Assert.NotEqual(localUpButtons[1].ComponentId, remoteSecondCompId);

        IReadOnlyList<UiElementRef> remoteUpLabels = await remote.FindAllByTextAsync("Up");
        Assert.Equal(2, remoteUpLabels.Count);

        DiagnosticsElementInspection? labelInspect = await remote.InspectElementAsync(UiTarget.FromElement(remoteUpLabels[1]));
        Assert.NotNull(labelInspect);
        Assert.Equal(remoteSecondCompId, labelInspect.OwnerComponentId);
        Assert.Equal(LocalStepper.UpKey, labelInspect.OwnerStableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, labelInspect.OwnerEventSlotId);

        UiTarget remoteSecondUp = UiTarget.ByIdentity(labelInspect.OwnerComponentId, labelInspect.OwnerStableKey);
        DiagnosticsElementInspection? buttonInspect = await remote.InspectElementAsync(remoteSecondUp);
        Assert.NotNull(buttonInspect);
        Assert.Equal(remoteSecondCompId, buttonInspect.Element.ComponentId);
        Assert.Equal(LocalStepper.UpKey, buttonInspect.Element.StableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, buttonInspect.Element.EventSlotId);

        // Also exercise the exact dynamic label pattern from learn/snippets/Ravia.Learn.Snippets/M15Components.cs ("Increase (N)").
        await using DiagnosticsLoopbackRig<LearnSnippetDualStepperPage> snippetRig = await DiagnosticsLoopbackRig<LearnSnippetDualStepperPage>.StartAsync(
            static () => new LearnSnippetDualStepperPage());
        await using RaviaRemoteDriver snippetRemote = await RaviaRemoteDriver.ConnectAsync(snippetRig.Endpoint);

        uint snippetSecondCompId = await snippetRig.InvokeOnUiAsync(static h => h.Root.SecondId.Value);
        IReadOnlyList<UiElementRef> remoteIncreaseLabels = await snippetRemote.FindAllByTextAsync("Increase (", TextMatchMode.Contains);
        Assert.Equal(2, remoteIncreaseLabels.Count);
        DiagnosticsElementInspection? snippetLabelInspect = await snippetRemote.InspectElementAsync(UiTarget.FromElement(remoteIncreaseLabels[1]));
        Assert.NotNull(snippetLabelInspect);
        Assert.Equal(snippetSecondCompId, snippetLabelInspect.OwnerComponentId);
        Assert.Equal(LearnSnippetStepper.UpKey, snippetLabelInspect.OwnerStableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, snippetLabelInspect.OwnerEventSlotId);

        DiagnosticsElementInspection? snippetButtonInspect = await snippetRemote.InspectElementAsync(
            UiTarget.ByIdentity(snippetLabelInspect.OwnerComponentId, snippetLabelInspect.OwnerStableKey));
        Assert.NotNull(snippetButtonInspect);
        Assert.Equal(snippetSecondCompId, snippetButtonInspect.Element.ComponentId);
        Assert.Equal(LearnSnippetStepper.UpKey, snippetButtonInspect.Element.StableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, snippetButtonInspect.Element.EventSlotId);
    }

    private sealed class LearnSnippetStepper : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;
        private int _value;

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == UpKey)
            {
                _value++;
                StateHasChanged();
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style row = Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 8f };
            _ = b.OpenRow(in row);
            try
            {
                _ = b.Button("Decrease"u8, key: DownKey);
                _ = b.Button($"Increase ({_value})", key: UpKey);
            }
            finally
            {
                b.CloseRow();
            }
        }
    }

    private sealed class LearnSnippetDualStepperPage : RaviaComponent
    {
        private readonly PassiveUnkeyedChild _filler = new();
        private readonly LearnSnippetStepper _first = new();
        private readonly LearnSnippetStepper _second = new();

        public ComponentId SecondId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Padding = Edges.All(12f), GapRow = 8f };
            _ = b.OpenCol(in col);
            try
            {
                if (!b.TryGetChild(selfId, 99u, 1u, out PassiveUnkeyedChild? f, out ComponentId fId))
                {
                    f = _filler;
                    fId = b.MountChild(selfId, 99u, 1u, f);
                }

                if (!b.TryGetChild(selfId, 1u, 1u, out LearnSnippetStepper? first, out ComponentId firstId))
                {
                    first = _first;
                    firstId = b.MountChild(selfId, 1u, 1u, first);
                }

                if (!b.TryGetChild(selfId, 1u, 2u, out LearnSnippetStepper? second, out ComponentId secondId))
                {
                    second = _second;
                    secondId = b.MountChild(selfId, 1u, 2u, second);
                }

                SecondId = secondId;
                b.RenderChild(f, fId, paramsChanged: false, forceRender: true);
                b.RenderChild(first, firstId, paramsChanged: false, forceRender: true);
                b.RenderChild(second, secondId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }
}
