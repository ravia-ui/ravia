using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Camera.Apple;

/// <summary>
/// P/Invoke declarations, <see cref="NativeLibrary.SetDllImportResolver"/> probe order, and
/// zero-GC <see cref="UnmanagedCallersOnlyAttribute"/> callbacks for <c>RaviaCameraApple.framework</c>.
/// </summary>
public static unsafe partial class AppleCameraNativeMethods
{
    /// <summary>Logical native library name resolved via <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public const string LibraryName = "RaviaCameraApple";

    private static int s_resolverRegistered;

    /// <summary>Every <c>@_cdecl</c> export bound by this assembly (pinned against the Swift sources by the ABI drift test).</summary>
    public static IReadOnlyList<string> EntryPoints { get; } =
    [
        "ravia_camera_apple_capabilities",
        "ravia_camera_apple_capture_photo",
        "ravia_camera_apple_copy_devices",
        "ravia_camera_apple_create",
        "ravia_camera_apple_create_ex",
        "ravia_camera_apple_destroy",
        "ravia_camera_apple_get_preview_layer",
        "ravia_camera_apple_release_iosurface",
        "ravia_camera_apple_set_torch",
        "ravia_camera_apple_start",
        "ravia_camera_apple_start_recording",
        "ravia_camera_apple_stop",
        "ravia_camera_apple_stop_recording",
        "ravia_camera_apple_switch_device",
    ];

    /// <summary>Registers the custom <c>.framework</c>/<c>.dylib</c> resolver once for this assembly.</summary>
    public static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(AppleCameraNativeMethods).Assembly, ResolveNativeLibrary);
        }
    }

    /// <summary>Returns the ordered candidate probe paths used by <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public static string[] GetProbeCandidates(string baseDirectory)
    {
        string baseDir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return
        [
            $"@rpath/{LibraryName}.framework/{LibraryName}",
            Path.Combine(baseDir, $"{LibraryName}.framework", LibraryName),
            Path.Combine(baseDir, $"lib{LibraryName}.dylib"),
            $"lib{LibraryName}.dylib",
        ];
    }

    /// <summary>Decodes a native UTF-8 barcode payload slice into a <see cref="BarcodeDetection"/>.</summary>
    public static BarcodeDetection DecodeBarcodePayload(
        ReadOnlySpan<byte> utf8Payload,
        uint formatMask,
        long timestampUnixMs)
    {
        string text = utf8Payload.IsEmpty ? string.Empty : Encoding.UTF8.GetString(utf8Payload);
        return new BarcodeDetection(text, (BarcodeFormat)formatMask, timestampUnixMs);
    }

    /// <summary>Maps a raw degree value (<c>0</c>, <c>90</c>, <c>180</c>, <c>270</c>) to <see cref="CameraFrameOrientation"/>.</summary>
    public static CameraFrameOrientation MapOrientation(int degrees) => degrees switch
    {
        90 => CameraFrameOrientation.Rotate90,
        180 => CameraFrameOrientation.Rotate180,
        270 => CameraFrameOrientation.Rotate270,
        _ => CameraFrameOrientation.Upright,
    };

    [ExcludeFromCodeCoverage]
    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
            {
                return handle;
            }
        }

        return 0;
    }

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_create")]
    internal static partial ulong Create(
        uint facing,
        uint previewMode,
        uint barcodeFormats,
        uint targetWidth,
        uint targetHeight,
        nint frameCallback,
        nint barcodeCallback,
        nint stateCallback,
        nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_create_ex")]
    internal static partial ulong CreateEx(
        uint facing,
        uint previewMode,
        uint barcodeFormats,
        uint targetWidth,
        uint targetHeight,
        byte* deviceId,
        int deviceIdLength,
        uint captureModes,
        nint frameCallback,
        nint barcodeCallback,
        nint stateCallback,
        nint captureCallback,
        nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_copy_devices")]
    internal static partial int CopyDevices(byte* buffer, int capacity);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_switch_device")]
    internal static partial int SwitchDevice(ulong handle, byte* deviceId, int deviceIdLength);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_capabilities")]
    internal static partial uint GetCapabilities(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_capture_photo")]
    internal static partial int CapturePhoto(ulong handle, byte* path, int pathLength, uint format, float quality, uint flash, long requestId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_start_recording")]
    internal static partial int StartRecording(
        ulong handle,
        byte* path,
        int pathLength,
        [MarshalAs(UnmanagedType.U1)] bool includeAudio,
        double maxSeconds,
        long maxBytes,
        uint quality);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_stop_recording")]
    internal static partial int StopRecording(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_start")]
    internal static partial int Start(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_stop")]
    internal static partial int Stop(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_destroy")]
    internal static partial void Destroy(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_set_torch")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetTorch(ulong handle, [MarshalAs(UnmanagedType.U1)] bool enabled);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_get_preview_layer")]
    internal static partial nint GetPreviewLayer(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_camera_apple_release_iosurface")]
    internal static partial void ReleaseIoSurface(nint ioSurfaceRef);

    /// <summary>
    /// Reads the logical device table (works before camera permission) via <c>ravia_camera_apple_copy_devices</c>.
    /// Throws <see cref="DllNotFoundException"/> when the framework is not deployed.
    /// </summary>
    [ExcludeFromCodeCoverage]
    internal static CameraDeviceInfo[] ReadDeviceTable()
    {
        EnsureResolverRegistered();
        int length = CopyDevices(null, 0);
        if (length <= 0)
        {
            return [];
        }

        byte[] buffer = new byte[length];
        fixed (byte* p = buffer)
        {
            length = Math.Min(length, CopyDevices(p, buffer.Length));
        }

        return CameraDeviceTable.Parse(buffer.AsSpan(0, length));
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void ReleaseRetainedIoSurfaceCallback(nint ioSurfaceRef)
    {
        try
        {
            if (ioSurfaceRef != 0)
            {
                ReleaseIoSurface(ioSurfaceRef);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }
}
