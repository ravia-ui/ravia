// Ported from three.js r186 (ShadowNode), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
fn bound(p:vec2f)->vec2f {
    return clamp(p,face.rect.xy+0.5,face.rect.xy+face.rect.zw-0.5);
}
@fragment fn fs(v:Vertex)->@location(0) vec2f {
    let n=u32(face.settings.y);
    var sum=vec2f(0.0);
    for(var i=0u;i<n;i++){
        let delta=select(0.0,2.0*f32(i)/f32(max(n-1u,1u))-1.0,n>1u);
        sum+=read_moments(v.clip.xy,delta*face.settings.x);
    }
    let m=sum/f32(n);
    return vec2f(m.x,sqrt(max(0.0,m.y-m.x*m.x)));
}
