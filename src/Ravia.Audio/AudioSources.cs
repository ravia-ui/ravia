namespace Ravia.Audio;

/// <summary>A local sound-effect clip (file path or <c>file://</c> URI). Embedded/asset clips are not supported yet.</summary>
public readonly struct AudioClipSource : IEquatable<AudioClipSource>
{
    private AudioClipSource(string? localPath) => LocalPath = localPath;

    /// <summary>Absolute local file path, or <c>null</c> when the source is not a local file.</summary>
    public string? LocalPath { get; }

    /// <summary>Creates a source from a local file path.</summary>
    public static AudioClipSource FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new AudioClipSource(path);
    }

    /// <summary>Creates a source from a <c>file://</c> URI; any other scheme yields a source that loads as <see cref="SoundEffectLoadStatus.NotFound"/>.</summary>
    public static AudioClipSource FromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return new AudioClipSource(uri.IsAbsoluteUri && uri.IsFile ? uri.LocalPath : null);
    }

    /// <summary>Returns the local path when the source is a local file.</summary>
    public bool TryGetLocalPath(out string path)
    {
        path = LocalPath ?? string.Empty;
        return LocalPath is not null;
    }

    /// <summary>Validates the source for loading: <see cref="SoundEffectLoadStatus.Loaded"/> when the file exists.</summary>
    public SoundEffectLoadStatus Validate() =>
        LocalPath is null || !File.Exists(LocalPath) ? SoundEffectLoadStatus.NotFound : SoundEffectLoadStatus.Loaded;

    /// <inheritdoc />
    public bool Equals(AudioClipSource other) => string.Equals(LocalPath, other.LocalPath, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AudioClipSource other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => LocalPath is null ? 0 : StringComparer.Ordinal.GetHashCode(LocalPath);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(AudioClipSource left, AudioClipSource right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(AudioClipSource left, AudioClipSource right) => !left.Equals(right);
}

/// <summary>Media for <see cref="IAudioPlayer.OpenAsync"/>: an <c>http(s)</c> stream (HLS, progressive) or a local file.</summary>
public sealed class AudioMediaSource
{
    private AudioMediaSource(Uri uri) => Uri = uri;

    /// <summary>Absolute media URI (<c>https:</c>, <c>http:</c> or <c>file:</c>).</summary>
    public Uri Uri { get; }

    /// <summary><c>true</c> for <c>file:</c> URIs.</summary>
    public bool IsLocalFile => Uri.IsFile;

    /// <summary>Creates a source from an absolute <c>http</c>, <c>https</c> or <c>file</c> URI.</summary>
    /// <exception cref="ArgumentException">The URI is relative or uses another scheme.</exception>
    public static AudioMediaSource FromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !(uri.IsFile || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            throw new ArgumentException("Audio media must be an absolute http(s) or file URI.", nameof(uri));
        }

        return new AudioMediaSource(uri);
    }

    /// <summary>Creates a source from a local file path.</summary>
    public static AudioMediaSource FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new AudioMediaSource(new Uri(Path.GetFullPath(path)));
    }

    /// <inheritdoc />
    public override string ToString() => Uri.ToString();
}
