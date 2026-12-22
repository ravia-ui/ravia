//! Cold-path, generation-checked glTF document workers. No renderer or host references.
mod accessors;
mod animation;
#[cfg(feature = "basisu")]
pub mod basis;
#[cfg(feature = "basisu")]
mod basis_arena;
mod document;
mod glb;
pub mod ktx2;
pub mod levels;
mod materials;
mod meshopt;
mod scene;
mod sections;
mod strings;
#[cfg(test)]
mod tests;
#[cfg(all(test, feature = "basisu"))]
mod tests_basis;
#[cfg(test)]
mod tests_ktx2;
mod validate;

mod tree;
use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc, Mutex,
};
use tree::Value;

/// Scalar asset protocol failure with a bounded JSON pointer and resource ordinal.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Error(pub i32, &'static str, Option<usize>);
impl Error {
    const INVALID: Self = Self(1, "", None);
    const STALE: Self = Self(2, "", None);
    const ROOT: Self = Self(3, "", None);
    const LIMIT: Self = Self(5, "", None);
    const CANCEL: Self = Self(6, "", None);
    const fn at(path: &'static str, index: usize) -> Self {
        Self(3, path, Some(index))
    }
}
type Result<T> = std::result::Result<T, Error>;
fn charge(left: &mut usize, n: usize) -> Result<()> {
    *left = left.checked_sub(n).ok_or(Error::LIMIT)?;
    Ok(())
}
fn copy(bytes: &[u8]) -> Result<Vec<u8>> {
    let mut v = Vec::new();
    v.try_reserve_exact(bytes.len()).map_err(|_| Error::LIMIT)?;
    v.extend_from_slice(bytes);
    Ok(v)
}
fn array<'a>(v: &'a Value, key: &'static str) -> Result<&'a [Value]> {
    v.get(key).map_or(Ok(&[][..]), |s| {
        s.as_array()
            .filter(|a| !a.is_empty())
            .map(Vec::as_slice)
            .ok_or(Error::ROOT)
    })
}
fn number(v: &Value) -> Result<usize> {
    v.as_u64()
        .and_then(|i| usize::try_from(i).ok())
        .ok_or(Error::ROOT)
}
fn optional(v: &Value, k: &str) -> Result<usize> {
    v.get(k).map_or(Ok(0), number)
}
fn positive(v: &Value) -> Result<usize> {
    number(v).and_then(|n| if n > 0 { Ok(n) } else { Err(Error::ROOT) })
}
fn check_cancel(stop: &AtomicBool) -> Result<()> {
    if stop.load(Ordering::Acquire) {
        Err(Error::CANCEL)
    } else {
        Ok(())
    }
}

struct Worker {
    cancelled: AtomicBool,
    inner: Mutex<Job>,
}
static ACTIVE: Mutex<(u64, Option<Arc<Worker>>)> = Mutex::new((0, None));

/// Reserve the single process worker before accepting any bytes.
/// # Errors
/// Invalid or unavailable grants fail without creating a job.
pub fn create(platform: u32, grant: usize) -> Result<u64> {
    if platform > 1 || !(65536..=if platform == 0 { 32 << 20 } else { 128 << 20 }).contains(&grant)
    {
        return Err(Error::INVALID);
    }
    let mut active = ACTIVE.lock().map_err(|_| Error::STALE)?;
    if active.1.is_some() {
        return Err(Error::LIMIT);
    }
    active.0 = active.0.checked_add(1).ok_or(Error::LIMIT)?;
    let mut diagnostic = reserved(1024)?;
    diagnostic.resize(1024, 0);
    active.1 = Some(Arc::new(Worker {
        cancelled: AtomicBool::new(false),
        inner: Mutex::new(Job {
            diagnostic,
            remaining: grant - 65536,
            grant,
            max_json: if platform == 0 { 4 << 20 } else { 16 << 20 },
            ..Job::default()
        }),
    }));
    Ok(active.0)
}

/// Live job lease acquired before the C adapter borrows any caller data.
pub struct Lease(Arc<Worker>);

/// Acquire a generation or retire it for destroy. A lease prevents concurrent retirement.
/// # Errors
/// Returns stale for a missing job, invalid when destruction races a live call.
pub fn acquire(handle: u64, op: u32) -> Result<Option<Lease>> {
    let worker = {
        let mut active = ACTIVE.lock().map_err(|_| Error::STALE)?;
        if active.0 != handle {
            return Err(Error::STALE);
        }
        let w = active.1.as_ref().ok_or(Error::STALE)?;
        if op == 9 {
            if Arc::strong_count(w) != 1 {
                return Err(Error::INVALID);
            }
            active.1 = None;
            return Ok(None);
        }
        let selected = Arc::clone(w);
        drop(active);
        selected
    };
    Ok(Some(Lease(worker)))
}

#[cfg(test)]
fn step(handle: u64, op: u32, index: usize, input: &[u8], output: &mut [u8]) -> Result<usize> {
    acquire(handle, op)?.map_or(Ok(0), |lease| lease.step(op, index, input, output))
}

impl Lease {
    /// Operate on owned storage after validation.
    /// # Errors
    /// Rejects invalid transitions, malformed input or resource exhaustion.
    pub fn step(&self, op: u32, index: usize, input: &[u8], output: &mut [u8]) -> Result<usize> {
        let worker = &self.0;
        if op == 8 {
            worker.cancelled.store(true, Ordering::Release);
            return Ok(0);
        }
        let mut job = worker.inner.try_lock().map_err(|_| Error::INVALID)?;
        if op == 12 {
            return send(&job.diagnostic[..job.error_len], output);
        }
        check_cancel(&worker.cancelled)?;
        if job.error_len != 0 {
            return Err(Error::INVALID);
        }
        let result = job.run(op, index, input, output, &worker.cancelled);
        if let Err(Error(code, path, idx)) = result {
            use std::io::Write;
            let mut out = job.diagnostic.as_mut_slice();
            let _ = write!(out, r#"{{"code":{code},"pointer":"{path}"#);
            if let Some(i) = idx {
                let _ = write!(out, "/{i}");
            }
            let resource = idx.map_or(-1, |i| i64::try_from(i).unwrap_or(-1));
            let _ = write!(out, r#"","resource":{resource}}}"#);
            job.error_len = 1024 - out.len();
        }
        result
    }
}
const fn send(src: &[u8], dst: &mut [u8]) -> Result<usize> {
    if !dst.is_empty() {
        if dst.len() != src.len() {
            return Err(Error::INVALID);
        }
        dst.copy_from_slice(src);
    }
    Ok(src.len())
}

#[derive(Default)]
struct Job {
    grant: usize,
    remaining: usize,
    max_json: usize,
    root: Option<Value>,
    diagnostic: Vec<u8>,
    error_len: usize,
    dependencies: Vec<(String, usize)>,
    sections: Vec<Vec<u8>>,
    slots: Vec<usize>,
    next: usize,
    finished: bool,
    sealed: bool,
}
impl Job {
    fn run(
        &mut self,
        op: u32,
        i: usize,
        input: &[u8],
        out: &mut [u8],
        stop: &AtomicBool,
    ) -> Result<usize> {
        match op {
            11 if self.root.is_none() && !self.finished && self.sections.is_empty() => {
                self.ingest(input, stop)?;
            }
            // KTX2 on an empty reserved job (plan F3a-3 K4): index is the capability mask, the
            // result the packed format, and the repacked chain becomes the only section.
            10 if self.root.is_none() && !self.finished && self.sections.is_empty() => {
                if input.len() > self.grant {
                    return Err(Error::LIMIT);
                }
                let mask = u32::try_from(i).map_err(|_| Error::INVALID)?;
                charge(&mut self.remaining, size_of::<Vec<u8>>())?;
                self.sections
                    .try_reserve_exact(1)
                    .map_err(|_| Error::LIMIT)?;
                let (info, chain) = ktx2::parse(input, mask, &mut self.remaining, stop)?;
                self.sections.push(chain);
                self.finished = true;
                return usize::try_from(info.packed()).map_err(|_| Error::LIMIT);
            }
            2 if self.root.is_some() => return Ok(self.dependencies.len()),
            3 if self.root.is_some() => {
                return send(
                    self.dependencies.get(i).ok_or(Error::INVALID)?.0.as_bytes(),
                    out,
                )
            }
            4 if self.root.is_some() && self.next == i => {
                let slot = self.dependencies.get(i).ok_or(Error::INVALID)?.1;
                if input.is_empty() {
                    return Err(Error::at("/dependencies", i));
                }
                charge(&mut self.remaining, input.len())?;
                *self.sections.get_mut(slot).ok_or(Error::INVALID)? = copy(input)?;
                self.next += 1;
            }
            5 if self.next == self.dependencies.len() => {
                let root = self.root.take().ok_or(Error::INVALID)?;
                let packed = validate::finish(
                    &root,
                    &self.sections,
                    &self.slots,
                    &mut self.remaining,
                    self.max_json * 2,
                    stop,
                )?;
                if !packed.is_empty() {
                    self.sections.push(packed);
                }
                check_cancel(stop)?;
                let metadata =
                    sections::describe(&root, &self.sections, &self.slots, &mut self.remaining)?;
                self.slots = Vec::new();
                self.sections.insert(0, metadata);
                self.finished = true;
                self.dependencies = Vec::new();
            }
            13 if self.finished && !self.sealed => {
                self.sealed = true;
                return Ok(self.sections.iter().map(Vec::capacity).sum::<usize>()
                    + 65536
                    + self.sections.capacity() * size_of::<Vec<u8>>());
            }
            6 if self.sealed => return Ok(self.sections.len()),
            7 if self.sealed => return send(self.sections.get(i).ok_or(Error::INVALID)?, out),
            _ => return Err(Error::INVALID),
        }
        Ok(0)
    }

    fn ingest(&mut self, input: &[u8], stop: &AtomicBool) -> Result<()> {
        if input.len() > self.grant {
            return Err(Error::LIMIT);
        }
        let (json, bin) = glb::split(input)?;
        if json.len() > self.max_json {
            return Err(Error::LIMIT);
        }
        let root = document::parse(json, &mut self.remaining, stop)?;
        validate::header(&root, self.remaining)?;
        let buffers = array(&root, "buffers")?;
        charge(
            &mut self.remaining,
            260 * size_of::<Vec<u8>>()
                + buffers.len() * size_of::<usize>()
                + 256 * size_of::<(String, usize)>(),
        )?;
        self.slots = reserved(buffers.len())?;
        self.sections
            .try_reserve_exact(260)
            .map_err(|_| Error::LIMIT)?;
        self.dependencies
            .try_reserve_exact(256)
            .map_err(|_| Error::LIMIT)?;
        self.sections
            .push(sections::table(&root, &mut self.remaining)?);
        let allow_placeholder = meshopt::required(&root)?;
        if bin.is_some() && buffers.first().is_none_or(|b| b.get("uri").is_some()) {
            return Err(Error::ROOT);
        }
        for (i, b) in buffers.iter().enumerate() {
            let length = positive(&b["byteLength"])?;
            if b.get("uri").is_none() && (bin.is_none() || i != 0) && allow_placeholder {
                self.slots.push(0);
                continue;
            }
            self.slots.push(self.sections.len());
            if b.get("uri").is_some() {
                self.dependency(&b["uri"], "buffer")?;
            } else {
                let bytes = bin
                    .filter(|_| i == 0)
                    .ok_or_else(|| Error::at("/buffers", i))?;
                let padding = bytes.get(length..).ok_or(Error::ROOT)?;
                if padding.len() > 3 || padding.iter().any(|b| *b != 0) {
                    return Err(Error::ROOT);
                }
                charge(&mut self.remaining, length)?;
                self.sections
                    .push(copy(bytes.get(..length).ok_or(Error::ROOT)?)?);
            }
        }
        for image in array(&root, "images")? {
            match (image.get("uri"), image.get("bufferView")) {
                (Some(uri), None) => self.dependency(uri, "image")?,
                (None, Some(_)) => {}
                _ => return Err(Error::ROOT),
            }
        }
        self.root = Some(root);
        Ok(())
    }
    fn dependency(&mut self, v: &Value, kind: &str) -> Result<()> {
        if self.dependencies.len() >= 256 {
            return Err(Error::LIMIT);
        }
        let uri = v.as_str().filter(|s| !s.is_empty()).ok_or(Error::ROOT)?;
        if uri.len() > 8192 && !uri.starts_with("data:") {
            return Err(Error::LIMIT);
        }
        charge(&mut self.remaining, kind.len() + 1 + uri.len())?;
        let mut descriptor = String::new();
        descriptor
            .try_reserve_exact(kind.len() + 1 + uri.len())
            .map_err(|_| Error::LIMIT)?;
        descriptor.push_str(kind);
        descriptor.push('\n');
        descriptor.push_str(uri);
        self.dependencies.push((descriptor, self.sections.len()));
        self.sections.push(Vec::new());
        Ok(())
    }
}

fn reserved<T>(count: usize) -> Result<Vec<T>> {
    let mut values = Vec::new();
    values.try_reserve_exact(count).map_err(|_| Error::LIMIT)?;
    Ok(values)
}
#[cfg(test)]
mod tests_meshopt;
#[cfg(test)]
mod tests_scene;
