using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Event-driven, 0% idle CPU macOS <see cref="IConnectivity"/> backed by lazily loaded
/// <c>Network.framework</c> (<c>nw_path_monitor</c>) with a synchronous &lt; 20 us initial seed via
/// <c>SystemConfiguration.framework</c> (<c>SCNetworkReachabilityGetFlags</c>) so the first synchronous
/// <see cref="CurrentState"/> read never reports a false offline state.
/// Every <see cref="ObjCBlock.CreateHeapBlock"/> is immediately paired with <see cref="ObjCBlock.BlockRelease"/>.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe partial class MacOsConnectivity : IConnectivity, IDisposable
{
    private const string NetworkFrameworkPath = "/System/Library/Frameworks/Network.framework/Network";
    private const string SystemConfigPath = "/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    // nw_path_status_t
    private const int NwPathStatusSatisfied = 1;
    private const int NwPathStatusSatisfiable = 3;

    // nw_interface_type_t
    private const int NwInterfaceTypeWifi = 1;
    private const int NwInterfaceTypeCellular = 2;
    private const int NwInterfaceTypeWired = 3;

    // SCNetworkReachabilityFlags
    private const uint ReachableFlag = 1u << 1;
    private const uint ConnectionRequiredFlag = 1u << 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct SockAddrIn
    {
        public byte SinLen;
        public byte SinFamily;
        public ushort SinPort;
        public uint SinAddr;
        public ulong SinZero;
    }

    [LibraryImport(LibSystem, EntryPoint = "dispatch_queue_create", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint DispatchQueueCreate(string label, nint attr);

    [LibraryImport(LibSystem, EntryPoint = "dispatch_release")]
    private static partial void DispatchRelease(nint obj);

    private readonly Lock _lock = new();
    private Action<ConnectivityState>? _handlers;
    private int _packedState = Pack(new ConnectivityState(NetworkAccess.Unknown, ConnectionProfiles.None));
    private bool _started;
    private bool _disposed;
    private nint _monitor;
    private nint _queue;

    private static readonly Lock s_symbolsLock = new();
    private static bool s_symbolsResolved;
    private static delegate* unmanaged[Cdecl]<nint> s_nwCreate;
    private static delegate* unmanaged[Cdecl]<nint, nint, void> s_nwSetUpdateHandler;
    private static delegate* unmanaged[Cdecl]<nint, nint, void> s_nwSetCancelHandler;
    private static delegate* unmanaged[Cdecl]<nint, nint, void> s_nwSetQueue;
    private static delegate* unmanaged[Cdecl]<nint, void> s_nwStart;
    private static delegate* unmanaged[Cdecl]<nint, void> s_nwCancel;
    private static delegate* unmanaged[Cdecl]<nint, void> s_nwRelease;
    private static delegate* unmanaged[Cdecl]<nint, int> s_nwPathGetStatus;
    private static delegate* unmanaged[Cdecl]<nint, int, byte> s_nwPathUsesInterfaceType;
    private static delegate* unmanaged[Cdecl]<nint, byte> s_nwPathIsConstrained;

    private static delegate* unmanaged[Cdecl]<nint, SockAddrIn*, nint> s_scCreateWithAddress;
    private static delegate* unmanaged[Cdecl]<nint, uint*, byte> s_scGetFlags;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public ConnectivityState CurrentState
    {
        get
        {
            if (IsSupported && !Volatile.Read(ref _started) && !Volatile.Read(ref _disposed))
            {
                EnsureStarted();
            }

            return Unpack(Volatile.Read(ref _packedState));
        }
    }

    public event Action<ConnectivityState>? ConnectivityChanged
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _handlers += value;
            }

            EnsureStarted();
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                _handlers -= value;
            }
        }
    }

    public void Dispose()
    {
        nint monitorToRelease;
        nint queueToRelease;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _handlers = null;
            monitorToRelease = _monitor;
            queueToRelease = _queue;
            _monitor = 0;
            _queue = 0;
        }

        if (monitorToRelease != 0)
        {
            if (s_nwCancel != null)
            {
                s_nwCancel(monitorToRelease);
            }

            if (s_nwRelease != null)
            {
                s_nwRelease(monitorToRelease);
            }
        }

        if (queueToRelease != 0)
        {
            DispatchRelease(queueToRelease);
        }
    }

    private void EnsureStarted()
    {
        lock (_lock)
        {
            if (_started || _disposed || !IsSupported)
            {
                return;
            }

            _started = true;
            ResolveSymbols();
            Volatile.Write(ref _packedState, Pack(SeedInitialStateSync()));

            if (s_nwCreate == null ||
                s_nwSetUpdateHandler == null ||
                s_nwSetQueue == null ||
                s_nwStart == null)
            {
                return;
            }

            nint monitor = s_nwCreate();
            if (monitor == 0)
            {
                return;
            }

            nint queue = DispatchQueueCreate("dev.ravia.connectivity", 0);
            if (queue == 0)
            {
                if (s_nwRelease != null)
                {
                    s_nwRelease(monitor);
                }

                return;
            }

            delegate* unmanaged[Cdecl]<nint, nint, void> updateFn = &OnPathUpdateImp;
            nint updateBlock = ObjCBlock.CreateHeapBlock((nint)updateFn, this);
            if (updateBlock != 0)
            {
                s_nwSetUpdateHandler(monitor, updateBlock);
                ObjCBlock.BlockRelease(updateBlock);
            }

            if (s_nwSetCancelHandler != null)
            {
                delegate* unmanaged[Cdecl]<nint, void> cancelFn = &OnCancelImp;
                nint cancelBlock = ObjCBlock.CreateHeapBlock((nint)cancelFn, this);
                if (cancelBlock != 0)
                {
                    s_nwSetCancelHandler(monitor, cancelBlock);
                    ObjCBlock.BlockRelease(cancelBlock);
                }
            }

            s_nwSetQueue(monitor, queue);
            _monitor = monitor;
            _queue = queue;
            s_nwStart(monitor);
        }
    }

    private void HandlePathUpdate(nint path)
    {
        if (Volatile.Read(ref _disposed) || path == 0 || s_nwPathGetStatus == null)
        {
            return;
        }

        int status = s_nwPathGetStatus(path);
        bool constrained = s_nwPathIsConstrained != null && s_nwPathIsConstrained(path) != 0;
        NetworkAccess access = status switch
        {
            NwPathStatusSatisfied => constrained ? NetworkAccess.ConstrainedInternet : NetworkAccess.Internet,
            NwPathStatusSatisfiable => NetworkAccess.Local,
            _ => NetworkAccess.None,
        };

        ConnectionProfiles profiles = ConnectionProfiles.None;
        if (s_nwPathUsesInterfaceType != null)
        {
            if (s_nwPathUsesInterfaceType(path, NwInterfaceTypeWifi) != 0)
            {
                profiles |= ConnectionProfiles.WiFi;
            }

            if (s_nwPathUsesInterfaceType(path, NwInterfaceTypeCellular) != 0)
            {
                profiles |= ConnectionProfiles.Cellular;
            }

            if (s_nwPathUsesInterfaceType(path, NwInterfaceTypeWired) != 0)
            {
                profiles |= ConnectionProfiles.Ethernet;
            }
        }

        if (access != NetworkAccess.None && profiles == ConnectionProfiles.None)
        {
            profiles = ConnectionProfiles.Unknown;
        }

        var next = new ConnectivityState(access, profiles);
        int packedNext = Pack(next);
        int previous = Interlocked.Exchange(ref _packedState, packedNext);
        if (previous == packedNext)
        {
            return;
        }

        Action<ConnectivityState>? snapshot;
        lock (_lock)
        {
            snapshot = _disposed ? null : _handlers;
        }

        snapshot?.Invoke(next);
    }

    private static ConnectivityState SeedInitialStateSync()
    {
        if (s_scCreateWithAddress == null || s_scGetFlags == null)
        {
            return new ConnectivityState(NetworkAccess.Unknown, ConnectionProfiles.None);
        }

        var zeroAddr = new SockAddrIn
        {
            SinLen = (byte)sizeof(SockAddrIn),
            SinFamily = 2, // AF_INET
        };

        nint reach = s_scCreateWithAddress(0, &zeroAddr);
        if (reach == 0)
        {
            return new ConnectivityState(NetworkAccess.Unknown, ConnectionProfiles.None);
        }

        try
        {
            uint flags = 0;
            if (s_scGetFlags(reach, &flags) == 0)
            {
                return new ConnectivityState(NetworkAccess.Unknown, ConnectionProfiles.None);
            }

            bool reachable = (flags & ReachableFlag) != 0 && (flags & ConnectionRequiredFlag) == 0;
            return reachable
                ? new ConnectivityState(NetworkAccess.Internet, ConnectionProfiles.Unknown)
                : ConnectivityState.Offline;
        }
        finally
        {
            ObjCRuntime.CFRelease(reach);
        }
    }

    private static void ResolveSymbols()
    {
        if (Volatile.Read(ref s_symbolsResolved))
        {
            return;
        }

        lock (s_symbolsLock)
        {
            if (Volatile.Read(ref s_symbolsResolved))
            {
                return;
            }

            if (NativeLibrary.TryLoad(NetworkFrameworkPath, out nint nw))
            {
                s_nwCreate = (delegate* unmanaged[Cdecl]<nint>)TryExport(nw, "nw_path_monitor_create");
                s_nwSetUpdateHandler = (delegate* unmanaged[Cdecl]<nint, nint, void>)TryExport(nw, "nw_path_monitor_set_update_handler");
                s_nwSetCancelHandler = (delegate* unmanaged[Cdecl]<nint, nint, void>)TryExport(nw, "nw_path_monitor_set_cancel_handler");
                s_nwSetQueue = (delegate* unmanaged[Cdecl]<nint, nint, void>)TryExport(nw, "nw_path_monitor_set_queue");
                s_nwStart = (delegate* unmanaged[Cdecl]<nint, void>)TryExport(nw, "nw_path_monitor_start");
                s_nwCancel = (delegate* unmanaged[Cdecl]<nint, void>)TryExport(nw, "nw_path_monitor_cancel");
                s_nwRelease = (delegate* unmanaged[Cdecl]<nint, void>)TryExport(nw, "nw_release");
                s_nwPathGetStatus = (delegate* unmanaged[Cdecl]<nint, int>)TryExport(nw, "nw_path_get_status");
                s_nwPathUsesInterfaceType = (delegate* unmanaged[Cdecl]<nint, int, byte>)TryExport(nw, "nw_path_uses_interface_type");
                s_nwPathIsConstrained = (delegate* unmanaged[Cdecl]<nint, byte>)TryExport(nw, "nw_path_is_constrained");
            }

            if (NativeLibrary.TryLoad(SystemConfigPath, out nint sc))
            {
                s_scCreateWithAddress = (delegate* unmanaged[Cdecl]<nint, SockAddrIn*, nint>)TryExport(sc, "SCNetworkReachabilityCreateWithAddress");
                s_scGetFlags = (delegate* unmanaged[Cdecl]<nint, uint*, byte>)TryExport(sc, "SCNetworkReachabilityGetFlags");
            }

            Volatile.Write(ref s_symbolsResolved, true);
        }
    }

    private static nint TryExport(nint lib, string name) =>
        NativeLibrary.TryGetExport(lib, name, out nint sym) ? sym : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPathUpdateImp(nint blockPtr, nint path)
    {
        try
        {
            ObjCBlock.TryGetContext<MacOsConnectivity>(blockPtr)?.HandlePathUpdate(path);
        }
        catch
        {
            // Never unwind managed exceptions into Network.framework.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCancelImp(nint blockPtr)
    {
        _ = blockPtr;
    }

    private static int Pack(ConnectivityState s) => ((int)s.Access << 16) | ((int)s.Profiles & 0xFFFF);

    private static ConnectivityState Unpack(int packed) =>
        new((NetworkAccess)((packed >> 16) & 0xFF), (ConnectionProfiles)(uint)(packed & 0xFFFF));
}
