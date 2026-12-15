//! Compact validation-only values. The original bytes remain authoritative for unknown fields.
//! All variable-size containers reserve fallibly under the streaming visitor's per-node grant.
use std::ops::Index;

#[derive(Debug)]
pub(super) enum Value {
    Null,
    Boolean(bool),
    Unsigned(u64),
    Signed(i64),
    Number(f64),
    String(String),
    Object(Vec<(String, Self)>),
    Array(Vec<Self>),
    IntegerText(String),
}

impl Value {
    pub fn get(&self, key: &str) -> Option<&Self> {
        let Self::Object(entries) = self else {
            return None;
        };
        let at = entries
            .binary_search_by(|(name, _)| name.as_str().cmp(key))
            .ok()?;
        Some(&entries[at].1)
    }
    pub const fn as_array(&self) -> Option<&Vec<Self>> {
        if let Self::Array(items) = self {
            Some(items)
        } else {
            None
        }
    }
    pub const fn as_object(&self) -> Option<&Vec<(String, Self)>> {
        if let Self::Object(items) = self {
            Some(items)
        } else {
            None
        }
    }
    pub const fn as_str(&self) -> Option<&str> {
        if let Self::String(s) = self {
            Some(s.as_str())
        } else {
            None
        }
    }
    pub const fn is_string(&self) -> bool {
        matches!(self, Self::String(_))
    }
    pub const fn is_object(&self) -> bool {
        matches!(self, Self::Object(_))
    }
    pub const fn is_null(&self) -> bool {
        matches!(self, Self::Null)
    }
    pub const fn as_bool(&self) -> Option<bool> {
        if let Self::Boolean(v) = self {
            Some(*v)
        } else {
            None
        }
    }
    pub const fn as_u64(&self) -> Option<u64> {
        if let Self::Unsigned(i) = self {
            Some(*i)
        } else {
            None
        }
    }
    pub fn as_f64(&self) -> Option<f64> {
        match self {
            Self::Unsigned(i) => Some(*i as f64),
            Self::Signed(i) => Some(*i as f64),
            Self::Number(f) => Some(*f),
            Self::IntegerText(s) => s.parse::<f64>().ok().filter(|v| v.is_finite()),
            _ => None,
        }
    }
}
impl Index<&str> for Value {
    type Output = Self;
    fn index(&self, key: &str) -> &Self {
        self.get(key).unwrap_or(&Self::Null)
    }
}
impl Index<usize> for Value {
    type Output = Self;
    fn index(&self, i: usize) -> &Self {
        self.as_array()
            .and_then(|v| v.get(i))
            .unwrap_or(&Self::Null)
    }
}
impl PartialEq<str> for Value {
    fn eq(&self, other: &str) -> bool {
        self.as_str() == Some(other)
    }
}
impl PartialEq<&str> for Value {
    fn eq(&self, other: &&str) -> bool {
        self.as_str() == Some(*other)
    }
}
