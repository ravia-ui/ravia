using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;
using static Ravia.Tests.M5c2NativeEngineUnitTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M5c2NativeEngineUnitTests
{
    [Fact]
    public unsafe void ReviewRegressions_UnmanagedExceptionSwallow_OverlappingReadback_GlobePreservation_AndBudgetDistinction()
    {
        // 1. [UnmanagedCallersOnly] trampolines swallow managed exceptions cleanly without aborting.
        var throwApi = new FakeNativeApi();
        using (var throwEngine = new NativeMapLibreEngine(MapLibreOptions.Default, throwApi, useAppleIoSurface: true))
        {
            throwEngine.AttachHost(new RecordingInvalidationHost { ThrowOnRequestWake = true }, null);
            var redrawWakeFn = (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.RedrawWakeCallbackPtr;
            redrawWakeFn(throwApi.LastEventHandler.UserData); // Must NOT throw across unmanaged boundary!
        }

        int throwCompSlot = MapLibreNativeCallbacks.AllocateCompletionSlot(0, static _ => throw new InvalidOperationException("handler boom"));
        MlnCompletionResult okRes = CreateOkCompletionResult();
        var asyncCompFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr;
        asyncCompFn((nint)throwCompSlot, &okRes); // Must NOT throw!

        // 2. Overlapping offscreen readback never overwrites Frame 1's view and never drops Frame 2.
        var rbApi = new FakeNativeApi();
        var rbHost = new RecordingInvalidationHost();
        using (var rbEngine = new NativeMapLibreEngine(new MapLibreOptions { ForceOffscreenCpuReadback = true }, rbApi, useAppleIoSurface: false))
        {
            rbEngine.AttachHost(rbHost, null);
            rbEngine.HandleMapCreatedCompletion(in okRes);
            rbEngine.HandleSessionAttachedCompletion(in okRes);
            rbEngine.DrainEventsOnUiThread();

            // Frame 1 arrives at lat 10.0, starts read_texture.
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 10.0;
            rbApi.NextFrameResult.View.Projection.To = MlnProjectionType.VerticalPerspective;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));

            // Frame 2 arrives at lat 20.0 WHILE Frame 1's read_texture is still in flight -> queued as follow-up!
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 20.0;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));
            Assert.True(rbEngine.HasPendingWork);

            // Frame 1 readback completes with green pixels -> must project with Frame 1's lat 10.0 (not 20.0) & Globe!
            byte[] px1 = [0, 255, 0, 255];
            fixed (byte* p1 = px1)
            {
                MlnTextureReadbackResult rb1 = new() { Data = MlnBufferView.FromPointer(p1, 4), Info = new MlnTextureImageInfo { Width = 1, Height = 1, Stride = 4, ByteLength = 4 } };
                MlnCompletionResult c1 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rb1, ValueCount = 1 };
                rbEngine.HandleReadTextureCompletion(rbEngine.CurrentReadbackEpoch, in c1);
            }

            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, rbEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(10.0, rbEngine.RenderedCamera.Center.Latitude, precision: 3);
            Assert.Equal(MapProjectionKind.Globe, rbEngine.RenderedCamera.Projection);
            // Must NOT start Frame 2's read_texture until Frame 1's pixels are uploaded by TryPresentStashedFrame!
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));

            var capBackend = new CapturingViewportBackend();
            using var vpMgr = new GpuViewportManager(capBackend);
            var vpCtx = new GpuViewportRenderContext(vpMgr, capBackend, new GpuViewportHandle(1, 1), 1, 1, 1f, 1f, 1f, 1, false);
            Assert.True(rbEngine.TryPresentStashedFrame(ref vpCtx));
            Assert.Equal(255, capBackend.Uploads[0].Pixels[1]);

            // Now next tick automatically dispatches Frame 2's follow-up read_texture!
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(2, rbApi.CallLog.Count(static c => c == "read_texture"));

            byte[] px2 = [0, 0, 255, 255];
            fixed (byte* p2 = px2)
            {
                MlnTextureReadbackResult rb2 = new() { Data = MlnBufferView.FromPointer(p2, 4), Info = new MlnTextureImageInfo { Width = 1, Height = 1, Stride = 4, ByteLength = 4 } };
                MlnCompletionResult c2 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rb2, ValueCount = 1 };
                rbEngine.HandleReadTextureCompletion(rbEngine.CurrentReadbackEpoch, in c2);
            }

            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, rbEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(20.0, rbEngine.RenderedCamera.Center.Latitude, precision: 3);
            Assert.True(rbEngine.TryPresentStashedFrame(ref vpCtx));
            Assert.Equal(255, capBackend.Uploads[1].Pixels[2]);
        }

        // 3. MapLibreController preserves requested Globe projection across a pre-style Mercator frame & re-applies on StyleLoaded.
        using var mockGlobe = new MockMapLibreEngine { AutoLoadStyle = false };
        using var globeCtrl = new MapLibreController(
            center: new GeoPoint(50.0, 20.0),
            zoom: 14.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mockGlobe);
        globeCtrl.SyncRenderedView(new MapCameraState(new GeoPoint(50.0, 20.0), 14.0, 0.0, 0.0, MapProjectionKind.Mercator));
        Assert.Equal(MapProjectionKind.Globe, globeCtrl.Projection);
        Assert.Equal(MapProjectionKind.Globe, globeCtrl.Camera.Projection);
        globeCtrl.HandleEngineEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
        mockGlobe.DemandFrameOnUiThread();
        _ = mockGlobe.AcquireAndStashFrameOnUiThread();
        Assert.Equal(MapProjectionKind.Globe, mockGlobe.RenderedCamera.Projection);

        // 4. Resize extent change rebuilds native projection & Busy demand re-arms cleanly.
        var resizeApi = new FakeNativeApi();
        using (var resizeEngine = new NativeMapLibreEngine(MapLibreOptions.Default, resizeApi, useAppleIoSurface: true))
        {
            resizeEngine.HandleMapCreatedCompletion(in okRes);
            resizeEngine.HandleSessionAttachedCompletion(in okRes);
            resizeEngine.DrainEventsOnUiThread();

            resizeApi.NextFrameResult.View.Extent = new MlnLogicalExtent { Width = 512, Height = 512, ScaleFactor = 2.0 };
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            ulong proj1 = resizeEngine.ProjectionHandle;

            // Identical camera + identical extent -> ViewUnchanged.
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewUnchanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(proj1, resizeEngine.ProjectionHandle);

            // Identical camera + NEW extent (window resize!) -> ViewChanged + new ProjectionHandle!
            resizeApi.NextFrameResult.View.Extent = new MlnLogicalExtent { Width = 1200, Height = 800, ScaleFactor = 2.0 };
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            Assert.NotEqual(proj1, resizeEngine.ProjectionHandle);

            // Busy demand re-arms HasPendingWork so rapid resize/pan demands are never dropped.
            resizeApi.FailNextDemandWithBusy = true;
            resizeEngine.SetViewportSize(1280f, 820f, 2f);
            Assert.True(resizeEngine.HasPendingWork);
            // Before MapLibre delivers the 1280x820 frame, _renderedExtent is still 1200x800,
            // so TryProject/Unproject apply the exact centered PixelCentered offset (+40, +10).
            Assert.True(resizeEngine.TryProject(50.0647, 19.9450, out float midX, out float midY));
            Assert.Equal(256f + 40f, midX, precision: 2);
            Assert.Equal(256f + 10f, midY, precision: 2);
            GeoPoint unprojMid = resizeEngine.Unproject(296f, 266f);
            Assert.True(unprojMid.IsFinite);

            resizeEngine.DemandFrameOnUiThread();
            Assert.False(resizeEngine.HasPendingWork);

            // Bounded cache defaults + auto-reduce-memory on MapIdle after camera move (0 extra demands).
            Assert.Equal((byte)0, resizeApi.LastTileCacheEnabled);
            Assert.Equal(16UL * 1024UL * 1024UL, resizeApi.LastMaxAmbientCacheBytes);
            Assert.Equal(1u, resizeApi.LastPrefetchZoomDelta);

            int demandsBeforeIdle = resizeApi.CallLog.Count(static c => c == "demand_frame");
            int reducesBeforeIdle = resizeApi.CallLog.Count(static c => c == "reduce_memory_use");
            var idleEv = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapIdle };
            resizeEngine.HandleRuntimeEvent(in idleEv);
            resizeEngine.DrainEventsOnUiThread();
            Assert.Equal(reducesBeforeIdle + 1, resizeApi.CallLog.Count(static c => c == "reduce_memory_use"));
            Assert.Equal(demandsBeforeIdle, resizeApi.CallLog.Count(static c => c == "demand_frame"));

            // Explicit ReduceMemoryUse + OS malloc relief helper execute cleanly.
            resizeEngine.ReduceMemoryUse();
            Assert.Equal(reducesBeforeIdle + 2, resizeApi.CallLog.Count(static c => c == "reduce_memory_use"));
            MapLibreNativeCallbacks.ReleaseOsMallocPressure();

            // Also verify MapLibreController.ReduceMemoryUse() forwards to IMapLibreEngine.
            var mockForMem = new MockMapLibreEngine();
            using var ctrlForMem = new MapLibreController(engineFactory: _ => mockForMem);
            ctrlForMem.ReduceMemoryUse();
            Assert.Equal(1, mockForMem.ReduceMemoryUseCount);
        }

        // 5. UnsupportedFormat from TryImportAppleIoSurface must NOT mark BudgetExceeded; real BudgetExceeded MUST.
        var fmtBackend = new CapturingViewportBackend { ImportSucceeds = false, ImportBudgetExceeded = false };
        using var fmtMgr = new GpuViewportManager(fmtBackend);
        var host = new ComponentHost();
        host.AttachViewportManager(fmtMgr);
        using var arena = new FrameArena();
        using var gpuCtx = new Ravia.Gpu.RaviaGpuContext();
        host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        var dummyVp = new MockMapLibreEngine();
        using var dummyCtrl = new MapLibreController(engineFactory: _ => dummyVp);
        var dummyView = new MapLibreView { Controller = dummyCtrl, Style = StyleOverride.Empty.WithWidth(Dimension.Px(64f)).WithHeight(Dimension.Px(64f)) };
        ComponentId rid = host.MountRoot(dummyView);
        InteractionSnapshot snap = default;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(64f, 64f, 1f, in snap, host);
        host.RenderRoot(ref fb, rid);
        gpuCtx.ComputeLayout(arena);
        fmtMgr.PrepareViewports(arena, host.ViewportSlots);
        GpuViewportHandle vh = host.ViewportSlots.SlotsSpan[0].Handle;
        Assert.True(vh.IsValid);

        Assert.False(fmtMgr.TryImportAppleIoSurfaceLocked(fmtBackend, vh, new nint(0x1234), 64, 64, GpuViewportFlags.PremultipliedAlpha, 0, 0));
        Assert.False(host.ViewportSlots.SlotsSpan[0].BudgetExceeded);

        fmtBackend.ImportBudgetExceeded = true;
        Assert.False(fmtMgr.TryImportAppleIoSurfaceLocked(fmtBackend, vh, new nint(0x1234), 64, 64, GpuViewportFlags.PremultipliedAlpha, 0, 0));
        Assert.True(host.ViewportSlots.SlotsSpan[0].BudgetExceeded);
        host.Clear();
    }
}
