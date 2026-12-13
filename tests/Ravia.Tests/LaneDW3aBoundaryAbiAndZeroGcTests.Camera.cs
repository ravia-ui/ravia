using System.Text;
using System.Text.RegularExpressions;
using Ravia.Camera.Apple;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (camera rows): Swift / Kotlin ABI parity and camera package boundaries.</summary>
public sealed partial class LaneDW3aBoundaryAbiAndZeroGcTests
{
    /// <summary>Test-only Swift export used by the plugin pipeline tests; never imported by the adapter.</summary>
    private const string AppleCameraStreamTestExport = "ravia_camera_apple_stream_test";

    [Fact]
    public void AppleCamera_SwiftCdeclExports_MatchCSharpEntryPoints()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.Camera.Apple", "native", "Sources", "RaviaCameraApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        Assert.True(exported.Remove(AppleCameraStreamTestExport));
        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Apple", "AppleCameraNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Contains("ravia_camera_apple_capture_photo", exported);
        Assert.Contains("ravia_camera_apple_start_recording", exported);
        Assert.Contains("ravia_camera_apple_copy_devices", exported);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleCameraNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaCameraApple", AppleCameraNativeMethods.LibraryName);
    }

    [Fact]
    public void AndroidCamera_KotlinJvmStaticSignatures_MatchAndroidCameraJniTable()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string kotlinDir = Path.Combine(root, "src", "Ravia.Camera.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "camera");
        var kotlin = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(kotlinDir, "*.kt"))
        {
            string text = File.ReadAllText(file);
            Match obj = KotlinObjectRegex().Match(text);
            if (!obj.Success)
            {
                continue;
            }

            string cls = "dev/raviaui/camera/" + obj.Groups[1].Value;
            foreach (Match m in KotlinJvmStaticRegex().Matches(text))
            {
                _ = kotlin.Add(cls + "#" + m.Groups[1].Value + "#" + JniDescriptor(m.Groups[2].Value, m.Groups[3].Value));
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Android", "AndroidCameraJni.cs"));
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in JniClassConstRegex().Matches(cs))
        {
            classes[m.Groups[1].Value] = m.Groups[2].Value;
        }

        int checkedCount = 0;
        foreach (Match m in JniMethodRegex().Matches(cs))
        {
            string key = classes[m.Groups[1].Value] + "#" + m.Groups[2].Value + "#" + m.Groups[3].Value;
            Assert.True(kotlin.Contains(key), $"AndroidCameraJni entry has no matching Kotlin @JvmStatic: {key}");
            checkedCount++;
        }

        Assert.Equal(9, checkedCount);

        // Every JNI string literal in the adapter goes through AndroidCameraJni (no stray hand-written signatures).
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Ravia.Camera.Android"), "AndroidCamera*.cs"))
        {
            if (!file.EndsWith("AndroidCameraJni.cs", StringComparison.Ordinal))
            {
                Assert.DoesNotMatch("GetStaticMethodID\\([^,]+,\\s*\"", File.ReadAllText(file));
            }
        }

        // Message codes and consumer keep rules stay aligned with the facade.
        string facade = File.ReadAllText(Path.Combine(kotlinDir, "RaviaCameraFacade.kt"));
        Assert.Contains("const val MSG_PHOTO_RESULT = 5", facade, StringComparison.Ordinal);
        Assert.Contains("const val MSG_RECORDING_RESULT = 6", facade, StringComparison.Ordinal);
        string rules = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Android", "native", "consumer-rules.pro"));
        foreach (string cls in classes.Values)
        {
            Assert.Contains(cls.Replace('/', '.'), rules, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PackageBoundaries_CameraAdapters_NoMedia3CameraXAndroidXOrMauiControls()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        foreach (string csproj in Directory.EnumerateFiles(Path.Combine(root, "src"), "Ravia.Camera*.csproj", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(csproj);
            Assert.DoesNotMatch("Include=\"[^\"]*(Media3|Camera\\.Camera|AndroidX|Microsoft\\.Maui\\.Controls)", text);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", text, StringComparison.Ordinal);
        }

        string core = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera", "Ravia.Camera.csproj"));
        Assert.DoesNotContain("PackageReference", core, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Host.", core, StringComparison.Ordinal);

        string gradle = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Android", "native", "build.gradle.kts"));
        Assert.DoesNotContain("androidx.camera", gradle, StringComparison.Ordinal);
        Assert.DoesNotContain("media3", gradle, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("(?m)^\\s*implementation\\(", gradle);
    }

    private static string JniDescriptor(string parameters, string returnType)
    {
        var sb = new StringBuilder("(");
        foreach (string raw in parameters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = raw.IndexOf(':', StringComparison.Ordinal);
            _ = sb.Append(JniType(raw[(colon + 1)..].Trim()));
        }

        return sb.Append(')').Append(returnType.Length == 0 ? "V" : JniType(returnType)).ToString();
    }

    private static string JniType(string kotlinType) => kotlinType.TrimEnd('?') switch
    {
        "Int" => "I",
        "Long" => "J",
        "Boolean" => "Z",
        "Unit" => "V",
        "String" => "Ljava/lang/String;",
        "Context" => "Landroid/content/Context;",
        "Surface" => "Landroid/view/Surface;",
        "Handler.Callback" => "Landroid/os/Handler$Callback;",
        string other => throw new InvalidOperationException("Unmapped Kotlin JNI type: " + other),
    };

    [GeneratedRegex("(?m)^object\\s+(\\w+)")]
    private static partial Regex KotlinObjectRegex();

    [GeneratedRegex("@JvmStatic\\s+(?:@\\w+(?:\\([^)]*\\))?\\s+)*fun\\s+(\\w+)\\s*\\(([^)]*)\\)\\s*(?::\\s*([\\w.?]+))?")]
    private static partial Regex KotlinJvmStaticRegex();

    [GeneratedRegex("const string (\\w+)Class = \"([^\"]+)\";")]
    private static partial Regex JniClassConstRegex();

    [GeneratedRegex("new\\((\\w+)Class, \"(\\w+)\", \"([^\"]+)\"\\)")]
    private static partial Regex JniMethodRegex();
}
