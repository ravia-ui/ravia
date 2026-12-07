using System.Globalization;
using System.Text;

namespace Ravia.A2Ui;

/// <summary>Discriminator for a non-boxing <see cref="A2UiValue"/>.</summary>
public enum A2UiValueKind : byte
{
    /// <summary>Unset / missing value.</summary>
    Undefined = 0,

    /// <summary>Explicit JSON <c>null</c>.</summary>
    Null = 1,

    /// <summary>JSON boolean (<c>true</c> or <c>false</c>).</summary>
    Boolean = 2,

    /// <summary>JSON IEEE-754 double-precision number.</summary>
    Number = 3,

    /// <summary>JSON UTF-16/UTF-8 string.</summary>
    String = 4,

    /// <summary>JSON array container backed by a handle in <see cref="A2UiDataModel"/>.</summary>
    Array = 5,

    /// <summary>JSON object container backed by a handle in <see cref="A2UiDataModel"/>.</summary>
    Object = 6,
}

/// <summary>
/// Explicit inline non-boxing tagged value struct representing any A2UI v1.0 JSON or expression value.
/// Caches pre-encoded UTF-8 bytes for string values so steady-state <c>FrameBuilder.Text</c> rendering
/// allocates 0 B on the managed GC heap.
/// </summary>
public readonly struct A2UiValue : IEquatable<A2UiValue>
{
    /// <summary>Shared undefined (missing) value.</summary>
    public static readonly A2UiValue Undefined = default;

    /// <summary>Shared explicit JSON <c>null</c> value.</summary>
    public static readonly A2UiValue Null = new(A2UiValueKind.Null, 0d, false, null, null, -1, 0u);

    /// <summary>Shared <c>true</c> value.</summary>
    public static readonly A2UiValue True = new(A2UiValueKind.Boolean, 1d, true, null, null, -1, 0u);

    /// <summary>Shared <c>false</c> value.</summary>
    public static readonly A2UiValue False = new(A2UiValueKind.Boolean, 0d, false, null, null, -1, 0u);

    /// <summary>Shared empty string value with cached empty UTF-8 buffer.</summary>
    public static readonly A2UiValue EmptyString = new(A2UiValueKind.String, 0d, false, string.Empty, Array.Empty<byte>(), -1, 0u);

    /// <summary>Value kind discriminator.</summary>
    public readonly A2UiValueKind Kind;

    /// <summary>Numeric payload when <see cref="Kind"/> is <see cref="A2UiValueKind.Number"/>.</summary>
    public readonly double NumberValue;

    /// <summary>Boolean payload when <see cref="Kind"/> is <see cref="A2UiValueKind.Boolean"/>.</summary>
    public readonly bool BoolValue;

    /// <summary>String payload when <see cref="Kind"/> is <see cref="A2UiValueKind.String"/>.</summary>
    public readonly string? StringValue;

    /// <summary>Pre-encoded UTF-8 bytes for string values (0 B steady-state text emission).</summary>
    internal readonly byte[]? Utf8Bytes;

    /// <summary>Flat container node handle inside <see cref="A2UiDataModel"/> for arrays and objects (<c>-1</c> for scalars).</summary>
    public readonly int ContainerHandle;

    /// <summary>Monotonic stable identity for container nodes (used as stable template keys across array splices).</summary>
    public readonly uint StableNodeId;

    private A2UiValue(
        A2UiValueKind kind,
        double numberValue,
        bool boolValue,
        string? stringValue,
        byte[]? utf8Bytes,
        int containerHandle,
        uint stableNodeId)
    {
        Kind = kind;
        NumberValue = numberValue;
        BoolValue = boolValue;
        StringValue = stringValue;
        Utf8Bytes = utf8Bytes;
        ContainerHandle = containerHandle;
        StableNodeId = stableNodeId;
    }

    /// <summary>True when <see cref="Kind"/> is <see cref="A2UiValueKind.Undefined"/>.</summary>
    public bool IsUndefined => Kind == A2UiValueKind.Undefined;

    /// <summary>True when <see cref="Kind"/> is <see cref="A2UiValueKind.Undefined"/> or <see cref="A2UiValueKind.Null"/>.</summary>
    public bool IsNullOrUndefined => Kind is A2UiValueKind.Undefined or A2UiValueKind.Null;

    /// <summary>Creates a boolean <see cref="A2UiValue"/> without allocation.</summary>
    public static A2UiValue FromBool(bool value) => value ? True : False;

    /// <summary>Creates a numeric <see cref="A2UiValue"/> without allocation.</summary>
    public static A2UiValue FromNumber(double value) => new(A2UiValueKind.Number, value, false, null, null, -1, 0u);

    /// <summary>Creates a string <see cref="A2UiValue"/> with pre-encoded UTF-8 bytes for zero-GC rendering.</summary>
    public static A2UiValue FromString(string? value)
    {
        if (value is null)
        {
            return Null;
        }

        if (value.Length == 0)
        {
            return EmptyString;
        }

        return new A2UiValue(A2UiValueKind.String, 0d, false, value, Encoding.UTF8.GetBytes(value), -1, 0u);
    }

    /// <summary>Creates a string <see cref="A2UiValue"/> from pre-encoded UTF-8 bytes and its decoded string.</summary>
    internal static A2UiValue FromStringAndUtf8(string value, byte[] utf8) =>
        value.Length == 0 ? EmptyString : new A2UiValue(A2UiValueKind.String, 0d, false, value, utf8, -1, 0u);

    /// <summary>Creates a container handle value pointing into <see cref="A2UiDataModel"/>.</summary>
    internal static A2UiValue FromContainer(A2UiValueKind kind, int handle, uint stableNodeId) =>
        new(kind, 0d, false, null, null, handle, stableNodeId);

    /// <summary>Returns cached UTF-8 bytes when <see cref="Kind"/> is <see cref="A2UiValueKind.String"/> (0 B GC).</summary>
    public ReadOnlySpan<byte> AsUtf8Span() =>
        Kind == A2UiValueKind.String && Utf8Bytes is not null ? Utf8Bytes : ReadOnlySpan<byte>.Empty;

    /// <summary>Evaluates JavaScript/A2UI truthiness without allocation.</summary>
    public bool ToBoolean(A2UiDataModel? model = null) => Kind switch
    {
        A2UiValueKind.Boolean => BoolValue,
        A2UiValueKind.Number => NumberValue != 0d && !double.IsNaN(NumberValue),
        A2UiValueKind.String => !string.IsNullOrEmpty(StringValue),
        A2UiValueKind.Array => model is null || model.GetArrayLength(ContainerHandle) > 0,
        A2UiValueKind.Object => true,
        _ => false,
    };

    /// <summary>Attempts to extract or parse a finite <see cref="double"/> value without throwing.</summary>
    public bool TryGetNumber(out double number)
    {
        if (Kind == A2UiValueKind.Number && double.IsFinite(NumberValue))
        {
            number = NumberValue;
            return true;
        }

        if (Kind == A2UiValueKind.String &&
            double.TryParse(StringValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            double.IsFinite(parsed))
        {
            number = parsed;
            return true;
        }

        number = 0d;
        return false;
    }

    /// <summary>Formats scalar values into a display string (allocates only for non-string kinds).</summary>
    public string ToDisplayString() => Kind switch
    {
        A2UiValueKind.String => StringValue ?? string.Empty,
        A2UiValueKind.Boolean => BoolValue ? "true" : "false",
        A2UiValueKind.Number => NumberValue.ToString("G", CultureInfo.InvariantCulture),
        A2UiValueKind.Null or A2UiValueKind.Undefined => string.Empty,
        A2UiValueKind.Array => "[Array]",
        A2UiValueKind.Object => "[Object]",
        _ => string.Empty,
    };

    /// <summary>
    /// Formats this value as UTF-8 into <paramref name="destination"/> with 0 B GC.
    /// Returns <c>true</c> if all bytes fit.
    /// </summary>
    public bool TryFormatUtf8(Span<byte> destination, out int bytesWritten)
    {
        switch (Kind)
        {
            case A2UiValueKind.String:
                if (Utf8Bytes is null || Utf8Bytes.Length == 0)
                {
                    bytesWritten = 0;
                    return true;
                }

                if (Utf8Bytes.Length > destination.Length)
                {
                    bytesWritten = 0;
                    return false;
                }

                Utf8Bytes.CopyTo(destination);
                bytesWritten = Utf8Bytes.Length;
                return true;

            case A2UiValueKind.Boolean:
                ReadOnlySpan<byte> boolUtf8 = BoolValue ? "true"u8 : "false"u8;
                if (boolUtf8.Length > destination.Length)
                {
                    bytesWritten = 0;
                    return false;
                }

                boolUtf8.CopyTo(destination);
                bytesWritten = boolUtf8.Length;
                return true;

            case A2UiValueKind.Number:
                return NumberValue.TryFormat(destination, out bytesWritten, "G", CultureInfo.InvariantCulture);

            default:
                bytesWritten = 0;
                return true;
        }
    }

    /// <inheritdoc />
    public bool Equals(A2UiValue other)
    {
        if (Kind != other.Kind)
        {
            return false;
        }

        return Kind switch
        {
            A2UiValueKind.Undefined or A2UiValueKind.Null => true,
            A2UiValueKind.Boolean => BoolValue == other.BoolValue,
            A2UiValueKind.Number => BitConverter.DoubleToInt64Bits(NumberValue) == BitConverter.DoubleToInt64Bits(other.NumberValue),
            A2UiValueKind.String => string.Equals(StringValue, other.StringValue, StringComparison.Ordinal),
            A2UiValueKind.Array or A2UiValueKind.Object => ContainerHandle == other.ContainerHandle && StableNodeId == other.StableNodeId,
            _ => false,
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is A2UiValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Kind switch
    {
        A2UiValueKind.Boolean => HashCode.Combine((byte)Kind, BoolValue),
        A2UiValueKind.Number => HashCode.Combine((byte)Kind, NumberValue),
        A2UiValueKind.String => HashCode.Combine((byte)Kind, StringValue),
        A2UiValueKind.Array or A2UiValueKind.Object => HashCode.Combine((byte)Kind, ContainerHandle, StableNodeId),
        _ => (byte)Kind,
    };

    /// <summary>Value equality operator.</summary>
    public static bool operator ==(A2UiValue left, A2UiValue right) => left.Equals(right);

    /// <summary>Value inequality operator.</summary>
    public static bool operator !=(A2UiValue left, A2UiValue right) => !left.Equals(right);
}
