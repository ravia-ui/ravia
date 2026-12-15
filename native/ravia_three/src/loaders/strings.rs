//! Decode a JSON string without allocating scratch beyond the input byte length.
use super::{Error, Result};
fn hex(chars: &mut std::str::Chars<'_>) -> Result<u32> {
    let mut unit = 0;
    for _ in 0..4 {
        unit = unit * 16
            + chars
                .next()
                .and_then(|c| c.to_digit(16))
                .ok_or(Error::ROOT)?;
    }
    Ok(unit)
}
fn unicode(chars: &mut std::str::Chars<'_>) -> Result<char> {
    let first = hex(chars)?;
    let code = if (0xd800..=0xdbff).contains(&first) {
        if chars.next() != Some('\\') || chars.next() != Some('u') {
            return Err(Error::ROOT);
        }
        let low = hex(chars)?;
        if !(0xdc00..=0xdfff).contains(&low) {
            return Err(Error::ROOT);
        }
        0x10000 + ((first - 0xd800) << 10) + (low - 0xdc00)
    } else {
        first
    };
    char::from_u32(code).ok_or(Error::ROOT)
}

pub(super) fn decode(raw: &[u8]) -> Result<String> {
    let mut text = String::new();
    text.try_reserve_exact(raw.len())
        .map_err(|_| Error::LIMIT)?;
    let mut chars = std::str::from_utf8(raw).map_err(|_| Error::ROOT)?.chars();
    while let Some(c) = chars.next() {
        if c != '\\' {
            text.push(c);
            continue;
        }
        text.push(match chars.next() {
            Some(ch @ ('"' | '\\' | '/')) => ch,
            Some('n') => '\n',
            Some('t') => '\t',
            Some('f') => '\x0c',
            Some('b') => '\x08',
            Some('r') => '\r',
            Some('u') => unicode(&mut chars)?,
            _ => return Err(Error::ROOT),
        });
    }
    Ok(text)
}
