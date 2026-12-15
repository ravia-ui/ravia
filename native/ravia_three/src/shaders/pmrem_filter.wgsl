// Ported from three.js r186 PMREMUtils.js and PMREMGenerator.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

@group(0) @binding(2) var image:texture_2d<f32>;

fn previous(d:vec3f)->vec3f {
    let size=vec2f(textureDimensions(image));
    return textureSampleLevel(image,linear_sampler,cube_address(d,filter_params.rect.w,size),0.0).rgb;
}

fn evaluate(n:vec3f)->vec3f {
    let roughness=filter_params.settings.x;
    let sigma=filter_params.settings.y;
    if roughness<0.001 && sigma==0.0 {return previous(n);}
    let up=select(vec3f(1,0,0),vec3f(0,0,1),abs(n.z)<0.999);
    let tangent=normalize(cross(up,n));
    let bitangent=cross(n,tangent);
    var accum=vec4f(0);
    if sigma>0.0 {
        let limit=min(sigma*3.0,3.14159265);
        let truncation=1.0-exp(-0.5*limit*limit/(sigma*sigma));
        for(var i=0u;i<20u;i++){
            let theta=sigma*sqrt(-2.0*log(1.0-(f32(i)+0.5)/20.0*truncation));
            let phi=f32(i)*2.39996323;
            let l=n*cos(theta)+(tangent*cos(phi)+bitangent*sin(phi))*sin(theta);
            accum+=vec4f(previous(l),1.0)*(sin(theta)/max(theta,1.e-12));
        }
    } else {
        let alpha=roughness*roughness;
        for(var i=0u;i<256u;i++){
            let r=sqrt(f32(i)/256.0);
            let phi=6.28318530718*(f32(reverseBits(i))*2.3283064365386963e-10);
            let xy=vec2f(cos(phi),sin(phi))*r;
            let ht=normalize(vec3f(alpha*xy, sqrt(max(0.0,1.0-dot(xy,xy)))));
            let h=normalize(tangent*ht.x+bitangent*ht.y+n*ht.z);
            let l=normalize(h*(dot(n,h)*2.0)-n);
            let weight=max(dot(n,l),0.0);
            if weight>0.0 {accum+=vec4f(previous(l),1.0)*weight;}
        }
    }
    return accum.rgb/max(accum.w,1.e-12);
}
