//! Supported material and texture fields are validated independently of renderer defaults.
use super::{
    array, number,
    scene::{field, vector},
    Error, Result, Value,
};

// Missing blocks use defaults. Present blocks must actually be objects.
fn block<'a>(parent: &'a Value, key: &str) -> Result<&'a Value> {
    match parent.get(key) {
        Some(value) if !value.is_object() => Err(Error::ROOT),
        _ => Ok(&parent[key]),
    }
}

fn map(v: &Value, total: usize) -> Result<()> {
    if !v.is_object() || number(&v["index"])? >= total {
        return Err(Error::ROOT);
    }
    let ext = block(block(v, "extensions")?, "KHR_texture_transform")?;
    for target in [v, ext] {
        if let Some(id) = target.get("texCoord") {
            number(id)?;
        }
    }
    let limit = f64::from(f32::MAX);
    vector(ext, "offset", 2, -limit, limit)?;
    vector(ext, "scale", 2, -limit, limit)?;
    field(ext, "rotation", -limit, limit)?;
    field(v, "scale", -limit, limit)?;
    field(v, "strength", 0., 1.)
}

pub(super) fn validate(root: &Value) -> Result<()> {
    for sampler in array(root, "samplers")? {
        for key in ["wrapS", "wrapT", "magFilter", "minFilter"] {
            if let Some(value) = sampler.get(key) {
                let n = number(value)?;
                let valid = match key {
                    "magFilter" => matches!(n, 9728 | 9729),
                    "minFilter" => matches!(n, 9728 | 9729 | 9984..=9987),
                    _ => matches!(n, 33071 | 33648 | 10497),
                };
                if !valid {
                    return Err(Error::ROOT);
                }
            }
        }
    }
    let total = array(root, "textures")?.len();
    for m in array(root, "materials")? {
        if m.get("doubleSided").is_some_and(|v| v.as_bool().is_none())
            || m.get("alphaMode")
                .is_some_and(|v| !matches!(v.as_str(), Some("OPAQUE" | "MASK" | "BLEND")))
        {
            return Err(Error::ROOT);
        }
        let e = block(m, "extensions")?;
        let p = block(m, "pbrMetallicRoughness")?;
        block(e, "KHR_materials_unlit")?;
        let coat = block(e, "KHR_materials_clearcoat")?;
        let sheen = block(e, "KHR_materials_sheen")?;
        let spec = block(e, "KHR_materials_specular")?;
        let trans = block(e, "KHR_materials_transmission")?;
        let volume = block(e, "KHR_materials_volume")?;
        vector(p, "baseColorFactor", 4, 0., 1.)?;
        vector(m, "emissiveFactor", 3, 0., 1.)?;
        vector(sheen, "sheenColorFactor", 3, 0., 1.)?;
        vector(spec, "specularColorFactor", 3, 0., 1.)?;
        vector(volume, "attenuationColor", 3, 0., 1.)?;
        for (obj, key) in [
            (p, "roughnessFactor"),
            (p, "metallicFactor"),
            (coat, "clearcoatFactor"),
            (coat, "clearcoatRoughnessFactor"),
            (sheen, "sheenRoughnessFactor"),
            (spec, "specularFactor"),
            (trans, "transmissionFactor"),
        ] {
            field(obj, key, 0., 1.)?;
        }
        let max = f64::from(f32::MAX);
        field(m, "alphaCutoff", 0., max)?;
        field(block(e, "KHR_materials_ior")?, "ior", 1., max)?;
        field(
            block(e, "KHR_materials_emissive_strength")?,
            "emissiveStrength",
            0.,
            max,
        )?;
        field(volume, "thicknessFactor", 0., max)?;
        field(
            volume,
            "attenuationDistance",
            f64::from(f32::MIN_POSITIVE),
            max,
        )?;
        for (obj, key) in [
            (m, "normalTexture"),
            (m, "occlusionTexture"),
            (m, "emissiveTexture"),
            (p, "baseColorTexture"),
            (p, "metallicRoughnessTexture"),
            (coat, "clearcoatTexture"),
            (coat, "clearcoatNormalTexture"),
            (coat, "clearcoatRoughnessTexture"),
            (sheen, "sheenColorTexture"),
            (sheen, "sheenRoughnessTexture"),
            (spec, "specularTexture"),
            (spec, "specularColorTexture"),
            (trans, "transmissionTexture"),
            (volume, "thicknessTexture"),
        ] {
            if let Some(value) = obj.get(key) {
                map(value, total)?;
            }
        }
    }
    Ok(())
}
