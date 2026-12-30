//! Android Vulkan `AHardwareBuffer` device init and GPU copy importer (`M6a.2`).

#![cfg(target_os = "android")]

use std::ffi::{c_int, c_void, CStr};
use std::sync::Mutex;

use ash::vk;

use ravia_frame::abi::RaviaStatus;

use super::viewport_external::ExternalReleaseCallback;
use super::viewport_vulkan_rules::{
    ahb_foreign_acquire_transfer, ahb_foreign_release_transfer, has_transfer_src_feature,
    select_memory_type_index, validate_ahb_dimensions_and_format,
};

#[repr(C)]
#[derive(Copy, Clone, Debug, Default)]
struct AHardwareBufferDesc {
    width: u32,
    height: u32,
    layers: u32,
    format: u32,
    usage: u64,
    stride: u32,
    rfu0: u32,
    rfu1: u64,
}

#[link(name = "android")]
extern "C" {
    fn AHardwareBuffer_describe(buffer: *const c_void, out_desc: *mut AHardwareBufferDesc);
    fn AHardwareBuffer_acquire(buffer: *const c_void);
    fn AHardwareBuffer_release(buffer: *const c_void);
}

extern "C" {
    fn dup(fd: c_int) -> c_int;
    fn close(fd: c_int) -> c_int;
}

/// Process-wide serialization lock for raw Vulkan `vkQueueSubmit` calls performed alongside
/// `wgpu` on shared Android devices (`VUID-vkQueueSubmit-queue-00063`).
static VULKAN_QUEUE_SUBMIT_LOCK: Mutex<()> = Mutex::new(());

/// Opens an Android `wgpu::Device` + `wgpu::Queue` with AHB external memory extensions when available.
///
/// Enables `VK_ANDROID_external_memory_android_hardware_buffer`, `VK_EXT_queue_family_foreign`, and
/// optional `VK_KHR_external_semaphore_fd` on Vulkan 1.1+, falling back to `adapter.request_device`.
///
/// # Errors
/// Returns [`RaviaStatus::GpuInitFailed`] if both HAL device creation and standard `request_device` fail.
pub fn open_android_vulkan_device(
    adapter: &wgpu::Adapter,
    label: &'static str,
    optional_features: wgpu::Features,
    required_limits: wgpu::Limits,
) -> Result<(wgpu::Device, wgpu::Queue), RaviaStatus> {
    let desc = wgpu::DeviceDescriptor {
        label: Some(label),
        required_features: optional_features,
        required_limits,
        memory_hints: wgpu::MemoryHints::MemoryUsage,
    };

    // SAFETY: `adapter.as_hal` borrows the Vulkan adapter; the returned `OpenDevice` is owned
    // and transferred immediately into `adapter.create_device_from_hal` after the closure exits.
    let hal_open = unsafe {
        adapter.as_hal::<wgpu_hal::api::Vulkan, _, _>(|hal_adapter_opt| {
            let hal_adapter = hal_adapter_opt?;
            let caps = hal_adapter.physical_device_capabilities();
            if caps.properties().api_version < vk::API_VERSION_1_1 {
                return None;
            }
            let ahb_ext = ash::android::external_memory_android_hardware_buffer::NAME;
            let foreign_ext = ash::ext::queue_family_foreign::NAME;
            if !caps.supports_extension(ahb_ext) || !caps.supports_extension(foreign_ext) {
                return None;
            }

            let mut enabled_exts = hal_adapter.required_device_extensions(optional_features);
            if !enabled_exts.contains(&ahb_ext) {
                enabled_exts.push(ahb_ext);
            }
            if !enabled_exts.contains(&foreign_ext) {
                enabled_exts.push(foreign_ext);
            }
            let sem_fd_ext = ash::khr::external_semaphore_fd::NAME;
            if caps.supports_extension(sem_fd_ext) && !enabled_exts.contains(&sem_fd_ext) {
                enabled_exts.push(sem_fd_ext);
            }

            let raw_instance = hal_adapter.shared_instance().raw_instance();
            let raw_phys = hal_adapter.raw_physical_device();
            let queue_families = raw_instance.get_physical_device_queue_family_properties(raw_phys);
            let family_index = queue_families
                .iter()
                .position(|q| q.queue_flags.contains(vk::QueueFlags::GRAPHICS))
                .and_then(|i| u32::try_from(i).ok())?;

            let mut enabled_features =
                hal_adapter.physical_device_features(&enabled_exts, optional_features);
            let ext_ptrs: Vec<*const std::ffi::c_char> =
                enabled_exts.iter().map(|ext| ext.as_ptr()).collect();
            let priorities = [1.0_f32];
            let queue_infos = [vk::DeviceQueueCreateInfo::default()
                .queue_family_index(family_index)
                .queue_priorities(&priorities)];
            let create_info = enabled_features.add_to_device_create(
                vk::DeviceCreateInfo::default()
                    .queue_create_infos(&queue_infos)
                    .enabled_extension_names(&ext_ptrs),
            );
            let raw_device = raw_instance
                .create_device(raw_phys, &create_info, None)
                .ok()?;

            hal_adapter
                .device_from_raw(
                    raw_device.clone(),
                    None,
                    &enabled_exts,
                    optional_features,
                    &wgpu::MemoryHints::MemoryUsage,
                    family_index,
                    0,
                )
                .map_or_else(
                    |_| {
                        // SAFETY: `device_from_raw` did not take ownership of `raw_device`.
                        raw_device.destroy_device(None);
                        None
                    },
                    Some,
                )
        })
    };

    if let Some(open_device) = hal_open {
        // SAFETY: `open_device` was created directly from `adapter` with `optional_features`.
        if let Ok(pair) = unsafe {
            adapter.create_device_from_hal::<wgpu_hal::api::Vulkan>(open_device, &desc, None)
        } {
            return Ok(pair);
        }
    }

    pollster::block_on(adapter.request_device(&desc, None)).map_err(|_| RaviaStatus::GpuInitFailed)
}

/// Owned in-flight Vulkan AHB copy resources retired once its `VkFence` signals.
struct InFlightAhbCopy {
    fence: vk::Fence,
    cmd_buf: vk::CommandBuffer,
    wait_semaphore: Option<vk::Semaphore>,
    src_image: vk::Image,
    src_memory: vk::DeviceMemory,
    ahb: *const c_void,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
}

// SAFETY: Vulkan handles and refcounted `AHardwareBuffer*` are synchronized under `Mutex`, and
// `release_cb` is guaranteed by the FFI caller to be thread-safe upon retirement.
unsafe impl Send for InFlightAhbCopy {}

impl InFlightAhbCopy {
    unsafe fn destroy(mut self, raw_dev: &ash::Device, cmd_pool: vk::CommandPool) {
        // SAFETY: Caller waited for `self.fence` to signal (or idled the device) so none of these
        // Vulkan objects or the acquired `AHardwareBuffer*` are referenced by any in-flight GPU work.
        unsafe {
            raw_dev.destroy_fence(self.fence, None);
            raw_dev.free_command_buffers(cmd_pool, &[self.cmd_buf]);
            if let Some(sem) = self.wait_semaphore.take() {
                raw_dev.destroy_semaphore(sem, None);
            }
            raw_dev.destroy_image(self.src_image, None);
            raw_dev.free_memory(self.src_memory, None);
            if !self.ahb.is_null() {
                AHardwareBuffer_release(self.ahb);
                self.ahb = std::ptr::null();
            }
            if let Some(cb) = self.release_cb.take() {
                cb(self.release_ctx);
            }
        }
    }
}

/// Pooled Vulkan command pool and fence-tracked retirement queue for Android `AHardwareBuffer` copies.
pub struct AndroidAhbTransferContext {
    cmd_pool: vk::CommandPool,
    in_flight: Vec<InFlightAhbCopy>,
}

// SAFETY: Guarded by `Mutex<Option<AndroidAhbTransferContext>>` on `ViewportRegistry`.
unsafe impl Send for AndroidAhbTransferContext {}

impl AndroidAhbTransferContext {
    unsafe fn create(raw_dev: &ash::Device, queue_family_index: u32) -> Result<Self, RaviaStatus> {
        let pool_info = vk::CommandPoolCreateInfo::default()
            .queue_family_index(queue_family_index)
            .flags(
                vk::CommandPoolCreateFlags::TRANSIENT
                    | vk::CommandPoolCreateFlags::RESET_COMMAND_BUFFER,
            );
        // SAFETY: `raw_dev` is live and `queue_family_index` is the active graphics queue family.
        let cmd_pool = unsafe { raw_dev.create_command_pool(&pool_info, None) }
            .map_err(|_| RaviaStatus::RenderFailed)?;
        Ok(Self {
            cmd_pool,
            in_flight: Vec::with_capacity(4),
        })
    }

    /// Non-blockingly polls signaled copy fences and releases retired `AHardwareBuffer` backings.
    pub fn poll_completed(&mut self, device: &wgpu::Device) {
        if self.in_flight.is_empty() {
            return;
        }
        // SAFETY: Borrows live Vulkan `ash::Device` while `ViewportRegistry` is alive.
        unsafe {
            device.as_hal::<wgpu_hal::api::Vulkan, _, _>(|hal_dev| {
                let Some(dev) = hal_dev else {
                    return;
                };
                let raw_dev = dev.raw_device();
                let mut i = 0;
                while i < self.in_flight.len() {
                    let done = raw_dev
                        .get_fence_status(self.in_flight[i].fence)
                        .unwrap_or(true);
                    if done {
                        let retired = self.in_flight.swap_remove(i);
                        retired.destroy(raw_dev, self.cmd_pool);
                    } else {
                        i += 1;
                    }
                }
            });
        }
    }

    /// Synchronously waits for all in-flight AHB copy fences and releases all backings.
    pub fn wait_and_drain(&mut self, device: &wgpu::Device, destroy_pool: bool) {
        // SAFETY: Borrows live Vulkan `ash::Device` while `ViewportRegistry` is alive.
        unsafe {
            device.as_hal::<wgpu_hal::api::Vulkan, _, _>(|hal_dev| {
                let Some(dev) = hal_dev else {
                    return;
                };
                let raw_dev = dev.raw_device();
                if !self.in_flight.is_empty() {
                    let fences: Vec<vk::Fence> = self.in_flight.iter().map(|c| c.fence).collect();
                    let _ = raw_dev.wait_for_fences(&fences, true, u64::MAX);
                    for retired in self.in_flight.drain(..) {
                        retired.destroy(raw_dev, self.cmd_pool);
                    }
                }
                if destroy_pool && self.cmd_pool != vk::CommandPool::null() {
                    raw_dev.destroy_command_pool(self.cmd_pool, None);
                    self.cmd_pool = vk::CommandPool::null();
                }
            });
        }
    }
}

/// Validates `ahb_ptr` dimensions & format before slot allocation or resource acquisition.
///
/// # Safety
/// `ahb_ptr` must be a valid, live `AHardwareBuffer*` for the duration of this call.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`], [`RaviaStatus::UnsupportedFormat`], or
/// [`RaviaStatus::InvalidArgument`].
pub unsafe fn describe_and_validate_ahb(
    ahb_ptr: *const c_void,
    expected_width: u32,
    expected_height: u32,
    max_texture_dim: u32,
) -> Result<(u32, u32, u64, u32), RaviaStatus> {
    if ahb_ptr.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    let mut desc = AHardwareBufferDesc::default();
    // SAFETY: Caller guarantees `ahb_ptr` is a valid `AHardwareBuffer*`.
    unsafe {
        AHardwareBuffer_describe(ahb_ptr, &raw mut desc);
    }
    let (w, h, bytes) = validate_ahb_dimensions_and_format(
        desc.width,
        desc.height,
        desc.format,
        expected_width,
        expected_height,
        max_texture_dim,
    )?;
    Ok((w, h, bytes, desc.format))
}

/// Copies an Android `AHardwareBuffer*` into `dst_texture` via Vulkan external memory.
///
/// Records `FOREIGN -> TRANSFER_SRC_OPTIMAL` + `vkCmdCopyImage` + explicit
/// `TRANSFER_WRITE -> FRAGMENT_SHADER_READ` dst barrier when `dst_was_sampled` is `true`.
///
/// On `Err`, `fence_fd` is **never** closed and `release_cb` is **never** invoked.
///
/// # Safety
/// `ahb_ptr` must be a valid `AHardwareBuffer*`; `dst_texture` must be an `Rgba8Unorm` `COPY_DST`
/// texture of exact dimensions `(width, height)`.
///
/// # Errors
/// Returns [`RaviaStatus::UnsupportedFormat`] or [`RaviaStatus::RenderFailed`].
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub unsafe fn import_and_copy_ahb(
    device: &wgpu::Device,
    queue: &wgpu::Queue,
    transfer_ctx_mutex: &Mutex<Option<AndroidAhbTransferContext>>,
    dst_texture: &wgpu::Texture,
    dst_was_sampled: bool,
    ahb_ptr: *const c_void,
    width: u32,
    height: u32,
    fence_fd: i32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> Result<(), RaviaStatus> {
    // Flush any pending `wgpu` `queue.write_texture` work when `dst` is still in `COPY_DST`
    // so our raw Vulkan copy never races ahead of an unsubmitted write.
    if !dst_was_sampled {
        queue.submit(std::iter::empty());
    }

    let mut dst_vk_image = vk::Image::null();
    // SAFETY: Extracts raw `vk::Image` handle without destroying it.
    unsafe {
        dst_texture.as_hal::<wgpu_hal::api::Vulkan, _, _>(|hal_tex| {
            if let Some(tex) = hal_tex {
                dst_vk_image = tex.raw_handle();
            }
        });
    }
    if dst_vk_image == vk::Image::null() {
        return Err(RaviaStatus::UnsupportedFormat);
    }

    let mut guard = transfer_ctx_mutex
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);

    // SAFETY: Borrows live Vulkan `ash::Device` and `vk::Queue` for the duration of this call.
    unsafe {
        device.as_hal::<wgpu_hal::api::Vulkan, _, _>(|hal_dev_opt| {
            let Some(hal_dev) = hal_dev_opt else {
                return Err(RaviaStatus::UnsupportedFormat);
            };
            let enabled: &[&CStr] = hal_dev.enabled_device_extensions();
            let ahb_ext = ash::android::external_memory_android_hardware_buffer::NAME;
            let foreign_ext = ash::ext::queue_family_foreign::NAME;
            if !enabled.contains(&ahb_ext) || !enabled.contains(&foreign_ext) {
                return Err(RaviaStatus::UnsupportedFormat);
            }
            let sem_fd_ext = ash::khr::external_semaphore_fd::NAME;
            if fence_fd >= 0 && !enabled.contains(&sem_fd_ext) {
                return Err(RaviaStatus::UnsupportedFormat);
            }

            let raw_instance = hal_dev.shared_instance().raw_instance();
            let raw_dev = hal_dev.raw_device();
            let queue_family = hal_dev.queue_family_index();
            let raw_queue = hal_dev.raw_queue();

            let ctx = match guard.as_mut() {
                Some(existing) if existing.cmd_pool != vk::CommandPool::null() => existing,
                _ => {
                    let created = AndroidAhbTransferContext::create(raw_dev, queue_family)?;
                    guard.insert(created)
                }
            };

            // Reap any already-completed copies first to keep the ring lean.
            let mut i = 0;
            while i < ctx.in_flight.len() {
                if raw_dev
                    .get_fence_status(ctx.in_flight[i].fence)
                    .unwrap_or(true)
                {
                    let retired = ctx.in_flight.swap_remove(i);
                    retired.destroy(raw_dev, ctx.cmd_pool);
                } else {
                    i += 1;
                }
            }

            let ahb_fn = ash::android::external_memory_android_hardware_buffer::Device::new(
                raw_instance,
                raw_dev,
            );
            let mut fmt_props = vk::AndroidHardwareBufferFormatPropertiesANDROID::default();
            let (allocation_size, memory_type_bits) = {
                let mut ahb_props =
                    vk::AndroidHardwareBufferPropertiesANDROID::default().push_next(&mut fmt_props);
                ahb_fn
                    .get_android_hardware_buffer_properties(ahb_ptr.cast(), &mut ahb_props)
                    .map_err(|_| RaviaStatus::RenderFailed)?;
                (ahb_props.allocation_size, ahb_props.memory_type_bits)
            };

            if allocation_size == 0 || !has_transfer_src_feature(fmt_props.format_features.as_raw())
            {
                return Err(RaviaStatus::UnsupportedFormat);
            }
            let Some(memory_type_index) = select_memory_type_index(memory_type_bits) else {
                return Err(RaviaStatus::UnsupportedFormat);
            };

            if fmt_props.format != vk::Format::R8G8B8A8_UNORM {
                return Err(RaviaStatus::UnsupportedFormat);
            }
            let vk_format = fmt_props.format;

            let mut ext_img_info = vk::ExternalMemoryImageCreateInfo::default()
                .handle_types(vk::ExternalMemoryHandleTypeFlags::ANDROID_HARDWARE_BUFFER_ANDROID);
            let img_info = vk::ImageCreateInfo::default()
                .push_next(&mut ext_img_info)
                .image_type(vk::ImageType::TYPE_2D)
                .format(vk_format)
                .extent(vk::Extent3D {
                    width,
                    height,
                    depth: 1,
                })
                .mip_levels(1)
                .array_layers(1)
                .samples(vk::SampleCountFlags::TYPE_1)
                .tiling(vk::ImageTiling::OPTIMAL)
                .usage(vk::ImageUsageFlags::TRANSFER_SRC)
                .sharing_mode(vk::SharingMode::EXCLUSIVE)
                .initial_layout(vk::ImageLayout::UNDEFINED);
            let src_image = raw_dev
                .create_image(&img_info, None)
                .map_err(|_| RaviaStatus::RenderFailed)?;

            let mut import_info =
                vk::ImportAndroidHardwareBufferInfoANDROID::default().buffer(ahb_ptr.cast_mut());
            let mut dedicated_info = vk::MemoryDedicatedAllocateInfo::default().image(src_image);
            let alloc_info = vk::MemoryAllocateInfo::default()
                .push_next(&mut import_info)
                .push_next(&mut dedicated_info)
                .allocation_size(allocation_size)
                .memory_type_index(memory_type_index);
            let Ok(src_memory) = raw_dev.allocate_memory(&alloc_info, None) else {
                raw_dev.destroy_image(src_image, None);
                return Err(RaviaStatus::RenderFailed);
            };
            if raw_dev.bind_image_memory(src_image, src_memory, 0).is_err() {
                raw_dev.destroy_image(src_image, None);
                raw_dev.free_memory(src_memory, None);
                return Err(RaviaStatus::RenderFailed);
            }

            let alloc_cmd = vk::CommandBufferAllocateInfo::default()
                .command_pool(ctx.cmd_pool)
                .level(vk::CommandBufferLevel::PRIMARY)
                .command_buffer_count(1);
            let Ok(cmd_bufs) = raw_dev.allocate_command_buffers(&alloc_cmd) else {
                raw_dev.destroy_image(src_image, None);
                raw_dev.free_memory(src_memory, None);
                return Err(RaviaStatus::RenderFailed);
            };
            let cmd_buf = cmd_bufs[0];

            let Ok(fence) = raw_dev.create_fence(&vk::FenceCreateInfo::default(), None) else {
                raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                raw_dev.destroy_image(src_image, None);
                raw_dev.free_memory(src_memory, None);
                return Err(RaviaStatus::RenderFailed);
            };

            let subresource_range = vk::ImageSubresourceRange {
                aspect_mask: vk::ImageAspectFlags::COLOR,
                base_mip_level: 0,
                level_count: 1,
                base_array_layer: 0,
                layer_count: 1,
            };
            let begin_info = vk::CommandBufferBeginInfo::default()
                .flags(vk::CommandBufferUsageFlags::ONE_TIME_SUBMIT);
            let record_res = (|| -> Result<(), vk::Result> {
                raw_dev.begin_command_buffer(cmd_buf, &begin_info)?;

                let acquire_q = ahb_foreign_acquire_transfer(queue_family);
                let src_acquire = vk::ImageMemoryBarrier::default()
                    .src_access_mask(vk::AccessFlags::empty())
                    .dst_access_mask(vk::AccessFlags::TRANSFER_READ)
                    .old_layout(vk::ImageLayout::GENERAL)
                    .new_layout(vk::ImageLayout::TRANSFER_SRC_OPTIMAL)
                    .src_queue_family_index(acquire_q.src_queue_family)
                    .dst_queue_family_index(acquire_q.dst_queue_family)
                    .image(src_image)
                    .subresource_range(subresource_range);
                let (dst_src_stage, dst_src_access, dst_old_layout) = if dst_was_sampled {
                    (
                        vk::PipelineStageFlags::FRAGMENT_SHADER,
                        vk::AccessFlags::SHADER_READ,
                        vk::ImageLayout::SHADER_READ_ONLY_OPTIMAL,
                    )
                } else {
                    (
                        vk::PipelineStageFlags::TRANSFER,
                        vk::AccessFlags::TRANSFER_WRITE,
                        vk::ImageLayout::TRANSFER_DST_OPTIMAL,
                    )
                };
                let dst_to_copy = vk::ImageMemoryBarrier::default()
                    .src_access_mask(dst_src_access)
                    .dst_access_mask(vk::AccessFlags::TRANSFER_WRITE)
                    .old_layout(dst_old_layout)
                    .new_layout(vk::ImageLayout::TRANSFER_DST_OPTIMAL)
                    .src_queue_family_index(vk::QUEUE_FAMILY_IGNORED)
                    .dst_queue_family_index(vk::QUEUE_FAMILY_IGNORED)
                    .image(dst_vk_image)
                    .subresource_range(subresource_range);
                raw_dev.cmd_pipeline_barrier(
                    cmd_buf,
                    dst_src_stage,
                    vk::PipelineStageFlags::TRANSFER,
                    vk::DependencyFlags::empty(),
                    &[],
                    &[],
                    &[src_acquire, dst_to_copy],
                );

                let copy_region = vk::ImageCopy {
                    src_subresource: vk::ImageSubresourceLayers {
                        aspect_mask: vk::ImageAspectFlags::COLOR,
                        mip_level: 0,
                        base_array_layer: 0,
                        layer_count: 1,
                    },
                    src_offset: vk::Offset3D::default(),
                    dst_subresource: vk::ImageSubresourceLayers {
                        aspect_mask: vk::ImageAspectFlags::COLOR,
                        mip_level: 0,
                        base_array_layer: 0,
                        layer_count: 1,
                    },
                    dst_offset: vk::Offset3D::default(),
                    extent: vk::Extent3D {
                        width,
                        height,
                        depth: 1,
                    },
                };
                raw_dev.cmd_copy_image(
                    cmd_buf,
                    src_image,
                    vk::ImageLayout::TRANSFER_SRC_OPTIMAL,
                    dst_vk_image,
                    vk::ImageLayout::TRANSFER_DST_OPTIMAL,
                    &[copy_region],
                );

                // Release ownership of the imported AHB back to `VK_QUEUE_FAMILY_FOREIGN_EXT`
                // (`TRANSFER_SRC_OPTIMAL -> GENERAL`) before the fence signals external reuse.
                let release_q = ahb_foreign_release_transfer(queue_family);
                let src_release = vk::ImageMemoryBarrier::default()
                    .src_access_mask(vk::AccessFlags::TRANSFER_READ)
                    .dst_access_mask(vk::AccessFlags::empty())
                    .old_layout(vk::ImageLayout::TRANSFER_SRC_OPTIMAL)
                    .new_layout(vk::ImageLayout::GENERAL)
                    .src_queue_family_index(release_q.src_queue_family)
                    .dst_queue_family_index(release_q.dst_queue_family)
                    .image(src_image)
                    .subresource_range(subresource_range);
                raw_dev.cmd_pipeline_barrier(
                    cmd_buf,
                    vk::PipelineStageFlags::TRANSFER,
                    vk::PipelineStageFlags::BOTTOM_OF_PIPE,
                    vk::DependencyFlags::empty(),
                    &[],
                    &[],
                    &[src_release],
                );

                if dst_was_sampled {
                    let dst_to_sample = vk::ImageMemoryBarrier::default()
                        .src_access_mask(vk::AccessFlags::TRANSFER_WRITE)
                        .dst_access_mask(vk::AccessFlags::SHADER_READ)
                        .old_layout(vk::ImageLayout::TRANSFER_DST_OPTIMAL)
                        .new_layout(vk::ImageLayout::SHADER_READ_ONLY_OPTIMAL)
                        .src_queue_family_index(vk::QUEUE_FAMILY_IGNORED)
                        .dst_queue_family_index(vk::QUEUE_FAMILY_IGNORED)
                        .image(dst_vk_image)
                        .subresource_range(subresource_range);
                    raw_dev.cmd_pipeline_barrier(
                        cmd_buf,
                        vk::PipelineStageFlags::TRANSFER,
                        vk::PipelineStageFlags::FRAGMENT_SHADER,
                        vk::DependencyFlags::empty(),
                        &[],
                        &[],
                        &[dst_to_sample],
                    );
                }

                raw_dev.end_command_buffer(cmd_buf)
            })();
            if record_res.is_err() {
                raw_dev.destroy_fence(fence, None);
                raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                raw_dev.destroy_image(src_image, None);
                raw_dev.free_memory(src_memory, None);
                return Err(RaviaStatus::RenderFailed);
            }

            // Import optional Android `SYNC_FD` semaphore via a duplicated fd so that if
            // `vkQueueSubmit` fails, the caller's original `fence_fd` remains untouched/unclosed.
            let wait_semaphore = if fence_fd >= 0 {
                let dup_fd = dup(fence_fd);
                if dup_fd < 0 {
                    raw_dev.destroy_fence(fence, None);
                    raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                    raw_dev.destroy_image(src_image, None);
                    raw_dev.free_memory(src_memory, None);
                    return Err(RaviaStatus::RenderFailed);
                }
                let Ok(sem) = raw_dev.create_semaphore(&vk::SemaphoreCreateInfo::default(), None)
                else {
                    let _ = close(dup_fd);
                    raw_dev.destroy_fence(fence, None);
                    raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                    raw_dev.destroy_image(src_image, None);
                    raw_dev.free_memory(src_memory, None);
                    return Err(RaviaStatus::RenderFailed);
                };
                let sem_fn = ash::khr::external_semaphore_fd::Device::new(raw_instance, raw_dev);
                let import_sem = vk::ImportSemaphoreFdInfoKHR::default()
                    .semaphore(sem)
                    .flags(vk::SemaphoreImportFlags::TEMPORARY)
                    .handle_type(vk::ExternalSemaphoreHandleTypeFlags::SYNC_FD)
                    .fd(dup_fd);
                if sem_fn.import_semaphore_fd(&import_sem).is_err() {
                    let _ = close(dup_fd);
                    raw_dev.destroy_semaphore(sem, None);
                    raw_dev.destroy_fence(fence, None);
                    raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                    raw_dev.destroy_image(src_image, None);
                    raw_dev.free_memory(src_memory, None);
                    return Err(RaviaStatus::RenderFailed);
                }
                Some(sem)
            } else {
                None
            };

            let wait_sems: [vk::Semaphore; 1] = [wait_semaphore.unwrap_or_default()];
            let wait_stages: [vk::PipelineStageFlags; 1] = [vk::PipelineStageFlags::TRANSFER];
            let cmds = [cmd_buf];
            let submit_info = if wait_semaphore.is_some() {
                vk::SubmitInfo::default()
                    .wait_semaphores(&wait_sems)
                    .wait_dst_stage_mask(&wait_stages)
                    .command_buffers(&cmds)
            } else {
                vk::SubmitInfo::default().command_buffers(&cmds)
            };

            let _queue_guard = VULKAN_QUEUE_SUBMIT_LOCK
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if raw_dev
                .queue_submit(raw_queue, &[submit_info], fence)
                .is_err()
            {
                if let Some(sem) = wait_semaphore {
                    raw_dev.destroy_semaphore(sem, None);
                }
                raw_dev.destroy_fence(fence, None);
                raw_dev.free_command_buffers(ctx.cmd_pool, &[cmd_buf]);
                raw_dev.destroy_image(src_image, None);
                raw_dev.free_memory(src_memory, None);
                return Err(RaviaStatus::RenderFailed);
            }

            // Submission succeeded: consume caller's `fence_fd` and retain AHB (+1) + `release_cb`.
            if fence_fd >= 0 {
                let _ = close(fence_fd);
            }
            AHardwareBuffer_acquire(ahb_ptr);
            ctx.in_flight.push(InFlightAhbCopy {
                fence,
                cmd_buf,
                wait_semaphore,
                src_image,
                src_memory,
                ahb: ahb_ptr,
                release_cb,
                release_ctx,
            });
            Ok(())
        })
    }
}
