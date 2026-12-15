namespace Ravia.Three;

/// <summary>A linear clear color or a borrowed texture. The default value selects the renderer clear color.</summary>
public readonly record struct SceneBackground
{
    /// <summary>The selected color, if present.</summary>
    public Color? Color { get; }
    /// <summary>The selected screen or environment texture, if present.</summary>
    public Texture? Texture { get; }

    private SceneBackground(Color color) => Color = color;
    private SceneBackground(Texture texture) => Texture = texture;

    /// <summary>Selects a linear clear color.</summary>
    public static implicit operator SceneBackground(Color value) => new(value);
    /// <summary>Selects an sRGB hex color.</summary>
    public static implicit operator SceneBackground(int value) => new(new Color(value));
    /// <summary>Selects a CSS color.</summary>
    public static implicit operator SceneBackground(string value) => new(new Color(value));
    /// <summary>Selects a texture without transferring ownership.</summary>
    public static implicit operator SceneBackground(Texture value) => new(value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>Compares texture identity and linear color.</summary>
    public bool Equals(SceneBackground other) => ReferenceEquals(Texture, other.Texture) && Nullable.Equals(Color, other.Color);
    /// <inheritdoc/>
    public override int GetHashCode() => Texture is null ? Color.GetHashCode() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Texture);
}
