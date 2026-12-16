using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Ravia.Audio;
using Ravia.Audio.Apple;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (audio rows): Swift ABI parity, Now Playing layout, package boundaries and 0 B hot paths.</summary>
public sealed partial class LaneDW3aBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void AppleAudio_SwiftCdeclExports_MatchCSharpEntryPoints()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.Audio.Apple", "native", "Sources", "RaviaAudioApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Audio.Apple", "AppleAudioNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Contains("ravia_audio_apple_sfx_play", exported);
        Assert.Contains("ravia_audio_apple_capture_start_stream", exported);
        Assert.Contains("ravia_audio_apple_nowplaying_update", exported);
        Assert.All(exported, name => Assert.StartsWith("ravia_audio_apple_", name, StringComparison.Ordinal));
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleAudioNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaAudioApple", AppleAudioNativeMethods.LibraryName);
    }

    [Fact]
    public void AppleAudio_NowPlayingInfoLayout_MatchesSwiftConstants()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swift = File.ReadAllText(Path.Combine(root, "src", "Ravia.Audio.Apple", "native", "Sources", "RaviaAudioApple", "NowPlayingBridge.swift"));
        var layout = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in SwiftLayoutConstRegex().Matches(swift))
        {
            layout[m.Groups[1].Value] = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal(layout["size"], Unsafe.SizeOf<RaviaNowPlayingInfo>());
        Assert.Equal(72, Unsafe.SizeOf<RaviaNowPlayingInfo>());
        string[] fields =
        [
            nameof(RaviaNowPlayingInfo.Title), nameof(RaviaNowPlayingInfo.Artist), nameof(RaviaNowPlayingInfo.Album),
            nameof(RaviaNowPlayingInfo.ArtworkPath), nameof(RaviaNowPlayingInfo.TitleLength), nameof(RaviaNowPlayingInfo.ArtistLength),
            nameof(RaviaNowPlayingInfo.AlbumLength), nameof(RaviaNowPlayingInfo.ArtworkPathLength), nameof(RaviaNowPlayingInfo.DurationSeconds),
            nameof(RaviaNowPlayingInfo.ElapsedSeconds), nameof(RaviaNowPlayingInfo.PlaybackRate), nameof(RaviaNowPlayingInfo.Reserved),
        ];
        Assert.Equal(fields.Length + 1, layout.Count);
        foreach (string field in fields)
        {
            string key = char.ToLowerInvariant(field[0]) + field[1..];
            Assert.Equal(layout[key], (int)Marshal.OffsetOf<RaviaNowPlayingInfo>(field));
        }
    }

    [Fact]
    public void AppleAudio_NativeErrorMapping_AndProbeOrder()
    {
        Assert.Equal(SoundEffectLoadStatus.NotFound, AppleAudioNativeMethods.MapLoadError(-1));
        Assert.Equal(SoundEffectLoadStatus.UnsupportedFormat, AppleAudioNativeMethods.MapLoadError(-2));
        Assert.Equal(SoundEffectLoadStatus.TooLarge, AppleAudioNativeMethods.MapLoadError(-3));
        Assert.Equal(SoundEffectLoadStatus.Failed, AppleAudioNativeMethods.MapLoadError(-4));
        Assert.Equal(Ravia.Bridge.AppPermissionStatus.Granted, AppleAudioNativeMethods.MapPermission(2));
        Assert.Equal(Ravia.Bridge.AppPermissionStatus.Denied, AppleAudioNativeMethods.MapPermission(1));
        Assert.Equal(Ravia.Bridge.AppPermissionStatus.Restricted, AppleAudioNativeMethods.MapPermission(3));
        Assert.Equal(Ravia.Bridge.AppPermissionStatus.Unknown, AppleAudioNativeMethods.MapPermission(0));
        Assert.Equal(AudioCaptureStatus.Unavailable, AppleAudioNativeMethods.MapCaptureError(-2));
        Assert.Equal(AudioCaptureStatus.Failed, AppleAudioNativeMethods.MapCaptureError(-4));

        string[] probes = AppleAudioNativeMethods.GetProbeCandidates("/app");
        Assert.Equal("@rpath/RaviaAudioApple.framework/RaviaAudioApple", probes[0]);
        Assert.Equal(Path.Combine("/app", "RaviaAudioApple.framework", "RaviaAudioApple"), probes[1]);
        Assert.Equal(Path.Combine("/app", "libRaviaAudioApple.dylib"), probes[2]);
    }

    [Fact]
    public void PackageBoundaries_AudioAdapters_PlatformApisOnly_CoreAudioHostFree()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string src = Path.Combine(root, "src");
        string[] audioProjects = Directory.GetFiles(src, "Ravia.Audio*.csproj", SearchOption.AllDirectories);
        Assert.Equal(4, audioProjects.Length);
        foreach (string csproj in audioProjects)
        {
            string text = File.ReadAllText(csproj);
            Assert.DoesNotContain("PackageReference", text, StringComparison.Ordinal);
            Assert.DoesNotMatch("(?i)Include=\"[^\"]*(AndroidX|Media3|ExoPlayer|Microsoft\\.Maui\\.Controls)", text);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.WebView", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Camera", text, StringComparison.Ordinal);
        }

        // No Kotlin/Java side-car for audio: the Android adapter is C# over built-in platform APIs.
        Assert.False(Directory.Exists(Path.Combine(src, "Ravia.Audio.Android", "native")));

        string core = File.ReadAllText(Path.Combine(src, "Ravia.Audio", "Ravia.Audio.csproj"));
        Assert.DoesNotContain("Ravia.Host", core, StringComparison.Ordinal);

        // Ravia core and the desktop host never reference the new optional packages.
        foreach (string project in new[] { "Ravia/Ravia.csproj", "Ravia.Host/Ravia.Host.csproj", "Ravia.Bridge/Ravia.Bridge.csproj" })
        {
            string text = File.ReadAllText(Path.Combine(src, project));
            Assert.DoesNotContain("Ravia.Audio", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.WebView", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Camera", text, StringComparison.Ordinal);
        }

        // The Android sources use no AndroidX / Media3 namespaces.
        foreach (string file in Directory.EnumerateFiles(Path.Combine(src, "Ravia.Audio.Android"), "*.cs"))
        {
            Assert.DoesNotMatch("(?i)(AndroidX|Media3|ExoPlayer)\\.[A-Za-z]", File.ReadAllText(file));
        }
    }

    [Fact]
    public async Task ZeroGc_SoundEffectPlay_120Frames()
    {
        var audio = new InMemoryAudioService(maxPolyphony: 8);
        audio.SoundEffects.VoicePolicy = SoundEffectVoicePolicy.StealOldest;
        string clip = Path.Combine(Path.GetTempPath(), "ravia-zero-gc-" + Guid.NewGuid().ToString("N") + ".wav");
        await File.WriteAllBytesAsync(clip, [0]);
        try
        {
            SoundEffectId id = (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(clip))).Id;
            int played = 0;
            Run(8);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(120);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, delta);
            Assert.Equal(128, played);

            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    played += audio.SoundEffects.Play(id, 0.8f, 1.1f) ? 1 : 0;
                }
            }
        }
        finally
        {
            File.Delete(clip);
        }
    }

    [Fact]
    public unsafe void ZeroGc_CaptureDispatchNotifierAndMeter_120Frames()
    {
        const int Frames = 1024;
        var sink = new NotifyingSink();
        var meter = new AudioLevelMeter();
        long clock = 0;
        int posts = 0;
        using var notifier = new AudioUiNotifier(sink, static _ => { }, a =>
        {
            posts++;
            a();
            return true;
        }, () => clock);
        sink.Notifier = notifier;
        short* data = (short*)NativeMemory.Alloc(Frames * sizeof(short));
        try
        {
            for (int i = 0; i < Frames; i++)
            {
                data[i] = (short)(i % 2 == 0 ? 16000 : -16000);
            }

            float level = 0f;
            Run(8);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(120);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, delta);
            Assert.Equal(128, sink.Buffers);
            Assert.True(level > 0f);
            Assert.True(posts > 1);

            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    clock += 16;
                    _ = AudioCaptureDispatcher.Dispatch(sink, meter, data, Frames, 1, 48_000, AudioSampleFormat.Int16, clock, i);
                    level += meter.Peak + meter.Rms + meter.RmsDecibels * 0f + meter.UpdateCount * 0f;
                }
            }
        }
        finally
        {
            NativeMemory.Free(data);
        }
    }

    [GeneratedRegex("static let ([a-zA-Z]+) = ([0-9]+)")]
    private static partial Regex SwiftLayoutConstRegex();

    private sealed class NotifyingSink : IAudioCaptureSink
    {
        public AudioUiNotifier? Notifier { get; set; }

        public int Buffers { get; private set; }

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            Buffers++;
            _ = Notifier?.Signal();
        }
    }
}
