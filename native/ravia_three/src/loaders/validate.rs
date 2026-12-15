//! Schema and cross-table invariants required before document publication.
use super::Value;
use super::{
    accessors::{Accessor, View},
    array, check_cancel, number, positive, Error, Result,
};
use std::sync::atomic::AtomicBool;

fn reference(v: &Value, key: &str, count: usize) -> Result<()> {
    if let Some(id) = v.get(key) {
        if number(id)? >= count {
            return Err(Error::ROOT);
        }
    }
    Ok(())
}
pub(super) fn header(root: &Value) -> Result<()> {
    if root["asset"]["version"] != "2.0"
        || root["asset"].get("minVersion").is_some_and(|v| v != "2.0")
    {
        return Err(Error::ROOT);
    }
    if !array(root, "extensionsRequired")?.is_empty() {
        return Err(Error(4, "/extensionsRequired", Some(0)));
    }
    if array(root, "extensionsUsed")?
        .iter()
        .any(|e| !e.is_string())
    {
        return Err(Error::ROOT);
    }
    for key in [
        "scenes",
        "nodes",
        "meshes",
        "materials",
        "buffers",
        "bufferViews",
        "accessors",
        "images",
        "textures",
        "samplers",
        "cameras",
        "animations",
        "skins",
    ] {
        if array(root, key)?.iter().any(|e| !e.is_object()) {
            return Err(Error::ROOT);
        }
    }
    cameras(root)?;
    hierarchy(root)
}

fn hierarchy(root: &Value) -> Result<()> {
    let nodes = array(root, "nodes")?;
    let scenes = array(root, "scenes")?;
    let meshes = array(root, "meshes")?;
    reference(root, "scene", scenes.len())?;
    if nodes.len() > 16384 {
        return Err(Error::LIMIT);
    }
    let mut parent = super::reserved(nodes.len())?;
    parent.resize(nodes.len(), false);
    let mut weights = super::reserved(nodes.len())?;
    for (i, node) in nodes.iter().enumerate() {
        reference(node, "camera", array(root, "cameras")?.len())?;
        reference(node, "skin", array(root, "skins")?.len())?;
        let mut weight = 1
            + usize::from(node.get("camera").is_some())
            + 2 * usize::from(node["extensions"].get("KHR_lights_punctual").is_some());
        if let Some(id) = node.get("mesh") {
            let mesh = meshes
                .get(number(id)?)
                .ok_or_else(|| Error::at("/nodes", i))?;
            weight += array(mesh, "primitives")?.len();
        }
        weights.push(weight);
        for (k, n) in [
            ("matrix", 16),
            ("scale", 3),
            ("rotation", 4),
            ("translation", 3),
        ] {
            if let Some(a) = node.get(k) {
                if (k != "matrix" && node.get("matrix").is_some())
                    || a.as_array().is_none_or(|a| {
                        a.len() != n
                            || a.iter()
                                .any(|v| v.as_f64().is_none_or(|x| x.abs() > f64::from(f32::MAX)))
                    })
                {
                    return Err(Error::at("/nodes", i));
                }
            }
        }
        for child in array(node, "children")? {
            let flag = parent
                .get_mut(number(child)?)
                .ok_or_else(|| Error::at("/nodes", i))?;
            if *flag {
                return Err(Error::at("/nodes", i));
            }
            *flag = true;
        }
    }
    let mut stack = super::reserved(nodes.len())?;
    let mut visited = 0;
    for (id, p) in parent.iter().enumerate() {
        if *p {
            continue;
        }
        stack.push((id, 1));
        while let Some((j, depth)) = stack.pop() {
            if depth > 128 {
                return Err(Error::LIMIT);
            }
            visited += 1;
            if id != j {
                weights[id] += weights[j];
            }
            for c in array(&nodes[j], "children")? {
                stack.push((number(c)?, depth + 1));
            }
        }
    }
    if visited != nodes.len() {
        return Err(Error::ROOT);
    }
    let mut left = 16384;
    let mut seen = super::reserved(nodes.len())?;
    seen.resize(nodes.len(), None);
    for (i, s) in scenes.iter().enumerate() {
        for n in array(s, "nodes")? {
            let j = number(n)?;
            if j >= nodes.len() || parent[j] || seen[j] == Some(i) {
                return Err(Error::at("/scenes", i));
            }
            seen[j] = Some(i);
            super::charge(&mut left, weights[j])?;
        }
    }
    Ok(())
}
pub(super) fn finish(root: &Value, sections: &[Vec<u8>], stop: &AtomicBool) -> Result<()> {
    let mut buffers = super::reserved(array(root, "buffers")?.len())?;
    for (i, b) in array(root, "buffers")?.iter().enumerate() {
        let n = positive(&b["byteLength"])?;
        buffers.push(
            sections
                .get(i + 1)
                .and_then(|s| s.get(..n))
                .ok_or_else(|| Error::at("/buffers", i))?,
        );
    }
    let mut views = super::reserved(array(root, "bufferViews")?.len())?;
    for (i, v) in array(root, "bufferViews")?.iter().enumerate() {
        views.push(View::new(v, &buffers).map_err(|_| Error::at("/bufferViews", i))?);
    }
    let mut accessors = super::reserved(array(root, "accessors")?.len())?;
    let mut work = 16 << 20;
    for (i, v) in array(root, "accessors")?.iter().enumerate() {
        check_cancel(stop)?;
        accessors.push(Accessor::new(v, &views, stop, &mut work).map_err(|e| {
            if e == Error::ROOT {
                Error::at("/accessors", i)
            } else {
                e
            }
        })?);
    }
    let mut image_index = buffers.len() + 1;
    for (i, image) in array(root, "images")?.iter().enumerate() {
        let bytes = if let Some(view) = image.get("bufferView") {
            if !image["mimeType"].is_string() {
                return Err(Error::at("/images", i));
            }
            views.get(number(view)?).ok_or(Error::ROOT)?.bytes
        } else {
            image_index += 1;
            sections.get(image_index - 1).ok_or(Error::ROOT)?.as_slice()
        };
        validate_image(bytes, image["mimeType"].as_str()).map_err(|_| Error::at("/images", i))?;
    }
    for tex in array(root, "textures")? {
        reference(tex, "source", array(root, "images")?.len())?;
        reference(tex, "sampler", array(root, "samplers")?.len())?;
    }
    for mat in array(root, "materials")? {
        for map in [
            &mat["normalTexture"],
            &mat["emissiveTexture"],
            &mat["occlusionTexture"],
            &mat["pbrMetallicRoughness"]["baseColorTexture"],
            &mat["pbrMetallicRoughness"]["metallicRoughnessTexture"],
        ] {
            if !map.is_null() && number(&map["index"])? >= array(root, "textures")?.len() {
                return Err(Error::ROOT);
            }
        }
    }
    for mesh in array(root, "meshes")? {
        let primitives = array(mesh, "primitives")?;
        if primitives.is_empty() {
            return Err(Error::ROOT);
        }
        let targets = array(&primitives[0], "targets")?.len();
        if mesh.get("weights").is_some() && array(mesh, "weights")?.len() != targets {
            return Err(Error::ROOT);
        }
        for p in primitives {
            if array(p, "targets")?.len() != targets {
                return Err(Error::ROOT);
            }
            primitive(p, &accessors, array(root, "materials")?.len())?;
        }
    }
    rig(root, &accessors)
}
fn rig(root: &Value, accessors: &[Accessor]) -> Result<()> {
    for skin in array(root, "skins")? {
        let joints = array(skin, "joints")?;
        if joints.is_empty()
            || joints.iter().any(|j| {
                number(j)
                    .ok()
                    .is_none_or(|n| n >= root["nodes"].as_array().map_or(0, Vec::len))
            })
        {
            return Err(Error::ROOT);
        }
        let mut ids = super::reserved(joints.len())?;
        for j in joints {
            ids.push(number(j)?);
        }
        ids.sort_unstable();
        if ids.windows(2).any(|w| w[0] == w[1]) {
            return Err(Error::ROOT);
        }
        if let Some(id) = skin.get("inverseBindMatrices") {
            let m = accessors.get(number(id)?).ok_or(Error::ROOT)?;
            if m.kind != 5126
                || m.lanes != 16
                || m.count < joints.len()
                || m.affine_count != m.count
            {
                return Err(Error::ROOT);
            }
        }
        reference(skin, "skeleton", array(root, "nodes")?.len())?;
    }
    for animation in array(root, "animations")? {
        let samplers = array(animation, "samplers")?;
        let channels = array(animation, "channels")?;
        if samplers.is_empty() || channels.is_empty() {
            return Err(Error::ROOT);
        }
        let get = |v: &Value| accessors.get(number(v)?).ok_or(Error::ROOT);
        for sample in samplers {
            let time = get(&sample["input"])?;
            if time.kind != 5126 || time.lanes != 1 || !time.timeline || !time.bounded {
                return Err(Error::ROOT);
            }
            get(&sample["output"])?;
        }
        for channel in channels {
            let sampler = samplers
                .get(number(&channel["sampler"])?)
                .ok_or(Error::ROOT)?;
            let target = &channel["target"];
            let output = get(&sampler["output"])?;
            let mut count = get(&sampler["input"])?.count;
            match sampler.get("interpolation") {
                None => {}
                Some(v) if v == "CUBICSPLINE" => count *= 3,
                Some(v) if v == "STEP" || v == "LINEAR" => {}
                _ => return Err(Error::ROOT),
            }
            let node = array(root, "nodes")?
                .get(number(&target["node"])?)
                .ok_or(Error::ROOT)?;
            if node.get("matrix").is_some() {
                return Err(Error::ROOT);
            }
            let lanes = match target["path"].as_str() {
                Some("rotation") => 4,
                Some("translation" | "scale") => 3,
                Some("weights") => {
                    let mesh = array(root, "meshes")?
                        .get(number(&node["mesh"])?)
                        .ok_or(Error::ROOT)?;
                    count = count
                        .checked_mul(array(&mesh["primitives"][0], "targets")?.len())
                        .ok_or(Error::LIMIT)?;
                    1
                }
                _ => return Err(Error::ROOT),
            };
            if output.lanes != lanes
                || output.count != count
                || (output.kind != 5126 && !(output.normalized && (lanes == 1 || lanes == 4)))
            {
                return Err(Error::ROOT);
            }
        }
    }
    Ok(())
}
fn primitive(p: &Value, a: &[Accessor], materials: usize) -> Result<()> {
    reference(p, "material", materials)?;
    let attrs = p["attributes"].as_object().ok_or(Error::ROOT)?;
    let get = |v: &Value| a.get(number(v)?).ok_or(Error::ROOT);
    let pos = get(&p["attributes"]["POSITION"])?;
    if pos.kind != 5126 || pos.lanes != 3 || !pos.bounded {
        return Err(Error::ROOT);
    }
    for (_, id) in attrs {
        if get(id)?.count != pos.count {
            return Err(Error::ROOT);
        }
    }
    for target in array(p, "targets")? {
        let deltas = target.as_object().ok_or(Error::ROOT)?;
        if deltas.is_empty() {
            return Err(Error::ROOT);
        }
        for (semantic, id) in deltas {
            let delta = get(id)?;
            if delta.count != pos.count
                || delta.kind != 5126
                || (matches!(semantic.as_str(), "POSITION" | "NORMAL" | "TANGENT")
                    && delta.lanes != 3)
                || (semantic == "POSITION" && !delta.bounded)
                || p["attributes"].get(semantic).is_none()
            {
                return Err(Error::ROOT);
            }
        }
    }
    let n = if let Some(id) = p.get("indices") {
        let idx = get(id)?;
        if idx.normalized || idx.maximum.is_none_or(|max| max >= pos.count) {
            return Err(Error::ROOT);
        }
        idx.count
    } else {
        pos.count
    };
    let mode = p.get("mode").map_or(Ok(4), number)?;
    if match mode {
        0 => true,
        1 => n % 2 == 0,
        2 | 3 => n >= 2,
        4 => n % 3 == 0,
        5 | 6 => n >= 3,
        _ => false,
    } {
        Ok(())
    } else {
        Err(Error::ROOT)
    }
}
fn validate_image(bytes: &[u8], mime: Option<&str>) -> Result<()> {
    let (w, h) = if let [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, a, b, c, d, e, f, g, h, ..] =
        bytes
    {
        if mime.is_some_and(|m| m != "image/png") {
            return Err(Error::ROOT);
        }
        (
            u32::from_be_bytes([*a, *b, *c, *d]),
            u32::from_be_bytes([*e, *f, *g, *h]),
        )
    } else {
        if mime.is_some_and(|m| m != "image/jpeg") {
            return Err(Error::ROOT);
        }
        let mut data = bytes.strip_prefix(&[255, 216]).ok_or(Error::ROOT)?;
        loop {
            let [255, tag, a, b, ..] = data else {
                return Err(Error::ROOT);
            };
            let len = usize::from(u16::from_be_bytes([*a, *b]));
            if len < 2 {
                return Err(Error::ROOT);
            }
            let next = data.get(len + 2..).ok_or(Error::ROOT)?;
            if matches!(tag, 192..=194) {
                let [_, _, _, _, _, h1, h2, w1, w2, ..] = data else {
                    return Err(Error::ROOT);
                };
                break (
                    u32::from(u16::from_be_bytes([*w1, *w2])),
                    u32::from(u16::from_be_bytes([*h1, *h2])),
                );
            }
            data = next;
        }
    };
    if (1..=8192).contains(&w) && (1..=8192).contains(&h) {
        Ok(())
    } else {
        Err(Error::LIMIT)
    }
}

fn cameras(root: &Value) -> Result<()> {
    let scalar = |v: &Value| {
        v.as_f64()
            .filter(|x| x.abs() <= f64::from(f32::MAX))
            .ok_or(Error::ROOT)
    };
    for camera in array(root, "cameras")? {
        match camera["type"].as_str() {
            Some("perspective") => {
                let p = &camera["perspective"];
                let near = scalar(&p["znear"])?;
                let fov = scalar(&p["yfov"])?;
                if near <= 0.0
                    || fov <= 0.0
                    || fov >= std::f64::consts::PI
                    || (p.get("zfar").is_some() && scalar(&p["zfar"])? <= near)
                    || (p.get("aspectRatio").is_some() && scalar(&p["aspectRatio"])? <= 0.0)
                {
                    return Err(Error::ROOT);
                }
            }
            Some("orthographic") => {
                let p = &camera["orthographic"];
                let near = scalar(&p["znear"])?;
                if near < 0.0
                    || scalar(&p["zfar"])? <= near
                    || scalar(&p["xmag"])? == 0.0
                    || scalar(&p["ymag"])? == 0.0
                {
                    return Err(Error::ROOT);
                }
            }
            _ => return Err(Error::ROOT),
        }
    }
    Ok(())
}
