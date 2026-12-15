//! Typed directory followed by the validated, typed source table and little-endian resource sections.
use super::{array, charge, Error, Result, Value};
use std::io::Write;

pub(super) fn describe(root: &Value, sections: &[Vec<u8>], left: &mut usize) -> Result<Vec<u8>> {
    let capacity = 65536;
    // The pinned JSON serializer escapes each input byte to at most six bytes.
    // Leave room for all 258 descriptors (64 bytes each) and numeric fields.
    let mut allowance = capacity - 258 * 64 - 512;
    for key in array(root, "extensionsUsed")? {
        charge(
            &mut allowance,
            3 + 6 * key.as_str().ok_or(Error::ROOT)?.len(),
        )?;
    }
    charge(left, capacity)?;
    let mut bytes = Vec::new();
    bytes
        .try_reserve_exact(capacity)
        .map_err(|_| Error::LIMIT)?;
    bytes.resize(capacity, 0);
    let mut out = bytes.as_mut_slice();
    let buffers = array(root, "buffers")?.len();
    write!(
        out,
        r#"{{"version":1,"scenes":{},"nodes":{},"extensions":"#,
        array(root, "scenes")?.len(),
        array(root, "nodes")?.len()
    )
    .map_err(|_| Error::LIMIT)?;
    write!(out, "[").map_err(|_| Error::LIMIT)?;
    for (i, key) in array(root, "extensionsUsed")?.iter().enumerate() {
        if i != 0 {
            write!(out, ",").map_err(|_| Error::LIMIT)?;
        }
        serde::Serialize::serialize(
            key.as_str().ok_or(Error::ROOT)?,
            &mut serde_json::Serializer::new(&mut out),
        )
        .map_err(|_| Error::LIMIT)?;
    }
    write!(out, "]").map_err(|_| Error::LIMIT)?;
    write!(out, r#","sections":["#).map_err(|_| Error::LIMIT)?;
    for (i, s) in sections.iter().enumerate() {
        let kind = if i == 0 {
            "table-v1"
        } else if i <= buffers {
            "buffer"
        } else {
            "image"
        };
        let separator = if i == 0 { "" } else { "," };
        write!(
            out,
            r#"{separator}{{"kind":"{kind}","length":{}}}"#,
            s.len()
        )
        .map_err(|_| Error::LIMIT)?;
    }
    write!(out, "]}}").map_err(|_| Error::LIMIT)?;
    let len = capacity - out.len();
    bytes.truncate(len);
    Ok(bytes)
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
