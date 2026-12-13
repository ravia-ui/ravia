using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.Audio.Apple;

/// <summary>
/// Blittable metadata passed to <c>ravia_audio_apple_nowplaying_update</c>. The layout (72 bytes) is pinned to
/// <c>RaviaNowPlayingInfoLayout</c> in <c>NowPlayingBridge.swift</c> by the Lane D ABI tests.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RaviaNowPlayingInfo
{
    /// <summary>UTF-8 title pointer (offset 0).</summary>
    public nint Title;

    /// <summary>UTF-8 artist pointer (offset 8).</summary>
    public nint Artist;

    /// <summary>UTF-8 album pointer (offset 16).</summary>
    public nint Album;

    /// <summary>UTF-8 artwork file path pointer (offset 24).</summary>
    public nint ArtworkPath;

    /// <summary>Title byte length (offset 32).</summary>
    public int TitleLength;

    /// <summary>Artist byte length (offset 36).</summary>
    public int ArtistLength;

    /// <summary>Album byte length (offset 40).</summary>
    public int AlbumLength;

    /// <summary>Artwork path byte length (offset 44).</summary>
    public int ArtworkPathLength;

    /// <summary>Duration in seconds (offset 48; 0 = live stream).</summary>
    public double DurationSeconds;

    /// <summary>Elapsed seconds (offset 56).</summary>
    public double ElapsedSeconds;

    /// <summary>Playback rate (offset 64).</summary>
    public float PlaybackRate;

    /// <summary>Reserved padding (offset 68).</summary>
    public int Reserved;
}

/// <summary>
/// P/Invoke declarations and the <see cref="NativeLibrary.SetDllImportResolver"/> probe order for
/// <c>RaviaAudioApple.framework</c> (Swift <c>@_cdecl</c> exports; blittable signatures only).
/// </summary>
public static partial class AppleAudioNativeMethods
{
    /// <summary>Logical native library name resolved via <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public const string LibraryName = "RaviaAudioApple";

    /// <summary>Every <c>@_cdecl</c> entry point the C# side binds (kept in sync with the Swift sources by tests).</summary>
    public static readonly string[] EntryPoints =
    [
        "ravia_audio_apple_sfx_create",
        "ravia_audio_apple_sfx_load",
        "ravia_audio_apple_sfx_play",
        "ravia_audio_apple_sfx_active_voices",
        "ravia_audio_apple_sfx_is_engine_running",
        "ravia_audio_apple_sfx_unload",
        "ravia_audio_apple_sfx_stop_all",
        "ravia_audio_apple_sfx_destroy",
        "ravia_audio_apple_player_create",
        "ravia_audio_apple_player_open",
        "ravia_audio_apple_player_play",
        "ravia_audio_apple_player_pause",
        "ravia_audio_apple_player_stop",
        "ravia_audio_apple_player_seek",
        "ravia_audio_apple_player_set_volume",
        "ravia_audio_apple_player_set_rate",
        "ravia_audio_apple_player_set_loop",
        "ravia_audio_apple_player_set_tick_interval",
        "ravia_audio_apple_player_destroy",
        "ravia_audio_apple_session_activate",
        "ravia_audio_apple_session_deactivate",
        "ravia_audio_apple_session_category",
        "ravia_audio_apple_session_current_output",
        "ravia_audio_apple_session_set_observer",
        "ravia_audio_apple_nowplaying_update",
        "ravia_audio_apple_nowplaying_clear",
        "ravia_audio_apple_nowplaying_set_commands",
        "ravia_audio_apple_nowplaying_info_size",
        "ravia_audio_apple_mic_permission_status",
        "ravia_audio_apple_mic_request_permission",
        "ravia_audio_apple_capture_start_stream",
        "ravia_audio_apple_capture_stop",
    ];

    private static int s_resolverRegistered;

    /// <summary>Registers the custom <c>.framework</c>/<c>.dylib</c> resolver once for this assembly.</summary>
    public static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(AppleAudioNativeMethods).Assembly, ResolveNativeLibrary);
        }
    }

    /// <summary>Returns the ordered candidate probe paths used by the resolver.</summary>
    public static string[] GetProbeCandidates(string baseDirectory)
    {
        string baseDir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return
        [
            $"@rpath/{LibraryName}.framework/{LibraryName}",
            Path.Combine(baseDir, $"{LibraryName}.framework", LibraryName),
            Path.Combine(baseDir, $"lib{LibraryName}.dylib"),
            $"lib{LibraryName}.dylib",
        ];
    }

    /// <summary>Maps a negative <c>sfx_load</c> result to <see cref="SoundEffectLoadStatus"/>.</summary>
    public static SoundEffectLoadStatus MapLoadError(int code) => code switch
    {
        -1 => SoundEffectLoadStatus.NotFound,
        -2 => SoundEffectLoadStatus.UnsupportedFormat,
        -3 => SoundEffectLoadStatus.TooLarge,
        _ => SoundEffectLoadStatus.Failed,
    };

    /// <summary>Maps <c>mic_permission_status</c> (0 undetermined, 1 denied, 2 granted, 3 restricted).</summary>
    public static Ravia.Bridge.AppPermissionStatus MapPermission(int code) => code switch
    {
        1 => Ravia.Bridge.AppPermissionStatus.Denied,
        2 => Ravia.Bridge.AppPermissionStatus.Granted,
        3 => Ravia.Bridge.AppPermissionStatus.Restricted,
        _ => Ravia.Bridge.AppPermissionStatus.Unknown,
    };

    /// <summary>Maps a negative <c>capture_start_stream</c> code to <see cref="AudioCaptureStatus"/>.</summary>
    public static AudioCaptureStatus MapCaptureError(int code) => code == -2 ? AudioCaptureStatus.Unavailable : AudioCaptureStatus.Failed;

    /// <summary>True when the framework can be loaded on this machine.</summary>
    [ExcludeFromCodeCoverage]
    public static bool IsNativeLibraryAvailable()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            return false;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], out nint handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
        }

        return false;
    }

    [ExcludeFromCodeCoverage]
    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
            {
                return handle;
            }
        }

        return 0;
    }

    // ---- Sound effects ----
    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_create")]
    internal static partial ulong SfxCreate(int maxVoices, int idleTimeoutMs);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_load")]
    internal static unsafe partial int SfxLoad(ulong handle, byte* path, int length);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_play")]
    internal static partial int SfxPlay(ulong handle, int clip, float volume, float rate, int steal);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_active_voices")]
    internal static partial int SfxActiveVoices(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_is_engine_running")]
    internal static partial int SfxIsEngineRunning(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_unload")]
    internal static partial void SfxUnload(ulong handle, int clip);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_stop_all")]
    internal static partial void SfxStopAll(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_sfx_destroy")]
    internal static partial void SfxDestroy(ulong handle);

    // ---- Streaming player ----
    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_create")]
    internal static partial ulong PlayerCreate(nint eventCallback, nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_open")]
    internal static unsafe partial int PlayerOpen(ulong handle, byte* url, int length, int isFile);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_play")]
    internal static partial void PlayerPlay(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_pause")]
    internal static partial void PlayerPause(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_stop")]
    internal static partial void PlayerStop(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_seek")]
    internal static partial void PlayerSeek(ulong handle, double seconds);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_set_volume")]
    internal static partial void PlayerSetVolume(ulong handle, float volume);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_set_rate")]
    internal static partial void PlayerSetRate(ulong handle, float rate);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_set_loop")]
    internal static partial void PlayerSetLoop(ulong handle, int loop);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_set_tick_interval")]
    internal static partial void PlayerSetTickInterval(ulong handle, int milliseconds);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_player_destroy")]
    internal static partial void PlayerDestroy(ulong handle);

    // ---- Session ----
    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_session_activate")]
    internal static partial int SessionActivate(int category, int options);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_session_deactivate")]
    internal static partial int SessionDeactivate();

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_session_category")]
    internal static partial int SessionCategory();

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_session_current_output")]
    internal static partial int SessionCurrentOutput();

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_session_set_observer")]
    internal static partial void SessionSetObserver(nint callback, nint userData);

    // ---- Now Playing ----
    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_nowplaying_update")]
    internal static unsafe partial int NowPlayingUpdate(RaviaNowPlayingInfo* info);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_nowplaying_clear")]
    internal static partial void NowPlayingClear();

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_nowplaying_set_commands")]
    internal static partial void NowPlayingSetCommands(int mask, nint callback, nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_nowplaying_info_size")]
    internal static partial int NowPlayingInfoSize();

    // ---- Microphone ----
    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_mic_permission_status")]
    internal static partial int MicPermissionStatus();

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_mic_request_permission")]
    internal static partial void MicRequestPermission(nint callback, nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_capture_start_stream")]
    internal static unsafe partial ulong CaptureStartStream(
        int sampleRate,
        int channels,
        int format,
        int bufferFrames,
        nint pcmCallback,
        nint stateCallback,
        nint userData,
        int* actualRate);

    [LibraryImport(LibraryName, EntryPoint = "ravia_audio_apple_capture_stop")]
    internal static partial void CaptureStop(ulong handle);
}
