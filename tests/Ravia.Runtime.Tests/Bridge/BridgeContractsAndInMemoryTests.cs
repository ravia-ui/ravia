using Ravia.Bridge;
using Xunit;

namespace Ravia.Runtime.Tests.Bridge;

public sealed class BridgeContractsAndInMemoryTests
{
    private sealed class DisposableClipboardStub : IClipboard, IDisposable
    {
        public int DisposeCount { get; private set; }
        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten) { bytesWritten = 0; return false; }
        public void WriteUtf8(ReadOnlySpan<byte> utf8) { }
        public void Dispose() => DisposeCount++;
    }


    private sealed class BridgeTestComponent : RaviaComponent
    {
        public IRaviaBridge ExposedBridge => Bridge;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.Box(Style.Default, selfId.Value, 1);
        }
    }

    [Fact]
    public void Bridge_LazyFactory_NeverInstantiatesUnusedCapabilities()
    {
        int clipCalls = 0;
        int fileCalls = 0;
        int secCalls = 0;
        int shareCalls = 0;
        int notifCalls = 0;
        int menuCalls = 0;
        int trayCalls = 0;

        DisposableClipboardStub? clipInstance = null;
        InMemoryTrayIcon? trayInstance = null;

        var bridge = new RaviaBridgeServices(
            clipboardFactory: () => { clipCalls++; clipInstance = new DisposableClipboardStub(); return clipInstance; },
            fileDialogFactory: () => { fileCalls++; return new InMemoryFileDialog(); },
            secureStoreFactory: () => { secCalls++; return new InMemorySecureStore(); },
            shareFactory: () => { shareCalls++; return new InMemoryShare(); },
            notificationsFactory: () => { notifCalls++; return new InMemoryNotifications(); },
            menuBarFactory: () => { menuCalls++; return new InMemoryMenuBar(); },
            trayIconFactory: () => { trayCalls++; trayInstance = new InMemoryTrayIcon(); return trayInstance; });

        // Constructing the container invokes zero factories.
        Assert.Equal(0, clipCalls + fileCalls + secCalls + shareCalls + notifCalls + menuCalls + trayCalls);

        // Accessing only Clipboard and TrayIcon instantiates only those two, once each.
        IClipboard c1 = bridge.Clipboard;
        IClipboard c2 = bridge.Clipboard;
        Assert.Same(c1, c2);
        ITrayIcon t1 = bridge.TrayIcon;
        ITrayIcon t2 = bridge.TrayIcon;
        Assert.Same(t1, t2);

        Assert.Equal(1, clipCalls);
        Assert.Equal(1, trayCalls);
        Assert.Equal(0, fileCalls);
        Assert.Equal(0, secCalls);
        Assert.Equal(0, shareCalls);
        Assert.Equal(0, notifCalls);
        Assert.Equal(0, menuCalls);

        // ComponentHost unifies Host.Clipboard -> Host.Bridge.Clipboard.
        var host = new ComponentHost();
        var comp = new BridgeTestComponent();
        _ = host.MountRoot(comp);
        host.AttachBridge(bridge);
        Assert.Same(bridge, comp.ExposedBridge);
        Assert.Same(c1, host.Clipboard);

        // Disposing disposes instantiated services only, without invoking unused factories.
        bridge.Dispose();
        bridge.Dispose(); // idempotent
        Assert.Equal(1, clipInstance!.DisposeCount);
        Assert.True(trayInstance!.IsDisposed);
        Assert.Equal(0, fileCalls + secCalls + shareCalls + notifCalls + menuCalls);

        // Post-dispose accesses fall back cleanly to unsupported singletons.
        Assert.Same(NullClipboard.Instance, bridge.Clipboard);
        Assert.Same(UnsupportedFileDialog.Instance, bridge.FileDialog);
    }

}
