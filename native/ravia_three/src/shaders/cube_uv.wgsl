// Ported from three.js r186 PMREMUtils.js and PMREMGenerator.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

fn rotate_direction(q:vec4f, d:vec3f) -> vec3f {
    return d + 2.0 * cross(q.xyz, cross(q.xyz,d) + q.w*d);
}

fn panorama(d:vec3f) -> vec2f {
    return vec2f(atan2(d.z,d.x)*0.15915494309,asin(clamp(d.y,-1.0,1.0))*0.31830988618)+0.5;
}

// Address a single CubeUV level. The smallest seven levels share the final tile row.
fn cube_address(d:vec3f, mip:f32, size:vec2f) -> vec2f {
    let a=abs(d);
    var face=0;
    var uv=vec2f(0.0);
    if a.x>a.z && a.x>a.y {
        face=select(3,0,d.x>0.0);
        uv=vec2f(select(-d.z,d.z,d.x>0.0),d.y)/a.x;
    } else if a.z>=a.x && a.z>a.y {
        face=select(5,2,d.z>0.0);
        uv=vec2f(select(d.x,-d.x,d.z>0.0),d.y)/a.z;
    } else {
        face=select(4,1,d.y>0.0);
        uv=vec2f(-d.x,select(d.z,-d.z,d.y>0.0))/max(a.y,1.e-10);
    }
    let side=exp2(max(mip,4.0));
    let offset=vec2f(f32(face%3)*side+max(4.0-mip,0.0)*48.0,size.y-4.0*side+f32(face/3)*side);
    return (offset+(uv*0.5+0.5)*(side-2.0)+1.0)/size;
}

fn cube_lod(r:f32) -> f32 {
    if r>=0.8 {return (1.0-r)*5.0-2.0;}
    if r>=0.4 {return (0.8-r)*7.5-1.0;}
    if r>=0.305 {return (0.4-r)/0.095+2.0;}
    if r>=0.21 {return (0.305-r)/0.095+3.0;}
    return -2.0*log2(max(1.16*r,1.e-8));
}
