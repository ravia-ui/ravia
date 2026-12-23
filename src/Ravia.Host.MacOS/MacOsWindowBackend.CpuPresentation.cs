namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private nint _cpuPresentationLayer;

    internal nint CpuPresentationLayerHandle =>
        Volatile.Read(ref _disposedFlag) != 0 ? 0 : _cpuPresentationLayer;

    internal bool HasMetalLayer =>
        Volatile.Read(ref _disposedFlag) == 0 && _metalLayer != 0;

    /// <summary>
    /// Ensures a plain <c>CALayer</c> (<c>zPosition = 1.0</c>, opaque) is active for CPU bitmap
    /// presentation, detaching and releasing any existing <c>CAMetalLayer</c> and disabling
    /// Metal-only <c>SystemMaterial</c>/EDR state cleanly.
    /// </summary>
    internal nint ActivateCpuPresentationLayer()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _rootLayer == 0)
        {
            return 0;
        }

        if (_cpuPresentationLayer != 0)
        {
            return _cpuPresentationLayer;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            ObjCRuntime.CGRect bounds = _view != 0
                ? ObjCRuntime.MsgSend_CGRect(_view, _selBounds)
                : new ObjCRuntime.CGRect(0, 0, Math.Max(1.0, _metrics.LogicalWidth), Math.Max(1.0, _metrics.LogicalHeight));
            double scale = _window != 0
                ? ObjCRuntime.MsgSend_Double(_window, _selBackingScaleFactor)
                : 1.0;
            if (!double.IsFinite(scale) || scale <= 0.0)
            {
                scale = 1.0;
            }

            float prevHeadroom = CurrentEdrHeadroom;

            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
            try
            {
                ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                if (_metalLayer != 0)
                {
                    nint oldMetal = _metalLayer;
                    _metalLayer = 0;
                    ObjCRuntime.MsgSend_Void(oldMetal, _selRemoveFromSuperlayer);
                    ObjCRuntime.MsgSend_Void(oldMetal, _selRelease);
                }

                InitializeCpuPresentationLayerLocked(bounds, scale);
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
            }

            DisableSystemMaterialAndEdrForCpuPresentation(prevHeadroom);
            return _cpuPresentationLayer;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    /// <summary>
    /// Activates the plain CPU presentation <c>CALayer</c> and returns a <see cref="MacOsCpuBitmapPresenter"/>
    /// bound to it (<c>ownsLayer: false</c>, retained for presenter lifetime).
    /// </summary>
    internal MacOsCpuBitmapPresenter CreateCpuBitmapPresenter()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposedFlag) != 0, this);
        nint layer = ActivateCpuPresentationLayer();
        if (layer == 0)
        {
            throw new InvalidOperationException("Failed to activate macOS CPU presentation layer.");
        }

        uint width = Math.Clamp(_metrics.PhysicalWidth, 1u, CpuPixelBufferBounds.MaxDimension);
        uint height = Math.Clamp(_metrics.PhysicalHeight, 1u, CpuPixelBufferBounds.MaxDimension);
        float dpiScale = float.IsFinite(_metrics.DpiScale) && _metrics.DpiScale > 0f ? _metrics.DpiScale : 1f;
        return MacOsCpuBitmapPresenter.CreateForLayer(layer, width, height, dpiScale, ownsLayer: false);
    }

    private void InitializeCpuPresentationLayerLocked(ObjCRuntime.CGRect bounds, double scale)
    {
        if (_cpuPresentationLayer != 0 || _rootLayer == 0 || _clsCALayer == 0)
        {
            return;
        }

        nint layer = ObjCRuntime.MsgSend_IntPtr(_clsCALayer, _selLayer);
        if (layer == 0)
        {
            return;
        }

        _cpuPresentationLayer = ObjCRuntime.MsgSend_IntPtr(layer, _selRetain);
        ObjCRuntime.MsgSend_Void_Double(_cpuPresentationLayer, _selSetZPosition, 1.0);
        ObjCRuntime.MsgSend_Void_Bool(_cpuPresentationLayer, _selSetOpaque, true);
        ObjCRuntime.MsgSend_Void_Double(_cpuPresentationLayer, _selSetContentsScale, scale);
        ObjCRuntime.MsgSend_Void_CGRect(_cpuPresentationLayer, _selSetFrame, bounds);
        ObjCRuntime.MsgSend_Void_IntPtr(_rootLayer, _selAddSublayer, _cpuPresentationLayer);
    }

    private void SyncCpuPresentationLayerInTransaction(ObjCRuntime.CGRect bounds, double scale)
    {
        if (_cpuPresentationLayer == 0)
        {
            return;
        }

        ObjCRuntime.MsgSend_Void_CGRect(_cpuPresentationLayer, _selSetFrame, bounds);
        ObjCRuntime.MsgSend_Void_Double(_cpuPresentationLayer, _selSetContentsScale, scale);
    }

    private void ReleaseCpuPresentationLayer()
    {
        if (_cpuPresentationLayer == 0)
        {
            return;
        }

        nint layer = _cpuPresentationLayer;
        _cpuPresentationLayer = 0;
        ObjCRuntime.MsgSend_Void(layer, _selRemoveFromSuperlayer);
        ObjCRuntime.MsgSend_Void(layer, _selRelease);
    }
}
