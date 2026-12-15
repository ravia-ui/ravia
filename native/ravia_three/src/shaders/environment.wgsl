// Ported from three.js r186 EnvironmentNode, PMREMNode and BasicLightingModel (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
fn light_sample(view_direction:vec3f,roughness:f32)->vec3f {
    var d = normalize((vec4f(view_direction,0.0)*camera.view).xyz);
    if draw.lit[6].z==1.0 { d.y = -d.y; }
    let q = vec4f(draw.lit[0].w, draw.lit[2].zw, draw.lit[4].w);
    return source_sample(rotate_direction(q,d),roughness)*draw.lit[6].y;
}
