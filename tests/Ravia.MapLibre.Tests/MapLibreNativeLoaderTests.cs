using System.Reflection;
using System.Runtime.InteropServices;
using Ravia.MapLibre.Native;
using Xunit;

namespace Ravia.MapLibre.Tests;

public sealed class MapLibreNativeLoaderTests
{
    [Fact]
    public void NativeLoader_LeavesOtherLibrariesToTheRuntime()
    {
        // The runtime resolves each P/Invoke once per process, so a call through one would depend on the test order.
        MethodInfo resolve = typeof(MapLibreNativeLoader).GetMethod("ResolveLibrary", BindingFlags.NonPublic | BindingFlags.Static)!;
        var resolver = resolve.CreateDelegate<DllImportResolver>();

        Assert.Equal(0, resolver("libSystem.B.dylib", typeof(MapLibreNativeLoader).Assembly, null));
    }
}
