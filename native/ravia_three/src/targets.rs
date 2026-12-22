//! Renderer-owned HDR scene targets (plan B1): `Rgba16Float` colour (4× MSAA when requested),
//! `Depth24Plus` with the same sample count, and a single-sample `Rgba16Float` resolve texture
//! the output pass samples. Sizes are bucketed up to 64-px steps; the scene renders into the
//! used sub-rectangle.
//!
//! F3 budget (plan B11): every (re)allocation walks a quality ladder against the renderer's cap
//! and the process [`BudgetPool`] — requested samples → 1× → pixel ratio × 0.75 steps down to
//! `0.5 ×` the requested ratio → the floor allocated anyway with `over_budget` set. Old targets
//! (and their reservation) are dropped before new ones are allocated, so live target bytes never
//! exceed `max(old, new)`. Targets grow as soon as the used size leaves the allocated buckets and
//! shrink only after the used size fitted a smaller bucket for [`SHRINK_FRAMES`] rendered frames.

use crate::budget::{BudgetPool, Reservation};
use crate::renderer::used_size;
use crate::targets_memoryless::Backing;

/// Bucket granularity of target sizes in physical pixels.
pub const BUCKET: u32 = 64;

/// Consecutive rendered frames the used size must fit a smaller bucket before targets shrink.
pub const SHRINK_FRAMES: u32 = 30;

/// Pixel-ratio step of the ladder.
const RATIO_STEP: f32 = 0.75;

/// Lowest pixel ratio of the ladder, relative to the requested one.
const RATIO_FLOOR: f32 = 0.5;

/// HDR colour format of the scene targets (r186 `HalfFloatType` output target).
pub const HDR_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Rgba16Float;
/// Depth format (r186 `depth24plus`).
pub const DEPTH_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Depth24Plus;

/// Rounds `px` up to the next multiple of [`BUCKET`] (at least one bucket).
#[must_use]
pub const fn bucket(px: u32) -> u32 {
    if px == 0 {
        BUCKET
    } else {
        px.div_ceil(BUCKET).saturating_mul(BUCKET)
    }
}

/// Bytes of a target set (plan B11 cost formula): `w×h×(samples×(8+4) + (samples>1 ? 8 : 0))`.
#[must_use]
pub fn target_bytes(width: u32, height: u32, samples: u32) -> u64 {
    let per_px = u64::from(samples) * 12 + if samples > 1 { 8 } else { 0 };
    u64::from(width) * u64::from(height) * per_px
}

/// One allocated target set.
pub struct SceneTargets {
    /// Allocated (bucketed) width.
    pub width: u32,
    /// Allocated (bucketed) height.
    pub height: u32,
    /// Sample count (`1` or `4`).
    pub samples: u32,
    /// Multisampled colour view (`samples > 1` only).
    pub msaa_view: Option<wgpu::TextureView>,
    /// Single-sample HDR colour (the MSAA resolve target, or the colour attachment at 1×).
    pub resolve_view: wgpu::TextureView,
    /// Depth view with `samples` samples.
    pub depth_view: wgpu::TextureView,
    /// Whether the multisampled attachments have no backing store: a pass may only clear and
    /// discard them.
    pub memoryless: bool,
    /// [`target_bytes`] of this set. Memoryless attachments are charged in full, so the quality
    /// ladder behaves the same on every platform.
    pub bytes: u64,
    /// Generation of this set (output bind groups key on it).
    pub generation: u64,
    /// Budget reservation of this set (released when the set drops).
    reservation: Option<Reservation>,
}

/// An attachment view of `samples` samples; memoryless when `backing` allows and the GPU can.
/// The flag reports whether the texture is memoryless.
fn attachment(
    device: &wgpu::Device,
    label: &str,
    (width, height, samples): (u32, u32, u32),
    format: wgpu::TextureFormat,
    usage: wgpu::TextureUsages,
    backing: Backing,
) -> (wgpu::TextureView, bool) {
    let desc = wgpu::TextureDescriptor {
        label: Some(label),
        size: wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: samples,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage,
        view_formats: &[],
    };
    let transient = (backing == Backing::Transient && samples > 1)
        .then(|| crate::targets_memoryless::attachment(device, &desc))
        .flatten();
    let memoryless = transient.is_some();
    let texture = transient.unwrap_or_else(|| device.create_texture(&desc));
    (
        texture.create_view(&wgpu::TextureViewDescriptor::default()),
        memoryless,
    )
}

impl SceneTargets {
    /// Allocates a target set inside out-of-memory + validation error scopes.
    ///
    /// Returns `None` when allocation failed.
    #[must_use]
    pub fn allocate(
        device: &wgpu::Device,
        width: u32,
        height: u32,
        samples: u32,
        backing: Backing,
    ) -> Option<Self> {
        device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let attach = wgpu::TextureUsages::RENDER_ATTACHMENT;
        let size = (width, height, samples);
        let msaa = (samples > 1).then(|| {
            attachment(
                device,
                "ravia_three_msaa",
                size,
                HDR_FORMAT,
                attach,
                backing,
            )
        });
        let (resolve_view, _) = attachment(
            device,
            "ravia_three_hdr",
            (width, height, 1),
            HDR_FORMAT,
            attach | wgpu::TextureUsages::TEXTURE_BINDING,
            Backing::Ordinary,
        );
        let (depth_view, depth_memoryless) = attachment(
            device,
            "ravia_three_depth",
            size,
            DEPTH_FORMAT,
            attach,
            backing,
        );
        let memoryless = depth_memoryless || msaa.as_ref().is_some_and(|(_, m)| *m);
        let validation = crate::pipelines::pop_error_scope(device);
        let oom = crate::pipelines::pop_error_scope(device);
        if validation || oom {
            return None;
        }
        Some(Self {
            width,
            height,
            samples,
            msaa_view: msaa.map(|(view, _)| view),
            resolve_view,
            depth_view,
            memoryless,
            bytes: target_bytes(width, height, samples),
            generation: 0,
            reservation: None,
        })
    }
}

/// What the scene needs this frame (logical size, requested pixel ratio and samples, host size).
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct TargetRequest {
    /// Logical width (`0` = use the host size).
    pub width: f32,
    /// Logical height (`0` = use the host size).
    pub height: f32,
    /// Requested pixel ratio (`<= 0` = 1).
    pub pixel_ratio: f32,
    /// Requested sample count (`1` or `4`).
    pub samples: u32,
    /// Host output width in physical pixels.
    pub host_width: u32,
    /// Host output height in physical pixels.
    pub host_height: u32,
}

impl TargetRequest {
    fn ratio(&self) -> f32 {
        if self.pixel_ratio.is_finite() && self.pixel_ratio > 0.0 {
            self.pixel_ratio
        } else {
            1.0
        }
    }

    fn used(&self, ratio: f32, max: u32) -> (u32, u32) {
        let (w, h) = used_size(
            self.width,
            self.height,
            ratio,
            self.host_width,
            self.host_height,
        );
        (w.min(max), h.min(max))
    }
}

/// Inputs that re-run the ladder when they change (size changes go through the bucket logic).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
struct LadderKey {
    samples: u32,
    ratio_bits: u32,
    cap: Option<u64>,
    budget: u64,
}

/// The allocated targets plus the used sub-rectangle of this frame.
pub struct EnsuredTargets<'a> {
    /// The allocated set.
    pub targets: &'a SceneTargets,
    /// Used width in physical pixels (`<= targets.width`).
    pub used_width: u32,
    /// Used height in physical pixels (`<= targets.height`).
    pub used_height: u32,
}

/// Target cache with the F3 ladder, bucketing and shrink hysteresis.
pub struct Targets {
    pool: &'static BudgetPool,
    cap: Option<u64>,
    current: Option<SceneTargets>,
    key: Option<LadderKey>,
    ratio: f32,
    /// `true` when the current set took any ladder step (fewer samples or a lower pixel ratio).
    pub degraded: bool,
    /// `true` when even the ladder floor exceeded the budget (allocated anyway).
    pub over_budget: bool,
    smaller_frames: u32,
    /// [`BudgetPool::releases`] as of the last reallocation, counting this cache's own drops
    /// (degraded sets retry the ladder once *other* renderers freed bytes).
    seen_releases: u64,
    /// Best rung whose allocation failed on the device (out of memory, unsupported 4× MSAA) for
    /// the current device and requested size: neither the ladder nor `can_upgrade` tries it, or
    /// anything better, again until the device or the size bucket changes.
    failed: Option<FailedRung>,
    /// Device allocation failures so far (tests).
    failed_allocations: u64,
    /// Test hook: allocations with more samples than this fail as if the device refused them.
    #[cfg(test)]
    pub fail_samples_above: Option<u32>,
    /// Backing the multisampled attachments may use (sticky once ordinary).
    backing: Backing,
    /// Incremented whenever the target set is replaced.
    generation: u64,
    allocations: u64,
}

impl Default for Targets {
    fn default() -> Self {
        Self::new(BudgetPool::process())
    }
}

impl Targets {
    /// Creates an empty cache reserving from `pool`.
    #[must_use]
    pub const fn new(pool: &'static BudgetPool) -> Self {
        Self {
            pool,
            cap: None,
            current: None,
            key: None,
            ratio: 1.0,
            degraded: false,
            over_budget: false,
            smaller_frames: 0,
            seen_releases: 0,
            failed: None,
            failed_allocations: 0,
            #[cfg(test)]
            fail_samples_above: None,
            backing: Backing::Transient,
            generation: 0,
            allocations: 0,
        }
    }

    /// Sets this renderer's own cap (`None` = only the process budget applies). Takes effect at the
    /// next render (the ladder re-runs).
    pub const fn set_cap(&mut self, cap: Option<u64>) {
        self.cap = cap;
    }

    /// Effective pixel ratio of the current set (the requested one before the first allocation).
    #[must_use]
    pub const fn effective_ratio(&self) -> Option<f32> {
        if self.current.is_some() {
            Some(self.ratio)
        } else {
            None
        }
    }

    /// Device allocation failures so far (tests).
    #[cfg(test)]
    #[must_use]
    pub const fn failed_allocations(&self) -> u64 {
        self.failed_allocations
    }

    /// Whether a failed rung is remembered for the current device and size (tests).
    #[cfg(test)]
    #[must_use]
    pub const fn remembers_failed_rung(&self) -> bool {
        self.failed.is_some()
    }

    /// Number of target-set allocations so far (tests).
    #[must_use]
    pub const fn allocations(&self) -> u64 {
        self.allocations
    }

    /// Forces the backing (tests).
    #[cfg(test)]
    pub const fn set_backing(&mut self, backing: Backing) {
        self.backing = backing;
    }

    /// Tells the cache what the next pass needs, before [`Self::ensure_with_shadows`]: a frame that
    /// keeps its attachments (`autoClear = false`) or draws very many triangles moves this renderer
    /// to ordinary textures for good, replacing a memoryless set once. Later light frames do not move
    /// it back.
    pub fn prepare(&mut self, auto_clear: bool, triangles: u64) {
        self.backing = self.backing.after(auto_clear, triangles);
        if self.backing == Backing::Ordinary && self.current.as_ref().is_some_and(|t| t.memoryless)
        {
            // A forgotten key re-runs the ladder, which drops the old set before allocating.
            self.key = None;
        }
    }

    /// Returns targets covering this frame's used size, (re)allocating through the ladder when the
    /// ladder inputs changed, the used size outgrew the allocated buckets, or it fitted a smaller
    /// bucket for [`SHRINK_FRAMES`] frames. Returns `None` when even the floor fails to allocate.
    pub fn ensure_with_shadows(
        &mut self,
        device: &wgpu::Device,
        request: &TargetRequest,
        shadows: &mut crate::shadow_gpu::Cache,
    ) -> Option<EnsuredTargets<'_>> {
        let max = device.limits().max_texture_dimension_2d;
        let key = LadderKey {
            samples: request.samples,
            ratio_bits: request.ratio().to_bits(),
            cap: self.cap,
            budget: self.pool.budget(),
        };
        let upgrade = self.key == Some(key) && self.can_upgrade(request, max, shadows.bytes());
        let realloc = match self.current.as_ref() {
            None => true,
            Some(_) if self.key != Some(key) || upgrade => true,
            Some(t) => {
                let (w, h) = request.used(self.ratio, max);
                if w > t.width || h > t.height {
                    true
                } else if bucket(w).min(max) < t.width || bucket(h).min(max) < t.height {
                    self.smaller_frames += 1;
                    self.smaller_frames >= SHRINK_FRAMES
                } else {
                    self.smaller_frames = 0;
                    false
                }
            }
        };
        if realloc {
            shadows.discard();
            self.reallocate(device, request, key, max);
        }
        let ratio = self.ratio;
        let targets = self.current.as_ref()?;
        let (w, h) = request.used(ratio, max);
        Some(EnsuredTargets {
            targets,
            used_width: w.min(targets.width),
            used_height: h.min(targets.height),
        })
    }

    /// A degraded or over-budget set re-runs the ladder when another reservation was released since
    /// its reallocation started and a strictly better rung than the current one fits the real
    /// headroom: `budget − (reserved − own)` (forced floor reservations can push `reserved` above
    /// the budget, so `available() + own` would overstate it and make over-budget renderers
    /// reallocate each other forever). Example: a route switch where the old view's targets are
    /// freed a frame after the new renderer's first allocation.
    ///
    /// Steady-state invariant (0 reallocations without a size/key/device change or a genuine
    /// release), which future edits must keep: (1) discovery mirrors reallocation — this walks the
    /// same rung order with the same `failed`, cap and bucket filters, and its headroom equals what
    /// `try_reserve` sees once the old set is dropped, so a `true` always lands on a strictly better
    /// rung; (2) upgrades only grow reservations, so a release caused by an upgrade never raises a
    /// neighbour's headroom and quality moves only upward until it settles.
    fn can_upgrade(&mut self, request: &TargetRequest, max: u32, extras: u64) -> bool {
        if !(self.degraded || self.over_budget) {
            return false;
        }
        let releases = self.pool.releases();
        if releases == self.seen_releases {
            return false;
        }
        self.seen_releases = releases;
        self.forget_failed_if_resized(request, max);
        let Some(current) = self.current.as_ref() else {
            return false;
        };
        let own = current.reservation.as_ref().map_or(0, Reservation::bytes);
        let others = self
            .pool
            .reserved()
            .saturating_sub(own)
            .saturating_sub(extras);
        let limit = self
            .cap
            .unwrap_or(u64::MAX)
            .min(self.pool.budget().saturating_sub(others));
        let requested = request.ratio();
        let samples = if request.samples > 1 { 4 } else { 1 };
        let floor = requested * RATIO_FLOOR;
        let mut rung = Some((samples, requested));
        while let Some((s, ratio)) = rung {
            rung = next_rung(s, ratio, requested, floor);
            if self.failed.is_some_and(|f| f.covers(s, ratio)) {
                continue;
            }
            let (w, h) = request.used(ratio, max);
            if target_bytes(bucket(w).min(max), bucket(h).min(max), s) > limit {
                continue;
            }
            // Rungs are walked best first: upgrade when the first fitting one is strictly better,
            // or when a forced floor can now be reserved within the budget (clears over_budget).
            return self.over_budget
                || s > current.samples
                || (s == current.samples && ratio > self.ratio);
        }
        false
    }

    /// Forgets the failed rung when the requested size moved to another bucket.
    fn forget_failed_if_resized(&mut self, request: &TargetRequest, max: u32) {
        let size = requested_buckets(request, max);
        if self.failed.is_some_and(|f| f.size != size) {
            self.failed = None;
        }
    }

    /// Allocates a set, honouring the test failure hook; records a device failure of the rung.
    fn try_allocate(
        &mut self,
        device: &wgpu::Device,
        (bw, bh): (u32, u32),
        (samples, ratio): (u32, f32),
        size: (u32, u32),
    ) -> Option<SceneTargets> {
        #[cfg(test)]
        let refused = self.fail_samples_above.is_some_and(|n| samples > n);
        #[cfg(not(test))]
        let refused = false;
        let set = if refused {
            None
        } else {
            SceneTargets::allocate(device, bw, bh, samples, self.backing)
        };
        if set.is_none() {
            self.failed_allocations += 1;
            if !self.failed.is_some_and(|f| f.covers(samples, ratio)) {
                self.failed = Some(FailedRung {
                    samples,
                    ratio,
                    size,
                });
            }
        }
        set
    }

    /// Drops the current set (and its reservation) first, then walks the ladder.
    fn reallocate(
        &mut self,
        device: &wgpu::Device,
        request: &TargetRequest,
        key: LadderKey,
        max: u32,
    ) {
        // Track the releases this reallocation causes itself (the old set, failed rungs), so only a
        // release by another renderer during or after it makes `can_upgrade` look again.
        let mut seen = self.pool.releases();
        if self
            .current
            .take()
            .is_some_and(|old| old.reservation.is_some())
        {
            seen += 1;
        }
        self.forget_failed_if_resized(request, max);
        let size = requested_buckets(request, max);
        self.generation += 1;
        self.smaller_frames = 0;
        self.key = Some(key);
        self.degraded = false;
        self.over_budget = false;
        let requested = request.ratio();
        let samples = if request.samples > 1 { 4 } else { 1 };
        let floor = requested * RATIO_FLOOR;
        let cap = self.cap.unwrap_or(u64::MAX);

        let mut rung = Some((samples, requested));
        while let Some((s, ratio)) = rung {
            rung = next_rung(s, ratio, requested, floor);
            if self.failed.is_some_and(|f| f.covers(s, ratio)) {
                continue;
            }
            let (w, h) = request.used(ratio, max);
            let (bw, bh) = (bucket(w).min(max), bucket(h).min(max));
            let cost = target_bytes(bw, bh, s);
            if cost > cap {
                continue;
            }
            let Some(reservation) = self.pool.try_reserve(cost) else {
                continue;
            };
            // On an out-of-memory/validation failure the reservation drops: one more rung down.
            if let Some(set) = self.try_allocate(device, (bw, bh), (s, ratio), size) {
                self.install(set, reservation, ratio, s != samples || ratio < requested);
                self.seen_releases = seen;
                return;
            }
            drop(reservation);
            seen += 1;
        }

        // Floor: allocate anyway and report `over_budget` (never omit the scene).
        let (w, h) = request.used(floor, max);
        let (bw, bh) = (bucket(w).min(max), bucket(h).min(max));
        let reservation = self.pool.reserve_forced(target_bytes(bw, bh, 1));
        if let Some(set) = SceneTargets::allocate(device, bw, bh, 1, self.backing) {
            self.install(set, reservation, floor, true);
            self.over_budget = true;
        } else {
            drop(reservation);
            seen += 1;
            self.failed_allocations += 1;
        }
        self.seen_releases = seen;
    }

    fn install(
        &mut self,
        mut set: SceneTargets,
        reservation: Reservation,
        ratio: f32,
        degraded: bool,
    ) {
        set.generation = self.generation;
        set.reservation = Some(reservation);
        self.current = Some(set);
        self.ratio = ratio;
        self.degraded = degraded;
        self.allocations += 1;
    }

    /// Current targets, if any.
    pub const fn current(&self) -> Option<&SceneTargets> {
        self.current.as_ref()
    }

    /// Drops the targets and their reservation (device change / reset).
    pub fn drop_gpu(&mut self) {
        self.current = None;
        self.failed = None;
        self.key = None;
        self.degraded = false;
        self.over_budget = false;
        self.smaller_frames = 0;
        self.generation += 1;
    }
}

/// A rung refused by the device, with the requested-size buckets it was refused at.
#[derive(Copy, Clone, Debug, PartialEq)]
struct FailedRung {
    samples: u32,
    ratio: f32,
    size: (u32, u32),
}

impl FailedRung {
    /// Whether `(samples, ratio)` is this rung or a better (earlier) one.
    fn covers(&self, samples: u32, ratio: f32) -> bool {
        samples > self.samples || (samples == self.samples && ratio >= self.ratio)
    }
}

/// Buckets of the used size at the requested pixel ratio (the "size" a failed rung is tied to).
fn requested_buckets(request: &TargetRequest, max: u32) -> (u32, u32) {
    let (w, h) = request.used(request.ratio(), max);
    (bucket(w).min(max), bucket(h).min(max))
}

/// The ladder rung after `(samples, ratio)`: 4× → 1× at the requested ratio, then the ratio × 0.75
/// while above the floor, then the floor itself; `None` after the floor.
fn next_rung(samples: u32, ratio: f32, requested: f32, floor: f32) -> Option<(u32, f32)> {
    if samples > 1 {
        return Some((1, requested));
    }
    if ratio <= floor {
        return None;
    }
    let next = ratio * RATIO_STEP;
    Some((1, if next > floor { next } else { floor }))
}
