//! UI-thread handles. A finalizer can revoke a token but cannot drop Metal objects on its thread.
use super::{ffi_catch, shared_from_handle, AssertUnwindSafe, RaviaStatus, ThreeRendererShared};
use crate::abi::{validate_frame_packet, FramePacket, ThemePalette};
use crate::abi_video::RaviaVideoFrameMeta as Meta;
use crate::gpu::dynamic_convert::{
    canvas::{self, Canvas},
    video::{Frame, Video},
    Surface,
};
use crate::layout::RaviaContext;
use std::cell::RefCell;
use std::collections::BTreeMap;
use std::ffi::c_void;
use std::sync::{
    atomic::{AtomicBool, AtomicUsize, Ordering},
    Arc, Mutex, Weak,
};

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct Request {
    pub slot: u32,
    pub serial: u32,
    pub epoch: u32,
    pub flags: u32,
    pub width: u32,
    pub height: u32,
    pub ordinal: u32,
    pub status_bits: u32,
}

const _: () = {
    use std::mem::{align_of, offset_of, size_of};
    assert!(size_of::<Request>() == 32 && align_of::<Request>() == 4);
    assert!(
        offset_of!(Request, slot) == 0
            && offset_of!(Request, serial) == 4
            && offset_of!(Request, epoch) == 8
            && offset_of!(Request, flags) == 12
    );
    assert!(
        offset_of!(Request, width) == 16
            && offset_of!(Request, height) == 20
            && offset_of!(Request, ordinal) == 24
            && offset_of!(Request, status_bits) == 28
    );
    assert!(size_of::<Meta>() == 32 && align_of::<Meta>() == 4);
    assert!(size_of::<FramePacket>() == 280 && align_of::<FramePacket>() == 8);
    assert!(size_of::<ThemePalette>() == 1024 && align_of::<ThemePalette>() == 4);
};

struct Bridge {
    token: usize,
    live: Arc<AtomicBool>,
    renderer: Weak<ThreeRendererShared>,
    epoch: u32,
    device: wgpu::Device,
    queue: wgpu::Queue,
    canvas: Option<(Box<Canvas>, RaviaContext)>,
    video: Option<Video>,
    stages: BTreeMap<u32, Surface>,
}

impl Bridge {
    fn clear(&self) {
        if let Some(renderer) = self.renderer.upgrade() {
            renderer.with_renderer(|r| {
                if r.resync_epoch() == self.epoch {
                    r.clear_dynamic();
                }
            });
        }
    }

    fn destination(&mut self, req: Request) {
        if !self
            .stages
            .get(&req.slot)
            .is_some_and(|s| s.matches(req.width, req.height, req.flags))
        {
            if self.stages.remove(&req.slot).is_some() {
                self.device.poll(wgpu::Maintain::Wait);
            }
            self.stages.insert(
                req.slot,
                Surface::new(&self.device, req.width, req.height, req.flags),
            );
        }
    }

    fn publish(&self, req: &mut Request, kind: u32) -> Result<(), RaviaStatus> {
        let renderer = self.renderer.upgrade().ok_or(RaviaStatus::InvalidHandle)?;
        let stage = self
            .stages
            .get(&req.slot)
            .ok_or(RaviaStatus::InvalidArgument)?;
        req.ordinal = renderer
            .with_renderer(|r| {
                r.stage_dynamic(req.epoch, req.slot, req.serial, kind, stage.texture.clone())
            })
            .ok_or(RaviaStatus::InvalidArgument)?;
        Ok(())
    }
}

impl Drop for Bridge {
    fn drop(&mut self) {
        if let Ok(mut map) = TOKENS.lock() {
            map.remove(&self.token);
        }
        self.clear();
        if let Some(video) = self.video.as_mut() {
            video.purge(&self.device, &self.queue);
        }
        self.queue.submit([]);
        self.device.poll(wgpu::Maintain::Wait);
    }
}

static NEXT: AtomicUsize = AtomicUsize::new(1);
static TOKENS: Mutex<BTreeMap<usize, Weak<AtomicBool>>> = Mutex::new(BTreeMap::new());
thread_local! {
    static BRIDGES: RefCell<BTreeMap<usize, Bridge>> = const { RefCell::new(BTreeMap::new()) };
}

#[cfg(test)]
pub fn thread_bridge_count() -> usize {
    BRIDGES.with(|cache| cache.borrow().len())
}

fn with_bridges(
    f: impl FnOnce(&mut BTreeMap<usize, Bridge>) -> Result<(), RaviaStatus>,
) -> Result<(), RaviaStatus> {
    BRIDGES.with(|cache| {
        let mut bridges = cache
            .try_borrow_mut()
            .map_err(|_| RaviaStatus::InvalidHandle)?;
        bridges.retain(|_, b| b.live.load(Ordering::Acquire) && b.renderer.strong_count() != 0);
        f(&mut bridges)
    })
}

fn check<T>(p: *const T) -> Result<(), RaviaStatus> {
    if p.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    if !p.is_aligned() || (p as usize).checked_add(std::mem::size_of::<T>()).is_none() {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

unsafe fn stage(
    handle: usize,
    request: *mut Request,
    mask: u32,
    f: impl FnOnce(&mut Bridge, &mut Request) -> Result<(), RaviaStatus>,
) -> Result<(), RaviaStatus> {
    check(request)?;
    // SAFETY: The FFI caller supplies an initialized, exclusively writable request.
    let mut req = unsafe { request.read() };
    if req.ordinal != 0
        || req.status_bits != 0
        || req.flags & !mask != 0
        || req.serial == 0
        || req.slot >= 1 << 20
        || req.width == 0
        || req.height == 0
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    with_bridges(|bridges| {
        let b = bridges.get_mut(&handle).ok_or(RaviaStatus::InvalidHandle)?;
        let limit = b.device.limits().max_texture_dimension_2d.min(
            if cfg!(any(target_os = "ios", target_os = "android")) {
                2048
            } else {
                4096
            },
        );
        if req.epoch != b.epoch
            || req.width > limit
            || req.height > limit
            || !b
                .renderer
                .upgrade()
                .is_some_and(|r| r.with_renderer(|rd| rd.can_stage_dynamic(req.epoch, req.slot)))
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        f(b, &mut req)?;
        b.publish(&mut req, if mask == 31 { 1 } else { 2 })?;
        // SAFETY: Caller guarantees this output through the synchronous call. No borrowed input escapes.
        unsafe {
            request.write(req);
        }
        Ok(())
    })
}

/// Creates a private bridge on the renderer's current GPU.
///
/// # Safety
/// Caller holds a live renderer handle and provides a writable pointer-sized output.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_dynamic_create(
    renderer: *mut c_void,
    out: *mut usize,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        check(out)?;
        let shared = shared_from_handle(renderer as u64)?;
        let (epoch, (device, queue)) = shared
            .with_renderer(|r| {
                let epoch = r.resync_epoch();
                r.dynamic_device(epoch).map(|d| (epoch, d))
            })
            .ok_or(RaviaStatus::InvalidHandle)?;
        let token = NEXT
            .fetch_update(Ordering::Relaxed, Ordering::Relaxed, |n| n.checked_add(1))
            .map_err(|_| RaviaStatus::BudgetExceeded)?;
        let live = Arc::new(AtomicBool::new(true));
        with_bridges(|bridges| {
            TOKENS
                .lock()
                .map_err(|_| RaviaStatus::InternalPanic)?
                .insert(token, Arc::downgrade(&live));
            bridges.insert(
                token,
                Bridge {
                    token,
                    live,
                    renderer: Arc::downgrade(&shared),
                    epoch,
                    device,
                    queue,
                    canvas: None,
                    video: None,
                    stages: BTreeMap::new(),
                },
            );
            // SAFETY: Checked output, caller supplies writable pointer.
            unsafe {
                out.write(token);
            }
            Ok(())
        })
    }))
}

/// Revokes a bridge. Destruction is deferred to its owner thread when called from a finalizer.
#[no_mangle]
pub extern "C" fn ravia_three_dynamic_destroy(handle: usize) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let live = TOKENS
            .lock()
            .map_err(|_| RaviaStatus::InternalPanic)?
            .remove(&handle)
            .and_then(|w| w.upgrade())
            .ok_or(RaviaStatus::InvalidHandle)?;
        live.store(false, Ordering::Release);
        with_bridges(|_| Ok(()))
    }))
}

/// Clears an abandoned submission. Token zero only sweeps dead bridges on this thread.
#[no_mangle]
pub extern "C" fn ravia_three_dynamic_clear(handle: usize) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        with_bridges(|bridges| {
            if handle != 0 {
                bridges
                    .get(&handle)
                    .ok_or(RaviaStatus::InvalidHandle)?
                    .clear();
            }
            Ok(())
        })
    }))
}

/// Renders a private packet into a candidate texture.
///
/// # Safety
/// Request and layout output are writable and disjoint from all packet and palette inputs.
/// All packet storage is borrowed exclusively through this synchronous call.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_dynamic_canvas(
    handle: usize,
    request: *mut Request,
    packet: *const FramePacket,
    palette: *const ThemePalette,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        check(packet)?;
        check(palette)?;
        // SAFETY: Caller supplies the packet ranges, valid palette, and exclusive request.
        unsafe {
            stage(handle, request, 31, |b, req| {
                let mut validated = validate_frame_packet(packet)?;
                canvas::validate(&validated, req.flags, req.width, req.height)?;
                b.destination(*req);
                let dst = b
                    .stages
                    .get(&req.slot)
                    .ok_or(RaviaStatus::InvalidArgument)?;
                let (workspace, ctx) = b.canvas.get_or_insert_with(|| {
                    (
                        Box::new(Canvas::new(&b.device, &b.queue, req.width, req.height)),
                        RaviaContext::new(),
                    )
                });
                let inputs = ctx.prepare_render(&mut validated)?;
                workspace.draw(inputs.into_gpu(), &*palette, req.flags, dst)
            })
        }
    }))
}

unsafe fn video(
    handle: usize,
    request: *mut Request,
    meta: *const Meta,
    frame: Frame<'_>,
) -> Result<(), RaviaStatus> {
    check(meta)?;
    // SAFETY: Borrowed metadata and player buffers remain valid until this synchronous call returns.
    unsafe {
        stage(handle, request, 7, |b, req| {
            if b.video.is_none() {
                b.video = Some(Video::new(&b.device)?);
            }
            req.status_bits = u32::from(matches!(frame, Frame::Apple(_)));
            (req.width, req.height) = b.video.as_mut().ok_or(RaviaStatus::InvalidHandle)?.upload(
                &b.device,
                &b.queue,
                *meta,
                frame,
                (req.width, req.height),
            )?;
            b.destination(*req);
            let dst = b
                .stages
                .get(&req.slot)
                .ok_or(RaviaStatus::InvalidArgument)?;
            b.video
                .as_ref()
                .ok_or(RaviaStatus::InvalidHandle)?
                .draw(&b.device, &b.queue, req.flags, dst)
        })
    }
}

unsafe fn plane<'a>(p: *const u8, len: u64) -> Result<&'a [u8], RaviaStatus> {
    check(p)?;
    let len = usize::try_from(len).map_err(|_| RaviaStatus::InvalidArgument)?;
    if len == 0 || len > isize::MAX as usize || (p as usize).checked_add(len).is_none() {
        return Err(RaviaStatus::InvalidArgument);
    }
    // SAFETY: The caller guarantees initialized bytes for the checked range for this call.
    Ok(unsafe { std::slice::from_raw_parts(p, len) })
}

/// Stages a borrowed NV12/P010 frame.
///
/// # Safety
/// Request is exclusively writable. Metadata and both plane ranges are readable and live for this call.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_dynamic_planes(
    handle: usize,
    request: *mut Request,
    meta: *const Meta,
    y: *const u8,
    ylen: u64,
    ys: u32,
    uv: *const u8,
    uvlen: u64,
    uvs: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        // SAFETY: Inputs remain borrowed for the synchronous upload only.
        unsafe {
            video(
                handle,
                request,
                meta,
                Frame::Planes(plane(y, ylen)?, plane(uv, uvlen)?, ys, uvs),
            )
        }
    }))
}

/// Stages a borrowed Apple pixel buffer.
///
/// # Safety
/// Request is exclusively writable. Caller keeps metadata and the pixel buffer alive until return.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_dynamic_apple(
    handle: usize,
    request: *mut Request,
    buffer: *const c_void,
    meta: *const Meta,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        // SAFETY: Caller keeps its +1 retain across the entire import.
        unsafe { video(handle, request, meta, Frame::Apple(buffer)) }
    }))
}
