// Ported from three.js r186 (test/unit/src/core/Layers.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Instancing. Ravia additions: enableAll/disableAll, default(Layers), channel 31 (unsigned mask).

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class LayersTests
{
    [Fact]
    public void Set()
    {
        var a = new Layers();
        for (int i = 0; i < 31; i++)
        {
            a.Set(i);
            Assert.Equal((uint)System.Math.Pow(2, i), a.Mask);
        }
    }

    [Fact]
    public void Enable()
    {
        var a = new Layers();
        a.Set(0);
        a.Enable(0);
        Assert.Equal(1u, a.Mask);

        a.Set(0);
        a.Enable(1);
        Assert.Equal(3u, a.Mask);

        a.Set(1);
        a.Enable(0);
        Assert.Equal(3u, a.Mask);

        a.Set(1);
        a.Enable(1);
        Assert.Equal(2u, a.Mask);
    }

    [Fact]
    public void Toggle()
    {
        var a = new Layers();
        a.Set(0);
        a.Toggle(0);
        Assert.Equal(0u, a.Mask);

        a.Set(0);
        a.Toggle(1);
        Assert.Equal(3u, a.Mask);

        a.Set(1);
        a.Toggle(0);
        Assert.Equal(3u, a.Mask);

        a.Set(1);
        a.Toggle(1);
        Assert.Equal(0u, a.Mask);
    }

    [Fact]
    public void Disable()
    {
        var a = new Layers();
        a.Set(0);
        a.Disable(0);
        Assert.Equal(0u, a.Mask);

        a.Set(0);
        a.Disable(1);
        Assert.Equal(1u, a.Mask);

        a.Set(1);
        a.Disable(0);
        Assert.Equal(2u, a.Mask);

        a.Set(1);
        a.Disable(1);
        Assert.Equal(0u, a.Mask);
    }

    [Fact]
    public void Test()
    {
        var a = new Layers();
        var b = new Layers();
        Assert.True(a.Test(b));

        a.Set(1);
        Assert.False(a.Test(b));

        b.Toggle(1);
        Assert.True(a.Test(b));
    }

    [Fact]
    public void IsEnabled()
    {
        var a = new Layers();
        a.Enable(1);
        Assert.True(a.IsEnabled(1));

        a.Enable(2);
        Assert.True(a.IsEnabled(2));

        a.Toggle(1);
        Assert.False(a.IsEnabled(1));
        Assert.True(a.IsEnabled(2));
    }

    [Fact]
    public void EnableAllDisableAllAndChannel31()
    {
        var a = new Layers();
        a.EnableAll();
        Assert.Equal(0xffffffffu, a.Mask);
        Assert.True(a.IsEnabled(31));

        a.DisableAll();
        Assert.Equal(0u, a.Mask);

        a.Set(31).Enable(0);
        Assert.Equal(0x80000001u, a.Mask);
        Assert.Equal(0u, default(Layers).Mask);
        Assert.Equal(new Layers(), new Layers());
        Assert.NotEqual(new Layers(), a);
        Assert.Equal("Layers(0x80000001)", a.ToString());
    }
}
