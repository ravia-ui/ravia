using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;
using Xunit.Sdk;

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

/// <summary>Theory data that needs ASTC textures: it is skipped unless the operating system reports Arm64, as on Apple silicon.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class AstcDataAttribute : DataAttribute
{
    private readonly object[] _data;

    /// <summary>Creates one row.</summary>
    public AstcDataAttribute(params object[] data)
    {
        _data = data;
        if (RuntimeInformation.OSArchitecture != Architecture.Arm64) Skip = "Needs ASTC textures: runs only where the operating system is Arm64 (Apple silicon).";
    }

    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}

internal static class MacOsGolden
{
    public const string SkipReason = "three.js r186 goldens were rendered by Chrome WebGPU on macOS/Metal; macOS only.";
}
