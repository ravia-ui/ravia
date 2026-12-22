using Ravia.Samples.M15.LaneA;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Blocking Wave 8A (<c>M15a / A8a</c>) verification suite covering mounted component ownership,
/// <see cref="RenderFragment"/> / <see cref="RenderFragment{TContext}"/> owner/scope entry and
/// restoration, <c>F1</c> key-mixing parity, repeated generic items with reorder and pruning,
/// exception and <see cref="ErrorBoundary"/> rollback, M16 Probes #2/#3, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM15OwnershipAndFragmentsTests
{
    private readonly struct PlacementMarker : IEquatable<PlacementMarker>
    {
        public readonly int ScopeId;

        public PlacementMarker(int scopeId) => ScopeId = scopeId;

        public bool Equals(PlacementMarker other) => ScopeId == other.ScopeId;

        public override bool Equals(object? obj) => obj is PlacementMarker other && Equals(other);

        public override int GetHashCode() => ScopeId;
    }

    private readonly struct ItemModel
    {
        public readonly uint Id;
        public readonly bool HasEditor;

        public ItemModel(uint id, bool hasEditor)
        {
            Id = id;
            HasEditor = hasEditor;
        }
    }

    private sealed class LifecycleProbeComponent : RaviaComponent
    {
        public int InjectServicesCount { get; private set; }
        public int InitializedCount { get; private set; }
        public int ParametersSetCount { get; private set; }
        public int RenderCount { get; private set; }
        public ComponentId ObservedOwner { get; private set; }
        public uint ObservedScope { get; private set; }
        public uint ResolvedLocalKey1 { get; private set; }
        public ComponentId ResolvedOwner1 { get; private set; }
        public bool ShouldThrow { get; set; }
        public string ThrowMessage { get; set; } = "Child boom";

        protected override void InjectServices(IServiceProvider services) => InjectServicesCount++;

        protected override void OnInitialized() => InitializedCount++;

        protected override void OnParametersSet() => ParametersSetCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ObservedOwner = b.OwnerId;
            ObservedScope = b.OwnerKeyScope;
            if (ShouldThrow)
            {
                throw new InvalidOperationException(ThrowMessage);
            }

            ResolvedLocalKey1 = b.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            ResolvedOwner1 = owner;
            _ = b.Box(Style.Default, owner.Value, ResolvedLocalKey1);
        }
    }

    private sealed class NestedHierarchyRoot : RaviaComponent
    {
        public LifecycleProbeComponent Grandchild { get; } = new();
        public BranchChild ChildA { get; } = new();
        public LifecycleProbeComponent ChildB { get; } = new();

        public ComponentId ChildAId { get; set; }
        public ComponentId ChildBId { get; set; }
        public ComponentId GrandchildId { get; set; }

        public ComponentId OwnerBeforeA { get; private set; }
        public ComponentId OwnerBetweenAAndB { get; private set; }
        public ComponentId OwnerAfterB { get; private set; }
        public uint ScopeBeforeA { get; private set; }
        public uint ScopeBetweenAAndB { get; private set; }
        public uint ScopeAfterB { get; private set; }
        public Action? OnMidRenderHook { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            try
            {
                OwnerBeforeA = b.OwnerId;
                ScopeBeforeA = b.OwnerKeyScope;

                ChildA.Grandchild = Grandchild;
                ChildA.GrandchildId = GrandchildId;
                b.RenderChild(ChildA, ChildAId, paramsChanged: false, forceRender: true);

                OwnerBetweenAAndB = b.OwnerId;
                ScopeBetweenAAndB = b.OwnerKeyScope;

                OnMidRenderHook?.Invoke();

                b.RenderChild(ChildB, ChildBId, paramsChanged: false, forceRender: true);

                OwnerAfterB = b.OwnerId;
                ScopeAfterB = b.OwnerKeyScope;
            }
            finally
            {
                b.CloseCol();
            }
        }

        internal sealed class BranchChild : RaviaComponent
        {
            public LifecycleProbeComponent? Grandchild { get; set; }
            public ComponentId GrandchildId { get; set; }
            public ComponentId OwnerBeforeGrandchild { get; private set; }
            public ComponentId OwnerAfterGrandchild { get; private set; }
            public uint ScopeBeforeGrandchild { get; private set; }
            public uint ScopeAfterGrandchild { get; private set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                _ = b.OpenCol(Style.Default, selfId.Value, 1u);
                try
                {
                    OwnerBeforeGrandchild = b.OwnerId;
                    ScopeBeforeGrandchild = b.OwnerKeyScope;
                    if (Grandchild is not null)
                    {
                        b.RenderChild(Grandchild, GrandchildId, paramsChanged: false, forceRender: true);
                    }

                    OwnerAfterGrandchild = b.OwnerId;
                    ScopeAfterGrandchild = b.OwnerKeyScope;
                }
                finally
                {
                    b.CloseCol();
                }
            }
        }
    }

    private sealed class AbaClickableChild : RaviaComponent
    {
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            uint key = b.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            _ = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            b.CloseButton();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    private sealed class AbaParentHost : RaviaComponent
    {
        public bool MountChild { get; set; } = true;
        public uint ChildKey { get; set; } = 1u;
        public AbaClickableChild? CurrentChild { get; private set; }
        public ComponentId CurrentChildId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            try
            {
                if (MountChild)
                {
                    if (!b.TryGetChild(selfId, 10u, ChildKey, out AbaClickableChild? child, out ComponentId childId))
                    {
                        child = new AbaClickableChild();
                        childId = b.MountChild(selfId, 10u, ChildKey, child);
                    }

                    CurrentChild = child;
                    CurrentChildId = childId;
                    b.RenderChild(child, childId, paramsChanged: false, forceRender: true);
                }
                else
                {
                    CurrentChild = null;
                    CurrentChildId = ComponentId.None;
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class TraceEditor : RaviaComponent
    {
        public List<(ComponentId Owner, uint Scope)>? Trace { get; set; }
        public int ClickCount { get; private set; }
        public uint ButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            Trace?.Add((b.OwnerId, b.OwnerKeyScope));
            uint key = b.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            ButtonNodeIndex = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            b.CloseButton();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    private sealed class TraceWrapper : RaviaComponent
    {
        public List<(ComponentId Owner, uint Scope)>? Trace { get; set; }
        public RenderFragment<ItemModel> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Trace?.Add((b.OwnerId, b.OwnerKeyScope));
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                ItemModel item = new(101u, hasEditor: true);
                ItemTemplate.Invoke(ref b, in item, itemKey: 101u);
                Trace?.Add((b.OwnerId, b.OwnerKeyScope));
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class TraceCard : RaviaComponent
    {
        public List<(ComponentId Owner, uint Scope)>? Trace { get; set; }
        public RenderFragment<ItemModel> ItemTemplate { get; set; }
        public TraceWrapper Wrapper { get; } = new();
        public ComponentId WrapperId { get; set; }
        public uint HeaderNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint FooterNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int CardClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Trace?.Add((b.OwnerId, b.OwnerKeyScope));
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                uint headerKey = b.RequireOwnerAndResolveKey(10u, out ComponentId headerOwner);
                HeaderNodeIndex = b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle,
                    headerOwner.Value,
                    headerKey,
                    InteractionFlags.Clickable,
                    ElementNode.SimpleEventSlot);
                b.CloseButton();

                Wrapper.Trace = Trace;
                Wrapper.ItemTemplate = ItemTemplate;
                b.RenderChild(Wrapper, WrapperId, paramsChanged: false, forceRender: true);

                Trace?.Add((b.OwnerId, b.OwnerKeyScope));
                uint footerKey = b.RequireOwnerAndResolveKey(20u, out ComponentId footerOwner);
                FooterNodeIndex = b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle,
                    footerOwner.Value,
                    footerKey,
                    InteractionFlags.Clickable,
                    ElementNode.SimpleEventSlot);
                b.CloseButton();
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                CardClickCount++;
            }
        }
    }

    private sealed class TraceHelperQ : RaviaComponent
    {
        public List<(ComponentId Owner, uint Scope)>? Trace { get; set; }
        public TraceEditor Editor { get; } = new();
        public ComponentId EditorId { get; set; }

        public RenderFragment CreateFragment(ComponentId selfId) =>
            new(
                this,
                selfId,
                static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                {
                    var q = (TraceHelperQ)ownerObj;
                    Assert.Equal(authorId, fb.OwnerId);
                    Assert.Equal(scopeKey, fb.OwnerKeyScope);
                    q.Trace?.Add((fb.OwnerId, fb.OwnerKeyScope));
                    q.Editor.Trace = q.Trace;
                    fb.RenderChild(q.Editor, q.EditorId, paramsChanged: false, forceRender: true);
                    q.Trace?.Add((fb.OwnerId, fb.OwnerKeyScope));
                },
                scopeKey: 2u);

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }
    }

    private sealed class TraceParentP : RaviaComponent
    {
        public List<(ComponentId Owner, uint Scope)> Trace { get; } = [];
        public TraceCard Card { get; } = new();
        public TraceHelperQ HelperQ { get; } = new();
        public ComponentId CardId { get; set; }
        public ComponentId HelperQId { get; set; }
        public uint SaveButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int SaveClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Trace.Clear();
            Trace.Add((b.OwnerId, b.OwnerKeyScope));
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                HelperQ.Trace = Trace;
                Card.Trace = Trace;
                Card.ItemTemplate = new RenderFragment<ItemModel>(
                    this,
                    selfId,
                    static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in ItemModel item) =>
                    {
                        var p = (TraceParentP)ownerObj;
                        Assert.Equal(authorId, fb.OwnerId);
                        Assert.Equal(scopeKey, fb.OwnerKeyScope);
                        p.Trace.Add((fb.OwnerId, fb.OwnerKeyScope));

                        uint saveKey = fb.RequireOwnerAndResolveKey(1u, out ComponentId saveOwner);
                        p.SaveButtonNodeIndex = fb.OpenButton(
                            FrameBuilder.ButtonDefaultStyle,
                            saveOwner.Value,
                            saveKey,
                            InteractionFlags.Clickable,
                            ElementNode.SimpleEventSlot);
                        fb.CloseButton();

                        RenderFragment qFrag = p.HelperQ.CreateFragment(p.HelperQId);
                        qFrag.Invoke(ref fb);

                        p.Trace.Add((fb.OwnerId, fb.OwnerKeyScope));
                    },
                    scopeKey: 0u);

                b.RenderChild(Card, CardId, paramsChanged: false, forceRender: true);
                Trace.Add((b.OwnerId, b.OwnerKeyScope));
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                SaveClickCount++;
            }
        }
    }

    private sealed class StatefulItemEditor : RaviaComponent
    {
        public int DraftValue { get; set; }
        public int InitializedCount { get; private set; }
        public bool ObservedFocused { get; private set; }
        public int ClickCount { get; private set; }

        protected override void OnInitialized() => InitializedCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            uint key = b.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            ObservedFocused = b.IsFocused(owner.Value, key);
            _ = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            b.CloseButton();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ClickCount++;
                DraftValue++;
            }
        }
    }

    private sealed class RepeatedItemListHost : RaviaComponent
    {
        public ItemModel[] Items { get; set; } = [];
        public int ItemCount { get; set; }
        public RenderFragment<ItemModel> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                for (int i = 0; i < ItemCount; i++)
                {
                    ItemTemplate.Invoke(ref b, in Items[i], itemKey: Items[i].Id);
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class RepeatedItemParent : RaviaComponent
    {
        public const ushort ItemActionSlot = 1;

        public RepeatedItemListHost ListHost { get; } = new();
        public ComponentId ListHostId { get; set; }
        public ItemModel[] Items { get; set; } = [new ItemModel(101u, hasEditor: true), new ItemModel(102u, hasEditor: false)];
        public int ItemCount { get; set; } = 2;

        public uint LastKey101 { get; private set; }
        public uint LastKey102 { get; private set; }
        public StatefulItemEditor? Editor101 { get; private set; }
        public ComponentId Editor101Id { get; private set; }
        public int Item101ActionCount { get; private set; }
        public int Item102ActionCount { get; private set; }

        private static readonly RenderFragmentDelegate<ItemModel> ItemThunk = RenderItemThunk;
        private static readonly KeyedEventThunk<uint> ItemActionThunk = OnItemActionThunk;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                ListHost.Items = Items;
                ListHost.ItemCount = ItemCount;
                ListHost.ItemTemplate = new RenderFragment<ItemModel>(this, selfId, ItemThunk, scopeKey: 7u);
                b.RenderChild(ListHost, ListHostId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void RenderItemThunk(
            object ownerObj,
            scoped ref FrameBuilder fb,
            ComponentId authorId,
            uint scopeKey,
            in ItemModel item)
        {
            var parent = (RepeatedItemParent)ownerObj;
            uint btnKey = fb.RequireOwnerAndResolveKey(1u, out ComponentId activeOwner);
            if (item.Id == 101u)
            {
                parent.LastKey101 = btnKey;
            }
            else if (item.Id == 102u)
            {
                parent.LastKey102 = btnKey;
            }

            fb.BindKeyedEvent(activeOwner, btnKey, ItemActionSlot, UiEventKind.Click, item.Id, ItemActionThunk);
            _ = fb.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                activeOwner.Value,
                btnKey,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                ItemActionSlot);
            fb.CloseButton();

            if (item.HasEditor)
            {
                uint editorKey = fb.RequireOwnerAndResolveKey(2u, out ComponentId editorParent);
                if (!fb.TryGetChild(editorParent, 10u, editorKey, out StatefulItemEditor? editor, out ComponentId editorId))
                {
                    editor = new StatefulItemEditor();
                    editorId = fb.MountChild(editorParent, 10u, editorKey, editor);
                }

                parent.Editor101 = editor;
                parent.Editor101Id = editorId;
                fb.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            }
        }

        private static void OnItemActionThunk(object ownerObj, uint itemId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            var parent = (RepeatedItemParent)ownerObj;
            if (itemId == 101u)
            {
                parent.Item101ActionCount++;
            }
            else if (itemId == 102u)
            {
                parent.Item102ActionCount++;
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ItemActionSlot)
            {
                _ = InvokeKeyedEvent(slotId, in e);
                return;
            }

            base.DispatchEvent(slotId, in e);
        }
    }

    private sealed class ErrorBoundaryHostParent : RaviaComponent
    {
        public ErrorBoundary Boundary { get; } = new();
        public ComponentId BoundaryId { get; set; }
        public bool ThrowInChildContent { get; set; }
        public bool LeaveCanvasScopeUnclosed { get; set; }
        public bool ThrowInErrorContent { get; set; }
        public string ChildErrorMessage { get; set; } = "Exact child fault";
        public string FallbackErrorMessage { get; set; } = "Fallback boom";
        public ComponentId ObservedErrorContentOwner { get; private set; }
        public uint ObservedErrorContentScope { get; private set; }
        public ComponentId OwnerAfterBoundary { get; private set; }
        public uint ScopeAfterBoundary { get; private set; }
        public uint SiblingNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                Boundary.ChildContent = new RenderFragment(
                    this,
                    selfId,
                    static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                    {
                        var p = (ErrorBoundaryHostParent)ownerObj;
                        if (p.LeaveCanvasScopeUnclosed)
                        {
                            Style csStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
                            CanvasScope cs = fb.Canvas(in csStyle);
                            cs.FillRect(0f, 0f, 16f, 16f, ColorToken.FromRgba(255, 0, 0, 255));
                            throw new InvalidOperationException(p.ChildErrorMessage);
                        }

                        if (p.ThrowInChildContent)
                        {
                            _ = fb.Box(Style.Default, fb.OwnerId.Value, 77u);
                            throw new InvalidOperationException(p.ChildErrorMessage);
                        }

                        _ = fb.Box(Style.Default, fb.OwnerId.Value, 10u);
                    },
                    scopeKey: 44u);

                Boundary.ErrorContent = new RenderFragment<Exception>(
                    this,
                    selfId,
                    static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in Exception ex) =>
                    {
                        var p = (ErrorBoundaryHostParent)ownerObj;
                        p.ObservedErrorContentOwner = fb.OwnerId;
                        p.ObservedErrorContentScope = fb.OwnerKeyScope;
                        if (p.ThrowInErrorContent)
                        {
                            throw new InvalidOperationException(p.FallbackErrorMessage);
                        }

                        uint key = fb.RequireOwnerAndResolveKey(5u, out ComponentId owner);
                        _ = fb.Box(Style.Default, owner.Value, key);
                    },
                    scopeKey: 88u);

                try
                {
                    b.RenderChild(Boundary, BoundaryId, paramsChanged: false, forceRender: true);
                }
                finally
                {
                    OwnerAfterBoundary = b.OwnerId;
                    ScopeAfterBoundary = b.OwnerKeyScope;
                }

                uint siblingKey = b.RequireOwnerAndResolveKey(99u, out ComponentId siblingOwner);
                SiblingNodeIndex = b.Box(Style.Default, siblingOwner.Value, siblingKey);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class PlacementCardChild : RaviaComponent
    {
        public int MarkerScopeId { get; set; }
        public RenderFragment ChildContent { get; set; }
        public ComponentId OwnerAfterFragment { get; private set; }
        public uint FooterNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int CardFooterClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var marker = new PlacementMarker(MarkerScopeId);
            using var cascade = b.PushCascadingValue(selfId, 1u, 1u, in marker, name: null, isFixed: false);
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                ChildContent.Invoke(ref b);
                OwnerAfterFragment = b.OwnerId;
                uint footerKey = b.RequireOwnerAndResolveKey(2u, out ComponentId cardOwner);
                FooterNodeIndex = b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle,
                    cardOwner.Value,
                    footerKey,
                    InteractionFlags.Clickable,
                    ElementNode.SimpleEventSlot);
                b.CloseButton();
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                CardFooterClicks++;
            }
        }
    }

    private sealed class PlacementDualScopeParent : RaviaComponent
    {
        public PlacementCardChild Card1 { get; } = new() { MarkerScopeId = 42 };
        public PlacementCardChild Card2 { get; } = new() { MarkerScopeId = 99 };
        public ComponentId Card1Id { get; set; }
        public ComponentId Card2Id { get; set; }

        public int ObservedMarker1 { get; private set; }
        public int ObservedMarker2 { get; private set; }
        public ComponentId ObservedOwner1 { get; private set; }
        public ComponentId ObservedOwner2 { get; private set; }
        public uint Button1NodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint Button2NodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int ParentClicks { get; private set; }
        public uint LastClickedKey { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                Card1.ChildContent = new RenderFragment(
                    this,
                    selfId,
                    static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                    {
                        var p = (PlacementDualScopeParent)ownerObj;
                        p.ObservedOwner1 = fb.OwnerId;
                        if (fb.TryReadCascadingValue<PlacementMarker>(null, out PlacementMarker m))
                        {
                            p.ObservedMarker1 = m.ScopeId;
                        }

                        uint key = fb.RequireOwnerAndResolveKey(1u, out ComponentId owner);
                        p.Button1NodeIndex = fb.OpenButton(
                            FrameBuilder.ButtonDefaultStyle,
                            owner.Value,
                            key,
                            InteractionFlags.Clickable,
                            ElementNode.SimpleEventSlot);
                        fb.CloseButton();
                    },
                    scopeKey: 101u);

                Card2.ChildContent = new RenderFragment(
                    this,
                    selfId,
                    static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                    {
                        var p = (PlacementDualScopeParent)ownerObj;
                        p.ObservedOwner2 = fb.OwnerId;
                        if (fb.TryReadCascadingValue<PlacementMarker>(null, out PlacementMarker m))
                        {
                            p.ObservedMarker2 = m.ScopeId;
                        }

                        uint key = fb.RequireOwnerAndResolveKey(1u, out ComponentId owner);
                        p.Button2NodeIndex = fb.OpenButton(
                            FrameBuilder.ButtonDefaultStyle,
                            owner.Value,
                            key,
                            InteractionFlags.Clickable,
                            ElementNode.SimpleEventSlot);
                        fb.CloseButton();
                    },
                    scopeKey: 102u);

                b.RenderChild(Card1, Card1Id, paramsChanged: false, forceRender: true);
                b.RenderChild(Card2, Card2Id, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ParentClicks++;
                LastClickedKey = e.StableKey;
            }
        }
    }

    private sealed class MemoFragmentHostCard : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int ParametersSetCount { get; private set; }
        public RenderFragment ChildContent { get; set; }
        public ComponentId OwnerAfterFragment { get; private set; }

        protected override void OnParametersSet() => ParametersSetCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                ChildContent.Invoke(ref b);
                OwnerAfterFragment = b.OwnerId;
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class MemoCleanSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public bool ReadBreakpoint { get; set; } = true;
        public bool ReadCascade { get; set; } = true;
        public int LastMarker { get; private set; }
        public ComponentId LastObservedOwner { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            LastObservedOwner = b.OwnerId;
            if (ReadBreakpoint)
            {
                _ = b.IsBreakpointActive(ResponsiveBreakpoints.Md);
            }

            if (ReadCascade && b.TryReadCascadingValue<PlacementMarker>(null, out PlacementMarker m))
            {
                LastMarker = m.ScopeId;
            }

            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }
    }

    private sealed class MemoFragmentParent : RaviaComponent
    {
        public MemoFragmentHostCard Card { get; } = new();
        public MemoCleanSibling CleanSibling { get; } = new();
        public ComponentId CardId { get; set; }
        public ComponentId CleanSiblingId { get; set; }
        public bool ForceCardRender { get; set; }
        public int CascadeMarker { get; set; } = 1;
        public bool LastObservedHovered { get; private set; }
        public uint FragmentButtonKey { get; private set; }
        public uint FragmentButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public ComponentId OwnerAfterCard { get; private set; }
        public ComponentId OwnerAfterSibling { get; private set; }

        private static readonly RenderFragmentDelegate CardContentThunk = RenderCardContent;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var marker = new PlacementMarker(CascadeMarker);
            using var cascade = b.PushCascadingValue(selfId, 1u, 1u, in marker, name: null, isFixed: false);
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                Card.ChildContent = new RenderFragment(this, selfId, CardContentThunk, scopeKey: 55u);
                b.RenderChild(Card, CardId, paramsChanged: false, forceRender: ForceCardRender);
                OwnerAfterCard = b.OwnerId;

                b.RenderChild(CleanSibling, CleanSiblingId, paramsChanged: false, forceRender: false);
                OwnerAfterSibling = b.OwnerId;
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void RenderCardContent(
            object ownerObj,
            scoped ref FrameBuilder fb,
            ComponentId authorId,
            uint scopeKey)
        {
            var p = (MemoFragmentParent)ownerObj;
            uint key = fb.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            p.FragmentButtonKey = key;
            bool hovered = fb.IsHovered(owner.Value, key);
            p.LastObservedHovered = hovered;
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with
            {
                Background = hovered
                    ? ColorToken.FromRgba(37, 99, 235, 255)
                    : ColorToken.FromRgba(30, 41, 59, 255),
            };
            p.FragmentButtonNodeIndex = fb.OpenButton(
                in btnStyle,
                owner.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            fb.CloseButton();
        }
    }

    private sealed class ZeroGcHarnessParent : RaviaComponent
    {
        public MemoFragmentHostCard PlainCard { get; } = new();
        public RepeatedItemListHost GenericList { get; } = new();
        public MemoCleanSibling CleanSibling { get; } = new() { ReadBreakpoint = false, ReadCascade = false };
        public ComponentId PlainCardId { get; set; }
        public ComponentId GenericListId { get; set; }
        public ComponentId CleanSiblingId { get; set; }
        public StatefulItemEditor? Editor101 { get; private set; }
        public ComponentId Editor101Id { get; private set; }
        public int ClickCount { get; private set; }

        private readonly ItemModel[] _items =
        [
            new ItemModel(101u, hasEditor: true),
            new ItemModel(102u, hasEditor: false),
        ];

        private static readonly RenderFragmentDelegate PlainThunk = RenderPlain;
        private static readonly RenderFragmentDelegate<ItemModel> GenericThunk = RenderGeneric;

        public void SwapItems() => (_items[0], _items[1]) = (_items[1], _items[0]);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                PlainCard.ChildContent = new RenderFragment(this, selfId, PlainThunk, scopeKey: 11u);
                b.RenderChild(PlainCard, PlainCardId, paramsChanged: false, forceRender: true);

                GenericList.Items = _items;
                GenericList.ItemCount = _items.Length;
                GenericList.ItemTemplate = new RenderFragment<ItemModel>(this, selfId, GenericThunk, scopeKey: 22u);
                b.RenderChild(GenericList, GenericListId, paramsChanged: false, forceRender: true);

                b.RenderChild(CleanSibling, CleanSiblingId, paramsChanged: false, forceRender: false);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void RenderPlain(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey)
        {
            uint key = fb.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            _ = fb.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner.Value,
                key,
                InteractionFlags.Clickable,
                ElementNode.SimpleEventSlot);
            fb.CloseButton();
        }

        private static void RenderGeneric(
            object ownerObj,
            scoped ref FrameBuilder fb,
            ComponentId authorId,
            uint scopeKey,
            in ItemModel item)
        {
            var p = (ZeroGcHarnessParent)ownerObj;
            uint btnKey = fb.RequireOwnerAndResolveKey(1u, out ComponentId owner);
            _ = fb.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner.Value,
                btnKey,
                InteractionFlags.Clickable,
                ElementNode.SimpleEventSlot);
            fb.CloseButton();

            if (item.HasEditor)
            {
                uint editorKey = fb.RequireOwnerAndResolveKey(2u, out ComponentId editorParent);
                if (!fb.TryGetChild(editorParent, 10u, editorKey, out StatefulItemEditor? editor, out ComponentId editorId))
                {
                    editor = new StatefulItemEditor();
                    editorId = fb.MountChild(editorParent, 10u, editorKey, editor);
                }

                p.Editor101 = editor;
                p.Editor101Id = editorId;
                fb.RenderChild(editor, editorId, paramsChanged: false, forceRender: false);
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    [Fact]
    public void A8a_MF1_MountedNesting_BuilderIsolation_And_UpfrontEnsureActiveGuard()
    {
        InteractionSnapshot empty = default;

        // 1. Mounted root / child / grandchild / sibling ownership & restoration + independent FrameBuilder isolation.
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        var host1 = new ComponentHost();
        var host2 = new ComponentHost();

        var root1 = new NestedHierarchyRoot();
        ComponentId root1Id = host1.MountRoot(root1);
        root1.ChildAId = host1.MountChild(root1Id, 1u, 1u, root1.ChildA);
        root1.GrandchildId = host1.MountChild(root1.ChildAId, 2u, 1u, root1.Grandchild);
        root1.ChildBId = host1.MountChild(root1Id, 3u, 1u, root1.ChildB);

        var root2 = new LifecycleProbeComponent();
        ComponentId root2Id = host2.MountRoot(root2);

        ComponentId b2OwnerBefore = ComponentId.None;
        ComponentId b2OwnerAfter = ComponentId.None;
        root1.OnMidRenderHook = () =>
        {
            host2.BeginRenderFrame();
            FrameBuilder b2 = arena2.BeginFrame(300f, 200f, 1f, in empty, host2);
            b2OwnerBefore = b2.OwnerId;
            host2.RenderRoot(ref b2, root2Id);
            b2OwnerAfter = b2.OwnerId;
        };

        host1.BeginRenderFrame();
        FrameBuilder b1 = arena1.BeginFrame(600f, 400f, 1f, in empty, host1);
        Assert.Equal(ComponentId.None, b1.OwnerId);

        host1.RenderRoot(ref b1, root1Id);

        Assert.Equal(ComponentId.None, b1.OwnerId);
        Assert.Equal(0u, b1.OwnerKeyScope);

        Assert.Equal(root1Id, root1.OwnerBeforeA);
        Assert.Equal(0u, root1.ScopeBeforeA);
        Assert.Equal(root1.ChildAId, root1.ChildA.OwnerBeforeGrandchild);
        Assert.Equal(0u, root1.ChildA.ScopeBeforeGrandchild);
        Assert.Equal(root1.GrandchildId, root1.Grandchild.ObservedOwner);
        Assert.Equal(0u, root1.Grandchild.ObservedScope);
        Assert.Equal(root1.GrandchildId, root1.Grandchild.ResolvedOwner1);
        Assert.Equal(1u, root1.Grandchild.ResolvedLocalKey1);
        Assert.Equal(root1.ChildAId, root1.ChildA.OwnerAfterGrandchild);
        Assert.Equal(0u, root1.ChildA.ScopeAfterGrandchild);
        Assert.Equal(root1Id, root1.OwnerBetweenAAndB);
        Assert.Equal(0u, root1.ScopeBetweenAAndB);
        Assert.Equal(root1.ChildBId, root1.ChildB.ObservedOwner);
        Assert.Equal(0u, root1.ChildB.ObservedScope);
        Assert.Equal(root1Id, root1.OwnerAfterB);
        Assert.Equal(0u, root1.ScopeAfterB);

        // Independent FrameBuilder #2 never polluted #1 and restored its own unowned state.
        Assert.Equal(ComponentId.None, b2OwnerBefore);
        Assert.Equal(root2Id, root2.ObservedOwner);
        Assert.Equal(ComponentId.None, b2OwnerAfter);

        // 2. Upfront EnsureActive() guard in RenderRoot & RenderChild:
        //    default, stale, and active-CanvasScope builders must throw BEFORE lifecycle/dirty mutation.
        using var guardArena = new FrameArena();
        var guardHost = new ComponentHost();
        var freshRoot = new LifecycleProbeComponent();
        ComponentId freshRootId = guardHost.MountRoot(freshRoot);
        var freshChild = new LifecycleProbeComponent();
        ComponentId freshChildId = guardHost.MountChild(freshRootId, 1u, 1u, freshChild);

        Assert.True(guardHost.IsComponentDirty(freshRootId));
        Assert.True(guardHost.IsComponentDirty(freshChildId));

        // 2a. Default FrameBuilder rejected on RenderRoot & RenderChild without mutating state.
        FrameBuilder defaultBuilder = default;
        bool threwDefaultRoot = false;
        try { guardHost.RenderRoot(ref defaultBuilder, freshRootId); }
        catch (InvalidOperationException) { threwDefaultRoot = true; }
        Assert.True(threwDefaultRoot);
        Assert.Equal(0, freshRoot.InjectServicesCount);
        Assert.Equal(0, freshRoot.InitializedCount);
        Assert.Equal(0, freshRoot.ParametersSetCount);
        Assert.Equal(0, freshRoot.RenderCount);
        Assert.True(guardHost.IsComponentDirty(freshRootId));

        bool threwDefaultChild = false;
        try { guardHost.RenderChild(ref defaultBuilder, freshChild, freshChildId, paramsChanged: false); }
        catch (InvalidOperationException) { threwDefaultChild = true; }
        Assert.True(threwDefaultChild);
        Assert.Equal(0, freshChild.InjectServicesCount);
        Assert.Equal(0, freshChild.InitializedCount);
        Assert.Equal(0, freshChild.ParametersSetCount);
        Assert.Equal(0, freshChild.RenderCount);
        Assert.True(guardHost.IsComponentDirty(freshChildId));

        // 2b. Stale FrameBuilder rejected on RenderRoot & RenderChild without mutating state.
        FrameBuilder staleBuilder = guardArena.BeginFrame(400f, 300f, 1f, in empty, guardHost);
        FrameBuilder liveBuilder = guardArena.BeginFrame(400f, 300f, 1f, in empty, guardHost);

        bool threwStaleRoot = false;
        try { guardHost.RenderRoot(ref staleBuilder, freshRootId); }
        catch (InvalidOperationException) { threwStaleRoot = true; }
        Assert.True(threwStaleRoot);
        Assert.Equal(0, freshRoot.InitializedCount);
        Assert.True(guardHost.IsComponentDirty(freshRootId));

        bool threwStaleChild = false;
        try { guardHost.RenderChild(ref staleBuilder, freshChild, freshChildId, paramsChanged: false); }
        catch (InvalidOperationException) { threwStaleChild = true; }
        Assert.True(threwStaleChild);
        Assert.Equal(0, freshChild.InitializedCount);
        Assert.True(guardHost.IsComponentDirty(freshChildId));

        // 2c. Active CanvasScope rejected on RenderRoot & RenderChild without mutating state.
        Style canvasStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
        using (liveBuilder.EnterOwnerScope(freshRootId))
        {
            CanvasScope cs = liveBuilder.Canvas(in canvasStyle);
            try
            {
                bool threwCanvasRoot = false;
                try { guardHost.RenderRoot(ref liveBuilder, freshRootId); }
                catch (InvalidOperationException) { threwCanvasRoot = true; }
                Assert.True(threwCanvasRoot);
                Assert.Equal(0, freshRoot.InitializedCount);
                Assert.Equal(0, freshRoot.RenderCount);
                Assert.True(guardHost.IsComponentDirty(freshRootId));

                bool threwCanvasChild = false;
                try { guardHost.RenderChild(ref liveBuilder, freshChild, freshChildId, paramsChanged: false); }
                catch (InvalidOperationException) { threwCanvasChild = true; }
                Assert.True(threwCanvasChild);
                Assert.Equal(0, freshChild.InitializedCount);
                Assert.Equal(0, freshChild.RenderCount);
                Assert.True(guardHost.IsComponentDirty(freshChildId));
            }
            finally
            {
                cs.Dispose();
            }
        }

        // 2d. After all rejected attempts, freshRoot and freshChild still initialize and render cleanly on a valid builder.
        guardHost.BeginRenderFrame();
        FrameBuilder cleanBuilder = guardArena.BeginFrame(400f, 300f, 1f, in empty, guardHost);
        guardHost.RenderRoot(ref cleanBuilder, freshRootId);
        Assert.Equal(1, freshRoot.InjectServicesCount);
        Assert.Equal(1, freshRoot.InitializedCount);
        Assert.Equal(1, freshRoot.ParametersSetCount);
        Assert.Equal(1, freshRoot.RenderCount);
        Assert.False(guardHost.IsComponentDirty(freshRootId));

        FrameBuilder cleanChildBuilder = guardArena.BeginFrame(400f, 300f, 1f, in empty, guardHost);
        _ = cleanChildBuilder.OpenCol(Style.Default);
        guardHost.RenderChild(ref cleanChildBuilder, freshChild, freshChildId, paramsChanged: false);
        cleanChildBuilder.CloseCol();
        Assert.Equal(1, freshChild.InitializedCount);
        Assert.Equal(1, freshChild.RenderCount);
        Assert.False(guardHost.IsComponentDirty(freshChildId));
    }

    [Fact]
    public void A8a_MF2_FragmentPreconditions_EmptyNoOp_And_UnmountRemountAbaRejection()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var hostOwner = new LifecycleProbeComponent();
        ComponentId hostOwnerId = host.MountRoot(hostOwner);
        InteractionSnapshot empty = default;

        bool plainThunkCalled = false;
        bool genericThunkCalled = false;

        // Constructors remain permissive for invalid ComponentIds (preserving equality-only unit tests).
        var nonePlain = new RenderFragment(
            hostOwner,
            ComponentId.None,
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => plainThunkCalled = true);
        var gen0Plain = new RenderFragment(
            hostOwner,
            new ComponentId(1u),
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => plainThunkCalled = true);
        var validPlain = new RenderFragment(
            hostOwner,
            hostOwnerId,
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => plainThunkCalled = true);

        var noneGeneric = new RenderFragment<int>(
            hostOwner,
            ComponentId.None,
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _, in int _) => genericThunkCalled = true);
        var gen0Generic = new RenderFragment<int>(
            hostOwner,
            new ComponentId(1u),
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _, in int _) => genericThunkCalled = true);
        var validGeneric = new RenderFragment<int>(
            hostOwner,
            hostOwnerId,
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _, in int _) => genericThunkCalled = true);

        int ctxVal = 7;

        // 1. Invalid-owner fail-fast on Invoke inside an active host scope (no owner leak!).
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        using (b.EnterOwnerScope(hostOwnerId, 5u))
        {
            bool threwNonePlain = false;
            try { nonePlain.Invoke(ref b); }
            catch (ArgumentException) { threwNonePlain = true; }
            Assert.True(threwNonePlain);
            Assert.False(plainThunkCalled);
            Assert.Equal(hostOwnerId, b.OwnerId);
            Assert.Equal(5u, b.OwnerKeyScope);

            bool threwGen0Plain = false;
            try { gen0Plain.Invoke(ref b); }
            catch (ArgumentException) { threwGen0Plain = true; }
            Assert.True(threwGen0Plain);
            Assert.False(plainThunkCalled);
            Assert.Equal(hostOwnerId, b.OwnerId);
            Assert.Equal(5u, b.OwnerKeyScope);

            bool threwNoneGeneric = false;
            try { noneGeneric.Invoke(ref b, in ctxVal); }
            catch (ArgumentException) { threwNoneGeneric = true; }
            Assert.True(threwNoneGeneric);
            Assert.False(genericThunkCalled);
            Assert.Equal(hostOwnerId, b.OwnerId);
            Assert.Equal(5u, b.OwnerKeyScope);

            bool threwGen0Generic = false;
            try { gen0Generic.Invoke(ref b, in ctxVal); }
            catch (ArgumentException) { threwGen0Generic = true; }
            Assert.True(threwGen0Generic);
            Assert.False(genericThunkCalled);
            Assert.Equal(hostOwnerId, b.OwnerId);
            Assert.Equal(5u, b.OwnerKeyScope);

            // Empty fragments remain zero-cost no-ops even inside owned scope.
            default(RenderFragment).Invoke(ref b);
            default(RenderFragment<int>).Invoke(ref b, in ctxVal);
            Assert.Equal(hostOwnerId, b.OwnerId);
            Assert.Equal(5u, b.OwnerKeyScope);
        }

        // 2. Non-empty Invoke rejects default, stale, and active-CanvasScope builders without calling thunk;
        //    empty fragments remain safe no-ops on all three.
        FrameBuilder defaultBuilder = default;
        default(RenderFragment).Invoke(ref defaultBuilder);
        default(RenderFragment<int>).Invoke(ref defaultBuilder, in ctxVal);

        bool threwDefaultPlain = false;
        try { validPlain.Invoke(ref defaultBuilder); }
        catch (InvalidOperationException) { threwDefaultPlain = true; }
        Assert.True(threwDefaultPlain);
        Assert.False(plainThunkCalled);

        bool threwDefaultGeneric = false;
        try { validGeneric.Invoke(ref defaultBuilder, in ctxVal); }
        catch (InvalidOperationException) { threwDefaultGeneric = true; }
        Assert.True(threwDefaultGeneric);
        Assert.False(genericThunkCalled);

        FrameBuilder live = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        default(RenderFragment).Invoke(ref b); // b is now stale
        default(RenderFragment<int>).Invoke(ref b, in ctxVal);

        bool threwStalePlain = false;
        try { validPlain.Invoke(ref b); }
        catch (InvalidOperationException) { threwStalePlain = true; }
        Assert.True(threwStalePlain);
        Assert.False(plainThunkCalled);

        bool threwStaleGeneric = false;
        try { validGeneric.Invoke(ref b, in ctxVal); }
        catch (InvalidOperationException) { threwStaleGeneric = true; }
        Assert.True(threwStaleGeneric);
        Assert.False(genericThunkCalled);

        Style canvasStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
        using (live.EnterOwnerScope(hostOwnerId))
        {
            CanvasScope cs = live.Canvas(in canvasStyle);
            try
            {
                default(RenderFragment).Invoke(ref live);
                default(RenderFragment<int>).Invoke(ref live, in ctxVal);

                bool threwCanvasPlain = false;
                try { validPlain.Invoke(ref live); }
                catch (InvalidOperationException) { threwCanvasPlain = true; }
                Assert.True(threwCanvasPlain);
                Assert.False(plainThunkCalled);

                bool threwCanvasGeneric = false;
                try { validGeneric.Invoke(ref live, in ctxVal); }
                catch (InvalidOperationException) { threwCanvasGeneric = true; }
                Assert.True(threwCanvasGeneric);
                Assert.False(genericThunkCalled);
            }
            finally
            {
                cs.Dispose();
            }
        }

        // 3. Unmount / remount ABA rejection: reused slot gets bumped generation; stale ComponentId stops dispatching.
        var abaHost = new ComponentHost();
        var abaParent = new AbaParentHost();
        ComponentId abaParentId = abaHost.MountRoot(abaParent);

        abaHost.BeginRenderFrame();
        FrameBuilder f1 = arena.BeginFrame(400f, 300f, 1f, in empty, abaHost);
        abaHost.RenderRoot(ref f1, abaParentId);
        abaHost.PruneUnvisitedChildren();

        AbaClickableChild firstChild = abaParent.CurrentChild!;
        ComponentId firstId = abaParent.CurrentChildId;
        Assert.True(firstId.IsValid);

        // Capture both plain and generic fragments from the mounted firstChild before unmount.
        bool stalePlainThunkRan = false;
        bool staleGenericThunkRan = false;
        var retainedPlain = new RenderFragment(
            firstChild,
            firstId,
            (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                stalePlainThunkRan = true;
                _ = fb.Box(Style.Default);
            },
            scopeKey: 33u);
        var retainedGeneric = new RenderFragment<int>(
            firstChild,
            firstId,
            (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in int _) =>
            {
                staleGenericThunkRan = true;
                _ = fb.Box(Style.Default);
            },
            scopeKey: 44u);

        var click = new UiEvent(UiEventKind.Click, stableKey: 1u);
        Assert.True(abaHost.DispatchEvent(firstId, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, firstChild.ClickCount);

        // Unmount first child.
        abaParent.MountChild = false;
        abaHost.BeginRenderFrame();
        FrameBuilder f2 = arena.BeginFrame(400f, 300f, 1f, in empty, abaHost);
        abaHost.RenderRoot(ref f2, abaParentId);
        abaHost.PruneUnvisitedChildren();
        Assert.False(abaHost.IsMounted(firstId));

        // Mount new child into the recycled slot (same SlotIndex, incremented Generation).
        abaParent.MountChild = true;
        abaParent.ChildKey = 2u;
        abaHost.BeginRenderFrame();
        FrameBuilder f3 = arena.BeginFrame(400f, 300f, 1f, in empty, abaHost);
        abaHost.RenderRoot(ref f3, abaParentId);
        abaHost.PruneUnvisitedChildren();

        AbaClickableChild secondChild = abaParent.CurrentChild!;
        ComponentId secondId = abaParent.CurrentChildId;
        Assert.Equal(firstId.SlotIndex, secondId.SlotIndex);
        Assert.NotEqual(firstId.Generation, secondId.Generation);

        // Replaying stale firstId MUST NOT dispatch to either firstChild or secondChild!
        Assert.False(abaHost.DispatchEvent(firstId, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, firstChild.ClickCount);
        Assert.Equal(0, secondChild.ClickCount);

        // Invoking retained plain or generic fragments whose author was unmounted (and slot reused)
        // MUST fail fast before invoking the thunk and without mutating caller owner or arena nodes!
        FrameBuilder f4 = arena.BeginFrame(400f, 300f, 1f, in empty, abaHost);
        _ = f4.OpenCol(Style.Default);
        uint nodesBeforeRetained = f4.NodeCount;
        using (f4.EnterOwnerScope(abaParentId, 9u))
        {
            bool threwRetainedPlain = false;
            try { retainedPlain.Invoke(ref f4); }
            catch (ArgumentException) { threwRetainedPlain = true; }
            Assert.True(threwRetainedPlain);
            Assert.False(stalePlainThunkRan);
            Assert.Equal(nodesBeforeRetained, f4.NodeCount);
            Assert.Equal(abaParentId, f4.OwnerId);
            Assert.Equal(9u, f4.OwnerKeyScope);

            bool threwRetainedGeneric = false;
            try { retainedGeneric.Invoke(ref f4, in ctxVal); }
            catch (ArgumentException) { threwRetainedGeneric = true; }
            Assert.True(threwRetainedGeneric);
            Assert.False(staleGenericThunkRan);
            Assert.Equal(nodesBeforeRetained, f4.NodeCount);
            Assert.Equal(abaParentId, f4.OwnerId);
            Assert.Equal(9u, f4.OwnerKeyScope);
        }

        f4.CloseCol();

        // Standalone hostless FrameBuilder still permits structurally valid ComponentIds.
        bool standalonePlainRan = false;
        var standaloneFrag = new RenderFragment(
            firstChild,
            new ComponentId(1, 1),
            (object _, scoped ref FrameBuilder _, ComponentId _, uint _) => standalonePlainRan = true);
        FrameBuilder standalone = arena.BeginFrame(400f, 300f, 1f);
        standaloneFrag.Invoke(ref standalone);
        Assert.True(standalonePlainRan);

        // Active secondId dispatches cleanly.
        Assert.True(abaHost.DispatchEvent(secondId, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, secondChild.ClickCount);
    }

    [Fact]
    public void A8a_MF3_ForwardedTemplateTrace_And_F1DoubleMixingParityMatrix()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot empty = default;

        // 1. Exact forwarded template trace:
        //    P/0 -> Card/0 -> Wrapper/0 -> P/S101 -> Q/S2 -> E/0 -> Q/S2 -> P/S101 -> Wrapper/0 -> Card/0 -> P/0
        var p = new TraceParentP();
        ComponentId pId = host.MountRoot(p);
        p.CardId = host.MountChild(pId, 1u, 1u, p.Card);
        p.Card.WrapperId = host.MountChild(p.CardId, 2u, 1u, p.Card.Wrapper);
        p.HelperQId = host.MountChild(pId, 3u, 1u, p.HelperQ);
        p.HelperQ.EditorId = host.MountChild(p.HelperQId, 4u, 1u, p.HelperQ.Editor);

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(600f, 400f, 1f, in empty, host);
        host.RenderRoot(ref b, pId);
        Assert.Equal(ComponentId.None, b.OwnerId);

        uint s101 = RaviaKeys.Combine(0u, 101u);
        (ComponentId Owner, uint Scope)[] expectedTrace =
        [
            (pId, 0u),
            (p.CardId, 0u),
            (p.Card.WrapperId, 0u),
            (pId, s101),
            (p.HelperQId, 2u),
            (p.HelperQ.EditorId, 0u),
            (p.HelperQId, 2u),
            (pId, s101),
            (p.Card.WrapperId, 0u),
            (p.CardId, 0u),
            (pId, 0u),
        ];
        Assert.Equal(expectedTrace, p.Trace.ToArray());

        // Verify emitted node ownership and dispatch for Card header/footer, P's Save button, and E's button.
        ElementNode headerNode = arena.ActiveNodes[(int)p.Card.HeaderNodeIndex];
        ElementNode footerNode = arena.ActiveNodes[(int)p.Card.FooterNodeIndex];
        ElementNode saveNode = arena.ActiveNodes[(int)p.SaveButtonNodeIndex];
        ElementNode editorNode = arena.ActiveNodes[(int)p.HelperQ.Editor.ButtonNodeIndex];

        Assert.Equal(p.CardId.Value, headerNode.ComponentId);
        Assert.Equal(p.CardId.Value, footerNode.ComponentId);
        Assert.Equal(pId.Value, saveNode.ComponentId);
        Assert.Equal(RaviaKeys.Combine(s101, 1u), saveNode.StableKey);
        Assert.Equal(p.HelperQ.EditorId.Value, editorNode.ComponentId);
        Assert.Equal(1u, editorNode.StableKey);

        var clickSave = new UiEvent(UiEventKind.Click, stableKey: saveNode.StableKey);
        Assert.True(host.DispatchEvent(new ComponentId(saveNode.ComponentId), saveNode.EventSlotId, in clickSave));
        Assert.Equal(1, p.SaveClickCount);
        Assert.Equal(0, p.Card.CardClickCount);

        var clickFooter = new UiEvent(UiEventKind.Click, stableKey: footerNode.StableKey);
        Assert.True(host.DispatchEvent(new ComponentId(footerNode.ComponentId), footerNode.EventSlotId, in clickFooter));
        Assert.Equal(1, p.Card.CardClickCount);
        Assert.Equal(1, p.SaveClickCount);

        var clickEditor = new UiEvent(UiEventKind.Click, stableKey: editorNode.StableKey);
        Assert.True(host.DispatchEvent(new ComponentId(editorNode.ComponentId), editorNode.EventSlotId, in clickEditor));
        Assert.Equal(1, p.HelperQ.Editor.ClickCount);

        // 2. F1 double-mixing parity matrix: (_scopeKey == 0 / != 0) x (itemKey == 0 / != 0)
        //    across both RenderFragment and RenderFragment<int>.
        uint[] scopeKeys = [0u, 37u];
        uint[] itemKeys = [0u, 101u];
        uint[] localKeys = [1u, 42u];

        FrameBuilder matrixBuilder = arena.BeginFrame(600f, 400f, 1f, in empty, host);
        _ = matrixBuilder.OpenCol(Style.Default);
        foreach (uint scopeKey in scopeKeys)
        {
            foreach (uint itemKey in itemKeys)
            {
                uint expectedEffectiveScope = itemKey == 0u ? scopeKey : RaviaKeys.Combine(scopeKey, itemKey);

                var plain = new RenderFragment(
                    p,
                    pId,
                    (object _, scoped ref FrameBuilder fb, ComponentId authorId, uint thunkScope) =>
                    {
                        Assert.Equal(pId, authorId);
                        Assert.Equal(pId, fb.OwnerId);
                        Assert.Equal(expectedEffectiveScope, thunkScope);
                        Assert.Equal(expectedEffectiveScope, fb.OwnerKeyScope);

                        foreach (uint localKey in localKeys)
                        {
                            uint explicitKey = thunkScope == 0u ? localKey : RaviaKeys.Combine(thunkScope, localKey);
                            uint helperKey = fb.RequireOwnerAndResolveKey(localKey, out ComponentId helperOwner);
                            Assert.Equal(pId, helperOwner);
                            Assert.Equal(explicitKey, helperKey);
                            if (expectedEffectiveScope == 0u)
                            {
                                Assert.Equal(localKey, helperKey);
                            }
                            else
                            {
                                Assert.Equal(RaviaKeys.Combine(expectedEffectiveScope, localKey), helperKey);
                            }
                        }
                    },
                    scopeKey);
                plain.Invoke(ref matrixBuilder, itemKey);

                int payload = 9;
                var generic = new RenderFragment<int>(
                    p,
                    pId,
                    (object _, scoped ref FrameBuilder fb, ComponentId authorId, uint thunkScope, in int val) =>
                    {
                        Assert.Equal(9, val);
                        Assert.Equal(pId, authorId);
                        Assert.Equal(pId, fb.OwnerId);
                        Assert.Equal(expectedEffectiveScope, thunkScope);
                        Assert.Equal(expectedEffectiveScope, fb.OwnerKeyScope);

                        foreach (uint localKey in localKeys)
                        {
                            uint explicitKey = thunkScope == 0u ? localKey : RaviaKeys.Combine(thunkScope, localKey);
                            uint helperKey = fb.RequireOwnerAndResolveKey(localKey, out ComponentId helperOwner);
                            Assert.Equal(pId, helperOwner);
                            Assert.Equal(explicitKey, helperKey);
                            if (expectedEffectiveScope == 0u)
                            {
                                Assert.Equal(localKey, helperKey);
                            }
                            else
                            {
                                Assert.Equal(RaviaKeys.Combine(expectedEffectiveScope, localKey), helperKey);
                            }
                        }
                    },
                    scopeKey);
                generic.Invoke(ref matrixBuilder, in payload, itemKey);
            }
        }

        matrixBuilder.CloseCol();
        Assert.Equal(ComponentId.None, matrixBuilder.OwnerId);
    }

    [Fact]
    public void A8a_MF4_RepeatedGenericItems_ReorderWithPruneAndFocus_And_StaleItemRemoval()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new RepeatedItemParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.ListHostId = host.MountChild(parentId, 1u, 1u, parent.ListHost);

        InteractionSnapshot empty = default;

        // Frame 1: render [101, 102], mount inner editor E inside item 101.
        host.BeginRenderFrame();
        FrameBuilder f1 = arena.BeginFrame(600f, 400f, 1f, in empty, host);
        host.RenderRoot(ref f1, parentId);
        host.PruneUnvisitedChildren();

        Assert.NotEqual(parent.LastKey101, parent.LastKey102);
        Assert.NotNull(parent.Editor101);
        ComponentId editorId1 = parent.Editor101Id;
        Assert.True(host.IsMounted(editorId1));
        Assert.Equal(1, parent.Editor101!.InitializedCount);
        parent.Editor101.DraftValue = 77;

        // Frame 2: reorder to [102, 101] while E holds focus, then prune unvisited children.
        parent.Items = [new ItemModel(102u, hasEditor: false), new ItemModel(101u, hasEditor: true)];
        parent.ItemCount = 2;
        var focusedOnEditor = new InteractionSnapshot(
            focusedComponentId: editorId1.Value,
            focusedStableKey: 1u,
            isKeyboardFocus: true);

        host.BeginRenderFrame();
        FrameBuilder f2 = arena.BeginFrame(600f, 400f, 1f, in focusedOnEditor, host);
        host.RenderRoot(ref f2, parentId);
        host.PruneUnvisitedChildren();

        // Reorder + PruneUnvisitedChildren MUST preserve E's ComponentId, instance, state, and focus!
        Assert.True(host.IsMounted(editorId1));
        Assert.Equal(editorId1, parent.Editor101Id);
        Assert.Equal(77, parent.Editor101.DraftValue);
        Assert.Equal(1, parent.Editor101.InitializedCount);
        Assert.True(parent.Editor101.ObservedFocused);

        // Both logical items dispatch cleanly to P with their stable keys after reorder.
        uint key101 = parent.LastKey101;
        uint key102 = parent.LastKey102;
        Assert.True(host.DispatchEvent(parentId, RepeatedItemParent.ItemActionSlot, new UiEvent(UiEventKind.Click, stableKey: key101)));
        Assert.True(host.DispatchEvent(parentId, RepeatedItemParent.ItemActionSlot, new UiEvent(UiEventKind.Click, stableKey: key102)));
        Assert.Equal(1, parent.Item101ActionCount);
        Assert.Equal(1, parent.Item102ActionCount);

        // Frame 3: remove item 101 (leaving [102]) and prune unvisited children.
        parent.Items = [new ItemModel(102u, hasEditor: false)];
        parent.ItemCount = 1;
        host.BeginRenderFrame();
        FrameBuilder f3 = arena.BeginFrame(600f, 400f, 1f, in empty, host);
        host.RenderRoot(ref f3, parentId);
        host.PruneUnvisitedChildren();

        Assert.False(host.IsMounted(editorId1));

        // Replaying removed item 101's events (both keyed action on P and editor click on stale editorId1) MUST do nothing.
        _ = host.DispatchEvent(parentId, RepeatedItemParent.ItemActionSlot, new UiEvent(UiEventKind.Click, stableKey: key101));
        Assert.Equal(1, parent.Item101ActionCount);
        Assert.False(host.DispatchEvent(editorId1, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: 1u)));
        Assert.Equal(77, parent.Editor101.DraftValue);
    }

    [Fact]
    public void A8a_MF5_ExceptionUnwinding_And_ErrorBoundaryRollback()
    {
        using var arena = new FrameArena();
        InteractionSnapshot empty = default;

        // 1. Throwing direct child without ErrorBoundary restores parent and root unowned state.
        {
            var host = new ComponentHost();
            var parent = new NestedHierarchyRoot();
            ComponentId parentId = host.MountRoot(parent);
            parent.ChildAId = host.MountChild(parentId, 1u, 1u, parent.ChildA);
            parent.GrandchildId = host.MountChild(parent.ChildAId, 2u, 1u, parent.Grandchild);
            parent.ChildBId = host.MountChild(parentId, 3u, 1u, parent.ChildB);
            parent.Grandchild.ShouldThrow = true;
            parent.Grandchild.ThrowMessage = "Grandchild boom";

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            InvalidOperationException? ex = null;
            try
            {
                host.RenderRoot(ref b, parentId);
            }
            catch (InvalidOperationException caught)
            {
                ex = caught;
            }

            Assert.NotNull(ex);
            Assert.Equal("Grandchild boom", ex!.Message);
            Assert.Equal(ComponentId.None, b.OwnerId);
            Assert.Equal(0u, b.OwnerKeyScope);
        }

        // 2. Throwing plain RenderFragment and generic RenderFragment<int> restore caller's owner & scope.
        {
            var host = new ComponentHost();
            var ownerObj = new LifecycleProbeComponent();
            ComponentId cardId = host.MountRoot(ownerObj);
            ComponentId parentId = host.MountChild(cardId, 1u, 1u, new LifecycleProbeComponent());

            var throwingPlain = new RenderFragment(
                ownerObj,
                parentId,
                static (object _, scoped ref FrameBuilder fb, ComponentId oid, uint scope) =>
                {
                    Assert.Equal(oid, fb.OwnerId);
                    Assert.Equal(scope, fb.OwnerKeyScope);
                    throw new InvalidOperationException("Plain frag boom");
                },
                scopeKey: 55u);

            var throwingGeneric = new RenderFragment<int>(
                ownerObj,
                parentId,
                static (object _, scoped ref FrameBuilder fb, ComponentId oid, uint scope, in int _) =>
                {
                    Assert.Equal(oid, fb.OwnerId);
                    Assert.Equal(scope, fb.OwnerKeyScope);
                    throw new InvalidOperationException("Generic frag boom");
                },
                scopeKey: 66u);

            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            using (b.EnterOwnerScope(cardId, 3u))
            {
                string? plainMsg = null;
                try { throwingPlain.Invoke(ref b); }
                catch (InvalidOperationException ex) { plainMsg = ex.Message; }
                Assert.Equal("Plain frag boom", plainMsg);
                Assert.Equal(cardId, b.OwnerId);
                Assert.Equal(3u, b.OwnerKeyScope);

                int payload = 1;
                string? genericMsg = null;
                try { throwingGeneric.Invoke(ref b, in payload, itemKey: 7u); }
                catch (InvalidOperationException ex) { genericMsg = ex.Message; }
                Assert.Equal("Generic frag boom", genericMsg);
                Assert.Equal(cardId, b.OwnerId);
                Assert.Equal(3u, b.OwnerKeyScope);
            }

            Assert.Equal(ComponentId.None, b.OwnerId);
        }

        // 3. ErrorBoundary rollback on throwing ChildContent -> exact CurrentException, ErrorContent enters captured scope, sibling keeps P/0.
        {
            var host = new ComponentHost();
            var parent = new ErrorBoundaryHostParent
            {
                ThrowInChildContent = true,
                ChildErrorMessage = "Exact child fault",
            };
            ComponentId parentId = host.MountRoot(parent);
            parent.BoundaryId = host.MountChild(parentId, 1u, 1u, parent.Boundary);

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            host.RenderRoot(ref b, parentId);

            Assert.True(parent.Boundary.HasError);
            InvalidOperationException caught = Assert.IsType<InvalidOperationException>(parent.Boundary.CurrentException);
            Assert.Equal("Exact child fault", caught.Message);
            Assert.Equal(parentId, parent.ObservedErrorContentOwner);
            Assert.Equal(88u, parent.ObservedErrorContentScope);
            Assert.Equal(parentId, parent.OwnerAfterBoundary);
            Assert.Equal(0u, parent.ScopeAfterBoundary);
            Assert.NotEqual(ElementNode.NoneIndex, parent.SiblingNodeIndex);
            Assert.Equal(parentId.Value, arena.ActiveNodes[(int)parent.SiblingNodeIndex].ComponentId);
            Assert.Equal(ComponentId.None, b.OwnerId);
        }

        // 4. ErrorBoundary rollback when ChildContent opens CanvasScope and throws without disposing it.
        {
            var host = new ComponentHost();
            var parent = new ErrorBoundaryHostParent
            {
                LeaveCanvasScopeUnclosed = true,
                ChildErrorMessage = "Unclosed canvas fault",
            };
            ComponentId parentId = host.MountRoot(parent);
            parent.BoundaryId = host.MountChild(parentId, 1u, 1u, parent.Boundary);

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            host.RenderRoot(ref b, parentId);

            Assert.True(parent.Boundary.HasError);
            InvalidOperationException caught = Assert.IsType<InvalidOperationException>(parent.Boundary.CurrentException);
            Assert.Equal("Unclosed canvas fault", caught.Message);
            Assert.Equal(0u, arena.ActiveCanvasScopeSeq);
            Assert.Equal(parentId, parent.ObservedErrorContentOwner);
            Assert.Equal(88u, parent.ObservedErrorContentScope);
            Assert.Equal(parentId, parent.OwnerAfterBoundary);
            Assert.Equal(0u, parent.ScopeAfterBoundary);
            Assert.NotEqual(ElementNode.NoneIndex, parent.SiblingNodeIndex);
            Assert.Equal(parentId.Value, arena.ActiveNodes[(int)parent.SiblingNodeIndex].ComponentId);
            Assert.Equal(ComponentId.None, b.OwnerId);
        }

        // 5. ErrorContent itself throwing still restores parent P/0 and root ComponentId.None.
        {
            var host = new ComponentHost();
            var parent = new ErrorBoundaryHostParent
            {
                ThrowInChildContent = true,
                ThrowInErrorContent = true,
                ChildErrorMessage = "Primary fault",
                FallbackErrorMessage = "Fallback boom",
            };
            ComponentId parentId = host.MountRoot(parent);
            parent.BoundaryId = host.MountChild(parentId, 1u, 1u, parent.Boundary);

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            InvalidOperationException? ex = null;
            try
            {
                host.RenderRoot(ref b, parentId);
            }
            catch (InvalidOperationException caught)
            {
                ex = caught;
            }

            Assert.NotNull(ex);
            Assert.Equal("Fallback boom", ex!.Message);
            Assert.Equal(parentId, parent.ObservedErrorContentOwner);
            Assert.Equal(88u, parent.ObservedErrorContentScope);
            Assert.Equal(parentId, parent.OwnerAfterBoundary);
            Assert.Equal(0u, parent.ScopeAfterBoundary);
            Assert.Equal(ComponentId.None, b.OwnerId);
            Assert.Equal(0u, b.OwnerKeyScope);
        }
    }

    [Fact]
    public void A8a_MF6_PlacementMarkerIndependence()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new PlacementDualScopeParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.Card1Id = host.MountChild(parentId, 1u, 1u, parent.Card1);
        parent.Card2Id = host.MountChild(parentId, 2u, 1u, parent.Card2);

        InteractionSnapshot empty = default;
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(600f, 400f, 1f, in empty, host);
        host.RenderRoot(ref b, parentId);

        // Same author P under two distinct insertion-site PlacementMarker scopes reads each child's marker
        // while keeping author ownership == parentId and restoring each card's own ID afterward.
        Assert.Equal(42, parent.ObservedMarker1);
        Assert.Equal(99, parent.ObservedMarker2);
        Assert.Equal(parentId, parent.ObservedOwner1);
        Assert.Equal(parentId, parent.ObservedOwner2);
        Assert.Equal(parent.Card1Id, parent.Card1.OwnerAfterFragment);
        Assert.Equal(parent.Card2Id, parent.Card2.OwnerAfterFragment);

        ElementNode btn1 = arena.ActiveNodes[(int)parent.Button1NodeIndex];
        ElementNode btn2 = arena.ActiveNodes[(int)parent.Button2NodeIndex];
        ElementNode footer1 = arena.ActiveNodes[(int)parent.Card1.FooterNodeIndex];
        ElementNode footer2 = arena.ActiveNodes[(int)parent.Card2.FooterNodeIndex];

        Assert.Equal(parentId.Value, btn1.ComponentId);
        Assert.Equal(parentId.Value, btn2.ComponentId);
        Assert.NotEqual(btn1.StableKey, btn2.StableKey);
        Assert.Equal(parent.Card1Id.Value, footer1.ComponentId);
        Assert.Equal(parent.Card2Id.Value, footer2.ComponentId);

        // Clicks on parent-authored buttons route to parentId (not Card1/Card2).
        Assert.True(host.DispatchEvent(new ComponentId(btn1.ComponentId), btn1.EventSlotId, new UiEvent(UiEventKind.Click, stableKey: btn1.StableKey)));
        Assert.Equal(1, parent.ParentClicks);
        Assert.Equal(btn1.StableKey, parent.LastClickedKey);
        Assert.Equal(0, parent.Card1.CardFooterClicks);

        Assert.True(host.DispatchEvent(new ComponentId(btn2.ComponentId), btn2.EventSlotId, new UiEvent(UiEventKind.Click, stableKey: btn2.StableKey)));
        Assert.Equal(2, parent.ParentClicks);
        Assert.Equal(btn2.StableKey, parent.LastClickedKey);
        Assert.Equal(0, parent.Card2.CardFooterClicks);

        // Card1's own footer routes to Card1.
        Assert.True(host.DispatchEvent(new ComponentId(footer1.ComponentId), footer1.EventSlotId, new UiEvent(UiEventKind.Click, stableKey: footer1.StableKey)));
        Assert.Equal(1, parent.Card1.CardFooterClicks);
        Assert.Equal(2, parent.ParentClicks);
    }

    [Fact]
    public void A8a_MF7_MemoizationHitMiss_InteractionDirtyForceRender_SiblingCacheHit_And_Invalidation()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new MemoFragmentParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.CardId = host.MountChild(parentId, 1u, 1u, parent.Card);
        parent.CleanSiblingId = host.MountChild(parentId, 2u, 1u, parent.CleanSibling);

        InteractionSnapshot empty = default;

        // Frame 1: initial miss renders both Card and CleanSibling.
        host.BeginRenderFrame();
        FrameBuilder f1 = arena.BeginFrame(500f, 300f, 1f, in empty, host);
        host.RenderRoot(ref f1, parentId);
        Assert.Equal(1, parent.Card.RenderCount);
        Assert.Equal(1, parent.Card.ParametersSetCount);
        Assert.Equal(1, parent.CleanSibling.RenderCount);
        Assert.Equal(parent.CardId, parent.Card.OwnerAfterFragment);
        Assert.Equal(parentId, parent.OwnerAfterCard);
        Assert.Equal(parentId, parent.OwnerAfterSibling);
        Assert.False(parent.LastObservedHovered);
        uint btnKey = parent.FragmentButtonKey;

        // Frame 2: clean memoization hit on both Card and CleanSibling preserves caller's owner and copied node identities.
        parent.ForceCardRender = false;
        host.BeginRenderFrame();
        FrameBuilder f2 = arena.BeginFrame(500f, 300f, 1f, in empty, host);
        host.RenderRoot(ref f2, parentId);
        Assert.Equal(1, parent.Card.RenderCount);
        Assert.Equal(1, parent.CleanSibling.RenderCount);
        Assert.True(host.LastFrameMemoHitCount >= 2);
        Assert.Equal(parentId, parent.OwnerAfterCard);
        Assert.Equal(parentId, parent.OwnerAfterSibling);
        ElementNode copiedBtn = arena.ActiveNodes[(int)parent.FragmentButtonNodeIndex];
        Assert.Equal(parentId.Value, copiedBtn.ComponentId);
        Assert.Equal(btnKey, copiedBtn.StableKey);

        // Frame 3: interaction-only dirtying of P (hovering P's button inside Card) with forceRender: true on Card
        // refreshes fragment-authored node WITHOUT spurious OnParametersSet on Card, while CleanSibling cache-hits!
        parent.ForceCardRender = true;
        host.MarkComponentDirty(parentId);
        var hoveredSnap = new InteractionSnapshot(hoveredComponentId: parentId.Value, hoveredStableKey: btnKey);
        host.BeginRenderFrame();
        FrameBuilder f3 = arena.BeginFrame(500f, 300f, 1f, in hoveredSnap, host);
        host.RenderRoot(ref f3, parentId);
        Assert.Equal(2, parent.Card.RenderCount);
        Assert.Equal(1, parent.Card.ParametersSetCount); // No spurious OnParametersSet!
        Assert.True(parent.LastObservedHovered);
        Assert.Equal(1, parent.CleanSibling.RenderCount); // Clean sibling still memoized!
        Assert.Equal(1, host.LastFrameMemoHitCount);
        Assert.Equal(parentId, parent.OwnerAfterCard);
        Assert.Equal(parentId, parent.OwnerAfterSibling);

        // Frame 4: M16 Probe #3 — crossing Md breakpoint (500 -> 800) invalidates CleanSibling.
        parent.ForceCardRender = false;
        host.BeginRenderFrame();
        FrameBuilder f4 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
        host.RenderRoot(ref f4, parentId);
        Assert.Equal(2, parent.CleanSibling.RenderCount);

        // Frame 5: M16 Probe #3 — cascading value mutation invalidates CleanSibling.
        parent.CascadeMarker = 77;
        host.BeginRenderFrame();
        FrameBuilder f5 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
        host.RenderRoot(ref f5, parentId);
        Assert.Equal(3, parent.CleanSibling.RenderCount);
        Assert.Equal(77, parent.CleanSibling.LastMarker);

        // Frame 6: M16 Probe #3 — O(1) theme swap does NOT re-render CleanSibling.
        host.NotifyThemeChanged();
        host.BeginRenderFrame();
        FrameBuilder f6 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
        host.RenderRoot(ref f6, parentId);
        Assert.Equal(3, parent.CleanSibling.RenderCount);
    }

    [Fact]
    public void A8a_MF8_SteadyState_ZeroManagedGcAllocations()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new ZeroGcHarnessParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.PlainCardId = host.MountChild(parentId, 1u, 1u, parent.PlainCard);
        parent.GenericListId = host.MountChild(parentId, 2u, 1u, parent.GenericList);
        parent.CleanSiblingId = host.MountChild(parentId, 3u, 1u, parent.CleanSibling);

        InteractionSnapshot empty = default;
        var click = new UiEvent(UiEventKind.Click, stableKey: 1u);

        // Warmup frames (hit + miss + reorder + plain/generic fragments + dispatch).
        for (int i = 0; i < 16; i++)
        {
            parent.SwapItems();
            host.BeginRenderFrame();
            FrameBuilder warm = arena.BeginFrame(600f, 400f, 1f, in empty, host);
            host.RenderRoot(ref warm, parentId);
            host.PruneUnvisitedChildren();
            _ = host.DispatchEvent(parentId, ElementNode.SimpleEventSlot, in click);
            _ = host.DispatchEvent(parent.Editor101Id, ElementNode.SimpleEventSlot, in click);
        }

        int siblingRendersBefore = parent.CleanSibling.RenderCount;
        int parentClicksBefore = parent.ClickCount;
        int editorClicksBefore = parent.Editor101!.ClickCount;

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            parent.SwapItems();
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(600f, 400f, 1f, in empty, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
            _ = host.DispatchEvent(parentId, ElementNode.SimpleEventSlot, in click);
            _ = host.DispatchEvent(parent.Editor101Id, ElementNode.SimpleEventSlot, in click);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, delta);
        Assert.Equal(siblingRendersBefore, parent.CleanSibling.RenderCount); // CleanSibling stayed memoized across all 128 frames!
        Assert.Equal(parentClicksBefore + 128, parent.ClickCount);
        Assert.Equal(editorClicksBefore + 128, parent.Editor101.ClickCount);
    }

    [Fact]
    public void LaneAShowcasePage_PublicApiOwnershipReorderFaultRecovery_And_ZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneAShowcasePage();
        ComponentId pageId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in empty, host);
            host.RenderRoot(ref fb, pageId);
            host.PruneUnvisitedChildren();
        }

        // Initial render: verify owner trace across page, card fragment, restored card, and item 101 template.
        RenderFrame();
        Assert.Equal(pageId, page.LastPageOwner);
        Assert.Equal(pageId, page.LastCardFragmentOwner);
        Assert.Equal(10u, page.LastCardFragmentScope);
        Assert.NotEqual(pageId, page.LastCardOwnerAfterFragment);
        Assert.True(page.LastCardOwnerAfterFragment.IsValid);
        Assert.Equal(pageId, page.LastItem101Owner);
        Assert.Equal(RaviaKeys.Combine(20u, 101u), page.LastItem101Scope);
        ComponentId initialEditorId = page.LastItem101EditorId;
        Assert.True(host.IsMounted(initialEditorId));

        // Click parent-owned card button, item actions, and swap order -> mounted editor ID stays intact.
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.CardActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.Item101ActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.Item102ActionResolvedKey)));
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.SwapOrderButtonKey)));
        Assert.Equal(1, page.ParentCardClicks);
        Assert.Equal(1, page.Item101Clicks);
        Assert.Equal(1, page.Item102Clicks);
        Assert.Equal(102u, page.FirstItemId);

        RenderFrame();
        Assert.Equal(initialEditorId, page.LastItem101EditorId);
        Assert.True(host.IsMounted(initialEditorId));

        // Trigger simulated fragment fault, render ErrorBoundary fallback, then recover via parent-owned button.
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.ToggleFaultButtonKey)));
        Assert.True(page.IsFaultActive);
        RenderFrame();
        Assert.True(host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneAShowcasePage.RecoverActionResolvedKey)));
        Assert.False(page.IsFaultActive);
        RenderFrame();

        // Steady-state 0 B GC verification on the public non-friend showcase.
        for (int i = 0; i < 8; i++)
        {
            RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
