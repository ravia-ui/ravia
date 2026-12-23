using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private static nint s_ivarStableIdOffset;
    private static nint s_ivarDetachedOffset;
    private static nint s_ivarOwnerViewOffset;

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

    private static nint GetProxyOwnerView(nint proxy) =>
        proxy != 0 && s_ivarOwnerViewOffset > 0 ? *(nint*)((byte*)proxy + s_ivarOwnerViewOffset) : 0;

    private static void SetProxyOwnerView(nint proxy, nint ownerView)
    {
        if (proxy != 0 && s_ivarOwnerViewOffset > 0)
        {
            *(nint*)((byte*)proxy + s_ivarOwnerViewOffset) = ownerView;
        }
    }

    private static bool TryGetBackendForProxy(nint proxy, [MaybeNullWhen(false)] out MacOsWindowBackend backend)
    {
        if (proxy == 0 || IsProxyDetached(proxy))
        {
            backend = null;
            return false;
        }

        nint ownerView = GetProxyOwnerView(proxy);
        return MacOsWindowRegistry.TryGetByView(ownerView, out backend);
    }

    private static void CacheIvarOffsets(nint elCls)
    {
        if (elCls == 0)
        {
            return;
        }

        nint idIvar = ObjCRuntime.GetInstanceVariable(elCls, "_raviaStableId");
        nint detIvar = ObjCRuntime.GetInstanceVariable(elCls, "_raviaDetached");
        nint ownerIvar = ObjCRuntime.GetInstanceVariable(elCls, "_raviaOwnerView");
        if (idIvar != 0)
        {
            s_ivarStableIdOffset = ObjCRuntime.IvarGetOffset(idIvar);
        }

        if (detIvar != 0)
        {
            s_ivarDetachedOffset = ObjCRuntime.IvarGetOffset(detIvar);
        }

        if (ownerIvar != 0)
        {
            s_ivarOwnerViewOffset = ObjCRuntime.IvarGetOffset(ownerIvar);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct NsRange(nuint location, nuint length)
    {
        public readonly nuint Location = location;
        public readonly nuint Length = length;
    }

    internal static NsRange BuildTableIndexRange(in AccessibilityTableCellInfo info, bool isColumn)
    {
        int index = isColumn ? info.ColumnIndex : info.RowIndex;
        int span = isColumn ? info.ColumnSpan : info.RowSpan;
        return new NsRange(
            location: (nuint)Math.Max(0, index),
            length: (nuint)Math.Max(1, span));
    }

    private static void RegisterAccessibilityV2ElementMethods(nint elCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, byte> elExpanded = &ElIsAccessibilityExpandedImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> elSelected = &ElIsAccessibilitySelectedImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> elModal = &ElIsAccessibilityModalImp;
        delegate* unmanaged[Cdecl]<nint, nint, NsRange> elRowRange = &ElAccessibilityRowIndexRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, NsRange> elColRange = &ElAccessibilityColumnIndexRangeImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> elIndex = &ElAccessibilityIndexImp;

        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilityExpanded"), (nint)elExpanded, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilitySelected"), (nint)elSelected, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("isAccessibilityModal"), (nint)elModal, "B@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityRowIndexRange"), (nint)elRowRange, "{_NSRange=QQ}@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityColumnIndexRange"), (nint)elColRange, "{_NSRange=QQ}@:");
        _ = ObjCRuntime.AddMethod(elCls, ObjCRuntime.RegisterSelector("accessibilityIndex"), (nint)elIndex, "q@:");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityEnabledImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            if (!TryGetBackendForProxy(self, out MacOsWindowBackend? inst) ||
                !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            return (node.States & AccessibilityStates.Disabled) == 0 ? (byte)1 : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityExpandedImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            return TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                (node.States & AccessibilityStates.Expanded) != 0
                ? (byte)1
                : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilitySelectedImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            return TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                (node.States & AccessibilityStates.Selected) != 0
                ? (byte)1
                : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ElIsAccessibilityModalImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            return TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                (node.States & AccessibilityStates.Modal) != 0
                ? (byte)1
                : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static NsRange ElAccessibilityRowIndexRangeImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            if (TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                node.Role is AccessibilityRole.TableCell or AccessibilityRole.TableRow)
            {
                AccessibilityTableCellInfo info = node.TableCellInfo;
                return BuildTableIndexRange(in info, isColumn: false);
            }

            return default;
        }
        catch
        {
            return default;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static NsRange ElAccessibilityColumnIndexRangeImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            if (TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                node.Role == AccessibilityRole.TableCell)
            {
                AccessibilityTableCellInfo info = node.TableCellInfo;
                return BuildTableIndexRange(in info, isColumn: true);
            }

            return default;
        }
        catch
        {
            return default;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ElAccessibilityIndexImp(nint self, nint cmd)
    {
        _ = cmd;
        try
        {
            if (TryGetBackendForProxy(self, out MacOsWindowBackend? inst) &&
                inst.TryResolveNodeForProxy(self, out AccessibilityNode node) &&
                node.Role == AccessibilityRole.TableRow)
            {
                return Math.Max(0, node.TableCellInfo.RowIndex);
            }

            return 0;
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
            if (!TryGetBackendForProxy(self, out MacOsWindowBackend? inst) ||
                !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            string? subrole = MacOsAccessibilityRoleMap.MapAxSubrole(node.Role);
            return subrole is not null
                ? ObjCRuntime.CreateNSString(subrole)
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
            if (!TryGetBackendForProxy(self, out MacOsWindowBackend? inst) ||
                !inst.TryResolveNodeForProxy(self, out AccessibilityNode node))
            {
                return 0;
            }

            if (node.Role == AccessibilityRole.Heading)
            {
                nint numCls = ObjCRuntime.GetClass("NSNumber");
                if (numCls != 0)
                {
                    int level = node.HeadingLevel > 0 ? node.HeadingLevel : 1;
                    return ObjCRuntime.MsgSend_IntPtr_Nint(numCls, ObjCRuntime.RegisterSelector("numberWithInteger:"), level);
                }
            }

            if (node.Role is AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput)
            {
                return ObjCRuntime.CreateNSString(node.Value ?? string.Empty);
            }

            if (node.Role is AccessibilityRole.StaticText or AccessibilityRole.Status)
            {
                string text = !string.IsNullOrEmpty(node.Value) ? node.Value : node.Label;
                return ObjCRuntime.CreateNSString(text);
            }

            if (!string.IsNullOrEmpty(node.Value))
            {
                return ObjCRuntime.CreateNSString(node.Value);
            }

            return 0;
        }
        catch
        {
            return 0;
        }
    }
}
