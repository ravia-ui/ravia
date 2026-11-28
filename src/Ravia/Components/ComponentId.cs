namespace Ravia;

/// <summary>
/// Compact, ABA-safe generational handle identifying a mounted stateful component inside an
/// <see cref="IComponentHost"/> (<c>4</c> bytes, zero boxing).
/// </summary>
/// <remarks>
/// Packs a 16-bit non-zero generation in the upper half and a 1-based 16-bit slot index in the
/// lower half (<c>(generation &lt;&lt; 16) | slotIndex</c>). Value <c>0</c> denotes <see cref="None"/>.
/// </remarks>
public readonly struct ComponentId : IEquatable<ComponentId>
{
    /// <summary>Sentinel identifier representing no mounted component.</summary>
    public static ComponentId None => default;

    /// <summary>Packed 32-bit generational identifier stored on <see cref="ElementNode.ComponentId"/>.</summary>
    public readonly uint Value;

    /// <summary>Creates a <see cref="ComponentId"/> from a raw packed 32-bit value.</summary>
    /// <param name="value">Packed generational identifier (<c>0</c> for none).</param>
    public ComponentId(uint value)
    {
        Value = value;
    }

    /// <summary>Creates a <see cref="ComponentId"/> from a 1-based slot index and 1-based generation.</summary>
    /// <param name="slotIndex">1-based table slot index (<c>1..65535</c>).</param>
    /// <param name="generation">1-based slot generation (<c>1..65535</c>).</param>
    public ComponentId(ushort slotIndex, ushort generation)
    {
        Value = slotIndex == 0 || generation == 0
            ? 0u
            : ((uint)generation << 16) | slotIndex;
    }

    /// <summary>1-based component table slot index (<c>0</c> if <see cref="None"/>).</summary>
    public ushort SlotIndex => (ushort)(Value & 0xFFFFu);

    /// <summary>1-based generation counter protecting against recycled slot ABA aliasing.</summary>
    public ushort Generation => (ushort)(Value >> 16);

    /// <summary>Returns <c>true</c> when this handle has both a non-zero slot index and non-zero generation.</summary>
    public bool IsValid => SlotIndex != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(ComponentId other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ComponentId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (int)Value;

    /// <inheritdoc />
    public override string ToString() => IsValid ? $"ComponentId({SlotIndex}#{Generation})" : "ComponentId(None)";

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ComponentId left, ComponentId right) => left.Value == right.Value;

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ComponentId left, ComponentId right) => left.Value != right.Value;
}
