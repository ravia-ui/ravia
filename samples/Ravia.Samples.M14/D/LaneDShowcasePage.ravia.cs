using System.Runtime.InteropServices;
using System.Text;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Maps;

namespace Ravia.Samples.M14.D;

/// <summary>
/// Interactive <c>M14</c> Wave 7A/7B (<c>D7a</c>/<c>D7b</c>) Lane D showcase exercising
/// <see cref="RaviaRendererSelector"/> across all 7 startup scenarios, CLI <c>--renderer=</c>
/// policy resolution and <see cref="RaviaRendererFailureFormatter"/> previews, a live detached
/// <see cref="MacOsCpuBitmapPresenter"/> on macOS, and CPU service degradation for
/// <c>&lt;Video&gt;</c> (standard/DRM/custom fallback) and 2D <c>&lt;MapView&gt;</c>.
/// </summary>
public unsafe partial class LaneDShowcasePage : RaviaComponent, IDisposable
{
    private const uint ProbeWidth = 256u;
    private const uint ProbeHeight = 144u;
    private const uint ExtraStridePaddingBytes = 64u;

    private static readonly string?[] s_envOverrides = [null, "software", "system-software", "hardware"];
    private static readonly string?[] s_cliFlags =
        [null, "--renderer=auto", "--renderer=hardware", "--renderer=software", "--renderer=system-software", "--renderer=bogus"];

    private int _selectedScenario = 1;
    private RaviaRendererMode _requestedMode = RaviaRendererMode.Auto;
    private int _envOverrideIndex;
    private int _cliFlagIndex;
    private bool _softwareCompiled = true;
    private bool _videoDrmProtected;
    private bool _videoCustomFallback;
    private readonly ProceduralMapTileSource _proceduralTiles = new(darkTheme: true);
    private RaviaRendererSelectionReport? _lastReport;
    private string _secondarySummary = "Secondary window: press Simulate Secondary after a successful primary selection.";

    private RaviaCpuPixelFormat _presenterFormat = RaviaCpuPixelFormat.Bgra8Premul;
    private float _presenterDpi = 2f;
    private bool _usePaddedStride;
    private uint _presenterGeneration;
    private long _lastSteadyStateGcBytes;
    private RaviaStatus _lastPresentStatus = RaviaStatus.Ok;
    private MacOsCpuBitmapPresenter? _detachedPresenter;
    private byte* _sampleBuffer;
    private nuint _sampleBufferCapacity;
    private readonly byte[] _previewRgba = new byte[ProbeWidth * ProbeHeight * 4u];
    private ImageSource _presenterPreviewImage;
    private bool _disposed;

    /// <summary>Initializes the Lane D showcase and runs initial startup-policy and presenter probes.</summary>
    public LaneDShowcasePage()
    {
        RunSelectedScenario();
        if (OperatingSystem.IsMacOS())
        {
            _detachedPresenter = MacOsCpuBitmapPresenter.CreateDetached(ProbeWidth, ProbeHeight, _presenterDpi);
            PresentSampleFrameCore();
        }
    }

    private string StatusSummary => _lastReport is { } r
        ? $"Status: D7b Active · Scenario S{_selectedScenario} · Backend={r.Result.RendererInfo.ActiveBackend} · WgpuProbed={r.Result.WgpuProbed}"
        : "Status: D7b Ready";

    private string AttemptCountSummary => _lastReport is { } r
        ? $"Attempts: {r.Result.TotalAttempts}/{RaviaRendererSelector.MaxTotalAttempts}"
        : "Attempts: 0/8";

    private string ModeButtonLabel => $"Mode: {_requestedMode}";

    private string EnvButtonLabel => $"Env: {s_envOverrides[_envOverrideIndex] ?? "unset"}";

    private string CompiledButtonLabel => _softwareCompiled ? "SW Compiled: On" : "SW Compiled: Off";

    private string FormatButtonLabel => $"Format: {_presenterFormat}";

    private string DpiButtonLabel => _presenterDpi > 1.5f ? "DPI: 2x" : "DPI: 1x";

    private string StrideButtonLabel => _usePaddedStride ? "Stride: +64B" : "Stride: Tight";

    private string CliFlagButtonLabel => $"CLI: {s_cliFlags[_cliFlagIndex] ?? "none"}";

    private string VideoDrmButtonLabel => _videoDrmProtected ? "Video: DRM" : "Video: Standard";

    private string VideoFallbackButtonLabel => _videoCustomFallback ? "Fallback: Custom" : "Fallback: Default";

    private string VideoLabSummary => _videoDrmProtected
        ? "Protected DRM clip — skips OpenVideo & never reads back pixels on CPU"
        : "Standard clip — skips GPU YUV allocation & keeps 0 idle frames on CPU";

    private string CliPolicySummary
    {
        get
        {
            string? cliFlag = s_cliFlags[_cliFlagIndex];
            string[] cliArgs = cliFlag is null ? Array.Empty<string>() : [cliFlag];
            RaviaRendererResolution res = RaviaRendererCli.ResolvePolicy(
                _requestedMode,
                cliArgs,
                s_envOverrides[_envOverrideIndex]);
            return $"Effective={res.EffectiveMode} · Source={res.Source} · PreferSysSW={res.PreferSystemSoftwareAdapter} · IgnoredEnv={res.IgnoredEnvironmentOverride}";
        }
    }

    private string FailureDialogPreviewSummary
    {
        get
        {
            if (_lastReport is { } report && !report.Result.Succeeded && report.Result.Failure is { } fail)
            {
                RaviaRendererAttemptRecord[] arr = report.Attempts is RaviaRendererAttemptRecord[] a ? a : [.. report.Attempts];
                RaviaRendererFailureMessage msg = RaviaRendererFailureFormatter.Format(in fail, arr);
                return $"Dialog [{msg.Title}] · {msg.Remediation}";
            }

            var sampleFailure = new RaviaRendererFailureInfo(
                RequestedMode: _requestedMode,
                FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
                StatusCode: (uint)RaviaStatus.GpuInitFailed,
                AttemptCount: 3,
                Summary: "Preview: all permitted GPU and CPU backends failed.");
            RaviaRendererFailureMessage preview = RaviaRendererFailureFormatter.Format(
                in sampleFailure,
                ReadOnlySpan<RaviaRendererAttemptRecord>.Empty);
            return $"Dialog Preview (select S7 Fail for live trace) · {preview.Remediation}";
        }
    }

    private string SelectionResultSummary
    {
        get
        {
            if (_lastReport is not { } report)
            {
                return "No selection run yet.";
            }

            RaviaRendererSelectionResult res = report.Result;
            if (res.Succeeded)
            {
                return $"OK · Backend={res.RendererInfo.ActiveBackend} · WgpuInit={res.RendererInfo.WgpuInitialized} · LastFail={res.RendererInfo.LastFailureStage} · Adapter={res.RendererInfo.AdapterName ?? "none"}";
            }

            RaviaRendererFailureInfo fail = res.Failure!.Value;
            return $"FAILED · Stage={fail.FailureStage} · Status={(RaviaStatus)fail.StatusCode} · {fail.Summary}";
        }
    }

    private string AttemptTraceSummary
    {
        get
        {
            if (_lastReport is not { } report || report.Attempts.Count == 0)
            {
                return "Trace: none";
            }

            var sb = new StringBuilder(128);
            sb.Append("Trace: ");
            for (int i = 0; i < report.Attempts.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(" -> ");
                }

                RaviaRendererAttemptRecord rec = report.Attempts[i];
                sb.Append('#');
                sb.Append(rec.AttemptIndex);
                sb.Append(' ');
                sb.Append(rec.BackendKind);
                sb.Append(rec.Succeeded ? "(Ok)" : $"({rec.FailureStage})");
            }

            return sb.ToString();
        }
    }

    private string SecondarySummary => _secondarySummary;

    private string PresenterTelemetrySummary
    {
        get
        {
            if (_detachedPresenter is { } p && !p.IsDisposed)
            {
                return $"CALayer {p.PresentedWidth}x{p.PresentedHeight} @ {p.DpiScale:0.#}x · Pref={p.PreferredPixelFormat} · PresentCount={p.PresentCount} · Gen={p.LastGeneration} · Status={_lastPresentStatus}";
            }

            return $"Non-macOS host · Preferred={RaviaCpuPixelFormat.Bgra8Premul} · Format={_presenterFormat} · DPI={_presenterDpi:0.#}x";
        }
    }

    private string PresenterGcSummary =>
        $"Steady-state Present GC delta: {_lastSteadyStateGcBytes} B · Stride={(_usePaddedStride ? ProbeWidth * 4u + ExtraStridePaddingBytes : ProbeWidth * 4u)} B/row";

    private void SelectScenario1() => SelectScenario(1);
    private void SelectScenario2() => SelectScenario(2);
    private void SelectScenario3() => SelectScenario(3);
    private void SelectScenario4() => SelectScenario(4);
    private void SelectScenario5() => SelectScenario(5);
    private void SelectScenario6() => SelectScenario(6);
    private void SelectScenario7() => SelectScenario(7);

    private void SelectScenario(int scenario)
    {
        _selectedScenario = scenario;
        RunSelectedScenario();
        StateHasChanged();
    }

    private void CycleRequestedMode()
    {
        _requestedMode = _requestedMode switch
        {
            RaviaRendererMode.Auto => RaviaRendererMode.HardwareOnly,
            RaviaRendererMode.HardwareOnly => RaviaRendererMode.SoftwareOnly,
            _ => RaviaRendererMode.Auto,
        };
        RunSelectedScenario();
        StateHasChanged();
    }

    private void CycleEnvironmentOverride()
    {
        _envOverrideIndex = (_envOverrideIndex + 1) % s_envOverrides.Length;
        RunSelectedScenario();
        StateHasChanged();
    }

    private void ToggleSoftwareCompiled()
    {
        _softwareCompiled = !_softwareCompiled;
        RunSelectedScenario();
        StateHasChanged();
    }

    private void SimulateSecondaryWindow()
    {
        if (_lastReport is not { } report || !report.Result.Succeeded)
        {
            _secondarySummary = "Secondary window: primary selection failed; cannot inherit backend.";
            StateHasChanged();
            return;
        }

        IRendererStartupProbe probe = CreateScenarioProbe(_selectedScenario, _softwareCompiled);
        RaviaRendererSelectionResult primary = report.Result;
        RaviaRendererSelectionRequest secondaryReq =
            RaviaRendererSelectionRequest.CreateForSecondaryWindow(in primary, 800u, 600u, dpiScale: 2f);
        RaviaRendererSelectionReport secondaryReport = RaviaRendererSelector.SelectWithReport(probe, in secondaryReq);
        _secondarySummary = secondaryReport.Result.Succeeded
            ? $"Secondary OK: Inherited={secondaryReport.Result.RendererInfo.ActiveBackend} · WgpuProbed={secondaryReport.Result.WgpuProbed} · Attempts={secondaryReport.Result.TotalAttempts}"
            : $"Secondary FAILED: Stage={secondaryReport.Result.Failure?.FailureStage} · Attempts={secondaryReport.Result.TotalAttempts}";
        StateHasChanged();
    }

    private void CyclePresenterFormat()
    {
        _presenterFormat = _presenterFormat switch
        {
            RaviaCpuPixelFormat.Bgra8Premul => RaviaCpuPixelFormat.Rgba8Premul,
            RaviaCpuPixelFormat.Rgba8Premul => RaviaCpuPixelFormat.Rgba8Straight,
            _ => RaviaCpuPixelFormat.Bgra8Premul,
        };
        PresentSampleFrameCore();
        StateHasChanged();
    }

    private void TogglePresenterDpi()
    {
        _presenterDpi = _presenterDpi > 1.5f ? 1f : 2f;
        _detachedPresenter?.Resize(ProbeWidth, ProbeHeight, _presenterDpi);
        PresentSampleFrameCore();
        StateHasChanged();
    }

    private void TogglePresenterStride()
    {
        _usePaddedStride = !_usePaddedStride;
        PresentSampleFrameCore();
        StateHasChanged();
    }

    private void PresentSampleFrame()
    {
        PresentSampleFrameCore();
        StateHasChanged();
    }

    private void CycleCliFlag()
    {
        _cliFlagIndex = (_cliFlagIndex + 1) % s_cliFlags.Length;
        RunSelectedScenario();
        StateHasChanged();
    }

    private void ToggleVideoDrm()
    {
        _videoDrmProtected = !_videoDrmProtected;
        StateHasChanged();
    }

    private void ToggleVideoCustomFallback()
    {
        _videoCustomFallback = !_videoCustomFallback;
        StateHasChanged();
    }

    private void RunSelectedScenario()
    {
        IRendererStartupProbe probe = CreateScenarioProbe(_selectedScenario, _softwareCompiled);
        string? cliFlag = s_cliFlags[_cliFlagIndex];
        string[] cliArgs = cliFlag is null ? Array.Empty<string>() : [cliFlag];
        RaviaRendererResolution resolvedPolicy = RaviaRendererCli.ResolvePolicy(
            _requestedMode,
            cliArgs,
            s_envOverrides[_envOverrideIndex]);
        var request = new RaviaRendererSelectionRequest(
            AppRequestedMode: resolvedPolicy.RequestedMode,
            EnvironmentValue: null,
            ForceSystemSoftwareAdapter: resolvedPolicy.PreferSystemSoftwareAdapter,
            PhysicalWidth: 960u,
            PhysicalHeight: 620u,
            DpiScale: 2f,
            MaxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: resolvedPolicy);
        _lastReport = RaviaRendererSelector.SelectWithReport(probe, in request);
        _secondarySummary = "Secondary window: ready to simulate inheritance from current primary selection.";
    }

    private void PresentSampleFrameCore()
    {
        if (_disposed || _detachedPresenter is null || _detachedPresenter.IsDisposed)
        {
            return;
        }

        uint stride = (ProbeWidth * 4u) + (_usePaddedStride ? ExtraStridePaddingBytes : 0u);
        nuint totalBytes = (nuint)((ulong)ProbeHeight * stride);
        EnsureSampleBuffer(totalBytes);
        FillSamplePattern(stride, _presenterFormat, ++_presenterGeneration);

        var view = new RaviaCpuPixelBufferView(
            dataPtr: (nint)_sampleBuffer,
            byteLength: totalBytes,
            width: ProbeWidth,
            height: ProbeHeight,
            strideBytes: stride,
            pixelFormat: _presenterFormat,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: _presenterGeneration);

        // Warm 1 present then measure steady-state Present GC delta.
        _lastPresentStatus = _detachedPresenter.Present(in view, _presenterDpi);
        long before = GC.GetAllocatedBytesForCurrentThread();
        _lastPresentStatus = _detachedPresenter.Present(in view, _presenterDpi);
        _lastSteadyStateGcBytes = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before);

        if (_lastPresentStatus == RaviaStatus.Ok)
        {
            UpdatePreviewImage(stride, _presenterFormat, _presenterGeneration);
        }
    }

    private void UpdatePreviewImage(uint strideBytes, RaviaCpuPixelFormat format, uint generation)
    {
        for (uint y = 0; y < ProbeHeight; y++)
        {
            byte* srcRow = _sampleBuffer + ((nuint)y * strideBytes);
            int dstRowOffset = (int)(y * ProbeWidth * 4u);
            for (uint x = 0; x < ProbeWidth; x++)
            {
                byte* px = srcRow + (x * 4u);
                int dst = dstRowOffset + (int)(x * 4u);
                if (format == RaviaCpuPixelFormat.Bgra8Premul)
                {
                    _previewRgba[dst] = px[2];
                    _previewRgba[dst + 1] = px[1];
                    _previewRgba[dst + 2] = px[0];
                    _previewRgba[dst + 3] = px[3];
                }
                else
                {
                    _previewRgba[dst] = px[0];
                    _previewRgba[dst + 1] = px[1];
                    _previewRgba[dst + 2] = px[2];
                    _previewRgba[dst + 3] = px[3];
                }
            }
        }

        using RaviaEncodedImage encoded = RaviaOffscreenRenderer.EncodePng(_previewRgba, ProbeWidth, ProbeHeight);
        byte[] pngBytes = encoded.AsSpan().ToArray();
        _presenterPreviewImage = ImageSource.FromBytes($"m14-lane-d-preview-{generation}", pngBytes);
    }

    private void EnsureSampleBuffer(nuint requiredBytes)
    {
        if (_sampleBuffer != null && _sampleBufferCapacity >= requiredBytes)
        {
            return;
        }

        byte* next = (byte*)NativeMemory.AllocZeroed(requiredBytes);
        if (_sampleBuffer != null)
        {
            NativeMemory.Free(_sampleBuffer);
        }

        _sampleBuffer = next;
        _sampleBufferCapacity = requiredBytes;
    }

    private void FillSamplePattern(uint strideBytes, RaviaCpuPixelFormat format, uint generation)
    {
        byte shift = (byte)((generation * 37u) & 0xFFu);
        uint bandOffset = (generation * 12u) % ProbeWidth;
        for (uint y = 0; y < ProbeHeight; y++)
        {
            byte* row = _sampleBuffer + ((nuint)y * strideBytes);
            bool isCheckerBar = y >= ProbeHeight - 20u;
            for (uint x = 0; x < ProbeWidth; x++)
            {
                byte r;
                byte g;
                byte b;
                if (isCheckerBar)
                {
                    bool light = (((x + bandOffset) / 16u) + ((y - (ProbeHeight - 20u)) / 10u)) % 2u == 0u;
                    r = light ? (byte)235 : (byte)36;
                    g = light ? (byte)242 : (byte)46;
                    b = light ? (byte)255 : (byte)64;
                }
                else
                {
                    bool diagStripe = ((x + y + bandOffset) % 32u) < 4u;
                    r = (byte)((x + shift) & 0xFFu);
                    g = (byte)((y * 2u) & 0xFFu);
                    b = format switch
                    {
                        RaviaCpuPixelFormat.Bgra8Premul => (byte)228,
                        RaviaCpuPixelFormat.Rgba8Premul => (byte)156,
                        _ => (byte)96,
                    };
                    if (diagStripe)
                    {
                        r = (byte)Math.Min(255, r + 48);
                        g = (byte)Math.Min(255, g + 48);
                        b = (byte)Math.Min(255, b + 48);
                    }
                }

                byte* px = row + (x * 4u);
                if (format == RaviaCpuPixelFormat.Bgra8Premul)
                {
                    px[0] = b;
                    px[1] = g;
                    px[2] = r;
                    px[3] = 255;
                }
                else
                {
                    px[0] = r;
                    px[1] = g;
                    px[2] = b;
                    px[3] = 255;
                }
            }
        }
    }

    /// <summary>Disposes the detached macOS CPU bitmap presenter and frees unmanaged sample pixel memory.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _detachedPresenter?.Dispose();
        _detachedPresenter = null;
        if (_sampleBuffer != null)
        {
            NativeMemory.Free(_sampleBuffer);
            _sampleBuffer = null;
            _sampleBufferCapacity = 0;
        }
    }

    private static SampleStartupProbe CreateScenarioProbe(int scenario, bool softwareCompiled)
    {
        RaviaStartupProbeOutcome cpuOk = softwareCompiled
            ? RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu)
            : RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.UnsupportedMode,
                RaviaStatus.Unsupported,
                "Software renderer not compiled.");
        RaviaStartupProbeOutcome presOk = RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);

        return scenario switch
        {
            1 => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Apple M-Series GPU")],
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported),
                cpuOk,
                presOk,
                softwareCompiled),
            2 => new SampleStartupProbe(
                [
                    RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.DeviceCreation, RaviaStatus.GpuInitFailed, "Primary device creation failed."),
                    RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Secondary Integrated GPU"),
                ],
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported),
                cpuOk,
                presOk,
                softwareCompiled),
            3 => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No hardware adapter.")],
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "System Software Adapter", isFallbackAdapter: true),
                cpuOk,
                presOk,
                softwareCompiled),
            4 => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "Graphics API unavailable.")],
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No system software adapter."),
                cpuOk,
                presOk,
                softwareCompiled),
            5 => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.SurfaceCreation, RaviaStatus.GpuInitFailed, "Metal swapchain surface failed.")],
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.SurfaceCreation, RaviaStatus.GpuInitFailed, "System adapter surface failed."),
                cpuOk,
                presOk,
                softwareCompiled),
            6 => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Forced-Mode Mock GPU")],
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "Forced-Mode System SW", isFallbackAdapter: true),
                cpuOk,
                presOk,
                softwareCompiled),
            _ => new SampleStartupProbe(
                [RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No GPU adapter.")],
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No system software adapter."),
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.OutOfMemory, "CPU framebuffer allocation failed."),
                RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.PresenterInit, RaviaStatus.RenderFailed, "Native presenter init failed."),
                softwareCompiled),
        };
    }

    private sealed class SampleStartupProbe(
        RaviaStartupProbeOutcome[] hardwareOutcomes,
        RaviaStartupProbeOutcome systemSoftwareOutcome,
        RaviaStartupProbeOutcome builtInCpuOutcome,
        RaviaStartupProbeOutcome presenterOutcome,
        bool isSoftwareCompiled) : IRendererStartupProbe
    {
        public bool IsSoftwareCompiled => isSoftwareCompiled;

        public int MaxHardwareAttempts => Math.Max(1, hardwareOutcomes.Length);

        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter)
        {
            _ = disallowSystemSoftwareAdapter;
            return hardwareOutcomes[Math.Clamp(attemptIndex, 0, hardwareOutcomes.Length - 1)];
        }

        public RaviaStartupProbeOutcome TryCreateSystemSoftware() => systemSoftwareOutcome;

        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = maxImageCacheBytes;
            return builtInCpuOutcome;
        }

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = dpiScale;
            return presenterOutcome;
        }
    }
}
