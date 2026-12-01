struct Uniforms {
    resolution_time_zoom: vec4<f32>,
    pan_mode_pad: vec4<f32>,
};

@group(0) @binding(0)
var<uniform> u: Uniforms;

struct VsOut {
    @builtin(position) pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

@vertex
fn vs_main(@builtin(vertex_index) idx: u32) -> VsOut {
    var positions = array<vec2<f32>, 3>(
        vec2<f32>(-1.0, -3.0),
        vec2<f32>(3.0, 1.0),
        vec2<f32>(-1.0, 1.0),
    );
    var out: VsOut;
    out.pos = vec4<f32>(positions[idx], 0.0, 1.0);
    out.uv = out.pos.xy * 0.5 + vec2<f32>(0.5);
    return out;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let res = max(u.resolution_time_zoom.xy, vec2<f32>(1.0, 1.0));
    let aspect = res.x / res.y;
    let t = u.resolution_time_zoom.z;
    let zoom = max(u.resolution_time_zoom.w, 0.25);
    let mode = u.pan_mode_pad.z;

    var p = (in.uv - vec2<f32>(0.5, 0.5)) / zoom;
    p.x = p.x * aspect;
    p = p + u.pan_mode_pad.xy;

    if mode < 0.5 {
        let w1 = sin(p.x * 8.0 + t * 1.4);
        let w2 = cos(p.y * 8.0 - t * 1.1);
        let w3 = sin((p.x + p.y) * 6.0 + t * 0.9);
        let v = (w1 + w2 + w3) * 0.1666 + 0.5;
        return vec4<f32>(0.10 + 0.35 * v, 0.24 + 0.48 * in.uv.y, 0.55 + 0.40 * (1.0 - v), 1.0);
    } else if mode < 1.5 {
        let d = length(p);
        let rings = 0.5 + 0.5 * sin(d * 24.0 - t * 3.0);
        let glow = exp(-d * 1.8);
        return vec4<f32>(0.12 + 0.72 * glow, 0.18 + 0.55 * rings, 0.42 + 0.50 * rings, 1.0);
    } else {
        let g = abs(fract(p * 6.0 + vec2<f32>(t * 0.15, -t * 0.1)) - vec2<f32>(0.5));
        let line = smoothstep(0.42, 0.48, max(g.x, g.y));
        let bg = vec3<f32>(0.08, 0.12, 0.20);
        let fg = vec3<f32>(0.22, 0.78, 0.92);
        return vec4<f32>(mix(bg, fg, line), 1.0);
    }
}
