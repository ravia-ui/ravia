//! UI-thread image staging store owned by `RaviaContext`.
//!
//! Decoded pixel buffers arrive via [`ImageStagingStore::stage`] on the UI thread, expose
//! natural logical dimensions to `taffy` for intrinsic aspect-ratio layout, hand off RGBA8
//! bytes to `GpuRenderer` once (dropping CPU staging immediately on upload), and collect
//! GPU-evicted handles for C# to drain once per frame.

use std::collections::BTreeMap;

use crate::image_compressed::DecodedCompressedImage;
use crate::image_decode::{validate_image_dimensions, RaviaDecodedImage};
use ravia_frame::abi::{RaviaCompressedTextureFormat, RaviaImageHandle, RaviaStatus};

/// Pixel / GPU block format for a [`StagedImageEntry`].
pub type ImagePixelFormat = RaviaCompressedTextureFormat;

/// Per-image metadata and optional pending CPU RGBA8 or compressed-block staging buffer.
#[derive(Debug)]
pub struct StagedImageEntry {
    /// Generation-tagged handle uniquely identifying this image entry.
    pub handle: RaviaImageHandle,
    /// Natural EXIF-oriented width in logical CSS pixels.
    pub natural_width: u32,
    /// Natural EXIF-oriented height in logical CSS pixels.
    pub natural_height: u32,
    /// Decoded pixel width ready for GPU upload.
    pub decoded_width: u32,
    /// Decoded pixel height ready for GPU upload.
    pub decoded_height: u32,
    /// Physical block-aligned GPU texture width (`== decoded_width` for RGBA8).
    pub physical_width: u32,
    /// Physical block-aligned GPU texture height (`== decoded_height` for RGBA8).
    pub physical_height: u32,
    /// Pixel format (`Rgba8`, `Bc7`, `Astc4x4`, `Astc6x6`, `Astc8x8`).
    pub pixel_format: ImagePixelFormat,
    /// Forces Tier-2 standalone texture allocation even when `<= 256×256` (animated/compressed handles).
    pub force_standalone: bool,
    /// Pending CPU pixel/block bytes (`Some` until uploaded to the GPU; retained for animated
    /// standalone handles so steady-state frame ticks reuse capacity with zero heap allocations).
    pub pending_rgba8: Option<Vec<u8>>,
    /// True when `pending_rgba8` contains fresh bytes awaiting GPU upload.
    pub has_pending_upload: bool,
    /// Renderer ID that has already uploaded this image (`0` = not uploaded yet).
    pub uploaded_renderer_id: u64,
}

/// UI-thread staging and eviction tracking table stored inside `RaviaContext`.
#[derive(Debug)]
pub struct ImageStagingStore {
    next_id: u32,
    next_generation: u32,
    entries: BTreeMap<u32, StagedImageEntry>,
    pending_upload_ids: Vec<u32>,
    evicted_handles: Vec<RaviaImageHandle>,
    failed_handles: Vec<RaviaImageHandle>,
    released_handles: Vec<RaviaImageHandle>,
}

impl ImageStagingStore {
    /// Creates an empty staging store with zero initial allocations for 0-image apps.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            next_id: 1,
            next_generation: 1,
            entries: BTreeMap::new(),
            pending_upload_ids: Vec::new(),
            evicted_handles: Vec::new(),
            failed_handles: Vec::new(),
            released_handles: Vec::new(),
        }
    }

    /// Stages a decoded unmanaged image on the UI thread and returns its unique handle.
    pub fn stage(&mut self, decoded: RaviaDecodedImage) -> RaviaImageHandle {
        self.stage_with_options(decoded, false)
    }

    /// Stages a decoded unmanaged image forced into a Tier-2 standalone GPU texture (used for
    /// animated images so in-place frame updates never disturb the shared shelf atlas).
    pub fn stage_standalone(&mut self, decoded: RaviaDecodedImage) -> RaviaImageHandle {
        self.stage_with_options(decoded, true)
    }

    fn stage_with_options(
        &mut self,
        decoded: RaviaDecodedImage,
        force_standalone: bool,
    ) -> RaviaImageHandle {
        let id = self.next_id;
        self.next_id = self.next_id.wrapping_add(1).max(1);
        let generation = self.next_generation;
        self.next_generation = self.next_generation.wrapping_add(1).max(1);

        let handle = RaviaImageHandle { id, generation };
        let entry = StagedImageEntry {
            handle,
            natural_width: decoded.natural_width,
            natural_height: decoded.natural_height,
            decoded_width: decoded.decoded_width,
            decoded_height: decoded.decoded_height,
            physical_width: decoded.decoded_width,
            physical_height: decoded.decoded_height,
            pixel_format: ImagePixelFormat::Rgba8,
            force_standalone,
            pending_rgba8: Some(decoded.rgba8),
            has_pending_upload: true,
            uploaded_renderer_id: 0,
        };
        self.entries.insert(id, entry);
        self.push_pending_upload_dedup(id);
        handle
    }

    /// Stages a block-compressed (`BC7` / `ASTC`) texture payload as a Tier-2 standalone texture.
    pub fn stage_compressed(&mut self, compressed: DecodedCompressedImage) -> RaviaImageHandle {
        let id = self.next_id;
        self.next_id = self.next_id.wrapping_add(1).max(1);
        let generation = self.next_generation;
        self.next_generation = self.next_generation.wrapping_add(1).max(1);

        let handle = RaviaImageHandle { id, generation };
        let entry = StagedImageEntry {
            handle,
            natural_width: compressed.natural_width,
            natural_height: compressed.natural_height,
            decoded_width: compressed.natural_width,
            decoded_height: compressed.natural_height,
            physical_width: compressed.physical_width,
            physical_height: compressed.physical_height,
            pixel_format: compressed.format,
            force_standalone: true,
            pending_rgba8: Some(compressed.block_bytes),
            has_pending_upload: true,
            uploaded_renderer_id: 0,
        };
        self.entries.insert(id, entry);
        self.push_pending_upload_dedup(id);
        handle
    }

    /// Queues an in-place straight-alpha `RGBA8` frame update for an existing standalone handle
    /// (deduplicating `pending_upload_ids` so rapid ticks before vsync never queue redundant uploads).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`], or
    /// [`RaviaStatus::ImageTooLarge`].
    pub fn update_rgba8(
        &mut self,
        handle: RaviaImageHandle,
        rgba: &[u8],
        width: u32,
        height: u32,
    ) -> Result<(), RaviaStatus> {
        if !handle.is_valid() {
            return Err(RaviaStatus::InvalidHandle);
        }
        let expected = validate_image_dimensions(width, height)?;
        if rgba.len() != expected {
            return Err(RaviaStatus::InvalidArgument);
        }
        let entry = self
            .entries
            .get_mut(&handle.id)
            .ok_or(RaviaStatus::InvalidHandle)?;
        if entry.handle.generation != handle.generation {
            return Err(RaviaStatus::InvalidHandle);
        }
        if entry.pixel_format != ImagePixelFormat::Rgba8 || !entry.force_standalone {
            return Err(RaviaStatus::InvalidArgument);
        }
        entry.decoded_width = width;
        entry.decoded_height = height;
        entry.physical_width = width;
        entry.physical_height = height;
        if let Some(buf) = entry.pending_rgba8.as_mut() {
            buf.clear();
            buf.extend_from_slice(rgba);
        } else {
            entry.pending_rgba8 = Some(rgba.to_vec());
        }
        entry.has_pending_upload = true;
        self.push_pending_upload_dedup(handle.id);
        Ok(())
    }

    fn push_pending_upload_dedup(&mut self, id: u32) {
        if !self.pending_upload_ids.contains(&id) {
            self.pending_upload_ids.push(id);
        }
    }

    /// Stages caller-supplied straight-alpha `RGBA8` pixels directly on the UI thread (used by
    /// `RaviaOffscreenRenderer.UploadDecodedRgba8` with zero disk or codec round-trip).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] or [`RaviaStatus::ImageTooLarge`].
    pub fn stage_raw_rgba8(
        &mut self,
        rgba: &[u8],
        width: u32,
        height: u32,
    ) -> Result<RaviaImageHandle, RaviaStatus> {
        let expected = validate_image_dimensions(width, height)?;
        if rgba.len() != expected {
            return Err(RaviaStatus::InvalidArgument);
        }
        Ok(self.stage(RaviaDecodedImage {
            natural_width: width,
            natural_height: height,
            decoded_width: width,
            decoded_height: height,
            rgba8: rgba.to_vec(),
        }))
    }

    /// Explicitly releases a staged or resident image handle, queuing GPU destruction.
    pub fn release(&mut self, handle: RaviaImageHandle) {
        if !handle.is_valid() {
            return;
        }
        let matches = self
            .entries
            .get(&handle.id)
            .is_some_and(|e| e.handle.generation == handle.generation);
        if matches {
            self.entries.remove(&handle.id);
            self.released_handles.push(handle);
        }
    }

    /// Looks up natural `(width, height)` for a live handle (used by `taffy` intrinsic sizing).
    #[must_use]
    pub fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)> {
        if !handle.is_valid() {
            return None;
        }
        let entry = self.entries.get(&handle.id)?;
        if entry.handle.generation == handle.generation {
            Some((entry.natural_width, entry.natural_height))
        } else {
            None
        }
    }

    /// Takes pending upload IDs to be drained by the active GPU renderer.
    pub fn take_pending_uploads(&mut self, out: &mut Vec<u32>) {
        out.clear();
        out.append(&mut self.pending_upload_ids);
    }

    /// Takes explicitly released handles so the GPU renderer can destroy their VRAM immediately.
    pub fn take_released_handles(&mut self, out: &mut Vec<RaviaImageHandle>) {
        out.clear();
        out.append(&mut self.released_handles);
    }

    /// Mutable access to a staged entry by slot `id`.
    pub fn get_mut(&mut self, id: u32) -> Option<&mut StagedImageEntry> {
        self.entries.get_mut(&id)
    }

    /// Records a handle evicted by `ImageGpuCache` (removing its metadata and queueing C# notification).
    pub fn record_evicted(&mut self, handle: RaviaImageHandle) {
        if !handle.is_valid() {
            return;
        }
        if let Some(entry) = self.entries.get(&handle.id) {
            if entry.handle.generation == handle.generation {
                self.entries.remove(&handle.id);
            }
        }
        if !self.evicted_handles.contains(&handle) {
            self.evicted_handles.push(handle);
        }
    }

    /// Drains up to `dst.len()` evicted handles for C# `OnAfterRender` synchronization.
    pub fn drain_evicted(&mut self, dst: &mut [RaviaImageHandle]) -> usize {
        let count = self.evicted_handles.len().min(dst.len());
        if count == 0 {
            return 0;
        }
        dst[..count].copy_from_slice(&self.evicted_handles[..count]);
        self.evicted_handles.drain(..count);
        count
    }

    /// Records a handle whose GPU upload failed permanently (e.g., unsupported compressed GPU
    /// format, dimension `> max_texture_dim`, or single texture exceeding cache budget), so C#
    /// transitions it to `ImageLoadStatus.Failed` once without re-decoding in a loop.
    pub fn record_failed(&mut self, handle: RaviaImageHandle) {
        if !handle.is_valid() {
            return;
        }
        if let Some(entry) = self.entries.get(&handle.id) {
            if entry.handle.generation == handle.generation {
                self.entries.remove(&handle.id);
            }
        }
        self.evicted_handles.retain(|h| *h != handle);
        if !self.failed_handles.contains(&handle) {
            self.failed_handles.push(handle);
        }
    }

    /// Returns `true` when `handle` is queued as a permanent GPU upload failure.
    #[must_use]
    pub fn is_failed(&self, handle: RaviaImageHandle) -> bool {
        self.failed_handles.contains(&handle)
    }

    /// Drains up to `dst.len()` permanently failed handles for C# `OnAfterRender` synchronization.
    pub fn drain_failed(&mut self, dst: &mut [RaviaImageHandle]) -> usize {
        let count = self.failed_handles.len().min(dst.len());
        if count == 0 {
            return 0;
        }
        dst[..count].copy_from_slice(&self.failed_handles[..count]);
        self.failed_handles.drain(..count);
        count
    }

    /// Returns the number of tracked entries currently in the store.
    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub fn entry_count(&self) -> usize {
        self.entries.len()
    }
}

impl Default for ImageStagingStore {
    fn default() -> Self {
        Self::new()
    }
}
