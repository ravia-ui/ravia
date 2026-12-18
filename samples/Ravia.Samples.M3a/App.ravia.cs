using System.Net;
using System.Text;
using Ravia.Host;

namespace Ravia.Samples.M3a;

/// <inheritdoc/>
public partial class App
{
    private readonly ProceduralShaderViewport _shaderViewport = new();
    private readonly ComputeParticlesViewport _computeViewport = new();
    private readonly HttpClient _http = new(RaviaDiagnosticsRegistry.WrapHttpHandler(new SimulatedOfflineHttpHandler()));
    private int _activeTab;
    private bool _isAnimating;
    private bool _dragging;
    private float _lastPointerX;
    private float _lastPointerY;
    private int _modeIndex;
    private int _zoomPercent = 100;
    private string _modeLabel = "Plasma";
    private int _memoPropGeneration = 1;
    private int _cleanTickCount;
    private int _httpCalls;
    private string _nativeModuleSummary = "Ready (libSystem.B.dylib + 0 B pools)";

    private void SelectShaderTab()
    {
        _activeTab = 0;
        _computeViewport.SetAnimating(false);
        _shaderViewport.SetAnimating(_isAnimating);
        StateHasChanged();
    }

    private void SelectComputeTab()
    {
        _activeTab = 1;
        _shaderViewport.SetAnimating(false);
        _computeViewport.SetAnimating(_isAnimating);
        StateHasChanged();
    }

    private void SelectFxLightTab()
    {
        _activeTab = 2;
        _shaderViewport.SetAnimating(false);
        _computeViewport.SetAnimating(false);
        StateHasChanged();
    }

    private void ToggleAnimate()
    {
        _isAnimating = !_isAnimating;
        _shaderViewport.SetAnimating(_isAnimating && _activeTab == 0);
        _computeViewport.SetAnimating(_isAnimating && _activeTab == 1);
        StateHasChanged();
    }

    private void ResetCamera()
    {
        if (_activeTab == 1)
        {
            _computeViewport.ResetParticles();
            return;
        }

        _shaderViewport.ResetCamera();
        _zoomPercent = 100;
        StateHasChanged();
    }

    private void CycleShaderMode()
    {
        _modeIndex = (_modeIndex + 1) % 3;
        _modeLabel = _modeIndex switch
        {
            0 => "Plasma",
            1 => "Rings",
            _ => "Grid",
        };
        _shaderViewport.SetMode(_modeIndex);
        StateHasChanged();
    }

    private void HandleViewportDown(in UiEvent e)
    {
        _dragging = true;
        _lastPointerX = e.PointerX;
        _lastPointerY = e.PointerY;
    }

    private void HandleViewportMove(in UiEvent e)
    {
        if (!_dragging)
        {
            return;
        }

        float dx = (e.PointerX - _lastPointerX) * 0.0025f;
        float dy = (e.PointerY - _lastPointerY) * 0.0025f;
        _lastPointerX = e.PointerX;
        _lastPointerY = e.PointerY;
        _shaderViewport.ApplyPan(-dx, dy);
    }

    private void HandleViewportUp(in UiEvent e)
    {
        _ = e;
        _dragging = false;
    }

    private void HandleViewportScroll(in UiEvent e)
    {
        float nextZoom = _shaderViewport.ApplyZoomDelta(e.ScrollDeltaY);
        int nextPct = (int)MathF.Round(nextZoom * 100f);
        if (nextPct != _zoomPercent)
        {
            _zoomPercent = nextPct;
            StateHasChanged();
        }
    }

    private void HandleComputePointerMove(in UiEvent e)
    {
        float headerOffsetY = RaviaDiagnosticsRegistry.IsSupported ? 156f : 104f;
        _computeViewport.SetAttractorFromWindowPointer(e.PointerX, e.PointerY, viewportOffsetX: 16f, viewportOffsetY: headerOffsetY);
    }

    private void TriggerCleanTick()
    {
        _cleanTickCount++;
        StateHasChanged();
    }

    private void TriggerMemoMiss()
    {
        _memoPropGeneration++;
        StateHasChanged();
    }

    private void RunNativeModuleProbe()
    {
        M11eNativeModuleSelfCheck.SelfCheckResult res = M11eNativeModuleSelfCheck.Verify();
        _nativeModuleSummary = res.Passed
            ? $"PID {res.ProcessId} · Sync {res.SyncAllocBytes} B · Pool {res.PoolAllocBytes} B · Events {res.EventAllocBytes} B"
            : $"Failed (PID {res.ProcessId}, allocs {res.SyncAllocBytes}/{res.PoolAllocBytes}/{res.EventAllocBytes} B)";
        StateHasChanged();
    }

    private void SendSimulatedHttp()
    {
        RunAsync(async () =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.ravia.local/v1/profile?access_token=demo_secret_token");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer demo_secret_bearer");
            using HttpResponseMessage resp = await _http.SendAsync(req).ConfigureAwait(false);
            _ = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            _httpCalls++;
            StateHasChanged();
        });
    }

    private sealed class SimulatedOfflineHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = request;
            _ = cancellationToken;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"ok\",\"source\":\"m3a-offline\"}", Encoding.UTF8, "application/json"),
            };
            response.Headers.TryAddWithoutValidation("X-Demo-Source", "Ravia.Samples.M3a");
            return Task.FromResult(response);
        }
    }
}
