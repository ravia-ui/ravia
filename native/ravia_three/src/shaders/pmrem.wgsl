// Ported from three.js r186 PMREMUtils.js and PMREMGenerator.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

struct Filter { rect:vec4f, settings:vec4f }
@group(0) @binding(0) var<uniform> filter_params:Filter;
@group(0) @binding(1) var linear_sampler:sampler;

@vertex fn vs_main(@builtin(vertex_index) i:u32) -> @builtin(position) vec4f {
    return vec4f(f32(i&1u)*4.0-1.0,f32(i>>1u)*4.0-1.0,0.0,1.0);
}

// WebGPU screen origin is the upper left. The plane order is [3,1,5,0,4,2].
fn face_direction(p:vec2f) -> vec3f {
    let side=filter_params.rect.z;
    let xy=p-filter_params.rect.xy;
    let tile=floor(xy/side);
    let uv=(xy-tile*side-1.0)/(side-2.0)*2.0-1.0;
    let u=uv.x;
    let v= -uv.y;
    switch i32(tile.x+3.0*tile.y) {
        case 0: {return vec3f(1.0,v,u);}
        case 1: {return vec3f(-u,-1.0,v);}
        case 2: {return vec3f(-u,v,1.0);}
        case 3: {return vec3f(-1.0,v,-u);}
        case 4: {return vec3f(-u,1.0,-v);}
        default: {return vec3f(u,v,-1.0);}
    }
}

@fragment fn fs_main(@builtin(position) coord:vec4f) -> @location(0) vec4f {
    return vec4f(evaluate(normalize(face_direction(coord.xy))),1.0);
}
