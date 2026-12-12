using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Lazy NativeAOT-safe macOS <see cref="IPermissions"/> querying <c>AVFoundation</c>, <c>CoreLocation</c>,
/// <c>LocalAuthentication</c>, and <c>UserNotifications</c> strictly on demand without forcing framework loads at startup.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsPermissions(IBridgeHostContext hostContext) : IPermissions
{
    private const string AvFoundationPath = "/System/Library/Frameworks/AVFoundation.framework/AVFoundation";
    private const string CoreLocationPath = "/System/Library/Frameworks/CoreLocation.framework/CoreLocation";
    private const string LocalAuthPath = "/System/Library/Frameworks/LocalAuthentication.framework/LocalAuthentication";

    public bool IsSupported => OperatingSystem.IsMacOS();

    public ValueTask<AppPermissionStatus> CheckStatusAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(AppPermissionStatus.Unavailable);
        }

        return ValueTask.FromResult(CheckStatusSync(permission));
    }

    public ValueTask<AppPermissionStatus> RequestAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(AppPermissionStatus.Unavailable);
        }

        if (permission is AppPermission.Camera or AppPermission.Microphone)
        {
            return RequestAvPermissionAsync(permission == AppPermission.Camera ? "vide" : "soun", cancellationToken);
        }

        return ValueTask.FromResult(CheckStatusSync(permission));
    }

    public bool ShouldShowRationale(AppPermission permission) => false;

    private static AppPermissionStatus CheckStatusSync(AppPermission permission)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();

        switch (permission)
        {
            case AppPermission.Camera:
                return CheckAvStatus("vide");
            case AppPermission.Microphone:
                return CheckAvStatus("soun");
            case AppPermission.LocationWhenInUse:
            case AppPermission.LocationAlways:
                return CheckCoreLocationStatus();
            case AppPermission.Biometrics:
                return CheckBiometricsStatus();
            default:
                return AppPermissionStatus.Unknown;
        }
    }

    private static AppPermissionStatus CheckAvStatus(string mediaType)
    {
        if (!NativeLibrary.TryLoad(AvFoundationPath, out _))
        {
            return AppPermissionStatus.Unavailable;
        }

        nint cls = ObjCRuntime.GetClass("AVCaptureDevice");
        if (cls == 0)
        {
            return AppPermissionStatus.Unavailable;
        }

        nint nsType = ObjCRuntime.CreateNSString(mediaType);
        nint status = ObjCRuntime.MsgSend_Nint_IntPtr(cls, ObjCRuntime.RegisterSelector("authorizationStatusForMediaType:"), nsType);
        return status switch
        {
            0 => AppPermissionStatus.Unknown,
            1 => AppPermissionStatus.Restricted,
            2 => AppPermissionStatus.Denied,
            3 => AppPermissionStatus.Granted,
            _ => AppPermissionStatus.Unknown,
        };
    }

    private static async ValueTask<AppPermissionStatus> RequestAvPermissionAsync(string mediaType, CancellationToken cancellationToken)
    {
        if (!NativeLibrary.TryLoad(AvFoundationPath, out _))
        {
            return AppPermissionStatus.Unavailable;
        }

        AppPermissionStatus current = CheckAvStatus(mediaType);
        if (current is AppPermissionStatus.Granted or AppPermissionStatus.Restricted)
        {
            return current;
        }

        nint cls = ObjCRuntime.GetClass("AVCaptureDevice");
        if (cls == 0)
        {
            return AppPermissionStatus.Unavailable;
        }

        var tcs = new TaskCompletionSource<AppPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() => _ = tcs.TrySetResult(AppPermissionStatus.Denied))
            : default;

        if (!TryDispatchAvAccessRequest(cls, mediaType, tcs))
        {
            return AppPermissionStatus.Denied;
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    private static unsafe bool TryDispatchAvAccessRequest(
        nint cls,
        string mediaType,
        TaskCompletionSource<AppPermissionStatus> tcs)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint nsType = ObjCRuntime.CreateNSString(mediaType);
        delegate* unmanaged[Cdecl]<nint, byte, void> handler = &OnAvAccessReplyImp;
        nint block = ObjCBlock.CreateHeapBlock((nint)handler, tcs);
        if (block == 0)
        {
            return false;
        }

        try
        {
            ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(
                cls,
                ObjCRuntime.RegisterSelector("requestAccessForMediaType:completionHandler:"),
                nsType,
                block);
            return true;
        }
        finally
        {
            ObjCBlock.BlockRelease(block);
        }
    }

    private static AppPermissionStatus CheckCoreLocationStatus()
    {
        if (!NativeLibrary.TryLoad(CoreLocationPath, out _))
        {
            return AppPermissionStatus.Unavailable;
        }

        nint cls = ObjCRuntime.GetClass("CLLocationManager");
        if (cls == 0)
        {
            return AppPermissionStatus.Unavailable;
        }

        if (!ObjCRuntime.MsgSend_Bool(cls, ObjCRuntime.RegisterSelector("locationServicesEnabled")))
        {
            return AppPermissionStatus.Disabled;
        }

        nint status = ObjCRuntime.MsgSend_Nint(cls, ObjCRuntime.RegisterSelector("authorizationStatus"));
        return status switch
        {
            0 => AppPermissionStatus.Unknown,
            1 => AppPermissionStatus.Restricted,
            2 => AppPermissionStatus.Denied,
            3 or 4 => AppPermissionStatus.Granted,
            _ => AppPermissionStatus.Unknown,
        };
    }

    private static unsafe AppPermissionStatus CheckBiometricsStatus()
    {
        if (!NativeLibrary.TryLoad(LocalAuthPath, out _))
        {
            return AppPermissionStatus.Unavailable;
        }

        nint cls = ObjCRuntime.GetClass("LAContext");
        if (cls == 0)
        {
            return AppPermissionStatus.Unavailable;
        }

        nint alloc = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc"));
        nint ctx = alloc != 0 ? ObjCRuntime.MsgSend_IntPtr(alloc, ObjCRuntime.RegisterSelector("init")) : 0;
        if (ctx == 0)
        {
            return AppPermissionStatus.Unavailable;
        }

        try
        {
            nint err = 0;
            bool ok = ObjCRuntime.MsgSend_Bool_Nint_IntPtrPtr(ctx, ObjCRuntime.RegisterSelector("canEvaluatePolicy:error:"), 1, &err);
            if (ok)
            {
                return AppPermissionStatus.Granted;
            }

            if (err == 0)
            {
                return AppPermissionStatus.Unavailable;
            }

            nint code = ObjCRuntime.MsgSend_Nint(err, ObjCRuntime.RegisterSelector("code"));
            return code switch
            {
                -6 => AppPermissionStatus.Unavailable,
                -7 or -5 => AppPermissionStatus.Disabled,
                -8 => AppPermissionStatus.Restricted,
                _ => AppPermissionStatus.Denied,
            };
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(ctx, ObjCRuntime.RegisterSelector("release"));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAvAccessReplyImp(nint blockPtr, byte granted)
    {
        try
        {
            var tcs = ObjCBlock.TryGetContext<TaskCompletionSource<AppPermissionStatus>>(blockPtr);
            _ = tcs?.TrySetResult(granted != 0 ? AppPermissionStatus.Granted : AppPermissionStatus.Denied);
        }
        catch
        {
            // Never unwind into AVFoundation.
        }
    }
}

/// <summary>
/// Lazy NativeAOT-safe macOS <see cref="IGeolocation"/> backed by <c>CoreLocation.framework</c>
/// (<c>CLLocationManager</c>) created and driven strictly on the AppKit main thread via
/// <see cref="IBridgeHostContext.TryPostMainThreadAction"/> so <c>CLLocationManager</c> always has a running
/// <c>CFRunLoop</c>. Zero CPU/power overhead until explicitly invoked.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsGeolocation(IBridgeHostContext hostContext) : IGeolocation, IDisposable
{
    private const string CoreLocationPath = "/System/Library/Frameworks/CoreLocation.framework/CoreLocation";

    private static readonly Lock s_delegateRegistryLock = new();
    private static readonly Dictionary<nint, MacOsGeolocation> s_byDelegate = new();
    private static nint s_delegateClass;

    private readonly Lock _lock = new();
    private readonly List<TaskCompletionSource<GeolocationResult>> _pendingSingleShot = new();
    private nint _manager;
    private nint _delegateObj;
    private bool _listening;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public bool IsListening
    {
        get
        {
            lock (_lock)
            {
                return _listening;
            }
        }
    }

    public event Action<GeolocationReading>? LocationChanged;

    public ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        var tcs = new TaskCompletionSource<GeolocationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (Volatile.Read(ref _disposed))
            {
                _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Cancelled));
                return;
            }

            if (!EnsureManagerOnMainThread())
            {
                _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: "CoreLocation unavailable."));
                return;
            }

            using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
            nint loc = ObjCRuntime.MsgSend_IntPtr(_manager, ObjCRuntime.RegisterSelector("location"));
            if (loc != 0 && TryReadLocation(loc, out GeolocationReading reading))
            {
                _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Ok, reading));
            }
            else
            {
                _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Timeout, ErrorMessage: "No cached location."));
            }
        });

        return posted
            ? new ValueTask<GeolocationResult>(tcs.Task)
            : ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
    }

    public ValueTask<GeolocationResult> GetLocationAsync(
        GeolocationRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        return new ValueTask<GeolocationResult>(GetLocationDeferredAsync(request, cancellationToken));
    }

    public ValueTask<bool> StartListeningAsync(
        GeolocationListeningRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (Volatile.Read(ref _disposed) || !EnsureManagerOnMainThread())
            {
                _ = tcs.TrySetResult(false);
                return;
            }

            using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
            ApplyAccuracyOnMainThread(request.Accuracy);
            ObjCRuntime.MsgSend_Void(_manager, ObjCRuntime.RegisterSelector("startUpdatingLocation"));
            lock (_lock)
            {
                _listening = true;
            }

            _ = tcs.TrySetResult(true);
        });

        return posted ? new ValueTask<bool>(tcs.Task) : ValueTask.FromResult(false);
    }

    public void StopListening()
    {
        lock (_lock)
        {
            if (!_listening)
            {
                return;
            }

            _listening = false;
        }

        _ = hostContext.TryPostMainThreadAction(() =>
        {
            if (_manager != 0)
            {
                ObjCRuntime.MsgSend_Void(_manager, ObjCRuntime.RegisterSelector("stopUpdatingLocation"));
            }
        });
    }

    public void Dispose()
    {
        List<TaskCompletionSource<GeolocationResult>>? toCancel = null;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _listening = false;
            if (_pendingSingleShot.Count > 0)
            {
                toCancel = new List<TaskCompletionSource<GeolocationResult>>(_pendingSingleShot);
                _pendingSingleShot.Clear();
            }
        }

        if (toCancel is not null)
        {
            for (int i = 0; i < toCancel.Count; i++)
            {
                _ = toCancel[i].TrySetResult(new GeolocationResult(GeolocationStatus.Cancelled));
            }
        }

        nint mgr = Interlocked.Exchange(ref _manager, 0);
        nint del = Interlocked.Exchange(ref _delegateObj, 0);
        if (del != 0)
        {
            lock (s_delegateRegistryLock)
            {
                s_byDelegate.Remove(del);
            }
        }

        if (mgr != 0 || del != 0)
        {
            void Cleanup()
            {
                if (mgr != 0)
                {
                    ObjCRuntime.MsgSend_Void(mgr, ObjCRuntime.RegisterSelector("stopUpdatingLocation"));
                    ObjCRuntime.MsgSend_Void_IntPtr(mgr, ObjCRuntime.RegisterSelector("setDelegate:"), 0);
                    ObjCRuntime.MsgSend_Void(mgr, ObjCRuntime.RegisterSelector("release"));
                }

                if (del != 0)
                {
                    ObjCRuntime.MsgSend_Void(del, ObjCRuntime.RegisterSelector("release"));
                }
            }

            if (hostContext.IsMainThread)
            {
                Cleanup();
            }
            else
            {
                _ = hostContext.TryPostMainThreadAction(Cleanup);
            }
        }
    }

    private async Task<GeolocationResult> GetLocationDeferredAsync(
        GeolocationRequest request,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<GeolocationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, hostContext.ShutdownToken);
        timeoutCts.CancelAfter(request.EffectiveTimeout);
        using CancellationTokenRegistration timeoutReg = timeoutCts.Token.Register(() =>
        {
            GeolocationStatus status = cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested
                ? GeolocationStatus.Cancelled
                : GeolocationStatus.Timeout;
            _ = tcs.TrySetResult(new GeolocationResult(status));
        });

        lock (_lock)
        {
            if (_disposed)
            {
                return new GeolocationResult(GeolocationStatus.Cancelled);
            }

            _pendingSingleShot.Add(tcs);
        }

        bool posted = hostContext.TryPostMainThreadAction(() =>
            DispatchSingleShotLocationOnMainThread(request, tcs));

        if (!posted)
        {
            _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        try
        {
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _ = _pendingSingleShot.Remove(tcs);
            }
        }
    }

    private void DispatchSingleShotLocationOnMainThread(
        GeolocationRequest request,
        TaskCompletionSource<GeolocationResult> tcs)
    {
        if (Volatile.Read(ref _disposed))
        {
            _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Cancelled));
            return;
        }

        if (!EnsureManagerOnMainThread())
        {
            _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: "CoreLocation unavailable."));
            return;
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint cls = ObjCRuntime.GetClass("CLLocationManager");
        if (cls != 0 && !ObjCRuntime.MsgSend_Bool(cls, ObjCRuntime.RegisterSelector("locationServicesEnabled")))
        {
            _ = tcs.TrySetResult(new GeolocationResult(GeolocationStatus.Disabled, ErrorMessage: "macOS Location Services disabled."));
            return;
        }

        ApplyAccuracyOnMainThread(request.Accuracy);
        ObjCRuntime.MsgSend_Void(_manager, ObjCRuntime.RegisterSelector("requestLocation"));
    }

    private bool EnsureManagerOnMainThread()
    {
        if (_manager != 0)
        {
            return true;
        }

        if (!NativeLibrary.TryLoad(CoreLocationPath, out _))
        {
            return false;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint cls = ObjCRuntime.GetClass("CLLocationManager");
        if (cls == 0)
        {
            return false;
        }

        nint alloc = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc"));
        nint mgr = alloc != 0 ? ObjCRuntime.MsgSend_IntPtr(alloc, ObjCRuntime.RegisterSelector("init")) : 0;
        if (mgr == 0)
        {
            return false;
        }

        nint delCls = EnsureDelegateClass();
        nint delAlloc = delCls != 0 ? ObjCRuntime.MsgSend_IntPtr(delCls, ObjCRuntime.RegisterSelector("alloc")) : 0;
        nint delObj = delAlloc != 0 ? ObjCRuntime.MsgSend_IntPtr(delAlloc, ObjCRuntime.RegisterSelector("init")) : 0;
        if (delObj == 0)
        {
            ObjCRuntime.MsgSend_Void(mgr, ObjCRuntime.RegisterSelector("release"));
            return false;
        }

        lock (s_delegateRegistryLock)
        {
            s_byDelegate[delObj] = this;
        }

        ObjCRuntime.MsgSend_Void_IntPtr(mgr, ObjCRuntime.RegisterSelector("setDelegate:"), delObj);
        _delegateObj = delObj;
        _manager = mgr;
        return true;
    }

    private void ApplyAccuracyOnMainThread(GeolocationAccuracy accuracy)
    {
        double meters = accuracy switch
        {
            GeolocationAccuracy.Lowest => 3000.0,
            GeolocationAccuracy.Low => 1000.0,
            GeolocationAccuracy.Medium => 100.0,
            GeolocationAccuracy.High => 10.0,
            GeolocationAccuracy.Best => -1.0, // kCLLocationAccuracyBest
            _ => 100.0,
        };
        ObjCRuntime.MsgSend_Void_Double(_manager, ObjCRuntime.RegisterSelector("setDesiredAccuracy:"), meters);
    }

    private void HandleLocationsUpdated(nint locationsArray)
    {
        if (locationsArray == 0 || Volatile.Read(ref _disposed))
        {
            return;
        }

        nint last = ObjCRuntime.MsgSend_IntPtr(locationsArray, ObjCRuntime.RegisterSelector("lastObject"));
        if (last == 0 || !TryReadLocation(last, out GeolocationReading reading))
        {
            return;
        }

        List<TaskCompletionSource<GeolocationResult>>? pending = null;
        bool isListening;
        lock (_lock)
        {
            isListening = _listening;
            if (_pendingSingleShot.Count > 0)
            {
                pending = new List<TaskCompletionSource<GeolocationResult>>(_pendingSingleShot);
                _pendingSingleShot.Clear();
            }
        }

        if (pending is not null)
        {
            var res = new GeolocationResult(GeolocationStatus.Ok, reading);
            for (int i = 0; i < pending.Count; i++)
            {
                _ = pending[i].TrySetResult(res);
            }
        }

        if (isListening)
        {
            LocationChanged?.Invoke(reading);
        }
    }

    private void HandleLocationError(nint nsError)
    {
        List<TaskCompletionSource<GeolocationResult>>? pending = null;
        lock (_lock)
        {
            if (_pendingSingleShot.Count > 0)
            {
                pending = new List<TaskCompletionSource<GeolocationResult>>(_pendingSingleShot);
                _pendingSingleShot.Clear();
            }
        }

        if (pending is null)
        {
            return;
        }

        nint code = nsError != 0 ? ObjCRuntime.MsgSend_Nint(nsError, ObjCRuntime.RegisterSelector("code")) : -1;
        nint desc = nsError != 0 ? ObjCRuntime.MsgSend_IntPtr(nsError, ObjCRuntime.RegisterSelector("localizedDescription")) : 0;
        string? msg = ObjCRuntime.ReadNSString(desc);
        GeolocationStatus status = code == 1 ? GeolocationStatus.PermissionDenied : GeolocationStatus.Error;
        var res = new GeolocationResult(status, ErrorMessage: msg);
        for (int i = 0; i < pending.Count; i++)
        {
            _ = pending[i].TrySetResult(res);
        }
    }

    private static bool TryReadLocation(nint clLocation, out GeolocationReading reading)
    {
        // CLLocationCoordinate2D is { double latitude; double longitude; } — identical ABI to CGPoint on arm64/x64.
        ObjCRuntime.CGPoint coord = ObjCRuntime.MsgSend_CGPoint(clLocation, ObjCRuntime.RegisterSelector("coordinate"));
        double alt = ObjCRuntime.MsgSend_Double(clLocation, ObjCRuntime.RegisterSelector("altitude"));
        double hAcc = ObjCRuntime.MsgSend_Double(clLocation, ObjCRuntime.RegisterSelector("horizontalAccuracy"));
        double course = ObjCRuntime.MsgSend_Double(clLocation, ObjCRuntime.RegisterSelector("course"));
        double speed = ObjCRuntime.MsgSend_Double(clLocation, ObjCRuntime.RegisterSelector("speed"));
        reading = new GeolocationReading(
            Latitude: coord.X,
            Longitude: coord.Y,
            Altitude: alt,
            AccuracyMeters: hAcc >= 0.0 ? hAcc : null,
            CourseDegrees: course >= 0.0 ? course : null,
            SpeedMetersPerSecond: speed >= 0.0 ? speed : null,
            TimestampUtc: DateTimeOffset.UtcNow);
        return true;
    }

    private static unsafe nint EnsureDelegateClass()
    {
        if (s_delegateClass != 0)
        {
            return s_delegateClass;
        }

        lock (s_delegateRegistryLock)
        {
            if (s_delegateClass != 0)
            {
                return s_delegateClass;
            }

            nint nsObj = ObjCRuntime.GetClass("NSObject");
            nint cls = ObjCRuntime.AllocateClassPair(nsObj, "RaviaCLLocationDelegate", 0);
            if (cls == 0)
            {
                s_delegateClass = ObjCRuntime.GetClass("RaviaCLLocationDelegate");
                return s_delegateClass;
            }

            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> didUpdate = &DidUpdateLocationsImp;
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> didFail = &DidFailWithErrorImp;
            _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("locationManager:didUpdateLocations:"), (nint)didUpdate, "v@:@@");
            _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("locationManager:didFailWithError:"), (nint)didFail, "v@:@@");
            ObjCRuntime.RegisterClassPair(cls);
            s_delegateClass = cls;
            return cls;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DidUpdateLocationsImp(nint self, nint cmd, nint manager, nint locations)
    {
        _ = cmd;
        _ = manager;
        try
        {
            MacOsGeolocation? owner;
            lock (s_delegateRegistryLock)
            {
                _ = s_byDelegate.TryGetValue(self, out owner);
            }

            owner?.HandleLocationsUpdated(locations);
        }
        catch
        {
            // Never unwind into CoreLocation.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DidFailWithErrorImp(nint self, nint cmd, nint manager, nint error)
    {
        _ = cmd;
        _ = manager;
        try
        {
            MacOsGeolocation? owner;
            lock (s_delegateRegistryLock)
            {
                _ = s_byDelegate.TryGetValue(self, out owner);
            }

            owner?.HandleLocationError(error);
        }
        catch
        {
            // Never unwind into CoreLocation.
        }
    }
}
