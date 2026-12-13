// Ported from three.js r186 (src/core/Layers.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: a mutable struct (owners expose it by ref, e.g. Object3D.Layers) with an unsigned 32-bit mask.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A layers mask (three.js <c>Layers</c>): an object is a member of any of 32 layers (0–31). <c>new Layers()</c> is a
/// member of layer 0 only; <c>default(Layers)</c> is a member of no layer.
/// </summary>
public struct Layers : IEquatable<Layers>
{
    /// <summary>The layers mask: bit <c>n</c> set means membership of layer <c>n</c>.</summary>
    public uint Mask;

    /// <summary>Constructs a layers mask that is a member of layer 0 only (three.js default).</summary>
    public Layers() => Mask = 1;

    /// <summary>Sets membership to the given layer only and removes membership of all others.</summary>
    [UnscopedRef]
    public ref Layers Set(int layer)
    {
        Mask = 1u << layer;
        return ref this;
    }

    /// <summary>Adds membership of the given layer.</summary>
    [UnscopedRef]
    public ref Layers Enable(int layer)
    {
        Mask |= 1u << layer;
        return ref this;
    }

    /// <summary>Adds membership of all 32 layers.</summary>
    [UnscopedRef]
    public ref Layers EnableAll()
    {
        Mask = 0xffffffff;
        return ref this;
    }

    /// <summary>Toggles membership of the given layer.</summary>
    [UnscopedRef]
    public ref Layers Toggle(int layer)
    {
        Mask ^= 1u << layer;
        return ref this;
    }

    /// <summary>Removes membership of the given layer.</summary>
    [UnscopedRef]
    public ref Layers Disable(int layer)
    {
        Mask &= ~(1u << layer);
        return ref this;
    }

    /// <summary>Removes membership of all layers.</summary>
    [UnscopedRef]
    public ref Layers DisableAll()
    {
        Mask = 0;
        return ref this;
    }

    /// <summary>Returns <see langword="true"/> if this and the given layers object share at least one layer.</summary>
    public readonly bool Test(in Layers layers) => (Mask & layers.Mask) != 0;

    /// <summary>Returns <see langword="true"/> if the given layer is enabled.</summary>
    public readonly bool IsEnabled(int layer) => (Mask & (1u << layer)) != 0;

    /// <inheritdoc />
    public readonly bool Equals(Layers other) => Mask == other.Mask;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Layers other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => (int)Mask;

    /// <inheritdoc />
    public override readonly string ToString() => $"Layers(0x{Mask:x8})";
}
