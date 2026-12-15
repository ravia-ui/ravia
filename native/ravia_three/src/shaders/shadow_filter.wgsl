struct Vertex {
    @builtin(position) clip:vec4f,
    @location(0) uv:vec2f,
}
@vertex fn vs(@builtin(vertex_index) i:u32)->Vertex {
    let uv=vec2f(f32((i<<1u)&2u),f32(i&2u));
    return Vertex(vec4f(uv*vec2f(2,-2)+vec2f(-1,1),0,1),uv);
}
