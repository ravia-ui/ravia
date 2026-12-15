// Ported from three.js r186 Background.js and NodeManager.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
struct Sky { view:mat4x4f, projection:mat4x4f, rotation:vec4f, params:vec4f, uv:vec4f, translation:vec4f }
@group(0) @binding(0) var<uniform> sky:Sky;
struct Vertex { @builtin(position) clip:vec4f, @location(0) position:vec2f }

@vertex fn vs_main(@builtin(vertex_index) i:u32)->Vertex {
    let xy=vec2f(f32(i&1u)*4.0-1.0,f32(i>>1u)*4.0-1.0);
    return Vertex(vec4f(xy,1,1),xy);
}

@fragment fn fs_main(v:Vertex)->@location(0) vec4f {
    let p=sky.projection;
    let offset=select(p[2].xy,-p[3].xy,p[3].w==1.0);
    let xy=(v.position+offset)/vec2f(p[0].x,p[1].y);
    var d=normalize((vec4f(xy,-1,0)*sky.view).xyz);
    // Background.getUV applies its scene rotation before PMREMNode flips generated Y.
    d=rotate_direction(sky.rotation,d);
    if sky.params.z>0.0 {d.y= -d.y;}
    if sky.params.w>0.0 {
        let uv=v.position*0.5+0.5;
        d=vec3f(sky.uv.xy*uv.x+sky.uv.zw*uv.y+sky.translation.xy,1.0);
    }
    return vec4f(source_sample(d,sky.params.y)*sky.params.x,1.0);
}
