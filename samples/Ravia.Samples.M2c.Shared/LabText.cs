namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Caches the text of the last enum value so a <c>@($"...")</c> line (lowered to the arena interpolated-string handler)
/// formats it with 0 B in steady-state frames: enums are not <see cref="IUtf8SpanFormattable"/>, and
/// <see cref="Enum.ToString()"/> boxes and allocates. A new string is built only when the value changes.
/// </summary>
/// <typeparam name="T">Enum type.</typeparam>
internal struct CachedEnumText<T>
    where T : struct, Enum
{
    private T _value;
    private string? _text;

    public string Get(T value)
    {
        if (_text is null || !EqualityComparer<T>.Default.Equals(value, _value))
        {
            _value = value;
            _text = value.ToString();
        }

        return _text;
    }
}

/// <summary>Pre-built 40-cell level-meter strings (index = lit cells) so the meter line renders with 0 B.</summary>
internal static class MeterBars
{
    public const int Cells = 40;

    private static readonly string[] s_bars = Build();

    public static string For(float rmsDecibels, bool on) =>
        s_bars[on ? Math.Clamp((int)((rmsDecibels + 60f) / 60f * Cells), 0, Cells) : 0];

    private static string[] Build()
    {
        var bars = new string[Cells + 1];
        for (int i = 0; i <= Cells; i++)
        {
            bars[i] = "[" + new string('|', i) + new string('.', Cells - i) + "]";
        }

        return bars;
    }
}
