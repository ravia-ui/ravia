using System.Runtime.InteropServices;

namespace Ravia.Learn.Snippets;

public partial class GpuViewportExample
{
    private readonly GradientViewport _viewport = new();
    private bool _dragging;

    private void TogglePause()
    {
        _viewport.SetPaused(!_viewport.IsPaused);
        StateHasChanged();
    }

    private void HandlePointerDown(in UiEvent e)
    {
        _dragging = true;
        _viewport.SetFocalPoint(e.PointerX, e.PointerY);
    }

    private void HandlePointerMove(in UiEvent e)
    {
        if (_dragging)
        {
            _viewport.SetFocalPoint(e.PointerX, e.PointerY);
        }
    }

    private void HandlePointerUp(in UiEvent e)
    {
        _ = e;
        _dragging = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderUniforms
    {
        public float Time;
        public float FocusX;
        public float FocusY;
        public float Pad;
    }

    private sealed class GradientViewport : IGpuViewport
    {
        private const string WgslSource = """
            struct Uniforms { time: f32, focus_x: f32, focus_y: f32, _pad: f32 };
            @group(0) @binding(0) var<uniform> u: Uniforms;
            struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32> };

            @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> VsOut {
                var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
                var o: VsOut;
                o.pos = vec4<f32>(p[idx], 0.0, 1.0);
                o.uv = vec2<f32>(o.pos.x * 0.5 + 0.5, 0.5 - o.pos.y * 0.5);
                return o;
            }

            @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
                let wave = 0.5 + 0.5 * sin(u.time + in.uv.x * 6.2831);
                return vec4<f32>(in.uv.x * 0.4, wave * 0.6, 0.85, 1.0);
            }
            """;

        private IGpuViewportInvalidationHost? _host;
        private GpuPipelineHandle _pipeline;
        private uint _deviceEpoch;
        private float _time;
        private float _focusX;
        private float _focusY;

        public bool IsPaused { get; private set; }
        public bool WantsAnimationTick => !IsPaused;
        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

        public void SetPaused(bool paused)
        {
            IsPaused = paused;
            _host?.RequestRedraw();
        }

        public void SetFocalPoint(float x, float y)
        {
            _focusX = x;
            _focusY = y;
            _host?.RequestRedraw();
        }

        public void Tick(float deltaTimeSeconds)
        {
            if (IsPaused)
            {
                return;
            }

            _time += deltaTimeSeconds;
            _host?.RequestRedraw();
        }

        public void OnGpuDeviceLost()
        {
            _pipeline = GpuPipelineHandle.None;
            _deviceEpoch = 0;
        }

        public void Render(ref GpuViewportRenderContext ctx)
        {
            if (!_pipeline.IsValid || _deviceEpoch != ctx.DeviceEpoch)
            {
                var desc = GpuPipelineDescriptor.Fullscreen<ShaderUniforms>(WgslSource);
                _pipeline = ctx.CreatePipeline(in desc);
                _deviceEpoch = ctx.DeviceEpoch;
            }

            ShaderUniforms uniforms = new()
            {
                Time = _time,
                FocusX = _focusX,
                FocusY = _focusY,
            };

            ctx.Clear(0.05f, 0.07f, 0.12f, 1.0f);
            ctx.SetPipeline(_pipeline);
            ctx.SetUniform(in uniforms);
            ctx.Draw(3);
        }
    }
}
