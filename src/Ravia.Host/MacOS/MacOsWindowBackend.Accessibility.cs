using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private static nint s_a11yElementClass;
    private static nint s_ivarStableIdOffset;
    private static nint s_ivarDetachedOffset;

    private IAccessibilityHostTarget? _a11yTarget;
    private bool _a11yActive;
    private AccessibilityTree? _a11yTree;
    private uint _a11yTreeVersion;
    private Dictionary<ulong, nint>? _a11yProxies;
    private List<ulong>? _a11yRemovalScratch;

    private nint _selConvertPointFromScreen;
    private nint _selMutableArray;
    private nint _selAddObject;
    private nint _notifLayoutChanged;
    private nint _notifFocusChanged;
    private nint _notifValueChanged;
    private nint _notifElementDestroyed;

    private void InitializeAccessibilitySelectors()
    {
        // All accessibility selectors, notification tokens, and RaviaAccessibilityElement ObjC class registration
        // are deferred strictly until EnsureAccessibilityActivated() so inactive apps pay 0 B startup overhead.
    }

    /// <inheritdoc />
    public void SetAccessibilityTarget(IAccessibilityHostTarget? target)
    {
        if (_a11yTarget is not null)
        {
            _a11yTarget.SetAccessibilityNotificationHandler(null);
        }

        _a11yTarget = target;
        if (_a11yActive && _a11yTarget is not null)
        {
            _a11yTarget.SetAccessibilityNotificationHandler(NotifyAccessibilityChanged);
        }
    }

    /// <inheritdoc />
    public void NotifyAccessibilityChanged(AccessibilityNotificationKind kind)
    {
        if (!_a11yActive || Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            EnsureAccessibilityTreeCurrent();
            nint notif = kind switch
            {
                AccessibilityNotificationKind.FocusChanged => _notifFocusChanged,
                AccessibilityNotificationKind.ValueChanged => _notifValueChanged,
                _ => _notifLayoutChanged,
            };

            if (notif == 0)
            {
                return;
            }

            nint targetElement = _view;
            if (kind is AccessibilityNotificationKind.FocusChanged or AccessibilityNotificationKind.ValueChanged &&
                _a11yTree is not null &&
                _a11yTree.FocusedNodeIndex > 0)
            {
                ulong focusedId = _a11yTree.Nodes[_a11yTree.FocusedNodeIndex].StableId;
                if (_a11yProxies is not null && _a11yProxies.TryGetValue(focusedId, out nint proxy))
                {
                    targetElement = kind == AccessibilityNotificationKind.FocusChanged ? _window : proxy;
                }
            }

            ObjCRuntime.NSAccessibilityPostNotification(targetElement, notif);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void ReleaseAccessibilityResources()
    {
        _a11yActive = false;
        _a11yTree = null;
        if (_a11yTarget is not null)
        {
            _a11yTarget.SetAccessibilityNotificationHandler(null);
            _a11yTarget = null;
        }

        if (_a11yProxies is not null)
        {
            nint selRelease = ObjCRuntime.RegisterSelector("release");
            foreach (KeyValuePair<ulong, nint> kvp in _a11yProxies)
            {
                DetachAndReleaseProxy(kvp.Value, _notifElementDestroyed, selRelease);
            }

            _a11yProxies.Clear();
            _a11yProxies = null;
        }

        ReleaseNotificationToken(ref _notifLayoutChanged);
        ReleaseNotificationToken(ref _notifFocusChanged);
        ReleaseNotificationToken(ref _notifValueChanged);
        ReleaseNotificationToken(ref _notifElementDestroyed);
    }

    private static void ReleaseNotificationToken(ref nint token)
    {
        nint t = Interlocked.Exchange(ref token, 0);
        if (t != 0)
        {
            ObjCRuntime.MsgSend_Void(t, ObjCRuntime.RegisterSelector("release"));
        }
    }

    private static void DetachAndReleaseProxy(nint proxy, nint destroyedNotif, nint selRelease)
    {
        if (proxy == 0)
        {
            return;
        }

        SetProxyDetached(proxy, detached: true);
        if (destroyedNotif != 0)
        {
            ObjCRuntime.NSAccessibilityPostNotification(proxy, destroyedNotif);
        }

        ObjCRuntime.MsgSend_Void(proxy, selRelease);
    }

    private void EnsureAccessibilityActivated()
    {
        if (_a11yActive)
        {
            return;
        }

        _a11yActive = true;
        EnsureAccessibilityElementClassRegistered();
        _selConvertPointFromScreen = ObjCRuntime.RegisterSelector("convertPointFromScreen:");
        _selMutableArray = ObjCRuntime.RegisterSelector("array");
        _selAddObject = ObjCRuntime.RegisterSelector("addObject:");
        nint selRetain = ObjCRuntime.RegisterSelector("retain");
        _notifLayoutChanged = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.CreateNSString("AXLayoutChanged"), selRetain);
        _notifFocusChanged = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.CreateNSString("AXFocusedUIElementChanged"), selRetain);
        _notifValueChanged = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.CreateNSString("AXValueChanged"), selRetain);
        _notifElementDestroyed = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.CreateNSString("AXUIElementDestroyed"), selRetain);
        _a11yProxies ??= new Dictionary<ulong, nint>(32);
        _a11yRemovalScratch ??= new List<ulong>(16);
        _a11yTarget?.SetAccessibilityNotificationHandler(NotifyAccessibilityChanged);
    }

    private AccessibilityTree? EnsureAccessibilityTreeCurrent()
    {
        if (_a11yTarget is null || Volatile.Read(ref _disposedFlag) != 0)
        {
            return null;
        }

        EnsureAccessibilityActivated();
        uint currentVer = _a11yTarget.AccessibilityVersion;
        if (_a11yTree is not null && _a11yTreeVersion == currentVer)
        {
            return _a11yTree;
        }

        AccessibilityTree tree = _a11yTarget.BuildAccessibilityTree();
        _a11yTree = tree;
        _a11yTreeVersion = currentVer;
        SyncProxies(tree);
        return tree;
    }

    private void SyncProxies(AccessibilityTree tree)
    {
        if (_a11yProxies is null || s_a11yElementClass == 0 || s_ivarStableIdOffset <= 0 || s_ivarDetachedOffset <= 0)
        {
            return;
        }

        _a11yRemovalScratch!.Clear();
        foreach (KeyValuePair<ulong, nint> kvp in _a11yProxies)
        {
            if (!tree.TryFindByStableId(kvp.Key, out int idx) || idx == 0)
            {
                _a11yRemovalScratch.Add(kvp.Key);
            }
        }

        if (_a11yRemovalScratch.Count > 0)
        {
            nint selRelease = ObjCRuntime.RegisterSelector("release");
            for (int i = 0; i < _a11yRemovalScratch.Count; i++)
            {
                ulong staleId = _a11yRemovalScratch[i];
                if (_a11yProxies.Remove(staleId, out nint staleProxy))
                {
                    DetachAndReleaseProxy(staleProxy, _notifElementDestroyed, selRelease);
                }
            }
        }

        ReadOnlySpan<AccessibilityNode> nodes = tree.Nodes;
        nint selAlloc = ObjCRuntime.RegisterSelector("alloc");
        nint selInit = ObjCRuntime.RegisterSelector("init");
        for (int i = 1; i < nodes.Length; i++)
        {
            ulong stableId = nodes[i].StableId;
            if (_a11yProxies.ContainsKey(stableId))
            {
                continue;
            }

            nint alloc = ObjCRuntime.MsgSend_IntPtr(s_a11yElementClass, selAlloc);
            nint proxy = alloc != 0 ? ObjCRuntime.MsgSend_IntPtr(alloc, selInit) : 0;
            if (proxy != 0)
            {
                SetProxyStableId(proxy, stableId);
                SetProxyDetached(proxy, detached: false);
                _a11yProxies[stableId] = proxy;
            }
        }
    }

    private bool TryResolveNodeForProxy(nint proxy, out AccessibilityNode node)
    {
        if (proxy == 0 || IsProxyDetached(proxy) || Volatile.Read(ref _disposedFlag) != 0)
        {
            node = default;
            return false;
        }

        AccessibilityTree? tree = EnsureAccessibilityTreeCurrent();
        if (tree is null)
        {
            node = default;
            return false;
        }

        ulong stableId = GetProxyStableId(proxy);
        if (tree.TryFindByStableId(stableId, out int idx) && idx > 0 && idx < tree.Count)
        {
            node = tree.Nodes[idx];
            return true;
        }

        node = default;
        return false;
    }

    private nint BuildChildProxyArray(int[] childIndices)
    {
        if (childIndices.Length == 0 || _a11yTree is null || _a11yProxies is null)
        {
            return _emptyNSArray;
        }

        nint mutArrCls = ObjCRuntime.GetClass("NSMutableArray");
        nint arr = ObjCRuntime.MsgSend_IntPtr(mutArrCls, _selMutableArray);
        if (arr == 0)
        {
            return _emptyNSArray;
        }

        ReadOnlySpan<AccessibilityNode> nodes = _a11yTree.Nodes;
        for (int i = 0; i < childIndices.Length; i++)
        {
            int childIdx = childIndices[i];
            if (childIdx > 0 && childIdx < nodes.Length &&
                _a11yProxies.TryGetValue(nodes[childIdx].StableId, out nint proxy) &&
                proxy != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(arr, _selAddObject, proxy);
            }
        }

        return arr;
    }

    private ObjCRuntime.CGRect ConvertRaviaRectToScreen(in LayoutBox box)
    {
        if (_view == 0 || _window == 0)
        {
            return default;
        }

        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        double appKitY = bounds.Size.Height - (box.Y + box.Height);
        var viewRect = new ObjCRuntime.CGRect(box.X, appKitY, box.Width, box.Height);
        ObjCRuntime.CGRect windowRect = ObjCRuntime.MsgSend_CGRect_CGRect_IntPtr(_view, _selConvertRectToView, viewRect, 0);
        return ObjCRuntime.MsgSend_CGRect_CGRect(_window, _selConvertRectToScreen, windowRect);
    }

    private nint HitTestAccessibilityFromScreen(ObjCRuntime.CGPoint screenPoint)
    {
        AccessibilityTree? tree = EnsureAccessibilityTreeCurrent();
        if (tree is null || _view == 0 || _window == 0)
        {
            return _view;
        }

        ObjCRuntime.CGPoint windowPt = ObjCRuntime.MsgSend_CGPoint_CGPoint(_window, _selConvertPointFromScreen, screenPoint);
        ObjCRuntime.CGPoint viewPt = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, windowPt, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        float logicalX = (float)viewPt.X;
        float logicalY = (float)(bounds.Size.Height - viewPt.Y);

        int hitIdx = tree.HitTest(logicalX, logicalY);
        if (hitIdx > 0 && hitIdx < tree.Count &&
            _a11yProxies is not null &&
            _a11yProxies.TryGetValue(tree.Nodes[hitIdx].StableId, out nint proxy) &&
            proxy != 0)
        {
            return proxy;
        }

        return _view;
    }

    private static string MapAxRole(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => "AXButton",
        AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput => "AXTextField",
        AccessibilityRole.StaticText => "AXStaticText",
        AccessibilityRole.Image => "AXImage",
        AccessibilityRole.ScrollArea => "AXScrollArea",
        AccessibilityRole.Popover => "AXPopover",
        AccessibilityRole.Tooltip => "AXHelpTag",
        _ => "AXGroup",
    };

    private static ulong GetProxyStableId(nint proxy) =>
        proxy != 0 && s_ivarStableIdOffset > 0 ? *(ulong*)((byte*)proxy + s_ivarStableIdOffset) : 0UL;

    private static void SetProxyStableId(nint proxy, ulong stableId)
    {
        if (proxy != 0 && s_ivarStableIdOffset > 0)
        {
            *(ulong*)((byte*)proxy + s_ivarStableIdOffset) = stableId;
        }
    }

    private static bool IsProxyDetached(nint proxy) =>
        proxy == 0 || s_ivarDetachedOffset <= 0 || *(byte*)((byte*)proxy + s_ivarDetachedOffset) != 0;

    private static void SetProxyDetached(nint proxy, bool detached)
    {
        if (proxy != 0 && s_ivarDetachedOffset > 0)
        {
            *(byte*)((byte*)proxy + s_ivarDetachedOffset) = detached ? (byte)1 : (byte)0;
        }
    }

    private static void RegisterAccessibilityMethods(nint viewCls)
    {
        // View-level NSAccessibility container overrides.
        delegate* unmanaged[Cdecl]<nint, nint, byte> viewIsEl = &ViewIsAccessibilityElementImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> viewRole = &ViewAccessibilityRoleImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> viewChildren = &ViewAccessibilityChildrenImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGPoint, nint> viewHitTest = &ViewAccessibilityHitTestImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> viewFocused = &ViewAccessibilityFocusedImp;

        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("isAccessibilityElement"), (nint)viewIsEl, "B@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("accessibilityRole"), (nint)viewRole, "@@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("accessibilityChildren"), (nint)viewChildren, "@@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("accessibilityHitTest:"), (nint)viewHitTest, "@@:{CGPoint=dd}");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("accessibilityFocusedUIElement"), (nint)viewFocused, "@@:");
    }

    private static void EnsureAccessibilityElementClassRegistered()
    {
        if (s_a11yElementClass != 0)
        {
            return;
        }

        // Register RaviaAccessibilityElement : NSAccessibilityElement lazily on first assistive-tech query.
        nint baseCls = ObjCRuntime.GetClass("NSAccessibilityElement");
        if (baseCls == 0)
        {
            return;
        }

        nint elCls = ObjCRuntime.AllocateClassPair(baseCls, "RaviaAccessibilityElement", 0);
        if (elCls == 0)
        {
            s_a11yElementClass = ObjCRuntime.GetClass("RaviaAccessibilityElement");
            CacheIvarOffsets(s_a11yElementClass);
            return;
        }

        _ = ObjCRuntime.AddIvar(elCls, "_raviaStableId", (nuint)sizeof(ulong), alignmentLog2: 3, "Q");
        _ = ObjCRuntime.AddIvar(elCls, "_raviaDetached", (nuint)sizeof(byte), alignmentLog2: 0, "C");

        delegate* unmanaged[Cdecl]<nint, nint, byte> elIsEl = &ElIsAccessibilityElementImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> elEnabled = &ElIsAccessibilityEnabledImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elParent = &ElAccessibilityParentImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elChildren = &ElAccessibilityChildrenImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGRect> elFrame = &ElAccessibilityFrameImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elRole = &ElAccessibilityRoleImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elSubrole = &ElAccessibilitySubroleImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elLabel = &ElAccessibilityLabelImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elTitle = &ElAccessibilityTitleImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elValue = &ElAccessibilityValueImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> elSetValue = &ElSetAccessibilityValueImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elPlaceholder = &ElAccessibilityPlaceholderImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> elFocused = &ElIsAccessibilityFocusedImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte, void> elSetFocused = &ElSetAccessibilityFocusedImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange> elSelRange = &ElSelectedTextRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.NSRange, void> elSetSelRange = &ElSetSelectedTextRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elCharCount = &ElNumberOfCharactersImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elSelText = &ElSelectedTextImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> elPress = &ElPerformPressImp;

        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilityElement"), (nint)elIsEl, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilityEnabled"), (nint)elEnabled, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityParent"), (nint)elParent, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityChildren"), (nint)elChildren, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityFrame"), (nint)elFrame, "{CGRect={CGPoint=dd}{CGSize=dd}}@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityRole"), (nint)elRole, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilitySubrole"), (nint)elSubrole, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityLabel"), (nint)elLabel, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityTitle"), (nint)elTitle, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityValue"), (nint)elValue, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("setAccessibilityValue:"), (nint)elSetValue, "v@:@");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityPlaceholderValue"), (nint)elPlaceholder, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilityFocused"), (nint)elFocused, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("setAccessibilityFocused:"), (nint)elSetFocused, "v@:B");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilitySelectedTextRange"), (nint)elSelRange, "{_NSRange=QQ}@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("setAccessibilitySelectedTextRange:"), (nint)elSetSelRange, "v@:{_NSRange=QQ}");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityNumberOfCharacters"), (nint)elCharCount, "q@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilitySelectedText"), (nint)elSelText, "@@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityPerformPress"), (nint)elPress, "B@:");

        ObjCRuntime.RegisterClassPair(elCls);
        s_a11yElementClass = elCls;
        CacheIvarOffsets(elCls);
    }

    private static void CacheIvarOffsets(nint elCls)
    {
        if (elCls == 0)
        {
            return;
        }

        nint idIvar = ObjCRuntime.GetInstanceVariable(elCls, "_raviaStableId");
        nint detIvar = ObjCRuntime.GetInstanceVariable(elCls, "_raviaDetached");
        if (idIvar != 0)
        {
            s_ivarStableIdOffset = ObjCRuntime.IvarGetOffset(idIvar);
        }

        if (detIvar != 0)
        {
            s_ivarDetachedOffset = ObjCRuntime.IvarGetOffset(detIvar);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ViewIsAccessibilityElementImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        return 0; // Container exposing semantic children on demand.
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityRoleImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        try
        {
            return ObjCRuntime.CreateNSString("AXGroup");
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityChildrenImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            AccessibilityTree? tree = inst?.EnsureAccessibilityTreeCurrent();
            return inst is not null && tree is not null && tree.Count > 0
                ? inst.BuildChildProxyArray(tree.Nodes[0].ChildIndices)
                : (inst?._emptyNSArray ?? 0);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityHitTestImp(nint self, nint cmd, ObjCRuntime.CGPoint point)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            return inst is not null ? inst.HitTestAccessibilityFromScreen(point) : self;
        }
        catch
        {
            return self;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityFocusedImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            AccessibilityTree? tree = inst?.EnsureAccessibilityTreeCurrent();
            if (inst is not null && tree is not null && tree.FocusedNodeIndex > 0 &&
                inst._a11yProxies is not null &&
                inst._a11yProxies.TryGetValue(tree.Nodes[tree.FocusedNodeIndex].StableId, out nint proxy) &&
                proxy != 0)
            {
                return proxy;
            }
        }
        catch
        {
            // Swallow across ObjC ABI.
        }

        return self;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityElementImp(nint self, nint cmd)
    {
        _ = cmd;
        return self != 0 && !IsProxyDetached(self) ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityEnabledImp(nint self, nint cmd)
    {
        _ = cmd;
        return self != 0 && !IsProxyDetached(self) ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityParentImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            if (node.ParentIndex <= 0)
            {
                return inst._view;
            }

            AccessibilityTree? tree = inst._a11yTree;
            if (tree is not null && node.ParentIndex < tree.Count &&
                inst._a11yProxies is not null &&
                inst._a11yProxies.TryGetValue(tree.Nodes[node.ParentIndex].StableId, out nint parentProxy))
            {
                return parentProxy;
            }

            return inst._view;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityChildrenImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return inst.BuildChildProxyArray(node.ChildIndices);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ObjCRuntime.CGRect ElAccessibilityFrameImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return default;
            }

            return inst.ConvertRaviaRectToScreen(in node.Bounds);
        }
        catch
        {
            return default;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityRoleImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return ObjCRuntime.CreateNSString(MapAxRole(node.Role));
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilitySubroleImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return node.Role == AccessibilityRole.SecureTextInput
                ? ObjCRuntime.CreateNSString("AXSecureTextField")
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityLabelImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            if (node.Role is AccessibilityRole.Button or AccessibilityRole.Popover or AccessibilityRole.Group or AccessibilityRole.StaticText)
            {
                return 0;
            }

            return string.IsNullOrEmpty(node.Label) ? 0 : ObjCRuntime.CreateNSString(node.Label);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityTitleImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return node.Role is AccessibilityRole.Button or AccessibilityRole.Popover or AccessibilityRole.Group &&
                !string.IsNullOrEmpty(node.Label)
                ? ObjCRuntime.CreateNSString(node.Label)
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityValueImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            if (node.Role is AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput)
            {
                return ObjCRuntime.CreateNSString(node.Value ?? string.Empty);
            }

            if (node.Role == AccessibilityRole.StaticText)
            {
                return ObjCRuntime.CreateNSString(node.Label);
            }

            return 0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ElSetAccessibilityValueImp(nint self, nint cmd, nint valueObj)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || inst._a11yTarget is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return;
            }

            if ((node.Actions & AccessibilityActions.SetValue) == 0)
            {
                return;
            }

            string text = ObjCRuntime.ReadNSString(valueObj) ?? string.Empty;
            _ = inst._a11yTarget.PerformAccessibilitySetValue(node.ComponentId, node.StableKey, text);
            inst.PostWakeup();
        }
        catch
        {
            // Swallow across ObjC ABI.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityPlaceholderImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return string.IsNullOrEmpty(node.Placeholder) ? 0 : ObjCRuntime.CreateNSString(node.Placeholder);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityFocusedImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            return inst is not null && inst.TryResolveNodeForProxy(self, out AccessibilityNode node) && node.IsFocused
                ? (byte)1
                : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ElSetAccessibilityFocusedImp(nint self, nint cmd, byte focused)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || inst._a11yTarget is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return;
            }

            if (focused != 0)
            {
                _ = inst._a11yTarget.PerformAccessibilityFocus(node.ComponentId, node.StableKey);
            }
            else if (node.IsFocused)
            {
                _ = inst._a11yTarget.PerformAccessibilityFocus(0, 0);
            }

            inst.PostWakeup();
        }
        catch
        {
            // Swallow across ObjC ABI.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static ObjCRuntime.NSRange ElSelectedTextRangeImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return default;
            }

            return new ObjCRuntime.NSRange(
                (ulong)Math.Max(0, node.SelectedLocationUtf16),
                (ulong)Math.Max(0, node.SelectedLengthUtf16));
        }
        catch
        {
            return default;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ElSetSelectedTextRangeImp(nint self, nint cmd, ObjCRuntime.NSRange range)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || inst._a11yTarget is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return;
            }

            int loc = range.IsNotFound ? 0 : (int)Math.Min(range.Location, int.MaxValue);
            int len = range.IsNotFound ? 0 : (int)Math.Min(range.Length, int.MaxValue);
            _ = inst._a11yTarget.PerformAccessibilitySetSelectedTextRange(node.ComponentId, node.StableKey, loc, len);
            inst.PostWakeup();
        }
        catch
        {
            // Swallow across ObjC ABI.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElNumberOfCharactersImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return node.Value?.Length ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElSelectedTextImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node) || string.IsNullOrEmpty(node.Value))
            {
                return ObjCRuntime.CreateNSString(string.Empty);
            }

            int start = Math.Clamp(node.SelectedLocationUtf16, 0, node.Value.Length);
            int len = Math.Clamp(node.SelectedLengthUtf16, 0, node.Value.Length - start);
            return ObjCRuntime.CreateNSString(len > 0 ? node.Value.Substring(start, len) : string.Empty);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElPerformPressImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            MacOsWindowBackend? inst = s_activeInstance;
            if (inst is null || inst._a11yTarget is null || !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            if ((node.Actions & AccessibilityActions.Press) == 0)
            {
                return 0;
            }

            bool ok = inst._a11yTarget.PerformAccessibilityPress(node.ComponentId, node.StableKey, node.EventSlotId);
            if (ok)
            {
                inst.PostWakeup();
            }

            return ok ? (byte)1 : (byte)0;
        }
        catch
        {
            return 0;
        }
    }
}
