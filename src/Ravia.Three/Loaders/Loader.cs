// Ported from three.js r186 (src/loaders/Loader.js), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: no LoadingManager, crossOrigin, withCredentials or request headers (the injected IImageFetcher owns the
// network policy); `path` prefixes relative string locations.
namespace Ravia.Three;

/// <summary>Base class for loaders (three.js <c>Loader</c>).</summary>
public abstract class Loader
{
    /// <summary>The base path prepended to relative string locations (three.js <c>path</c>, default empty).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Sets <see cref="Path"/> and returns this loader (three.js <c>setPath</c>).</summary>
    /// <param name="path">The base path.</param>
    /// <returns>This loader.</returns>
    public Loader SetPath(string path)
    {
        Path = path ?? string.Empty;
        return this;
    }

    /// <summary>
    /// Resolves a string location (plan F2b D7): <c>http(s)://</c> → URI, <c>file://</c> or an absolute path → file;
    /// a relative path is combined with <see cref="Path"/> once (three.js <c>path + url</c>) and classified again; a
    /// still-relative result is a file path, read relative to the working directory, then the app base directory.
    /// <c>asset://</c> strings are not resolved at run time.
    /// </summary>
    /// <param name="url">The location.</param>
    /// <returns>The image source.</returns>
    /// <exception cref="ArgumentException">The location is empty, an <c>asset://</c> string or a relative path without a base path.</exception>
    protected ImageSource Resolve(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (Classify(url, nameof(url)) is { } direct)
        {
            return direct;
        }

        if (Path.Length == 0)
        {
            throw new ArgumentException(
                $"'{url}' is not an http(s)://, file:// or absolute location (set Path, or pass an ImageSource).", nameof(url));
        }

        string combined = Path.EndsWith('/') ? Path + url : Path + "/" + url;
        return Classify(combined, nameof(url)) ?? ImageSource.FromFile(combined);
    }

    /// <summary>Classifies an absolute location; <see langword="null"/> for a relative one.</summary>
    private static ImageSource? Classify(string location, string paramName)
    {
        if (location.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "asset:// strings are not resolved at run time; use ImageSource.FromEmbedded(assembly, logicalName).", paramName);
        }

        if (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            location.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return ImageSource.FromUri(location);
        }

        if (location.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || System.IO.Path.IsPathRooted(location))
        {
            return ImageSource.FromFile(location);
        }

        // Not `cond ? FromFile(..) : null`: ImageSource converts implicitly from string, so that null would become None.
        return default(ImageSource?);
    }
}
