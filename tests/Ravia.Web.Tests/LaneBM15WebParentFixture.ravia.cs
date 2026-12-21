namespace Ravia.Web.Tests;

public readonly record struct LaneBM15Item(int Id);

public readonly struct LaneBM15PlacementMarker(uint zoneId) : IEquatable<LaneBM15PlacementMarker>
{
    public readonly uint ZoneId = zoneId;

    public bool Equals(LaneBM15PlacementMarker other) => ZoneId == other.ZoneId;

    public override bool Equals(object? obj) => obj is LaneBM15PlacementMarker other && Equals(other);

    public override int GetHashCode() => (int)ZoneId;
}

public sealed class LaneBM15WebSlotHost : RaviaComponent, IRaviaWebRenderable
{
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    public int RenderWebCount { get; private set; }

    public int NativeRenderCount { get; private set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        NativeRenderCount++;
        _ = b.OpenBox(Style.Default, selfId.Value, 1u);
        ChildContent.Invoke(ref b);
        b.CloseBox();
    }

    public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        RenderWebCount++;
        b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, "web-slot-host"u8);
        RenderFragment childContent = ChildContent;
        b.InvokeFragment(in childContent);
        b.CloseElement();
    }
}

public sealed class LaneBM15InnerActionChild : RaviaComponent
{
    public const uint ActionButtonKey = 1u;

    public ComponentId ObservedOwnerId { get; private set; }

    public int Clicks { get; private set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        ObservedOwnerId = b.OwnerId;
        _ = b.Button($"Inner ({Clicks})", key: ActionButtonKey);
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == ActionButtonKey)
        {
            Clicks++;
            StateHasChanged();
        }
    }
}

public sealed class LaneBM15PlacementReader : RaviaComponent
{
    [CascadingParameter]
    public LaneBM15PlacementMarker Marker { get; set; }

    public uint LastRenderedZoneId { get; private set; }

    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out LaneBM15PlacementMarker next) && !Marker.Equals(next))
        {
            Marker = next;
            return true;
        }

        return false;
    }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        LastRenderedZoneId = Marker.ZoneId;
        _ = b.Text(Style.Default, $"ReaderZone={Marker.ZoneId}");
    }
}

public sealed class LaneBM15NativePlacementCard : RaviaComponent
{
    public const uint HeaderKey = 1u;
    public const uint FooterKey = 2u;

    [Parameter]
    public uint ZoneId { get; set; }

    [Parameter]
    public RenderFragment ChildContent { get; set; }

    public int HeaderClicks { get; private set; }

    public int FooterClicks { get; private set; }

    public ComponentId OwnerBeforeFragment { get; private set; }

    public ComponentId OwnerAfterFragment { get; private set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        OwnerBeforeFragment = b.OwnerId;
        _ = b.OpenCol(Style.Default);
        try
        {
            _ = b.Button($"CardHeader Z{ZoneId}", key: HeaderKey);
            var marker = new LaneBM15PlacementMarker(ZoneId);
            using (b.PushCascadingValue(b.OwnerId, callSiteId: 1u, stableKey: 1u, in marker))
            {
                ChildContent.Invoke(ref b, itemKey: ZoneId);
            }

            OwnerAfterFragment = b.OwnerId;
            _ = b.Button($"CardFooter Z{ZoneId}", key: FooterKey);
        }
        finally
        {
            b.CloseCol();
        }
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == HeaderKey)
        {
            HeaderClicks++;
            StateHasChanged();
        }
        else if (e.StableKey == FooterKey)
        {
            FooterClicks++;
            StateHasChanged();
        }
    }
}

public sealed class LaneBM15WebPlacementCard : RaviaComponent, IRaviaWebRenderable
{
    public const uint WebCardButtonKey = 11u;

    [Parameter]
    public uint ZoneId { get; set; }

    [Parameter]
    public RenderFragment NativeSlot { get; set; }

    public int CardWebClicks { get; private set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        var marker = new LaneBM15PlacementMarker(ZoneId);
        using (b.PushCascadingValue(b.OwnerId, callSiteId: 1u, stableKey: 1u, in marker))
        {
            NativeSlot.Invoke(ref b, itemKey: ZoneId);
        }
    }

    public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "web-placement-card"u8);
        b.OpenElement(WebNodeKind.Button, selfId.Value, WebCardButtonKey, "px-2 py-1"u8, eventSlotId: ElementNode.SimpleEventSlot, InteractionFlags.Clickable);
        b.TextSpan(selfId.Value, 12u, $"WebCard Z{ZoneId}");
        b.CloseElement();

        var marker = new LaneBM15PlacementMarker(ZoneId);
        using (b.PushCascadingValue(selfId, callSiteId: 1u, stableKey: 1u, in marker))
        {
            RenderFragment nativeSlot = NativeSlot;
            b.InvokeFragment(in nativeSlot, itemKey: ZoneId);
        }

        b.CloseElement();
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == WebCardButtonKey)
        {
            CardWebClicks++;
            StateHasChanged();
        }
    }
}

public sealed class LaneBM15StatefulEditor : RaviaComponent
{
    public const uint EditButtonKey = 1u;

    public static readonly List<LaneBM15StatefulEditor> MountedInstances = [];

    [Parameter]
    public int ItemId { get; set; }

    public int EditCount { get; private set; }

    public int RenderCount { get; private set; }

    public ComponentId ObservedOwnerId { get; private set; }

    protected override void OnInitialized()
    {
        MountedInstances.Add(this);
    }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        RenderCount++;
        ObservedOwnerId = b.OwnerId;
        _ = b.Button($"Edit {ItemId}:{EditCount}", key: EditButtonKey);
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == EditButtonKey)
        {
            EditCount++;
            StateHasChanged();
        }
    }
}

public sealed class LaneBM15NativeItemList : RaviaComponent
{
    [Parameter]
    public IReadOnlyList<LaneBM15Item>? Items { get; set; }

    [Parameter]
    public RenderFragment<LaneBM15Item> ItemTemplate { get; set; }

    public ComponentId ObservedOwnerId { get; private set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        ObservedOwnerId = b.OwnerId;
        _ = b.OpenCol(Style.Default);
        try
        {
            IReadOnlyList<LaneBM15Item>? items = Items;
            if (items is not null && ItemTemplate.HasValue)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    LaneBM15Item item = items[i];
                    ItemTemplate.Invoke(ref b, in item, (uint)item.Id);
                }
            }
        }
        finally
        {
            b.CloseCol();
        }
    }
}

public sealed class LaneBM15FaultingCanvasChild : RaviaComponent
{
    [Parameter]
    public bool ShouldThrow { get; set; }

    [Parameter]
    public bool LeaveCanvasOpen { get; set; }

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        _ = b.Text(Style.Default, "ShouldBeRolledBack"u8);
        if (ShouldThrow && LeaveCanvasOpen)
        {
            Style style = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(60f),
            };
            CanvasScope leaked = b.Canvas(in style, InteractionMode.None, key: 7u);
            leaked.FillRect(0f, 0f, 60f, 30f, ColorToken.FromRgba(220, 38, 38, 255));
            throw new InvalidOperationException("Unclosed canvas boom");
        }

        if (ShouldThrow)
        {
            throw new InvalidOperationException("Plain child boom");
        }

        _ = b.Text(Style.Default, "HealthyChild"u8);
    }
}

public sealed class LaneBM15ScopedCanvasHost : RaviaComponent
{
    public const uint PassiveCanvasAKey = 10u;
    public const uint PassiveCanvasBKey = 20u;
    public const uint ClickCanvasKey = 30u;
    public const uint DragCanvasKey = 40u;

    public float PassiveAWidth { get; private set; }

    public float PassiveAHeight { get; private set; }

    public float PassiveBWidth { get; private set; }

    public float PassiveBHeight { get; private set; }

    public float DragWidth { get; private set; }

    public float DragHeight { get; private set; }

    public int ClickCanvasClicks { get; private set; }

    public int DragPointerEvents { get; private set; }

    public int DragKeyEvents { get; private set; }

    public void TriggerRender() => StateHasChanged();

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        _ = b.OpenCol(Style.Default);
        try
        {
            Style flexStyle = Style.Default with
            {
                FlexGrow = 1f,
            };

            CanvasScope passiveA = b.Canvas(in flexStyle, InteractionMode.None, key: PassiveCanvasAKey);
            try
            {
                PassiveAWidth = passiveA.Width;
                PassiveAHeight = passiveA.Height;
                if (passiveA.Width > 0f && passiveA.Height > 0f)
                {
                    passiveA.FillRect(0f, 0f, passiveA.Width, passiveA.Height, ColorToken.FromRgba(16, 185, 129, 255));
                }
            }
            finally
            {
                passiveA.Dispose();
            }

            CanvasScope passiveB = b.Canvas(in flexStyle, InteractionMode.None, key: PassiveCanvasBKey);
            try
            {
                PassiveBWidth = passiveB.Width;
                PassiveBHeight = passiveB.Height;
                if (passiveB.Width > 0f && passiveB.Height > 0f)
                {
                    passiveB.FillRect(0f, 0f, passiveB.Width, passiveB.Height, ColorToken.FromRgba(59, 130, 246, 255));
                }
            }
            finally
            {
                passiveB.Dispose();
            }

            Style clickStyle = Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(40f),
            };
            CanvasScope clickCanvas = b.Canvas(in clickStyle, InteractionMode.Click, key: ClickCanvasKey);
            try
            {
                clickCanvas.FillRect(0f, 0f, clickCanvas.Width, clickCanvas.Height, ColorToken.FromRgba(234, 88, 12, 255));
            }
            finally
            {
                clickCanvas.Dispose();
            }

            CanvasScope dragCanvas = b.Canvas(in flexStyle, InteractionMode.Drag, key: DragCanvasKey);
            try
            {
                DragWidth = dragCanvas.Width;
                DragHeight = dragCanvas.Height;
                if (dragCanvas.Width > 0f && dragCanvas.Height > 0f)
                {
                    dragCanvas.FillRect(0f, 0f, dragCanvas.Width, dragCanvas.Height, ColorToken.FromRgba(124, 58, 237, 255));
                }
            }
            finally
            {
                dragCanvas.Dispose();
            }
        }
        finally
        {
            b.CloseCol();
        }
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.StableKey == ClickCanvasKey && e.Kind == UiEventKind.Click)
        {
            ClickCanvasClicks++;
            StateHasChanged();
        }
        else if (e.StableKey == DragCanvasKey)
        {
            if (e.Kind is UiEventKind.PointerDown or UiEventKind.PointerMove or UiEventKind.PointerUp)
            {
                DragPointerEvents++;
                StateHasChanged();
            }
            else if (e.Kind is UiEventKind.KeyDown or UiEventKind.KeyUp)
            {
                DragKeyEvents++;
                StateHasChanged();
            }
        }
    }
}

public partial class LaneBM15WebParentFixture
{
    public const uint WebFallbackProbeLocalKey = 601u;

    private static readonly RenderFragmentDelegate s_markerProbeThunk = RenderMarkerProbe;
    private static readonly RenderFragmentDelegate s_webFallbackProbeThunk = RenderWebFallbackProbe;

    public bool ShowTier3WalkCard { get; set; }

    public bool ShowRepeatedList { get; set; }

    public bool ShowPlacementProbes { get; set; }

    public bool ShowErrorBoundary { get; set; }

    public bool ShowCanvasControl { get; set; }

    public bool FaultChildShouldThrow { get; set; }

    public bool FaultChildLeaveCanvasOpen { get; set; }

    public LaneBM15Item[] Items { get; set; } = [new LaneBM15Item(101), new LaneBM15Item(102)];

    public LaneBM15WebSlotHost? WebSlotHost { get; private set; }

    public LaneBM15NativePlacementCard? WalkCard { get; private set; }

    public LaneBM15InnerActionChild? InnerChild { get; private set; }

    public LaneBM15NativeItemList? RepeatedList { get; private set; }

    public LaneBM15NativePlacementCard? SiteACard { get; private set; }

    public LaneBM15NativePlacementCard? SiteBCard { get; private set; }

    public LaneBM15PlacementReader? SiteAReader { get; private set; }

    public LaneBM15PlacementReader? SiteBReader { get; private set; }

    public LaneBM15WebPlacementCard? WebSiteCCard { get; private set; }

    public LaneBM15WebPlacementCard? WebSiteDCard { get; private set; }

    public ErrorBoundary? Boundary { get; private set; }

    public LaneBM15InnerActionChild? PostBoundarySibling { get; private set; }

    public LaneBM15ScopedCanvasHost? CanvasHost { get; private set; }

    public int ParentWebClicks { get; private set; }

    public int WebFragmentClicks { get; private set; }

    public int ForwardedFragClicks { get; private set; }

    public int ForwardedFragAfterClicks { get; private set; }

    public int ParentAfterWalkClicks { get; private set; }

    public int RepeatedItemClickCount { get; private set; }

    public int LastRepeatedItemId { get; private set; }

    public int SiteAMarkupClicks { get; private set; }

    public int SiteBMarkupClicks { get; private set; }

    public int SimpleProbeClicks { get; private set; }

    public uint LastSimpleProbeKey { get; private set; }

    public uint ObservedNativeSiteZoneA { get; private set; }

    public uint ObservedNativeSiteZoneB { get; private set; }

    public uint ObservedWebSiteZoneC { get; private set; }

    public uint ObservedWebSiteZoneD { get; private set; }

    [Parameter]
    public RenderFragment MarkerProbeFragment
    {
        get => new(this, Id, s_markerProbeThunk);
        set { _ = value; }
    }

    public RenderFragment WebFallbackProbeFragment => new(this, Id, s_webFallbackProbeThunk);

    public void TriggerRender() => StateHasChanged();

    private static void RenderMarkerProbe(
        object owner,
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint scopeKey)
    {
        _ = ownerId;
        _ = scopeKey;
        var page = (LaneBM15WebParentFixture)owner;
        _ = b.TryReadCascadingValue(name: null, out LaneBM15PlacementMarker marker);
        if (marker.ZoneId == 10u)
        {
            page.ObservedNativeSiteZoneA = marker.ZoneId;
        }
        else if (marker.ZoneId == 20u)
        {
            page.ObservedNativeSiteZoneB = marker.ZoneId;
        }

        _ = b.Button($"NativeProbe Z{marker.ZoneId}", key: 500u + marker.ZoneId);
    }

    private static void RenderWebFallbackProbe(
        object owner,
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint scopeKey)
    {
        _ = ownerId;
        _ = scopeKey;
        var page = (LaneBM15WebParentFixture)owner;
        _ = b.TryReadCascadingValue(name: null, out LaneBM15PlacementMarker marker);
        if (marker.ZoneId == 30u)
        {
            page.ObservedWebSiteZoneC = marker.ZoneId;
        }
        else if (marker.ZoneId == 40u)
        {
            page.ObservedWebSiteZoneD = marker.ZoneId;
        }

        _ = b.Button($"WebProbe Z{marker.ZoneId}", key: WebFallbackProbeLocalKey);
    }

    private void HandleParentWebClick()
    {
        ParentWebClicks++;
        StateHasChanged();
    }

    private void HandleWebFragmentClick()
    {
        WebFragmentClicks++;
        StateHasChanged();
    }

    private void HandleForwardedFragClick()
    {
        ForwardedFragClicks++;
        StateHasChanged();
    }

    private void HandleForwardedFragAfterClick()
    {
        ForwardedFragAfterClicks++;
        StateHasChanged();
    }

    private void HandleParentAfterWalkClick()
    {
        ParentAfterWalkClicks++;
        StateHasChanged();
    }

    private void HandleRepeatedItemClick(int itemId)
    {
        RepeatedItemClickCount++;
        LastRepeatedItemId = itemId;
        StateHasChanged();
    }

    private void HandleSiteAMarkupClick()
    {
        SiteAMarkupClicks++;
        StateHasChanged();
    }

    private void HandleSiteBMarkupClick()
    {
        SiteBMarkupClicks++;
        StateHasChanged();
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click)
        {
            SimpleProbeClicks++;
            LastSimpleProbeKey = e.StableKey;
            StateHasChanged();
        }
    }
}
