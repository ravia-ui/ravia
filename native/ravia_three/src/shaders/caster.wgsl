// Ported from three.js r186 (ShadowBaseNode and NodeMaterial), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
struct LitOut {
    @builtin(position) clip: vec4f,
    @location(0) uv: vec2f,
    @location(1) uv1: vec2f,
}
const MISSING_NORMAL = vec3f(0,1,0);
fn lit_vertex(local:vec3f, normal:vec3f, color:vec4f, uv:vec2f, uv1:vec2f) -> LitOut {
    var p=local;
    if HAS_MAP_DISPLACEMENT {
        p+=normalize(normal)*(map_displacement(uv,uv1).x*maps.displacement_scale+maps.displacement_bias);
    }
    return LitOut(face.vp*(draw.model_view*vec4f(p,1.0)),uv,uv1);
}
@fragment fn fs_cast(in:LitOut) {
    let a=map_map(in.uv,in.uv1).a*map_alpha(in.uv,in.uv1).x;
    if draw.params.x>0.0 && a<=draw.params.x {discard;}
}
