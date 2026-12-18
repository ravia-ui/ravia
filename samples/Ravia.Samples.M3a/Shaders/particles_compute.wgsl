// Interactive 2D WGSL Compute Particle Simulation (`FX6` showcase).
// Fixed @group(0) binding layout:
//   @binding(0): var<uniform> SimUniforms
//   @binding(1): var<storage, read_write> array<Particle>
//   @binding(2): var<storage, read_write> array<QuadVertex> (6 vertices per particle)

struct SimUniforms {
    dt: f32,
    time_seconds: f32,
    aspect: f32,
    particle_count: u32,
    attractor_x: f32,
    attractor_y: f32,
    radius_ndc: f32,
    attractor_strength: f32,
};

struct Particle {
    pos: vec2<f32>,
    vel: vec2<f32>,
    color: vec4<f32>,
};

struct QuadVertex {
    pos: vec2<f32>,
    uv: vec2<f32>,
    color: vec4<f32>,
};

@group(0) @binding(0) var<uniform> u: SimUniforms;
@group(0) @binding(1) var<storage, read_write> particles: array<Particle>;
@group(0) @binding(2) var<storage, read_write> vertices: array<QuadVertex>;

@compute @workgroup_size(64)
fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x;
    if (i >= u.particle_count) {
        return;
    }

    var p = particles[i];
    let aspect = max(u.aspect, 0.25);

    if (u.dt > 0.0) {
        let strength = clamp(u.attractor_strength, 0.0, 1.0);
        // Aspect-corrected vector so vortices orbit in true circles at any window aspect ratio.
        let diff_ndc = vec2<f32>(u.attractor_x, u.attractor_y) - p.pos;
        let diff_iso = vec2<f32>(diff_ndc.x * aspect, diff_ndc.y);
        let dist = max(length(diff_iso), 0.06);
        let dir_iso = diff_iso / dist;
        let swirl_iso = vec2<f32>(-dir_iso.y, dir_iso.x);

        let pull = 2.2 / (dist + 0.18);
        let vortex = 1.45 / (dist + 0.35);
        let accel_iso = (dir_iso * pull + swirl_iso * vortex) * strength;
        let accel_ndc = vec2<f32>(accel_iso.x / aspect, accel_iso.y);

        // Low fluid drag while actively driven; heavier viscous friction as drive fades so
        // particles visibly glide, decelerate, and come to a gentle rest before sleeping.
        let drag_base = mix(0.08, 0.38, strength);
        let damp = pow(drag_base, u.dt);
        p.vel = (p.vel + accel_ndc * u.dt) * damp;
        let speed = length(p.vel);
        if (speed > 2.4) {
            p.vel = p.vel * (2.4 / speed);
        } else if (strength <= 0.001 && speed < 0.004) {
            p.vel = vec2<f32>(0.0, 0.0);
        }
        p.pos = p.pos + p.vel * u.dt;

        if (p.pos.x < -0.96 || p.pos.x > 0.96) {
            p.pos.x = clamp(p.pos.x, -0.96, 0.96);
            p.vel.x = -p.vel.x * 0.85;
        }
        if (p.pos.y < -0.96 || p.pos.y > 0.96) {
            p.pos.y = clamp(p.pos.y, -0.96, 0.96);
            p.vel.y = -p.vel.y * 0.85;
        }

        particles[i] = p;
    }

    let rx = u.radius_ndc / aspect;
    let ry = u.radius_ndc;
    let base = i * 6u;

    let p00 = p.pos + vec2<f32>(-rx, -ry);
    let p10 = p.pos + vec2<f32>(rx, -ry);
    let p11 = p.pos + vec2<f32>(rx, ry);
    let p01 = p.pos + vec2<f32>(-rx, ry);

    vertices[base + 0u] = QuadVertex(p00, vec2<f32>(-1.0, -1.0), p.color);
    vertices[base + 1u] = QuadVertex(p10, vec2<f32>(1.0, -1.0), p.color);
    vertices[base + 2u] = QuadVertex(p11, vec2<f32>(1.0, 1.0), p.color);
    vertices[base + 3u] = QuadVertex(p00, vec2<f32>(-1.0, -1.0), p.color);
    vertices[base + 4u] = QuadVertex(p11, vec2<f32>(1.0, 1.0), p.color);
    vertices[base + 5u] = QuadVertex(p01, vec2<f32>(-1.0, 1.0), p.color);
}
