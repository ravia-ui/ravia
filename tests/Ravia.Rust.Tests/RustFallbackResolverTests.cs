using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace Ravia.Rust.Tests;

public sealed class RustFallbackResolverTests
{
    [Fact]
    public void EveryFallbackIsAskedInRegistrationOrder()
    {
        [DllImport("ravia_fallback_order_probe")]
        static extern void ProbeFallbackOrder();

        Assembly asm = typeof(RustFallbackResolverTests).Assembly;
        var asked = new List<string>();
        nint First(string name, Assembly a, DllImportSearchPath? sp) => Ask("first", name);
        nint Second(string name, Assembly a, DllImportSearchPath? sp) => Ask("second", name);
        nint Ask(string resolver, string name)
        {
            if (name == "ravia_fallback_order_probe")
            {
                asked.Add(resolver);
            }

            return 0;
        }

        RustNativeLibraryResolver.RegisterFallbackResolver(asm, First);
        RustNativeLibraryResolver.RegisterFallbackResolver(asm, Second);
        RustNativeLibraryResolver.RegisterFallbackResolver(asm, First);

        Assert.Throws<DllNotFoundException>(ProbeFallbackOrder);
        Assert.Equal(["first", "second"], asked);
    }
}
