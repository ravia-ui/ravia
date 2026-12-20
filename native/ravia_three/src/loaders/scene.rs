//! Checks that must hold before graph creation or scheduling an image decode.
use super::{array, number, Error, Result, Value};

pub(super) fn scalar(v: &Value, min: f64, max: f64) -> Result<f64> {
    v.as_f64()
        .filter(|x| *x >= min && *x <= max)
        .ok_or(Error::ROOT)
}
pub(super) fn field(v: &Value, key: &str, min: f64, max: f64) -> Result<()> {
    if let Some(item) = v.get(key) {
        scalar(item, min, max)?;
    }
    Ok(())
}
pub(super) fn vector(v: &Value, key: &str, n: usize, min: f64, max: f64) -> Result<()> {
    if let Some(a) = v.get(key) {
        let values = a
            .as_array()
            .filter(|items| items.len() == n)
            .ok_or(Error::ROOT)?;
        for x in values {
            scalar(x, min, max)?;
        }
    }
    Ok(())
}
pub(super) fn validate(root: &Value) -> Result<()> {
    let lights = array(&root["extensions"]["KHR_lights_punctual"], "lights")?;
    for light in lights {
        let kind = light["type"].as_str().ok_or(Error::ROOT)?;
        if !matches!(kind, "point" | "directional" | "spot") {
            return Err(Error::ROOT);
        }
        vector(light, "color", 3, 0., 1.)?;
        field(light, "intensity", 0., f64::from(f32::MAX))?;
        field(
            light,
            "range",
            f64::from(f32::MIN_POSITIVE),
            f64::from(f32::MAX),
        )?;
        if let Some(spot) = light.get("spot") {
            if kind != "spot" || !spot.is_object() {
                return Err(Error::ROOT);
            }
            let angle = |k: &str, default: f64| {
                spot.get(k)
                    .map_or(Ok(default), |v| scalar(v, 0., std::f64::consts::FRAC_PI_2))
            };
            if angle("innerConeAngle", 0.)? >= angle("outerConeAngle", std::f64::consts::FRAC_PI_4)?
            {
                return Err(Error::ROOT);
            }
        }
    }
    for (i, node) in array(root, "nodes")?.iter().enumerate() {
        let fail = || Error::at("/nodes", i);
        if let Some(ext) = node["extensions"].get("KHR_lights_punctual") {
            if number(&ext["light"])? >= lights.len() {
                return Err(fail());
            }
        }
        if let Some(q) = node.get("rotation") {
            let q = q.as_array().ok_or_else(fail)?;
            let norm = q
                .iter()
                .try_fold(0., |sum, v| scalar(v, -1., 1.).map(|x| x.mul_add(x, sum)))?;
            if (norm - 1.).abs() > 0.001 {
                return Err(fail());
            }
        }
        if node.get("weights").is_some() {
            let m = array(root, "meshes")?
                .get(number(&node["mesh"])?)
                .ok_or_else(fail)?;
            vector(
                node,
                "weights",
                array(&m["primitives"][0], "targets")?.len(),
                -f64::from(f32::MAX),
                f64::from(f32::MAX),
            )?;
        }
    }
    Ok(())
}
