// Ported from three.js r186 (test/unit/src/math/ColorManagement.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// three.js only checks `enabled`; the remaining facts cover the ported subset (convert, transfer, primaries) from
// the three.js source.

using Xunit;

namespace Ravia.Three.Tests.Math;

[Collection(ColorManagementCollection.Name)]
public sealed class ColorManagementTests : IDisposable
{
    private readonly bool _enabled = ColorManagement.Enabled;

    public void Dispose() => ColorManagement.Enabled = _enabled;

    [Fact]
    public void Enabled()
    {
        Assert.True(ColorManagement.Enabled, "ColorManagement.Enabled is true by default.");
        Assert.Equal(ColorSpace.LinearSRGB, ColorManagement.WorkingColorSpace);
    }

    [Fact]
    public void Convert()
    {
        ColorManagement.Enabled = true;
        Color c = new(0.5f, 0.5f, 0.5f);
        ColorManagement.Convert(ref c, ColorSpace.SRGB, ColorSpace.LinearSRGB);
        Assert.Equal(0.21404, c.R, 5);

        ColorManagement.Convert(ref c, ColorSpace.LinearSRGB, ColorSpace.SRGB);
        Assert.Equal(0.5, c.R, 4);

        // Same space, NoColorSpace and disabled management are identity conversions.
        Color d = new(0.5f, 0.5f, 0.5f);
        ColorManagement.Convert(ref d, ColorSpace.SRGB, ColorSpace.SRGB);
        ColorManagement.Convert(ref d, ColorSpace.NoColorSpace, ColorSpace.LinearSRGB);
        ColorManagement.Convert(ref d, ColorSpace.SRGB, ColorSpace.NoColorSpace);
        ColorManagement.Enabled = false;
        ColorManagement.Convert(ref d, ColorSpace.SRGB, ColorSpace.LinearSRGB);
        Assert.Equal(new Color(0.5f, 0.5f, 0.5f), d);
    }

    [Fact]
    public void WorkingColorSpaceConversions()
    {
        ColorManagement.Enabled = true;
        Color c = new(0.21404114f, 0, 1);
        ColorManagement.WorkingToColorSpace(ref c, ColorSpace.SRGB);
        Assert.Equal(0.5, c.R, 4);
        ColorManagement.ColorSpaceToWorking(ref c, ColorSpace.SRGB);
        Assert.Equal(0.21404, c.R, 0.0001); // LinearToSRGB uses three.js's 0.41666 exponent, so round trips drift ~5e-6
        ColorManagement.FromWorkingColorSpace(ref c, ColorSpace.SRGB);
        Assert.Equal(0.5, c.R, 4);
        ColorManagement.ToWorkingColorSpace(ref c, ColorSpace.SRGB);
        Assert.Equal(0.21404, c.R, 0.0001); // LinearToSRGB uses three.js's 0.41666 exponent, so round trips drift ~5e-6
        Assert.Equal(1, c.B, 5);
    }

    [Fact]
    public void GetTransferAndPrimaries()
    {
        Assert.Equal(ColorSpaceTransfer.SRGB, ColorManagement.GetTransfer(ColorSpace.SRGB));
        Assert.Equal(ColorSpaceTransfer.Linear, ColorManagement.GetTransfer(ColorSpace.LinearSRGB));
        Assert.Equal(ColorSpaceTransfer.Linear, ColorManagement.GetTransfer(ColorSpace.NoColorSpace));
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorManagement.GetTransfer((ColorSpace)42));

        Assert.Equal([0.640f, 0.330f, 0.300f, 0.600f, 0.150f, 0.060f], ColorManagement.GetPrimaries(ColorSpace.SRGB).ToArray());
        Assert.Equal([0.3127f, 0.3290f], ColorManagement.GetWhitePoint(ColorSpace.LinearSRGB).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => ColorManagement.GetPrimaries(ColorSpace.NoColorSpace).Length);

        Vector3 lum = default;
        ColorManagement.GetLuminanceCoefficients(ref lum);
        Assert.Equal(new Vector3(0.2126f, 0.7152f, 0.0722f), lum);
    }

    [Fact]
    public void TransferFunctions()
    {
        Assert.Equal(0.0773993808f * 0.04f, ColorManagement.SRGBToLinear(0.04f));
        Assert.Equal(12.92f * 0.003f, ColorManagement.LinearToSRGB(0.003f));
        Assert.Equal(1, ColorManagement.SRGBToLinear(1), 5);
        Assert.Equal(1, ColorManagement.LinearToSRGB(1), 4);
    }
}
