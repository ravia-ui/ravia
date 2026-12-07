using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    /// <inheritdoc />
    public Task AddImageAsync(
        string imageId,
        MapImageData image,
        MapStyleImageOptions? options = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        image.ValidateOrThrow(nameof(image));
        if (options is MapStyleImageOptions imgOpts)
        {
            imgOpts.ValidateOrThrow(nameof(options));
        }

        if (image.IsPremultiplied)
        {
            Task task = DispatchSetStyleImageDirect(imageId, in image, options, ct);
            RequestDemand();
            return task;
        }

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        return AddImageFromOwnedBufferAsync(imageId, owned, options, ct);
    }

    internal Task AddImageFromOwnedBufferAsync(
        string imageId,
        OwnedRgbaBuffer buffer,
        MapStyleImageOptions? options,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        Task task = RunAsyncCommand(
            "mln_map_set_style_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(imageId);
                MlnPremultipliedRgba8Image nativeImage = MlnPremultipliedRgba8Image.Create(
                    buffer.Width,
                    buffer.Height,
                    buffer.Stride,
                    buffer.Pointer,
                    buffer.ByteLength);
                fixed (byte* idPtr = idBytes)
                {
                    return DispatchSetStyleImageWithOptions(
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        &nativeImage,
                        options,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    private Task DispatchSetStyleImageDirect(
        string imageId,
        in MapImageData image,
        MapStyleImageOptions? options,
        CancellationToken ct)
    {
        uint width = image.Width;
        uint height = image.Height;
        uint stride = image.EffectiveStride;
        ReadOnlyMemory<byte> pixels = image.Pixels;
        nuint byteLength = checked((nuint)stride * height);
        return RunAsyncCommand(
            "mln_map_set_style_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(imageId);
                fixed (byte* idPtr = idBytes)
                fixed (byte* pixPtr = pixels.Span)
                {
                    MlnPremultipliedRgba8Image nativeImage = MlnPremultipliedRgba8Image.Create(
                        width,
                        height,
                        stride,
                        pixPtr,
                        byteLength);
                    return DispatchSetStyleImageWithOptions(
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        &nativeImage,
                        options,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
    }

    private MlnStatus DispatchSetStyleImageWithOptions(
        MlnBufferView idView,
        MlnPremultipliedRgba8Image* nativeImage,
        MapStyleImageOptions? options,
        MlnCompletion* compPtr,
        MlnDiagnostic* diagPtr)
    {
        if (options is not MapStyleImageOptions opts)
        {
            return _api.MapSetStyleImage(_map, idView, nativeImage, null, compPtr, diagPtr);
        }

        MlnStyleImageOptions nativeOpts = MlnStyleImageOptions.Create();
        MlnStyleImageOptionFields fields =
            MlnStyleImageOptionFields.PixelRatio |
            MlnStyleImageOptionFields.Sdf |
            MlnStyleImageOptionFields.KeepUnused;
        nativeOpts.PixelRatio = opts.PixelRatio;
        nativeOpts.Sdf = opts.Sdf ? (byte)1 : (byte)0;
        nativeOpts.KeepUnused = opts.KeepUnused ? (byte)1 : (byte)0;

        if (opts.Content is MapImageContent c)
        {
            fields |= MlnStyleImageOptionFields.Content;
            nativeOpts.Content = new MlnImageContent { Left = c.Left, Top = c.Top, Right = c.Right, Bottom = c.Bottom };
        }

        if (opts.TextFitWidth is MapStyleImageTextFit fw)
        {
            fields |= MlnStyleImageOptionFields.TextFitWidth;
            nativeOpts.TextFitWidth = (MlnStyleImageTextFit)fw;
        }

        if (opts.TextFitHeight is MapStyleImageTextFit fh)
        {
            fields |= MlnStyleImageOptionFields.TextFitHeight;
            nativeOpts.TextFitHeight = (MlnStyleImageTextFit)fh;
        }

        MlnImageStretch[]? sx = opts.StretchX is { Length: > 0 } ? ConvertStretches(opts.StretchX) : null;
        MlnImageStretch[]? sy = opts.StretchY is { Length: > 0 } ? ConvertStretches(opts.StretchY) : null;
        fixed (MlnImageStretch* sxPtr = sx)
        fixed (MlnImageStretch* syPtr = sy)
        {
            if (sx is not null)
            {
                fields |= MlnStyleImageOptionFields.StretchX;
                nativeOpts.StretchX = sxPtr;
                nativeOpts.StretchXCount = (nuint)sx.Length;
            }

            if (sy is not null)
            {
                fields |= MlnStyleImageOptionFields.StretchY;
                nativeOpts.StretchY = syPtr;
                nativeOpts.StretchYCount = (nuint)sy.Length;
            }

            nativeOpts.Fields = fields;
            return _api.MapSetStyleImage(_map, idView, nativeImage, &nativeOpts, compPtr, diagPtr);
        }
    }

    private static MlnImageStretch[] ConvertStretches(MapImageStretch[] stretches)
    {
        var arr = new MlnImageStretch[stretches.Length];
        for (int i = 0; i < stretches.Length; i++)
        {
            arr[i] = new MlnImageStretch { From = stretches[i].From, To = stretches[i].To };
        }

        return arr;
    }

    /// <inheritdoc />
    public Task RemoveImageAsync(string imageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);

        Task task = RunAsyncCommand(
            "mln_map_remove_style_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(imageId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapRemoveStyleImage(_map, MlnBufferView.FromPointer(idPtr, idBytes.Length), compPtr, diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task<bool> HasImageAsync(string imageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);

        return RunAsyncQuery<bool>(
            "mln_map_get_style_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(imageId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapGetStyleImage(_map, MlnBufferView.FromPointer(idPtr, idBytes.Length), compPtr, diagPtr);
                }
            },
            static (in MlnCompletionResult result) => result.Value is not null && result.ValueCount > 0,
            ct);
    }

    /// <inheritdoc />
    public Task AddImageSourceAsync(
        string sourceId,
        MapImageQuad coordinates,
        MapImageData image,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));
        image.ValidateOrThrow(nameof(image));

        if (image.IsPremultiplied)
        {
            uint w = image.Width;
            uint h = image.Height;
            uint stride = image.EffectiveStride;
            nuint bytes = checked((nuint)stride * h);
            ReadOnlyMemory<byte> pixels = image.Pixels;
            Task task = RunAsyncCommand(
                "mln_map_add_image_source_image",
                (compPtr, diagPtr) =>
                {
                    byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                    MlnLatLng* coords = stackalloc MlnLatLng[4];
                    WriteQuadToNative(in coordinates, coords);
                    fixed (byte* idPtr = idBytes)
                    fixed (byte* pixPtr = pixels.Span)
                    {
                        MlnPremultipliedRgba8Image nativeImg = MlnPremultipliedRgba8Image.Create(w, h, stride, pixPtr, bytes);
                        return _api.MapAddImageSourceImage(
                            _map,
                            MlnBufferView.FromPointer(idPtr, idBytes.Length),
                            coords,
                            4,
                            &nativeImg,
                            compPtr,
                            diagPtr);
                    }
                },
                ct);
            RequestDemand();
            return task;
        }

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        return AddImageSourceFromOwnedBufferAsync(sourceId, coordinates, owned, ct);
    }

    internal Task AddImageSourceFromOwnedBufferAsync(
        string sourceId,
        MapImageQuad coordinates,
        OwnedRgbaBuffer buffer,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        Task task = RunAsyncCommand(
            "mln_map_add_image_source_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                MlnLatLng* coords = stackalloc MlnLatLng[4];
                WriteQuadToNative(in coordinates, coords);
                MlnPremultipliedRgba8Image nativeImg = MlnPremultipliedRgba8Image.Create(
                    buffer.Width,
                    buffer.Height,
                    buffer.Stride,
                    buffer.Pointer,
                    buffer.ByteLength);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapAddImageSourceImage(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        coords,
                        4,
                        &nativeImg,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task AddImageSourceFromUrlAsync(
        string sourceId,
        MapImageQuad coordinates,
        string url,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        string sourceJson = MapLibreJsonHelpers.BuildImageSourceJson(in coordinates, url);

        Task task = RunAsyncCommand(
            "mln_map_add_style_source_json",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                byte[] jsonBytes = Encoding.UTF8.GetBytes(sourceJson);
                fixed (byte* idPtr = idBytes)
                fixed (byte* jsonPtr = jsonBytes)
                {
                    return _api.MapAddStyleSourceJson(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(jsonPtr, jsonBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task UpdateImageSourceImageAsync(
        string sourceId,
        MapImageData image,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        image.ValidateOrThrow(nameof(image));

        if (image.IsPremultiplied)
        {
            uint w = image.Width;
            uint h = image.Height;
            uint stride = image.EffectiveStride;
            nuint bytes = checked((nuint)stride * h);
            ReadOnlyMemory<byte> pixels = image.Pixels;
            Task task = RunAsyncCommand(
                "mln_map_set_image_source_image",
                (compPtr, diagPtr) =>
                {
                    byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                    fixed (byte* idPtr = idBytes)
                    fixed (byte* pixPtr = pixels.Span)
                    {
                        MlnPremultipliedRgba8Image nativeImg = MlnPremultipliedRgba8Image.Create(w, h, stride, pixPtr, bytes);
                        return _api.MapSetImageSourceImage(
                            _map,
                            MlnBufferView.FromPointer(idPtr, idBytes.Length),
                            &nativeImg,
                            compPtr,
                            diagPtr);
                    }
                },
                ct);
            RequestDemand();
            return task;
        }

        using OwnedRgbaBuffer owned = OwnedRgbaBuffer.CreatePremultipliedCopy(in image, nameof(image));
        return UpdateImageSourceFromOwnedBufferAsync(sourceId, owned, ct);
    }

    internal Task UpdateImageSourceFromOwnedBufferAsync(string sourceId, OwnedRgbaBuffer buffer, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        Task task = RunAsyncCommand(
            "mln_map_set_image_source_image",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                MlnPremultipliedRgba8Image nativeImg = MlnPremultipliedRgba8Image.Create(
                    buffer.Width,
                    buffer.Height,
                    buffer.Stride,
                    buffer.Pointer,
                    buffer.ByteLength);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapSetImageSourceImage(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        &nativeImg,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task SetImageSourceUrlAsync(string sourceId, string url, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        Task task = RunAsyncCommand(
            "mln_map_set_image_source_url",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                byte[] urlBytes = Encoding.UTF8.GetBytes(url);
                fixed (byte* idPtr = idBytes)
                fixed (byte* urlPtr = urlBytes)
                {
                    return _api.MapSetImageSourceUrl(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(urlPtr, urlBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task SetImageSourceCoordinatesAsync(string sourceId, MapImageQuad coordinates, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        coordinates.ValidateOrThrow(nameof(coordinates));

        Task task = RunAsyncCommand(
            "mln_map_set_image_source_coordinates",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                MlnLatLng* coords = stackalloc MlnLatLng[4];
                WriteQuadToNative(in coordinates, coords);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapSetImageSourceCoordinates(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        coords,
                        4,
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task<MapImageQuad> GetImageSourceCoordinatesAsync(string sourceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        return RunAsyncQuery<MapImageQuad>(
            "mln_map_get_image_source_coordinates",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(sourceId);
                fixed (byte* idPtr = idBytes)
                {
                    return _api.MapGetImageSourceCoordinates(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount < 4 || result.ValueSize < (uint)sizeof(MlnLatLng))
                {
                    throw new InvalidOperationException("mln_map_get_image_source_coordinates completed without 4 corner coordinates.");
                }

                nuint stride = result.ValueSize;
                MlnLatLng* c0 = (MlnLatLng*)(result.Value + (0 * stride));
                MlnLatLng* c1 = (MlnLatLng*)(result.Value + (1 * stride));
                MlnLatLng* c2 = (MlnLatLng*)(result.Value + (2 * stride));
                MlnLatLng* c3 = (MlnLatLng*)(result.Value + (3 * stride));
                return new MapImageQuad(
                    new GeoPoint(c0->Latitude, c0->Longitude),
                    new GeoPoint(c1->Latitude, c1->Longitude),
                    new GeoPoint(c2->Latitude, c2->Longitude),
                    new GeoPoint(c3->Latitude, c3->Longitude));
            },
            ct);
    }

    private static void WriteQuadToNative(in MapImageQuad quad, MlnLatLng* dst)
    {
        dst[0] = new MlnLatLng { Latitude = quad.TopLeft.Latitude, Longitude = quad.TopLeft.Longitude };
        dst[1] = new MlnLatLng { Latitude = quad.TopRight.Latitude, Longitude = quad.TopRight.Longitude };
        dst[2] = new MlnLatLng { Latitude = quad.BottomRight.Latitude, Longitude = quad.BottomRight.Longitude };
        dst[3] = new MlnLatLng { Latitude = quad.BottomLeft.Latitude, Longitude = quad.BottomLeft.Longitude };
    }
}
