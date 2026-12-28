//! Additional cross-channel and sampler constraints.
use super::{array, number, reserved, Error, Result, Value};
pub(super) fn validate(root: &Value, available: usize) -> Result<()> {
    for clip in array(root, "animations")? {
        for track in array(clip, "samplers")? {
            if track
                .get("interpolation")
                .is_some_and(|v| !matches!(v.as_str(), Some("STEP" | "LINEAR" | "CUBICSPLINE")))
            {
                return Err(Error::ROOT);
            }
        }
        let channels = array(clip, "channels")?;
        let mut scratch = available;
        super::charge(&mut scratch, channels.len() * size_of::<(usize, &str)>())?;
        let mut keys = reserved(channels.len())?;
        for c in channels {
            let target = &c["target"];
            let path = target["path"].as_str().ok_or(Error::ROOT)?;
            if let Some(node) = target.get("node") {
                keys.push((number(node)?, path));
            }
        }
        keys.sort_unstable();
        if keys.windows(2).any(|p| p[0] == p[1]) {
            return Err(Error::ROOT);
        }
    }
    Ok(())
}
