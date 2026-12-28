//! Schema and cross-table invariants required before document publication.
use super::Value;
use super::{
    accessors::{Accessor, View},
    array, charge, check_cancel, meshopt, number, optional, positive, reserved, Error, Result,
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
pub(super) fn header(root: &Value, mut scratch: usize) -> Result<()> {
    if root["asset"]["version"] != "2.0"
        || root["asset"].get("minVersion").is_some_and(|v| v != "2.0")
    {
        return Err(Error::ROOT);
    }
    let used = array(root, "extensionsUsed")?;
    let required = array(root, "extensionsRequired")?;
    for (i, key) in required.iter().enumerate() {
        let name = key.as_str().ok_or(Error::ROOT)?;
        if !matches!(
            name,
            "EXT_meshopt_compression"
                | "KHR_mesh_quantization"
                | "KHR_lights_punctual"
                | "KHR_texture_transform"
                | "KHR_materials_emissive_strength"
                | "KHR_materials_clearcoat"
                | "KHR_materials_sheen"
                | "KHR_materials_specular"
                | "KHR_materials_ior"
                | "KHR_materials_unlit"
                | "KHR_materials_transmission"
                | "KHR_materials_volume"
                | "KHR_texture_basisu"
        ) {
            return Err(Error(4, "/extensionsRequired", Some(i)));
        }
        if !used.iter().any(|e| e == name) || required[..i].iter().any(|e| e == name) {
            return Err(Error::ROOT);
        }
    }
    charge(&mut scratch, used.len() * size_of::<&str>())?;
    let mut names = reserved(used.len())?;
    for key in used {
        names.push(key.as_str().filter(|n| !n.is_empty()).ok_or(Error::ROOT)?);
    }
    names.sort_unstable();
    if names.windows(2).any(|s| s[0] == s[1]) {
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
    super::scene::validate(root)?;
    super::materials::validate(root)?;
    super::animation::validate(root, scratch)?;
    let per_node = size_of::<bool>()
        + size_of::<bool>()
        + size_of::<usize>()
        + size_of::<(usize, usize)>()
        + size_of::<Option<usize>>();
    charge(&mut scratch, array(root, "nodes")?.len() * per_node)?;
    charge(
        &mut scratch,
        array(root, "meshes")?.len() * size_of::<usize>(),
    )?;
    hierarchy(root)
}

/// The nodes that are joints, and how many nodes use each mesh. Wrong references are reported elsewhere.
fn uses(root: &Value) -> Result<(Vec<bool>, Vec<usize>)> {
    let nodes = array(root, "nodes")?;
    let mut joints = super::reserved(nodes.len())?;
    joints.resize(nodes.len(), false);
    for skin in array(root, "skins")? {
        for joint in array(skin, "joints")? {
            if let Some(flag) = number(joint).ok().and_then(|n| joints.get_mut(n)) {
                *flag = true;
            }
        }
    }
    let count = array(root, "meshes")?.len();
    let mut meshes = super::reserved(count)?;
    meshes.resize(count, 0);
    for mesh in nodes.iter().filter_map(|n| n.get("mesh")) {
        if let Some(count) = number(mesh).ok().and_then(|n| meshes.get_mut(n)) {
            *count += 1;
        }
    }
    Ok((joints, meshes))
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
    let (joints, mesh_uses) = uses(root)?;
    for (i, node) in nodes.iter().enumerate() {
        reference(node, "camera", array(root, "cameras")?.len())?;
        reference(node, "skin", array(root, "skins")?.len())?;
        let camera = node.get("camera").is_some();
        let light = node["extensions"].get("KHR_lights_punctual").is_some();
        let mut weight = 1 + usize::from(camera) + 2 * usize::from(light);
        if let Some(id) = node.get("mesh") {
            let id = number(id)?;
            let mesh = meshes.get(id).ok_or_else(|| Error::at("/nodes", i))?;
            let primitives = array(mesh, "primitives")?.len();
            // C# puts a group around the parts of a shared mesh, unless the node is that group.
            let group = primitives > 1 && mesh_uses[id] > 1 && (camera || light || joints[i]);
            weight += primitives + usize::from(group);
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
    // Each scene constructs a Group, including the synthetic empty scene.
    charge(&mut left, scenes.len().max(1))?;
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
pub(super) fn finish(
    root: &Value,
    sections: &[Vec<u8>],
    slots: &[usize],
    left: &mut usize,
    max_image: usize,
    stop: &AtomicBool,
) -> Result<Vec<u8>> {
    let source = array(root, "buffers")?;
    let descriptors = array(root, "bufferViews")?;
    charge(
        left,
        source.len() * (size_of::<&[u8]>() + 1)
            + descriptors.len() * size_of::<View>()
            + array(root, "accessors")?.len() * size_of::<Accessor>(),
    )?;
    let mut buffers = reserved(source.len())?;
    let mut used = reserved(source.len())?;
    used.resize(source.len(), false);
    for (i, b) in source.iter().enumerate() {
        let n = positive(&b["byteLength"])?;
        let slot = slots[i];
        let bytes = if slot == 0 {
            &[][..]
        } else {
            sections
                .get(slot)
                .and_then(|s| s.get(..n))
                .ok_or_else(|| Error::at("/buffers", i))?
        };
        buffers.push(bytes);
    }
    let packed = meshopt::pack(root, &buffers, left, stop)?;
    let mut views = reserved(descriptors.len())?;
    let mut record = 0;
    for (i, v) in descriptors.iter().enumerate() {
        check_cancel(stop)?;
        let id = number(&v["buffer"])?;
        let b = source.get(id).ok_or(Error::ROOT)?;
        let length = positive(&v["byteLength"])?;
        let end = optional(v, "byteOffset")?
            .checked_add(length)
            .ok_or(Error::ROOT)?;
        if end > positive(&b["byteLength"])? {
            return Err(Error::at("/bufferViews", i));
        }
        let view = if v["extensions"].get(meshopt::KEY).is_some() {
            used[id] = true;
            let data = meshopt::slice(&packed, record, i, length)?;
            record += 1;
            View::decoded(v, data)
        } else {
            View::new(v, &buffers)
        };
        views.push(view.map_err(|_| Error::at("/bufferViews", i))?);
    }
    if slots
        .iter()
        .zip(used)
        .any(|(&slot, referenced)| slot == 0 && !referenced)
    {
        return Err(Error::ROOT);
    }
    let mut work = 16 << 20;
    let fallback = !packed.is_empty() && !meshopt::required(root)?;
    let first = 1 + slots.iter().filter(|&&slot| slot != 0).count();
    images(
        root,
        &sections[first..],
        &views,
        fallback.then_some(buffers.as_slice()),
        left,
        max_image,
        stop,
    )?;
    if fallback {
        // Reuse the view directory and the remaining work allowance. The real
        // fallback must stand alone even when this reader selects compressed data.
        validate_payload(root, &views, stop, &mut work, *left)?;
        for (i, v) in descriptors.iter().enumerate() {
            if v["extensions"].get(meshopt::KEY).is_some() {
                views[i] = View::new(v, &buffers).map_err(|_| Error::at("/bufferViews", i))?;
            }
        }
    }
    validate_payload(root, &views, stop, &mut work, *left)?;
    Ok(packed)
}

fn validate_payload(
    root: &Value,
    views: &[View],
    stop: &AtomicBool,
    work: &mut usize,
    available: usize,
) -> Result<()> {
    let mut accessors = super::reserved(array(root, "accessors")?.len())?;
    for (i, v) in array(root, "accessors")?.iter().enumerate() {
        check_cancel(stop)?;
        accessors.push(Accessor::new(v, views, stop, work).map_err(|e| {
            if e == Error::ROOT {
                Error::at("/accessors", i)
            } else {
                e
            }
        })?);
    }
    for (i, tex) in array(root, "textures")?.iter().enumerate() {
        // KHR_texture_basisu is the only extension-defined image source; its ordinary `source` is optional.
        let images = array(root, "images")?.len();
        let basisu = tex["extensions"].get("KHR_texture_basisu");
        if let Some(ext) = basisu {
            if ext.get("source").is_none() {
                return Err(Error::at("/textures", i));
            }
            reference(ext, "source", images).map_err(|_| Error::at("/textures", i))?;
        } else if tex.get("source").is_none() && tex.get("extensions").is_some() {
            return Err(Error::at("/textures", i));
        }
        reference(tex, "source", images)?;
        reference(tex, "sampler", array(root, "samplers")?.len())?;
    }
    let quant = array(root, "extensionsUsed")?
        .iter()
        .any(|e| e == "KHR_mesh_quantization");
    let meshes = array(root, "meshes")?;
    let mut scratch = available;
    charge(&mut scratch, meshes.len() * size_of::<usize>())?;
    let mut limits = reserved(meshes.len())?;
    limits.resize(meshes.len(), usize::MAX);
    for node in array(root, "nodes")? {
        if let Some(skin) = node.get("skin") {
            let joints = array(
                array(root, "skins")?
                    .get(number(skin)?)
                    .ok_or(Error::ROOT)?,
                "joints",
            )?
            .len();
            let limit = limits.get_mut(number(&node["mesh"])?).ok_or(Error::ROOT)?;
            *limit = (*limit).min(joints);
        }
    }
    for (mesh, limit) in meshes.iter().zip(limits) {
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
            primitive(p, &accessors, array(root, "materials")?.len(), quant, limit)?;
        }
    }
    rig(root, &accessors, available)
}
fn rig(root: &Value, accessors: &[Accessor], available: usize) -> Result<()> {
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
        let mut scratch = available;
        charge(&mut scratch, joints.len() * size_of::<usize>())?;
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
            // Without a node, the channel belongs to an extension. It is kept but not played.
            if target.get("node").is_none() {
                continue;
            }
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
            if output.columns != 1
                || output.lanes != lanes
                || output.count != count
                || (output.kind != 5126 && !(output.normalized && (lanes == 1 || lanes == 4)))
            {
                return Err(Error::ROOT);
            }
        }
    }
    Ok(())
}
fn primitive(
    p: &Value,
    a: &[Accessor],
    materials: usize,
    quant: bool,
    joints: usize,
) -> Result<()> {
    reference(p, "material", materials)?;
    let attrs = p["attributes"].as_object().ok_or(Error::ROOT)?;
    let get = |v: &Value| a.get(number(v)?).ok_or(Error::ROOT);
    let pos = get(&p["attributes"]["POSITION"])?;
    if !(pos.kind == 5126 || quant && matches!(pos.kind, 5120..=5123))
        || pos.lanes != 3
        || !pos.bounded
    {
        return Err(Error::ROOT);
    }
    if joints != usize::MAX && p["attributes"].get("JOINTS_0").is_none() {
        return Err(Error::ROOT);
    }
    for (name, id) in attrs {
        let attr = get(id)?;
        let float = attr.kind == 5126;
        let unsigned = matches!(attr.kind, 5121 | 5123);
        let unit = float || unsigned && attr.normalized;
        let normal = float || quant && matches!(attr.kind, 5120 | 5122) && attr.normalized;
        let paired = |key: &str, suffix: &str| {
            attrs
                .binary_search_by(|(name, _)| name.bytes().cmp(key.bytes().chain(suffix.bytes())))
                .is_ok()
        };
        let valid = match name.as_str() {
            "NORMAL" => attr.lanes == 3 && normal,
            "TANGENT" => attr.lanes == 4 && normal,
            n if n.starts_with("TEXCOORD_") => {
                attr.lanes == 2 && (unit || quant && matches!(attr.kind, 5120..=5123))
            }
            n if n.starts_with("COLOR_") => matches!(attr.lanes, 3 | 4) && unit,
            n if n.starts_with("JOINTS_") => {
                attr.lanes == 4
                    && unsigned
                    && !attr.normalized
                    && attr.max_joint < joints
                    && paired("WEIGHTS_", &n[7..])
            }
            n if n.starts_with("WEIGHTS_") => attr.lanes == 4 && unit && paired("JOINTS_", &n[8..]),
            _ => true,
        };
        if !valid || attr.columns != 1 || attr.count != pos.count {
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
                || !(delta.kind == 5126 || quant && matches!(delta.kind, 5120 | 5122))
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
fn images(
    root: &Value,
    external: &[Vec<u8>],
    views: &[View],
    fallback: Option<&[&[u8]]>,
    left: &mut usize,
    mut allowance: usize,
    stop: &AtomicBool,
) -> Result<()> {
    let items = array(root, "images")?;
    let descriptors = array(root, "bufferViews")?;
    let capacity = items
        .len()
        .checked_mul(1 + usize::from(fallback.is_some()))
        .ok_or(Error::LIMIT)?;
    charge(
        left,
        capacity
            .checked_mul(size_of::<(&[u8], usize)>())
            .ok_or(Error::LIMIT)?,
    )?;
    let mut spans = reserved(capacity)?;
    let mut iter = external.iter();
    for (i, item) in items.iter().enumerate() {
        check_cancel(stop)?;
        let data = if let Some(view) = item.get("bufferView") {
            if !item["mimeType"].is_string() {
                return Err(Error::at("/images", i));
            }
            let index = number(view)?;
            let descriptor = descriptors.get(index).ok_or(Error::ROOT)?;
            if let Some(buffers) = fallback {
                if descriptor["extensions"].get(meshopt::KEY).is_some() {
                    spans.push((View::new(descriptor, buffers)?.bytes, i));
                }
            }
            views.get(index).ok_or(Error::ROOT)?.bytes
        } else {
            iter.next().ok_or(Error::ROOT)?.as_slice()
        };
        spans.push((data, i));
    }
    spans.sort_unstable_by_key(|(b, i)| (b.as_ptr(), b.len(), *i));
    let groups = || spans.chunk_by(|(a, _), (b, _)| std::ptr::eq(*a, *b));
    let edge = if allowance == 8 << 20 { 2048 } else { 4096 };
    for group in groups() {
        check_cancel(stop)?;
        charge(&mut allowance, group[0].0.len())
            .map_err(|e| Error(e.0, "/images", Some(group[0].1)))?;
    }
    for group in groups() {
        let (bytes, i) = group[0];
        // KTX2 images are validated by op 10 when the KTX2 loader reads them (plan F3a-3 K4).
        let mime = if bytes.starts_with(&super::ktx2::IDENTIFIER) {
            "image/ktx2"
        } else {
            validate_image(bytes, None, stop, edge).map_err(|e| Error(e.0, "/images", Some(i)))?;
            if bytes.starts_with(&[255, 216]) {
                "image/jpeg"
            } else {
                "image/png"
            }
        };
        for &(_, index) in group {
            check_cancel(stop)?;
            if items[index].get("mimeType").is_some_and(|s| s != mime) {
                return Err(Error::at("/images", index));
            }
        }
    }
    Ok(())
}
fn validate_image(bytes: &[u8], mime: Option<&str>, stop: &AtomicBool, edge: u32) -> Result<()> {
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
        let mut markers = 0;
        loop {
            check_cancel(stop)?;
            markers += 1;
            if markers > 4096 {
                return Err(Error::LIMIT);
            }
            while data.starts_with(&[255, 255]) {
                if data.len() % 4096 == 0 {
                    check_cancel(stop)?;
                }
                data = &data[1..];
            }
            let [255, tag, a, b, ..] = data else {
                return Err(Error::ROOT);
            };
            let len = usize::from(u16::from_be_bytes([*a, *b]));
            if len < 2 {
                return Err(Error::ROOT);
            }
            let next = data.get(len + 2..).ok_or(Error::ROOT)?;
            if matches!(tag, 195 | 197..=207 | 220 | 222 | 223) {
                return Err(Error(4, "", None));
            }
            if matches!(tag, 192..=194) {
                let [precision, h1, h2, w1, w2, count, components @ ..] = &data[4..len + 2] else {
                    return Err(Error::ROOT);
                };
                if *count == 0 || components.len() != 3 * usize::from(*count) {
                    return Err(Error::ROOT);
                }
                if *precision != 8 || !matches!(*count, 1 | 3) {
                    return Err(Error(4, "", None));
                }
                break (
                    u32::from(u16::from_be_bytes([*w1, *w2])),
                    u32::from(u16::from_be_bytes([*h1, *h2])),
                );
            }
            data = next;
        }
    };
    if w == 0 || h == 0 {
        return Err(Error::ROOT);
    }
    if w <= edge && h <= edge {
        Ok(())
    } else {
        Err(Error::LIMIT)
    }
}

fn cameras(root: &Value) -> Result<()> {
    // Match the precision used by the managed projection matrices before comparing planes.
    let scalar = |v: &Value| {
        v.as_f64()
            .filter(|x| x.abs() <= f64::from(f32::MAX))
            .map(|x| x as f32)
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
                    || fov >= std::f32::consts::PI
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
