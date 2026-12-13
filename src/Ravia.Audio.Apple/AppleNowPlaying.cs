using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Audio.Apple;

/// <summary>
/// <c>MPNowPlayingInfoCenter</c> + <c>MPRemoteCommandCenter</c> (iOS lock screen / Control Center, macOS Now Playing menu and
/// media keys). Metadata travels as one blittable <see cref="RaviaNowPlayingInfo"/>; commands arrive on the main thread.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class AppleNowPlaying : INowPlaying, IDisposable
{
    private readonly AppleAudioService _owner;
    private GCHandle _self;
    private RemoteCommands _commands;

    public AppleNowPlaying(AppleAudioService owner)
    {
        _owner = owner;
        _self = GCHandle.Alloc(this);
    }

    public event Action<RemoteCommandEvent>? CommandReceived;

    public bool IsSupported => true;

    public RemoteCommands EnabledCommands
    {
        get => _commands;
        set
        {
            _commands = value;
            _owner.MainThread.CaptureCurrentContext();
            AppleAudioNativeMethods.NowPlayingSetCommands(
                (int)value,
                value == RemoteCommands.None ? 0 : (nint)(delegate* unmanaged[Cdecl]<nint, int, double, double, void>)&OnCommand,
                GCHandle.ToIntPtr(_self));
        }
    }

    public void Update(in NowPlayingInfo info)
    {
        byte[] title = Utf8(info.Title);
        byte[] artist = Utf8(info.Artist);
        byte[] album = Utf8(info.Album);
        byte[] artwork = Utf8(info.ArtworkPath);
        fixed (byte* t = title)
        fixed (byte* ar = artist)
        fixed (byte* al = album)
        fixed (byte* aw = artwork)
        {
            var native = new RaviaNowPlayingInfo
            {
                Title = (nint)t,
                Artist = (nint)ar,
                Album = (nint)al,
                ArtworkPath = (nint)aw,
                TitleLength = title.Length,
                ArtistLength = artist.Length,
                AlbumLength = album.Length,
                ArtworkPathLength = artwork.Length,
                DurationSeconds = info.DurationSeconds,
                ElapsedSeconds = info.ElapsedSeconds,
                PlaybackRate = info.PlaybackRate,
            };
            _ = AppleAudioNativeMethods.NowPlayingUpdate(&native);
        }
    }

    public void Clear() => AppleAudioNativeMethods.NowPlayingClear();

    public void Dispose()
    {
        AppleAudioNativeMethods.NowPlayingSetCommands(0, 0, 0);
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    private static byte[] Utf8(string? value) => string.IsNullOrEmpty(value) ? [] : Encoding.UTF8.GetBytes(value);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCommand(nint userData, int command, double position, double interval)
    {
        try
        {
            if (userData == 0 || GCHandle.FromIntPtr(userData).Target is not AppleNowPlaying self)
            {
                return;
            }

            self.CommandReceived?.Invoke(new RemoteCommandEvent((RemoteCommands)command, position, interval));
            self._owner.MainThread.RequestFrame();
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary (app handlers run inside this callback).
        }
    }
}
