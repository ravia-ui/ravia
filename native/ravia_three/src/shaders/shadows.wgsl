// Ported from three.js r186 (ShadowNode, PointShadowNode, PostProcessingUtils,
// SpotLightNode), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
struct Shadow {
    projection: mat4x4f,
    light_near: vec4f,
    filter_params: vec4f,
    far: vec4f,
    flags: vec4u,
}
@group(3) @binding(0) var<uniform> projections: array<Shadow,128>;
@group(3) @binding(1) var<uniform> rects: array<vec4f,768>;
@group(3) @binding(2) var depths: texture_depth_2d;
@group(3) @binding(3) var compare_depth: sampler_comparison;
@group(3) @binding(4) var distribution: texture_2d<f32>;
@group(3) @binding(5) var linear_clamp: sampler;
@group(3) @binding(6) var cookies: texture_2d_array<f32>;

fn vogel(i:u32, xy:vec2f) -> vec2f {
    let noise = fract(52.9829189 * fract(dot(xy, vec2f(0.06711056, 0.00583715))));
    let theta = 2.39996323 * f32(i) + noise * 6.28318530718;
    return sqrt((f32(i)+0.5)*0.2) * vec2f(cos(theta),sin(theta));
}

fn atlas_uv(rect:vec4f, uv:vec2f) -> vec2f {
    let pixel = rect.xy + clamp(uv * rect.zw, vec2f(0.5), rect.zw - 0.5);
    return pixel / vec2f(textureDimensions(depths));
}

fn flat_shadow(rect:vec4f, clip:vec4f, params:vec4f, pixel:vec2f) -> f32 {
    if clip.w <= 0.0 {return 1.0;}
    let uv = clip.xy / clip.w * vec2f(0.5,-0.5) + 0.5;
    let z = clip.z / clip.w + params.x;
    if any(uv < vec2f(0.0)) || any(uv > vec2f(1.0)) || z > 1.0 {return 1.0;}
    if frame.mode.y == 3u {
        let moments = textureSampleLevel(distribution,linear_clamp,atlas_uv(rect,uv),0.0).rg;
        if z <= moments.x {return 1.0;}
        let variance = max(1e-7,moments.y*moments.y);
        let delta = z - moments.x;
        return saturate((variance/(variance+delta*delta)-0.3)/0.65);
    }
    if frame.mode.y == 1u {
        return textureSampleCompareLevel(depths,compare_depth,atlas_uv(rect,uv),z);
    }
    var sum = 0.0;
    for(var i=0u;i<5u;i++){
        let tap = uv + vogel(i,pixel) * (params.z/rect.z);
        sum += textureSampleCompareLevel(depths,compare_depth,atlas_uv(rect,tap),z);
    }
    return sum * 0.2;
}

// The face convention already accounts for WebGPU Y. The basis also reconstructs
// directions for bilinear neighbours which leave the current square.
struct Face {
    index:u32,
    axis:vec3f,
    right:vec3f,
    down:vec3f,
}
fn cube_face(d:vec3f) -> Face {
    let a=abs(d);
    var down=vec3f(0,1,0);
    var axis=vec3f(0,0,sign(d.z));
    var index=select(5u,4u,d.z>=0.0);
    if a.x>=max(a.y,a.z) {
        axis=vec3f(sign(d.x),0,0);
        index=select(1u,0u,d.x>=0.0);
    } else if a.y>=a.z {
        axis=vec3f(0,sign(d.y),0);
        down=vec3f(0,0,-sign(d.y));
        index=select(2u,3u,d.y>=0.0);
    }
    return Face(index,axis,cross(down,axis),down);
}
fn face_uv(f:Face,d:vec3f) -> vec2f {
    return 0.5+0.5*vec2f(dot(f.right,d),dot(f.down,d))/dot(f.axis,d);
}
fn neighbour(base:u32, f:Face, uv:vec2f, z:f32) -> f32 {
    let plane = uv*2.0-1.0;
    let d = f.axis+f.right*plane.x+f.down*plane.y;
    let adjacent = cube_face(d);
    let r = rects[base+adjacent.index];
    let pixel = r.xy+clamp(floor(face_uv(adjacent,d)*r.zw),vec2f(0.0),r.zw-1.0);
    return select(0.0,1.0,z<=textureLoad(depths,vec2i(pixel),0));
}
fn cube_tap(base:u32,d:vec3f,z:f32) -> f32 {
    let f=cube_face(d);
    let r=rects[base+f.index];
    let uv=face_uv(f,d);
    let p=uv*r.zw-0.5;
    if frame.mode.y!=2u || (all(p>=vec2f(0.0)) && all(p<=r.zw-1.0)) {
        return textureSampleCompareLevel(depths,compare_depth,atlas_uv(r,uv),z);
    }
    let origin=floor(p)+0.5;
    let w=fract(p);
    let a=neighbour(base,f,origin/r.zw,z);
    let b=neighbour(base,f,(origin+vec2f(1,0))/r.zw,z);
    let c=neighbour(base,f,(origin+vec2f(0,1))/r.zw,z);
    let e=neighbour(base,f,(origin+1.0)/r.zw,z);
    return mix(mix(a,b,w.x),mix(c,e,w.x),w.y);
}
fn cube_shadow(base:u32, world:vec3f, sh:Shadow, pixel:vec2f) -> f32 {
    let v=world-sh.light_near.xyz;
    let d=max(max(abs(v.x),abs(v.y)),abs(v.z));
    let n=sh.light_near.w;
    let far=sh.far.x;
    if d<n || d>far || d==0.0 {return 1.0;}
    let z=far*(d-n)/((far-n)*d)+sh.filter_params.x;
    let dir=normalize(v);
    if frame.mode.y==1u {return cube_tap(base,dir,z);}
    let tangent=normalize(cross(dir,select(vec3f(1,0,0),vec3f(0,1,0),abs(dir.x)>abs(dir.z))));
    let bitangent=cross(dir,tangent);
    var sum=0.0;
    for(var i=0u;i<5u;i++){
        let offset=vogel(i,pixel)*(sh.filter_params.z/rects[base].z);
        sum+=cube_tap(base,dir+tangent*offset.x+bitangent*offset.y,z);
    }
    return sum*0.2;
}

fn projection_factor(i:u32, s:Surface) -> vec3f {
    let selector=u32(lights[i].cone.z);
    if selector==0u || selector>128u {return vec3f(1.0);}
    let sh=projections[selector-1u];
    let base=(selector-1u)*6u;
    var rgb=vec3f(1.0);
    if sh.flags.y!=0u {
        let clip=sh.projection*vec4f(s.position_view,1.0);
        let uvw=clip.xyz/clip.w*vec3f(0.5,0.5,1.0)+vec3f(0.5,0.5,0.0);
        if clip.w>0.0 && all(uvw>vec3f(0.0)) && all(uvw<vec3f(1.0)) {
            rgb=textureSampleLevel(cookies,linear_clamp,uvw.xy,i32(sh.flags.y-1u),0.0).rgb;
        } else if sh.flags.x!=0u && draw.lit[6].w!=0.0 {
            // r186 generated WebGPU code evaluates visibility only inside the
            // projection. Outside it the shadow term retains its zero initializer.
            return vec3f(1.0-sh.filter_params.w);
        }
    }
    if draw.lit[6].w==0.0 || sh.flags.x==0u {return rgb;}
    let view=mat3x3f(camera.view[0].xyz,camera.view[1].xyz,camera.view[2].xyz);
    let world_normal=normalize(transpose(view)*s.n);
    let clip=sh.projection*vec4f(s.position_view+view*world_normal*sh.filter_params.y,1.0);
    var visibility=1.0;
    if i>=frame.ends.y && i<frame.ends.z {
        visibility=cube_shadow(base,clip.xyz,sh,s.pixel);
    } else {
        visibility=flat_shadow(rects[base],clip,sh.filter_params,s.pixel);
    }
    return rgb*mix(1.0,visibility,sh.filter_params.w);
}
