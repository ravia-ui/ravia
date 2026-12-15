struct FaceData {
    vp: mat4x4f,
    rect: vec4f,
    settings: vec4f,
}
@group(0) @binding(0) var<uniform> face: FaceData;
