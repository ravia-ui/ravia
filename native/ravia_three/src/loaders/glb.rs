//! GLB envelope validation. Chunk payloads borrow only the current ingress buffer.
use super::{Error, Result};

fn word(bytes: &[u8], offset: usize) -> Result<usize> {
    let raw = bytes.get(offset..offset + 4).ok_or(Error::ROOT)?;
    Ok(u32::from_le_bytes(raw.try_into().map_err(|_| Error::ROOT)?) as usize)
}

pub(super) fn split(bytes: &[u8]) -> Result<(&[u8], Option<&[u8]>)> {
    if !bytes.starts_with(b"glTF") {
        return Ok((bytes, None));
    }
    if word(bytes, 4)? != 2 || word(bytes, 8)? != bytes.len() {
        return Err(Error::ROOT);
    }
    let mut at = 12;
    let mut json = None;
    let mut bin = None;
    let mut ordinal = 0;
    while at < bytes.len() {
        let n = word(bytes, at)?;
        let kind = word(bytes, at + 4)?;
        at += 8;
        let end = at.checked_add(n).ok_or(Error::ROOT)?;
        let chunk = bytes.get(at..end).ok_or(Error::ROOT)?;
        if n % 4 != 0 {
            return Err(Error::ROOT);
        }
        match (ordinal, kind) {
            (0, 0x4e4f_534a) => json = Some(chunk),
            (1, 0x004e_4942) => bin = Some(chunk),
            (0, _) | (_, 0x4e4f_534a | 0x004e_4942) => return Err(Error::ROOT),
            _ => {}
        }
        ordinal += 1;
        at = end;
    }
    Ok((json.ok_or(Error::ROOT)?, bin))
}
