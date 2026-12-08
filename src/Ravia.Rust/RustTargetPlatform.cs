namespace Ravia.Rust;

/// <summary>
/// Target OS family used by <see cref="RustNativeLibraryResolver"/> to select native library probe paths.
/// </summary>
public enum RustTargetPlatform
{
    /// <summary>macOS desktop (<c>.dylib</c> / <c>.framework</c>).</summary>
    MacOs = 0,

    /// <summary>iOS device or simulator (<c>@rpath/&lt;Framework&gt;.framework/&lt;Framework&gt;</c>).</summary>
    Ios = 1,

    /// <summary>Android (<c>lib&lt;name&gt;.so</c>).</summary>
    Android = 2,

    /// <summary>Linux desktop (<c>lib&lt;name&gt;.so</c>).</summary>
    Linux = 3,

    /// <summary>Windows desktop (<c>&lt;name&gt;.dll</c>).</summary>
    Windows = 4,
}
