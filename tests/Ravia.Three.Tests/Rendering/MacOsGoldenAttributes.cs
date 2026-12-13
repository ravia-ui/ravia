using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>A <see cref="FactAttribute"/> that is skipped (not passed) off macOS, where no r186 goldens apply.</summary>
public sealed class MacOsGoldenFactAttribute : FactAttribute
{
    /// <summary>Sets <see cref="FactAttribute.Skip"/> when the test host isn't macOS.</summary>
    public MacOsGoldenFactAttribute()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Skip = MacOsGolden.SkipReason;
        }
    }
}

/// <summary>A <see cref="TheoryAttribute"/> that is skipped (not passed) off macOS, where no r186 goldens apply.</summary>
public sealed class MacOsGoldenTheoryAttribute : TheoryAttribute
{
    /// <summary>Sets <see cref="FactAttribute.Skip"/> when the test host isn't macOS.</summary>
    public MacOsGoldenTheoryAttribute()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Skip = MacOsGolden.SkipReason;
        }
    }
}

internal static class MacOsGolden
{
    public const string SkipReason = "three.js r186 goldens were rendered by Chrome WebGPU on macOS/Metal; macOS only.";
}
