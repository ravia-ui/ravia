//! Single-pass JSON ingestion. Errors carry no allocated text. All variable-size
//! containers grow fallibly under the grant, including escaped strings and keys.
use super::{charge, check_cancel, strings, Error, Result, Value};
use std::sync::atomic::AtomicBool;

struct Reader<'a> {
    source: &'a [u8],
    at: usize,
    left: &'a mut usize,
    stop: &'a AtomicBool,
}

pub(super) fn parse(bytes: &[u8], remaining: &mut usize, stop: &AtomicBool) -> Result<Value> {
    // Covers decoded UTF-8, descriptors and temporary validation tables. The binary
    // output table gets its own exact reservation, including all numeric payloads.
    charge(remaining, bytes.len().checked_mul(3).ok_or(Error::LIMIT)?)?;
    let mut reader = Reader {
        source: bytes,
        at: 0,
        left: remaining,
        stop,
    };
    let root = reader.value(0)?;
    reader.space();
    if reader.at != bytes.len() {
        return Err(Error::ROOT);
    }
    Ok(root)
}

impl Reader<'_> {
    fn peek(&self) -> Option<u8> {
        self.source.get(self.at).copied()
    }
    fn eat(&mut self, byte: u8) -> bool {
        if self.peek() != Some(byte) {
            return false;
        }
        self.at += 1;
        true
    }
    fn space(&mut self) {
        while matches!(self.peek(), Some(b' ' | b'\r' | b'\t' | b'\n')) {
            self.at += 1;
        }
    }
    fn value(&mut self, depth: usize) -> Result<Value> {
        if depth > 64 {
            return Err(Error::LIMIT);
        }
        check_cancel(self.stop)?;
        charge(self.left, 512)?;
        self.space();
        match self.peek() {
            Some(b'{') => self.object(depth),
            Some(b'[') => self.list(depth),
            Some(b'"') => self.string().map(Value::String),
            Some(b't') => self.literal(b"true", Value::Boolean(true)),
            Some(b'f') => self.literal(b"false", Value::Boolean(false)),
            Some(b'n') => self.literal(b"null", Value::Null),
            Some(b'-' | b'0'..=b'9') => self.numeric(),
            _ => Err(Error::ROOT),
        }
    }
    fn literal(&mut self, token: &[u8], value: Value) -> Result<Value> {
        if !self.source[self.at..].starts_with(token) {
            return Err(Error::ROOT);
        }
        self.at += token.len();
        Ok(value)
    }
    fn string(&mut self) -> Result<String> {
        if !self.eat(b'"') {
            return Err(Error::ROOT);
        }
        let start = self.at;
        loop {
            match self.peek() {
                Some(b'"') => {
                    let bytes = &self.source[start..self.at];
                    self.at += 1;
                    return strings::decode(bytes);
                }
                Some(b'\\') => {
                    self.at += 1;
                    if self.peek().is_none() {
                        return Err(Error::ROOT);
                    }
                }
                None | Some(0..=31) => return Err(Error::ROOT),
                _ => {}
            }
            self.at += 1;
        }
    }
    fn object(&mut self, depth: usize) -> Result<Value> {
        self.at += 1;
        self.space();
        let mut members = Vec::new();
        if self.eat(b'}') {
            return Ok(Value::Object(members));
        }
        loop {
            let key = self.string()?;
            self.space();
            if !self.eat(b':') {
                return Err(Error::ROOT);
            }
            let value = self.value(depth + 1)?;
            members.try_reserve(1).map_err(|_| Error::LIMIT)?;
            members.push((key, value));
            self.space();
            if self.eat(b'}') {
                break;
            }
            if !self.eat(b',') {
                return Err(Error::ROOT);
            }
            self.space();
        }
        members.sort_unstable_by(|a, b| a.0.cmp(&b.0));
        if members.windows(2).any(|w| w[0].0 == w[1].0) {
            return Err(Error::ROOT);
        }
        Ok(Value::Object(members))
    }
    fn list(&mut self, depth: usize) -> Result<Value> {
        self.at += 1;
        self.space();
        let mut values = Vec::new();
        if self.eat(b']') {
            return Ok(Value::Array(values));
        }
        loop {
            let v = self.value(depth + 1)?;
            values.try_reserve(1).map_err(|_| Error::LIMIT)?;
            values.push(v);
            self.space();
            if self.eat(b']') {
                break;
            }
            if !self.eat(b',') {
                return Err(Error::ROOT);
            }
        }
        Ok(Value::Array(values))
    }
    fn digits(&mut self) -> Result<()> {
        let start = self.at;
        while matches!(self.peek(), Some(b'0'..=b'9')) {
            self.at += 1;
        }
        if start == self.at {
            return Err(Error::ROOT);
        }
        Ok(())
    }
    fn numeric(&mut self) -> Result<Value> {
        let start = self.at;
        let negative = self.eat(b'-');
        if !self.eat(b'0') {
            self.digits()?;
        }
        let fraction = self.eat(b'.');
        if fraction {
            self.digits()?;
        }
        let exponent = self.eat(b'e') || self.eat(b'E');
        if exponent {
            if !self.eat(b'+') {
                self.eat(b'-');
            }
            self.digits()?;
        }
        let text = std::str::from_utf8(&self.source[start..self.at]).map_err(|_| Error::ROOT)?;
        if !fraction && !exponent {
            let parsed = if negative {
                text.parse::<i64>().map(Value::Signed)
            } else {
                text.parse::<u64>().map(Value::Unsigned)
            };
            if let Ok(value) = parsed {
                return Ok(value);
            }
            // Unknown extension payloads can use wider integer literals. Required
            // indices reject these. Float fields use a finite approximation.
            let mut raw = String::new();
            raw.try_reserve_exact(text.len())
                .map_err(|_| Error::LIMIT)?;
            raw.push_str(text);
            return Ok(Value::IntegerText(raw));
        }
        let value = text.parse::<f64>().map_err(|_| Error::ROOT)?;
        if !value.is_finite() {
            return Err(Error::ROOT);
        }
        Ok(Value::Number(value))
    }
}
