using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests;

/// <summary>
/// F0b: the three-flavour engine (<c>RaviaNativeFlavor=three</c>) is loaded and its renderer exports work
/// through the internal <see cref="ThreeRenderer"/> / <see cref="ThreeRendererHandle"/> interop.
/// </summary>
public sealed class ThreeNativeTests
{
    [Fact]
    public void ThreeFlavourEngine_IsLoaded()
    {
        nint lib = NativeLibrary.Load("ravia_native", typeof(ThreeRenderer).Assembly, null);
        Assert.True(
            NativeLibrary.TryGetExport(lib, "ravia_three_renderer_create", out _),
            "The loaded libravia_native lacks ravia_three_* exports: it is the default flavour. Run `make build-three` "
            + "(or build Ravia.Three) so native/target/three/<profile>/ holds the three-flavour engine.");
    }

    [Fact]
    public void Renderer_CreatesSetsColorAndDisposesIdempotently()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        Assert.False(renderer.IsDisposed);
        renderer.SetClearColor(0.25f, 0.5f, 0.75f, 1f);

        renderer.Dispose();
        Assert.True(renderer.IsDisposed);
        renderer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => renderer.SetClearColor(0f, 0f, 0f, 1f));
    }

    // Must-fail 2: against the default engine (JIT, e.g. a CLI [RaviaPreview]) TryCreate returns false and never throws.
    [Fact]
    public unsafe void TryCreate_ReturnsFalse_WhenEngineLacksThreeExportOrLibraryIsMissing()
    {
        Assert.False(ThreeRenderer.TryCreate(&MissingExport, out ThreeRenderer? noExport));
        Assert.Null(noExport);
        Assert.False(ThreeRenderer.TryCreate(&MissingLibrary, out ThreeRenderer? noLibrary));
        Assert.Null(noLibrary);
        Assert.False(ThreeRenderer.TryCreate(&FailingStatus, out ThreeRenderer? failed));
        Assert.Null(failed);
        Assert.False(ThreeRenderer.TryCreate(&NullHandle, out ThreeRenderer? nullHandle));
        Assert.Null(nullHandle);
    }

    private static ThreeNativeStatus MissingExport(out nint raw) =>
        throw new EntryPointNotFoundException("ravia_three_renderer_create");

    private static ThreeNativeStatus MissingLibrary(out nint raw) =>
        throw new DllNotFoundException("ravia_native");

    private static ThreeNativeStatus FailingStatus(out nint raw)
    {
        raw = nint.Zero;
        return ThreeNativeStatus.InternalPanic;
    }

    private static ThreeNativeStatus NullHandle(out nint raw)
    {
        raw = nint.Zero;
        return ThreeNativeStatus.Ok;
    }

    [Theory]
    [InlineData(float.NaN, 0f, 0f, 1f)]
    [InlineData(0f, float.PositiveInfinity, 0f, 1f)]
    [InlineData(0f, 0f, float.NegativeInfinity, 1f)]
    [InlineData(0f, 0f, 0f, float.NaN)]
    public void SetClearColor_RejectsNonFiniteBeforeCallingNative(float r, float g, float b, float a)
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => renderer!.SetClearColor(r, g, b, a));
            renderer!.SetClearColor(0.1f, 0.2f, 0.3f, 1f);
        }
    }

    [Fact]
    public void Exports_RejectNullAndReportStatuses()
    {
        Assert.Equal(ThreeNativeStatus.NullPointer, ThreeNative.Destroy(nint.Zero));
        Assert.Equal(ThreeNativeStatus.NullPointer, ThreeNative.SetClearColor(nint.Zero, 0f, 0f, 0f, 1f));
        Assert.Equal(ThreeNativeStatus.NullPointer, ThreeNative.SetClearColor(3, 0f, 0f, 0f, 1f));
        Assert.Equal(ThreeNativeStatus.InvalidArgument, ThreeNative.SetClearColor(nint.Zero, float.NaN, 0f, 0f, 1f));
    }

    [Fact]
    public void Handle_IsInvalidOnlyForZero()
    {
        using var invalid = new ThreeRendererHandle(nint.Zero);
        Assert.True(invalid.IsInvalid);

        Assert.Equal(ThreeNativeStatus.Ok, ThreeNative.Create(out nint raw));
        using var valid = new ThreeRendererHandle(raw);
        Assert.False(valid.IsInvalid);
    }
}
