using Ravia.Bridge;
using Ravia.Video;

namespace Ravia.Samples.M3b;

/// <summary>
/// Root component for the M3b <c>&lt;Video&gt;</c> and <c>&lt;NativeHost&gt;</c> DRM underlay showcase.
/// </summary>
public sealed partial class App : RaviaComponent
{
    private static readonly FileFilter[] s_videoFileFilters =
    [
        new FileFilter("Video Files", ["mp4", "mov", "m4v", "ts", "3gp"]),
    ];

    private readonly VideoController _controller = new();
    private readonly string _mp4Path;
    private readonly bool _initialPlaying;
    private string _source;
    private string _modeLabel;
    private string? _lastOpenedDirectory;
    private bool _isOpeningFile;
    private bool _drmProtected;
    private bool _customControls;

    /// <summary>Creates the M3b showcase component.</summary>
    public App(string? initialSource = null, bool initialPlaying = true)
    {
        _initialPlaying = initialPlaying;
        _mp4Path = ResolveSampleClipPath();
        if (!string.IsNullOrWhiteSpace(initialSource))
        {
            bool isUri = initialSource.Contains("://", StringComparison.Ordinal);
            _source = isUri ? initialSource : Path.GetFullPath(initialSource);
            _modeLabel = FormatModeLabel(_source, _mp4Path);
            if (!isUri)
            {
                _lastOpenedDirectory = Path.GetDirectoryName(_source);
            }
        }
        else if (File.Exists(_mp4Path))
        {
            _source = _mp4Path;
            _modeLabel = "Hardware H.264 MP4";
        }
        else
        {
            _source = "synthetic://nv12";
            _modeLabel = "Synthetic NV12";
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Bridge.MenuBar.IsSupported)
        {
            Bridge.MenuBar.SetMenus([
                new MenuSection("File", [
                    MenuItem.Action("file.open-video", "Open Video...", OpenVideoFile, new MenuKeyEquivalent("o")),
                ]),
            ]);
        }
    }

    /// <inheritdoc />
    protected override void OnUnhandledAsyncException(Exception exception)
    {
        _modeLabel = "Dialog Error";
        StateHasChanged();
    }

    private static string FormatModeLabel(string source, string sampleClipPath)
    {
        if (source.Contains("p010", StringComparison.OrdinalIgnoreCase))
        {
            return "Synthetic P010 HDR10";
        }

        if (source.StartsWith("synthetic://", StringComparison.OrdinalIgnoreCase))
        {
            return "Synthetic NV12";
        }

        if (string.Equals(source, sampleClipPath, StringComparison.Ordinal))
        {
            return "Hardware H.264 MP4";
        }

        string fileName = Path.GetFileName(source);
        return string.IsNullOrWhiteSpace(fileName) ? "Local Video" : fileName;
    }

    private static string ResolveSampleClipPath()
    {
        string nextToExe = Path.Combine(AppContext.BaseDirectory, "Assets", "sample-clip.mp4");
        if (File.Exists(nextToExe))
        {
            return nextToExe;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "samples", "Ravia.Samples.M3b", "Assets", "sample-clip.mp4");
    }

    private void OpenVideoFile()
    {
        if (_isOpeningFile || !Bridge.FileDialog.IsSupported)
        {
            return;
        }

        _isOpeningFile = true;
        RunAsync(async () =>
        {
            try
            {
                string? defaultDir = !string.IsNullOrWhiteSpace(_lastOpenedDirectory) && Directory.Exists(_lastOpenedDirectory)
                    ? _lastOpenedDirectory
                    : Path.GetDirectoryName(_mp4Path);

                FileDialogResult result = await Bridge.FileDialog.OpenAsync(new OpenFileDialogOptions(
                    Title: "Open Video File",
                    DefaultDirectory: defaultDir,
                    Filters: s_videoFileFilters));

                if (!result.IsCancelled && !string.IsNullOrWhiteSpace(result.FirstPath))
                {
                    LoadLocalVideoFile(result.FirstPath);
                }
            }
            finally
            {
                _isOpeningFile = false;
            }
        });
    }

    private void LoadLocalVideoFile(string path)
    {
        if (!File.Exists(path))
        {
            _modeLabel = "File Not Found";
            StateHasChanged();
            return;
        }

        _lastOpenedDirectory = Path.GetDirectoryName(path);
        bool sameSource = string.Equals(_source, path, StringComparison.Ordinal);
        _source = path;
        _modeLabel = FormatModeLabel(path, _mp4Path);
        if (sameSource)
        {
            _controller.Seek(0.0);
        }

        _controller.Play();
        StateHasChanged();
    }

    private void SelectHardwareMp4()
    {
        _source = File.Exists(_mp4Path) ? _mp4Path : "synthetic://nv12";
        _modeLabel = File.Exists(_mp4Path) ? "Hardware H.264 MP4" : "Synthetic NV12";
        _controller.Play();
        StateHasChanged();
    }

    private void SelectSyntheticNv12()
    {
        _source = "synthetic://nv12";
        _modeLabel = "Synthetic NV12";
        _controller.Play();
        StateHasChanged();
    }

    private void SelectSyntheticP010()
    {
        _source = "synthetic://p010";
        _modeLabel = "Synthetic P010 HDR10";
        _controller.Play();
        StateHasChanged();
    }

    private void ToggleDrmMode()
    {
        _drmProtected = !_drmProtected;
        StateHasChanged();
    }

    private void ToggleControlsMode()
    {
        _customControls = !_customControls;
        StateHasChanged();
    }
}
