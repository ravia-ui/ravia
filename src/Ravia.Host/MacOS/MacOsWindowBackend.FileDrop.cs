using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

/// <summary>
/// Pure testable helpers for macOS <c>NSDraggingDestination</c> Finder file-drop path normalization
/// and top-left logical coordinate conversion.
/// </summary>
internal static class MacOsFileDropHelper
{
    /// <summary>Hard upper cap on file paths resolved per Finder drag session to prevent pathological pasteboard floods.</summary>
    public const int MaxFileDropPaths = 64;

    /// <summary>
    /// Normalizes raw POSIX file paths or <c>file://</c> URIs (resolving Finder <c>file:///.file/id=...</c>
    /// file-reference URLs via <paramref name="fileReferenceResolver"/> when supplied), rejecting non-file URLs
    /// and capping the result at <paramref name="maxPaths"/>.
    /// </summary>
    public static string[] NormalizeDroppedPaths(
        IEnumerable<string?> rawInputs,
        int maxPaths = MaxFileDropPaths,
        Func<string, string?>? fileReferenceResolver = null)
    {
        ArgumentNullException.ThrowIfNull(rawInputs);
        int cap = Math.Clamp(maxPaths, 1, MaxFileDropPaths);
        var paths = new List<string>();
        foreach (string? raw in rawInputs)
        {
            if (paths.Count >= cap)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && uri.IsFile)
                {
                    string local = uri.LocalPath;
                    if (!string.IsNullOrWhiteSpace(local) && local.StartsWith("/.file/id=", StringComparison.Ordinal))
                    {
                        string? resolved = fileReferenceResolver?.Invoke(trimmed);
                        if (!string.IsNullOrWhiteSpace(resolved) &&
                            resolved.StartsWith('/') &&
                            !resolved.StartsWith("/.file/id=", StringComparison.Ordinal))
                        {
                            paths.Add(resolved);
                        }

                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(local))
                    {
                        paths.Add(local);
                    }
                }

                continue;
            }

            // Reject non-file URI schemes such as https://, mailto:, etc.
            if (trimmed.Contains("://", StringComparison.Ordinal))
            {
                continue;
            }

            if (trimmed.StartsWith('/'))
            {
                paths.Add(trimmed);
            }
        }

        return paths.Count == 0 ? Array.Empty<string>() : paths.ToArray();
    }

    /// <summary>Converts bottom-left AppKit NSView coordinates to top-left Ravia logical window coordinates.</summary>
    public static void ConvertAppKitPointToTopLeftLogical(
        double viewX,
        double viewY,
        double viewHeight,
        out float logicalX,
        out float logicalY)
    {
        logicalX = (float)viewX;
        logicalY = (float)(viewHeight - viewY);
    }
}

internal sealed unsafe partial class MacOsWindowBackend
{
    private const nuint NsDragOperationNone = 0;
    private const nuint NsDragOperationCopy = 1;

    private bool _enableFileDrop;
    private Action<FileDropEvent>? _onFileDrop;
    private string[] _activeDropPaths = Array.Empty<string>();

    public void SetFileDropCallback(Action<FileDropEvent>? onFileDrop)
    {
        _onFileDrop = onFileDrop;
    }

    private void ConfigureFileDrop(bool enable)
    {
        _enableFileDrop = enable;
        if (!enable || _view == 0)
        {
            return;
        }

        nint arrayCls = ObjCRuntime.GetClass("NSArray");
        nint pasteboardTypeFileUrl = ObjCRuntime.CreateNSString("public.file-url");
        if (arrayCls == 0 || pasteboardTypeFileUrl == 0)
        {
            return;
        }

        nint types = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            arrayCls,
            ObjCRuntime.RegisterSelector("arrayWithObject:"),
            pasteboardTypeFileUrl);
        if (types != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_view, ObjCRuntime.RegisterSelector("registerForDraggedTypes:"), types);
        }
    }

    private static void RegisterFileDropMethods(nint viewCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, byte> wantsPeriodicImp = &WantsPeriodicDraggingUpdatesImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, byte> prepareImp = &PrepareForDragOperationImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, nuint> enteredImp = &DraggingEnteredImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, nuint> updatedImp = &DraggingUpdatedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> exitedImp = &DraggingExitedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, byte> performImp = &PerformDragOperationImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> endedImp = &DraggingEndedImp;

        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("wantsPeriodicDraggingUpdates"), (nint)wantsPeriodicImp, "B@:");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("prepareForDragOperation:"), (nint)prepareImp, "B@:@");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("draggingEntered:"), (nint)enteredImp, "Q@:@");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("draggingUpdated:"), (nint)updatedImp, "Q@:@");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("draggingExited:"), (nint)exitedImp, "v@:@");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("performDragOperation:"), (nint)performImp, "B@:@");
        _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("draggingEnded:"), (nint)endedImp, "v@:@");
    }

    private nuint HandleDraggingEntered(nint sender)
    {
        if (!_enableFileDrop || Volatile.Read(ref _disposedFlag) != 0)
        {
            return NsDragOperationNone;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        string[] paths = ExtractFilePathsFromDraggingInfo(sender);
        _activeDropPaths = paths;
        if (paths.Length == 0)
        {
            return NsDragOperationNone;
        }

        ExtractDragLogicalPoint(sender, out float x, out float y);
        _onFileDrop?.Invoke(new FileDropEvent(FileDropPhase.Enter, x, y, paths));
        return NsDragOperationCopy;
    }

    private nuint HandleDraggingUpdated(nint sender)
    {
        if (!_enableFileDrop || _activeDropPaths.Length == 0 || Volatile.Read(ref _disposedFlag) != 0)
        {
            return NsDragOperationNone;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ExtractDragLogicalPoint(sender, out float x, out float y);
        _onFileDrop?.Invoke(new FileDropEvent(FileDropPhase.Hover, x, y, _activeDropPaths));
        return NsDragOperationCopy;
    }

    private void HandleDraggingExited(nint sender)
    {
        if (!_enableFileDrop || _activeDropPaths.Length == 0)
        {
            return;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        _activeDropPaths = Array.Empty<string>();
        ExtractDragLogicalPoint(sender, out float x, out float y);
        _onFileDrop?.Invoke(new FileDropEvent(FileDropPhase.Leave, x, y, Array.Empty<string>()));
    }

    private byte HandlePerformDragOperation(nint sender)
    {
        if (!_enableFileDrop || Volatile.Read(ref _disposedFlag) != 0)
        {
            return 0;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        string[] paths = _activeDropPaths.Length > 0 ? _activeDropPaths : ExtractFilePathsFromDraggingInfo(sender);
        _activeDropPaths = Array.Empty<string>();
        if (paths.Length == 0)
        {
            return 0;
        }

        ExtractDragLogicalPoint(sender, out float x, out float y);
        _onFileDrop?.Invoke(new FileDropEvent(FileDropPhase.Drop, x, y, paths));
        return 1;
    }

    private void HandleDraggingEnded(nint sender)
    {
        if (_activeDropPaths.Length == 0)
        {
            return;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        _activeDropPaths = Array.Empty<string>();
        ExtractDragLogicalPoint(sender, out float x, out float y);
        _onFileDrop?.Invoke(new FileDropEvent(FileDropPhase.Leave, x, y, Array.Empty<string>()));
    }

    private void ExtractDragLogicalPoint(nint sender, out float logicalX, out float logicalY)
    {
        if (sender == 0 || _view == 0)
        {
            logicalX = 0f;
            logicalY = 0f;
            return;
        }

        ObjCRuntime.CGPoint windowPt = ObjCRuntime.MsgSend_CGPoint(sender, ObjCRuntime.RegisterSelector("draggingLocation"));
        ObjCRuntime.CGPoint viewPt = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, windowPt, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        MacOsFileDropHelper.ConvertAppKitPointToTopLeftLogical(viewPt.X, viewPt.Y, bounds.Size.Height, out logicalX, out logicalY);
    }

    private static string[] ExtractFilePathsFromDraggingInfo(nint sender)
    {
        if (sender == 0)
        {
            return Array.Empty<string>();
        }

        nint pasteboard = ObjCRuntime.MsgSend_IntPtr(sender, ObjCRuntime.RegisterSelector("draggingPasteboard"));
        if (pasteboard == 0)
        {
            return Array.Empty<string>();
        }

        nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
        nint nsArrayCls = ObjCRuntime.GetClass("NSArray");
        nint nsDictCls = ObjCRuntime.GetClass("NSDictionary");
        nint nsNumCls = ObjCRuntime.GetClass("NSNumber");
        if (nsUrlCls == 0 || nsArrayCls == 0 || nsDictCls == 0 || nsNumCls == 0)
        {
            return Array.Empty<string>();
        }

        nint classes = ObjCRuntime.MsgSend_IntPtr_IntPtr(nsArrayCls, ObjCRuntime.RegisterSelector("arrayWithObject:"), nsUrlCls);
        nint key = ObjCRuntime.CreateNSString("NSPasteboardURLReadingFileURLsOnlyKey");
        nint yesVal = ObjCRuntime.MsgSend_IntPtr_Bool(nsNumCls, ObjCRuntime.RegisterSelector("numberWithBool:"), true);
        nint options = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr(
            nsDictCls,
            ObjCRuntime.RegisterSelector("dictionaryWithObject:forKey:"),
            yesVal,
            key);

        nint urls = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr(
            pasteboard,
            ObjCRuntime.RegisterSelector("readObjectsForClasses:options:"),
            classes,
            options);
        if (urls == 0)
        {
            return Array.Empty<string>();
        }

        nuint count = ObjCRuntime.MsgSend_Nuint(urls, ObjCRuntime.RegisterSelector("count"));
        if (count == 0)
        {
            return Array.Empty<string>();
        }

        int limit = (int)Math.Min(count, (nuint)MacOsFileDropHelper.MaxFileDropPaths);
        var rawPaths = new List<string?>(limit);
        nint selObjAtIndex = ObjCRuntime.RegisterSelector("objectAtIndex:");
        nint selFilePathUrl = ObjCRuntime.RegisterSelector("filePathURL");
        nint selPath = ObjCRuntime.RegisterSelector("path");

        for (int i = 0; i < limit; i++)
        {
            nint nsUrl = ObjCRuntime.MsgSend_IntPtr_Nint(urls, selObjAtIndex, i);
            if (nsUrl == 0)
            {
                continue;
            }

            // Convert Finder file:///.file/id=... file-reference URLs to canonical POSIX path URLs.
            nint filePathUrl = ObjCRuntime.MsgSend_IntPtr(nsUrl, selFilePathUrl);
            nint targetUrl = filePathUrl != 0 ? filePathUrl : nsUrl;
            nint nsPath = ObjCRuntime.MsgSend_IntPtr(targetUrl, selPath);
            rawPaths.Add(ObjCRuntime.ReadNSString(nsPath));
        }

        return MacOsFileDropHelper.NormalizeDroppedPaths(rawPaths, MacOsFileDropHelper.MaxFileDropPaths);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte WantsPeriodicDraggingUpdatesImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        return 0; // NO: maintain 0.0% idle CPU during stationary Finder hover.
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte PrepareForDragOperationImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        _ = sender;
        return MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst) && inst._enableFileDrop ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint DraggingEnteredImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            return MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst)
                ? inst.HandleDraggingEntered(sender)
                : NsDragOperationNone;
        }
        catch
        {
            return NsDragOperationNone;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint DraggingUpdatedImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            return MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst)
                ? inst.HandleDraggingUpdated(sender)
                : NsDragOperationNone;
        }
        catch
        {
            return NsDragOperationNone;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DraggingExitedImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.HandleDraggingExited(sender);
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte PerformDragOperationImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            return MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst)
                ? inst.HandlePerformDragOperation(sender)
                : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DraggingEndedImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.HandleDraggingEnded(sender);
            }
        }
        catch
        {
        }
    }
}
