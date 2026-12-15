//! ABI v5. Nested inputs and write-only result cells live only for a synchronous submit.
use crate::abi::{FrameInput, RaviaThreeTexture, SubmitError};
use crate::resources::MAX_SLOTS;
use std::mem::{align_of, offset_of, size_of};

/// One 128-byte environment record. Kinds 1..6 denote sky, material, cube, bake, capture and dynamic.
#[derive(Clone, Copy, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
#[repr(C)]
pub struct Record {
    /// Record discriminator.
    pub kind: u32,
    /// Destination slot or capture ordinal.
    pub slot: u32,
    /// Source slot or sky mapping.
    pub source: u32,
    /// Kind-specific flags.
    pub flags: u32,
    /// Scope, input range, dimension or combine mode.
    pub a: u32,
    /// Version, count, height or scope.
    pub b: u32,
    /// Capture ordinal, light offset or content serial.
    pub c: u32,
    /// Light count or dynamic stage ticket.
    pub d: u32,
    /// Linear values or XYZW quaternion followed by binding parameters.
    pub p: [f32; 16],
    /// Optional nested texture descriptor.
    pub data: u64,
    /// Nested descriptor size.
    pub length: u64,
    /// Pointer to a distinct writable u32.
    pub result: u64,
    /// Must be zero.
    pub reserved: u64,
}

const _: () = {
    assert!(size_of::<Record>() == 128 && align_of::<Record>() == 8);
    assert!(
        offset_of!(Record, kind) == 0
            && offset_of!(Record, slot) == 4
            && offset_of!(Record, source) == 8
            && offset_of!(Record, flags) == 12
    );
    assert!(
        offset_of!(Record, a) == 16
            && offset_of!(Record, b) == 20
            && offset_of!(Record, c) == 24
            && offset_of!(Record, d) == 28
    );
    assert!(
        offset_of!(Record, p) == 32
            && offset_of!(Record, data) == 96
            && offset_of!(Record, length) == 104
    );
    assert!(offset_of!(Record, result) == 112 && offset_of!(Record, reserved) == 120);
};

fn span<T>(ptr: u64) -> bool {
    usize::try_from(ptr).is_ok_and(|v| {
        v != 0 && v.is_multiple_of(align_of::<T>()) && v.checked_add(size_of::<T>()).is_some()
    })
}

const fn overlaps(ptr: u64, len: u64, base: u64, bytes: u64) -> bool {
    bytes > 0 && ptr < base.saturating_add(bytes) && base < ptr.saturating_add(len)
}

impl Record {
    pub(crate) const fn cube_end(&self) -> usize {
        self.a as usize + if self.flags == 0 { 6 } else { 1 }
    }
    fn valid_cube(&self, input: &FrameInput<'_>) -> bool {
        if self.flags > 1 || self.a as usize > input.textures.len() {
            return false;
        }
        let Some(faces) = input.textures.get(self.a as usize..self.cube_end()) else {
            return false;
        };
        let Some(first) = faces.first() else {
            return false;
        };
        first.width > 0
            && first.width == first.height
            && first.slot == self.slot
            && first.version == self.b
            && faces.iter().all(|face| {
                let mut state = *face;
                state.data = first.data;
                state.byte_len = first.byte_len;
                state == *first
                    && if self.flags == 1 {
                        face.data == 0 && face.byte_len == 0
                    } else {
                        face.data != 0
                            && face.byte_len != 0
                            && face.data.checked_add(face.byte_len).is_some()
                    }
            })
    }

    fn valid_result(&self, input: &FrameInput<'_>) -> bool {
        let ptr = self.result;
        if !span::<u32>(ptr) || overlaps(ptr, 4, input.desc.info_out, 72) {
            return false;
        }
        Self::disjoint(input, ptr, 4)
    }

    fn disjoint(input: &FrameInput<'_>, ptr: u64, len: u64) -> bool {
        macro_rules! rows {
            ($($s:expr),*) => { $(if overlaps(ptr,len,$s.as_ptr() as u64,std::mem::size_of_val($s) as u64){return false;})* };
        }
        rows!(
            std::slice::from_ref(input.desc),
            input.environment,
            input.textures,
            input.items,
            input.materials,
            input.lights,
            input.shadows,
            input.material_maps,
            input.uploads,
            input.releases
        );
        !input
            .textures
            .iter()
            .any(|r| overlaps(ptr, len, r.data, r.byte_len))
            && !input
                .uploads
                .iter()
                .any(|r| overlaps(ptr, len, r.data, r.byte_len))
            && !input
                .environment
                .iter()
                .any(|r| overlaps(ptr, len, r.data, r.length))
    }
}

impl<'a> FrameInput<'a> {
    /// Adds environment rows to the complete set of in-process frame arrays.
    /// # Safety
    /// All nested descriptors must be readable and each result cell exclusively writable,
    /// disjoint from all other inputs and outputs, for the duration of the frame.
    /// # Errors
    /// Returns an error on a malformed envelope.
    pub unsafe fn with_environment(mut self, rows: &'a [Record]) -> Result<Self, SubmitError> {
        self.environment = rows;
        self.validate_environment()?;
        Ok(self)
    }

    pub(crate) fn dynamic_descriptor(&self, row: &Record) -> Option<&RaviaThreeTexture> {
        if row.kind != 6
            || !self
                .environment
                .as_ptr_range()
                .contains(&std::ptr::from_ref(row))
            || !span::<RaviaThreeTexture>(row.data)
            || row.length != 64
        {
            return None;
        }
        // SAFETY: Record belongs to this input. Both unsafe constructors require live nested data.
        Some(unsafe { &*(row.data as *const RaviaThreeTexture) })
    }

    pub(crate) fn write_result(&self, row: &Record, value: u32) {
        if row.result != 0
            && self
                .environment
                .as_ptr_range()
                .contains(&std::ptr::from_ref(row))
        {
            // SAFETY: The validated frame owns a distinct writable cell for every job until return.
            unsafe {
                (row.result as *mut u32).write(value);
            }
        }
    }

    fn valid_dynamic(&self, r: &Record) -> bool {
        let serial = r.c;
        matches!(r.flags, 1 | 2)
            && serial != 0
            && r.d != 0
            && self.dynamic_descriptor(r).is_some_and(|d| {
                d.slot == r.slot
                    && d.version == serial
                    && (d.width, d.height) == (r.a, r.b)
                    && d.data == 0
                    && d.byte_len == 0
                    && d.format == crate::abi::TEX_RGBA8
                    && d.color_space <= 1
                    && d.flags & !7 == 0
                    && crate::textures::SamplerKey::from_record(d).is_some()
                    && d.width > 0
                    && d.height > 0
            })
    }
    #[allow(clippy::too_many_lines)] // Validate every field of the six wire layouts before mutation.
    pub(crate) fn validate_environment(&self) -> Result<(), SubmitError> {
        let bad = SubmitError::InvalidArgument;
        if self.environment.len() > 1 << 24
            || (self.desc.info_out != 0
                && (!span::<crate::abi::RaviaThreeInfo>(self.desc.info_out)
                    || !Record::disjoint(self, self.desc.info_out, 72)))
        {
            return Err(bad);
        }
        let captures = self.environment.iter().filter(|r| r.kind == 5).count() as u32;
        let mut ordinal = 0;
        let mut ends = None;
        for (i, r) in self.environment.iter().enumerate() {
            let previous = &self.environment[..i];
            let unit = || (r.p[..4].iter().map(|x| x * x).sum::<f32>() - 1.).abs() <= 0.001;
            let empty = |start: usize| r.p[start..].iter().all(|v| *v == 0.);
            let valid = match r.kind {
                1 => {
                    matches!(r.source, 300..=304 | 306)
                        && r.a <= captures
                        && r.flags == 0
                        && r.b == 0
                        && r.c == 0
                        && r.d == 0
                        && (r.p[5] == 0. || r.source == 306)
                        && empty(if r.source == 300 { 12 } else { 6 })
                        && unit()
                        && (0.0..=1.0).contains(&r.p[5])
                        && !previous.iter().any(|x| x.kind == 1 && x.a == r.a)
                }
                2 => {
                    r.source < MAX_SLOTS
                        && matches!(r.flags, 301..=304 | 306)
                        && r.a <= 2
                        && r.b <= captures
                        && r.c == 0
                        && r.d == 0
                        && empty(6)
                        && unit()
                        && !previous
                            .iter()
                            .any(|x| x.kind == 2 && x.slot == r.slot && x.b == r.b)
                }
                3 => {
                    r.source == 0
                        && r.c == 0
                        && r.d == 0
                        && empty(0)
                        && r.valid_cube(self)
                        && !previous.iter().any(|x| {
                            x.kind == 3
                                && (x.a as usize) < r.cube_end()
                                && (r.a as usize) < x.cube_end()
                        })
                }
                4 => {
                    r.d == 0
                        && empty(0)
                        && r.a.is_power_of_two()
                        && (16..=512).contains(&r.a)
                        && match r.flags {
                            1 | 2 => {
                                r.source < MAX_SLOTS
                                    && r.slot != r.source
                                    && r.c == 0
                                    && !self.environment[i..]
                                        .iter()
                                        .any(|x| x.kind == 4 && x.slot == r.source)
                            }
                            3 => r.source == u32::MAX && r.c > 0 && r.c <= captures,
                            _ => false,
                        }
                }
                5 => {
                    ordinal += 1;
                    if ends.is_some_and(|e| e != (r.a, r.c)) || r.c < self.shadows.len() as u32 {
                        return Err(bad);
                    }
                    ends = Some((
                        r.a.checked_add(r.b).ok_or(bad)?,
                        r.c.checked_add(r.d).ok_or(bad)?,
                    ));
                    r.source == 0
                        && r.slot == ordinal
                        && r.flags <= 2
                        && r.p[3] > 0.
                        && r.p[4] > r.p[3]
                        && r.p[5] >= 0.
                }
                6 => r.source == 0 && empty(0) && self.valid_dynamic(r),
                _ => false,
            };
            let job = matches!(r.kind, 3 | 4 | 6);
            if !valid
                || r.slot >= MAX_SLOTS
                || r.reserved != 0
                || !r.p.iter().all(|x| x.is_finite())
                || (r.kind != 6 && (r.data != 0 || r.length != 0))
                || (!job && r.result != 0)
                || (job
                    && (!r.valid_result(self)
                        || previous.iter().any(|x| {
                            x.result == r.result
                                || (matches!(x.kind, 3 | 4 | 6) && x.slot == r.slot)
                        })))
            {
                return Err(bad);
            }
        }
        if ends
            .is_some_and(|(a, b)| a as usize != self.items.len() || b as usize != self.lights.len())
        {
            return Err(bad);
        }
        self.validate_dependencies(None)
    }

    // Reject feedback through either the scene environment, sky or cached material maps.
    pub(crate) fn validate_dependencies(
        &self,
        cache: Option<&crate::material_maps::MaterialMaps>,
    ) -> Result<(), SubmitError> {
        let bad = SubmitError::InvalidArgument;
        for (i, r) in self.environment.iter().enumerate() {
            if matches!(r.kind, 3 | 4 | 6)
                && self.textures.iter().enumerate().any(|(j, t)| {
                    t.slot == r.slot && (r.kind != 3 || !(r.a as usize..r.cube_end()).contains(&j))
                })
            {
                return Err(bad);
            }
            if r.kind != 4 || r.flags != 3 {
                continue;
            }
            let capture = self
                .environment
                .iter()
                .find(|c| c.kind == 5 && c.slot == r.c)
                .ok_or(bad)?;
            let future = |slot| {
                self.environment[i..]
                    .iter()
                    .any(|b| b.kind == 4 && b.slot == slot)
            };
            if self.environment.iter().any(|x| {
                (x.kind == 1 && x.a == r.c && future(x.slot))
                    || (x.kind == 2 && x.b == r.c && future(x.source))
            }) {
                return Err(bad);
            }
            for item in &self.items[capture.a as usize..(capture.a + capture.b) as usize] {
                let maps = self
                    .material_maps
                    .iter()
                    .rev()
                    .find(|m| m.material == item.material)
                    .or_else(|| cache.and_then(|m| m.record(item.material)));
                if maps.is_some_and(|m| {
                    m.maps
                        .iter()
                        .enumerate()
                        .any(|(j, entry)| m.mask & (1 << j) != 0 && future(entry.texture))
                }) {
                    return Err(bad);
                }
            }
        }
        Ok(())
    }
}
