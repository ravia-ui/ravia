//! Per-scope environment overrides. Never retain borrowed frame pointers.
use crate::environment_abi::Record;
use crate::textures::{TextureSlot, Textures};

#[derive(Default)]
pub struct Environment {
    pub failed_inputs: Vec<u32>,
    pub pending_inputs: Vec<u32>,
    pub sky: Option<Record>,
    pub bindings: std::collections::HashMap<u32, Record>,
    pub background: crate::background::Sky,
}

impl Environment {
    pub(crate) fn load(&mut self, rows: &[Record], scope: u32) {
        self.sky = None;
        self.bindings.clear();
        for row in rows {
            match row.kind {
                1 if row.a == scope => self.sky = Some(*row),
                2 if row.b == scope => {
                    self.bindings.insert(row.slot, *row);
                }
                _ => {}
            }
        }
    }
    pub(crate) fn binding<'a>(
        &self,
        material: u32,
        textures: &'a Textures,
    ) -> Option<(&Record, &'a TextureSlot)> {
        let row = self.bindings.get(&material)?;
        let tex = textures.get_any(row.source)?;
        tex.valid_environment(row.flags).then_some((row, tex))
    }
    pub(crate) fn write(&self, material: u32, kind: u32, textures: &Textures, pad: &mut [f32; 28]) {
        if let Some((r, t)) = self.binding(material, textures) {
            pad[3] = r.p[0];
            pad[10] = r.p[1];
            pad[11] = r.p[2];
            pad[19] = r.p[3];
            pad[25] = r.p[4];
            pad[26] = match r.flags {
                306 if t.generated => 1.,
                306 => 2.,
                302 | 304 => 4.,
                _ => 3.,
            };
            if matches!(
                kind,
                crate::abi::MATERIAL_BASIC
                    | crate::abi::MATERIAL_LAMBERT
                    | crate::abi::MATERIAL_PHONG
            ) {
                pad[12] = r.a as f32;
                pad[13] = r.p[5];
            }
        }
    }
}

pub const fn variant(mapping: u32) -> u8 {
    match mapping {
        301 | 302 => 1,
        303 | 304 => 2,
        306 => 3,
        _ => 4,
    }
}

pub fn sampling(kind: u8, group: u32, binding: u32) -> String {
    let dimension = if kind == 1 { "cube" } else { "2d" };
    let body = match kind {
        1 => "return textureSampleLevel(env_tex,env_sampler,vec3f(-d.x,d.yz),0.0).rgb;",
        2 => "return textureSampleLevel(env_tex,env_sampler,panorama(d),0.0).rgb;",
        3 => {
            "
            let size=vec2f(textureDimensions(env_tex));
            let mip=clamp(cube_lod(r),-2.0,log2(size.y)-2.0);
            let base=floor(mip);
            let a=textureSampleLevel(env_tex,env_sampler,cube_address(d,base,size),0.0).rgb;
            if base==mip {return a;}
            let b=textureSampleLevel(env_tex,env_sampler,cube_address(d,base+1.0,size),0.0).rgb;
            return mix(a,b,fract(mip));"
        }
        _ => "return textureSampleLevel(env_tex,env_sampler,d.xy,0.0).rgb;",
    };
    format!(
        "{}\n@group({group}) @binding({binding}) var env_tex:texture_{dimension}<f32>;
        @group({group}) @binding({}) var env_sampler:sampler;
        fn source_sample(d:vec3f,r:f32)->vec3f {{ {body} }}\n",
        include_str!("shaders/cube_uv.wgsl"),
        binding + 1
    )
}

pub fn shader(source: String, kind: u8) -> String {
    if kind == 0 {
        return source;
    }
    let mut shader = sampling(kind, 3, 7);
    shader.push_str(&source.replace(
        "fn light_sample(d:vec3f,r:f32)->vec3f { return vec3f(0.0); }",
        include_str!("shaders/environment.wgsl"),
    ));
    shader
}
