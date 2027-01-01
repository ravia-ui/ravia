using System.Text;
using Ravia.Camera.Apple;
using Xunit;

namespace Ravia.Camera.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed unsafe class M6a2SwiftPluginPipelineAndTemplateTests
{
    [Fact]
    public void AppleCameraNativeMethods_ProbeCandidatesOrientationAndBarcodeDecode_AreDeterministic()
    {
        string[] candidates = AppleCameraNativeMethods.GetProbeCandidates("/app/bin");
        Assert.Contains("@rpath/RaviaCameraApple.framework/RaviaCameraApple", candidates);
        Assert.Contains(Path.Combine("/app/bin", "RaviaCameraApple.framework", "RaviaCameraApple"), candidates);
        Assert.Contains(Path.Combine("/app/bin", "libRaviaCameraApple.dylib"), candidates);

        Assert.Equal(CameraFrameOrientation.Upright, AppleCameraNativeMethods.MapOrientation(0));
        Assert.Equal(CameraFrameOrientation.Rotate90, AppleCameraNativeMethods.MapOrientation(90));
        Assert.Equal(CameraFrameOrientation.Rotate180, AppleCameraNativeMethods.MapOrientation(180));
        Assert.Equal(CameraFrameOrientation.Rotate270, AppleCameraNativeMethods.MapOrientation(270));
        Assert.Equal(CameraFrameOrientation.Upright, AppleCameraNativeMethods.MapOrientation(45));

        byte[] qr = Encoding.UTF8.GetBytes("https://ravia.dev/qr");
        BarcodeDetection det = AppleCameraNativeMethods.DecodeBarcodePayload(
            qr,
            (uint)BarcodeFormat.QrCode,
            1700000000000L);
        Assert.Equal(BarcodeFormat.QrCode, det.Format);
        Assert.Equal("https://ravia.dev/qr", det.RawValue);
        Assert.Equal(1700000000000L, det.TimestampUnixMs);

        BarcodeDetection empty = AppleCameraNativeMethods.DecodeBarcodePayload(ReadOnlySpan<byte>.Empty, (uint)BarcodeFormat.Ean13, 0L);
        Assert.Equal(string.Empty, empty.RawValue);

        // Idempotent DllImportResolver registration & UseAppleCamera plugin registration.
        AppleCameraNativeMethods.EnsureResolverRegistered();
        AppleCameraNativeMethods.EnsureResolverRegistered();
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseAppleCamera();
        Assert.NotNull(builder);
    }
}
