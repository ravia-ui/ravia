//! Typed directory followed by the validated, typed source table and little-endian resource sections.
use super::{array, charge, Error, Result, Value};
use std::io::Write;

pub(super) fn describe(
    root: &Value,
    sections: &[Vec<u8>],
    slots: &[usize],
    left: &mut usize,
) -> Result<Vec<u8>> {
    if sections.len() > 259 {
        return Err(Error::LIMIT);
    }
    // Count with the same formatter, including JSON escapes and decimal widths.
    // The counting sink cannot fail: serde_json boxes an I/O error on a short write.
    let mut count = DirectorySize(0);
    write_directory(root, sections, slots, &mut count)?;
    if count.0 > 65536 {
        return Err(Error::LIMIT);
    }
    charge(left, count.0)?;
    let mut bytes = super::reserved(count.0)?;
    bytes.resize(count.0, 0);
    write_directory(root, sections, slots, bytes.as_mut_slice())?;
    Ok(bytes)
}

struct DirectorySize(usize);

impl Write for DirectorySize {
    fn write(&mut self, buf: &[u8]) -> std::io::Result<usize> {
        self.0 = self.0.saturating_add(buf.len());
        Ok(buf.len())
    }

    fn flush(&mut self) -> std::io::Result<()> {
        Ok(())
    }
}

fn write_directory(
    root: &Value,
    sections: &[Vec<u8>],
    slots: &[usize],
    mut out: impl Write,
) -> Result<()> {
    write!(
        out,
        r#"{{"version":2,"scenes":{},"nodes":{}"#,
        array(root, "scenes")?.len(),
        array(root, "nodes")?.len()
    )
    .map_err(|_| Error::LIMIT)?;
    for (field, key) in [
        ("extensions", "extensionsUsed"),
        ("required", "extensionsRequired"),
    ] {
        write!(out, r#","{field}":["#).map_err(|_| Error::LIMIT)?;
        for (i, key) in array(root, key)?.iter().enumerate() {
            if i != 0 {
                out.write_all(b",").map_err(|_| Error::LIMIT)?;
            }
            serde::Serialize::serialize(
                key.as_str().ok_or(Error::ROOT)?,
                &mut serde_json::Serializer::new(&mut out),
            )
            .map_err(|_| Error::LIMIT)?;
        }
        out.write_all(b"]").map_err(|_| Error::LIMIT)?;
    }
    out.write_all(br#","sections":["#)
        .map_err(|_| Error::LIMIT)?;
    let mut buffers = slots.iter().enumerate().filter(|(_, slot)| **slot != 0);
    let mut images = array(root, "images")?
        .iter()
        .enumerate()
        .filter(|(_, v)| v.get("uri").is_some());
    for (i, s) in sections.iter().enumerate() {
        let (kind, index) = if i == 0 {
            ("table-v1", 0)
        } else if let Some((j, &slot)) = buffers.next() {
            if slot != i {
                return Err(Error::ROOT);
            }
            ("buffer", j)
        } else if let Some((j, _)) = images.next() {
            ("image", j)
        } else if i == sections.len() - 1 {
            ("decoded", 0)
        } else {
            return Err(Error::ROOT);
        };
        let separator = if i == 0 { "" } else { "," };
        write!(
            out,
            r#"{separator}{{"kind":"{kind}","length":{},"index":{index}}}"#,
            s.len()
        )
        .map_err(|_| Error::LIMIT)?;
    }
    if buffers.next().is_some() || images.next().is_some() {
        return Err(Error::ROOT);
    }
    out.write_all(b"]}").map_err(|_| Error::LIMIT)?;
    Ok(())
}

// A typed, self-delimiting preorder table. Key strings are rows too. Each array
// or object has a u32 count, each string a u32 UTF-8 byte length. Numeric payloads
// are native-independent little-endian u64, i64 or f64. No JSON reparse on adoption.
pub(super) fn table(value: &Value, remaining: &mut usize) -> Result<Vec<u8>> {
    let n = table_size(value);
    charge(remaining, n)?;
    let mut out = super::reserved(n)?;
    emit(&mut out, value);
    Ok(out)
}

fn table_size(value: &Value) -> usize {
    match value {
        Value::Null | Value::Boolean(_) => 1,
        Value::Number(_) | Value::Signed(_) | Value::Unsigned(_) => 9,
        Value::String(s) | Value::IntegerText(s) => 5 + s.len(),
        Value::Array(values) => 5 + values.iter().map(table_size).sum::<usize>(),
        Value::Object(entries) => {
            5 + entries
                .iter()
                .map(|(key, v)| 5 + key.len() + table_size(v))
                .sum::<usize>()
        }
    }
}
fn emit_string(out: &mut Vec<u8>, text: &str) {
    out.push(5);
    out.extend_from_slice(&(text.len() as u32).to_le_bytes());
    out.extend_from_slice(text.as_bytes());
}
fn emit(out: &mut Vec<u8>, value: &Value) {
    match value {
        Value::Null => out.push(0),
        Value::Boolean(v) => out.push(1 + u8::from(*v)),
        Value::Unsigned(v) => {
            out.push(3);
            out.extend_from_slice(&v.to_le_bytes());
        }
        Value::Signed(v) => {
            out.push(8);
            out.extend_from_slice(&v.to_le_bytes());
        }
        Value::Number(v) => {
            out.push(4);
            out.extend_from_slice(&v.to_le_bytes());
        }
        Value::String(s) => emit_string(out, s),
        Value::IntegerText(s) => {
            out.push(9);
            out.extend_from_slice(&(s.len() as u32).to_le_bytes());
            out.extend_from_slice(s.as_bytes());
        }
        Value::Array(values) => {
            out.push(6);
            out.extend_from_slice(&(values.len() as u32).to_le_bytes());
            for v in values {
                emit(out, v);
            }
        }
        Value::Object(entries) => {
            out.push(7);
            out.extend_from_slice(&(entries.len() as u32).to_le_bytes());
            for (key, v) in entries {
                emit_string(out, key);
                emit(out, v);
            }
        }
    }
}
