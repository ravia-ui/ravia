//! `SharedRenderer` delegation methods for offscreen `<GpuViewport>` resources and passes.

use std::ffi::c_void;
#[cfg(feature = "three")]
use std::sync::Arc;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc,
    RaviaGpuComputePipelineHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaNativeProducerArgs, RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc,
    RaviaViewportStats,
};

#[cfg(feature = "three")]
use super::three_producer::ThreeRendererShared;
#[cfg(any(test, feature = "test-support"))]
use super::viewport::ViewportAllocFault;
use super::viewport::ViewportProducer;
use super::viewport_external::ExternalReleaseCallback;

impl super::SharedRenderer {
    /// Updates the configured offscreen viewport VRAM byte budget (`MaxViewportBytes`).
    pub fn set_viewport_budget(&mut self, max_bytes: u64) {
        self.viewports.set_budget_bytes(max_bytes);
    }

    /// Returns current offscreen viewport registry telemetry.
    #[must_use]
    pub const fn viewport_stats(&self) -> RaviaViewportStats {
        self.viewports.stats()
    }

    /// Registers a new logical offscreen viewport handle.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::create_viewport`] errors.
    pub fn create_viewport(
        &mut self,
        options: RaviaViewportOptions,
    ) -> Result<RaviaViewportHandle, RaviaStatus> {
        self.viewports.create_viewport(options)
    }

    /// Attaches (or with `None`, detaches) an in-process Rust [`ViewportProducer`] on a viewport
    /// handle; a replaced producer receives `on_detached`.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::set_producer`] errors.
    pub fn set_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        producer: Option<Box<dyn ViewportProducer>>,
    ) -> Result<(), RaviaStatus> {
        self.viewports.set_producer(handle, producer)
    }

    /// Builds and attaches the native producer for `kind` (`PRODUCER_KIND_*`) on a viewport handle.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::attach_producer`] errors.
    pub fn attach_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        kind: u32,
        args: &RaviaNativeProducerArgs,
    ) -> Result<(), RaviaStatus> {
        self.viewports.attach_producer(handle, kind, args)
    }

    /// Claims `shared` exclusively and attaches it as a `PRODUCER_KIND_THREE` viewport producer.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::attach_three_producer`] errors.
    #[cfg(feature = "three")]
    pub fn attach_three_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        args: &RaviaNativeProducerArgs,
        shared: Arc<ThreeRendererShared>,
    ) -> Result<(), RaviaStatus> {
        self.viewports.attach_three_producer(handle, args, shared)
    }

    /// Renders the attached native producer directly into the viewport's offscreen texture.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::execute_producer`] errors.
    pub fn render_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        dpi_scale: f32,
    ) -> Result<(), RaviaStatus> {
        if self.viewports.execute_producer(
            &self.device,
            &self.queue,
            handle,
            dpi_scale,
            self.device_key,
        )? {
            self.cached_frame_invalidated = true;
        }
        Ok(())
    }

    /// Process-unique identity of this renderer's GPU device (see `ViewportProducerFrame::device_key`).
    #[must_use]
    pub const fn device_key(&self) -> u64 {
        self.device_key
    }

    /// Allocates or resizes an offscreen viewport texture pair.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::resize_viewport`] errors.
    pub fn resize_viewport(
        &mut self,
        handle: RaviaViewportHandle,
        physical_width: u32,
        physical_height: u32,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        let res = self.viewports.resize_viewport(
            &self.device,
            &self.standalone_image_layout,
            handle,
            physical_width,
            physical_height,
            &mut invalidated,
        );
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    #[cfg(any(test, feature = "test-support"))]
    pub const fn override_viewport_msaa4_support(&mut self, supported: bool) {
        self.viewports.override_msaa4_support(supported);
    }

    #[cfg(any(test, feature = "test-support"))]
    pub const fn inject_viewport_alloc_fault(&mut self, fault: ViewportAllocFault) {
        self.viewports.inject_alloc_fault(fault);
    }

    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub const fn viewport_pending_retirement_bytes(&self) -> u64 {
        self.viewports.pending_retirement_bytes()
    }

    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub const fn viewport_retire_wait_count(&self) -> u64 {
        self.viewports.retire_wait_count()
    }

    /// Destroys a viewport handle and frees its offscreen textures immediately.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::destroy_viewport`] errors.
    pub fn destroy_viewport(&mut self, handle: RaviaViewportHandle) -> Result<(), RaviaStatus> {
        if self
            .viewports
            .destroy_viewport(&self.device, &self.queue, handle)?
        {
            self.cached_frame_invalidated = true;
        }
        Ok(())
    }

    /// Purges all allocated offscreen viewport textures (mobile background / critical memory hook).
    pub fn purge_viewports(&mut self, aggressive: bool) {
        if self
            .viewports
            .purge_textures(&self.device, &self.queue, aggressive)
        {
            self.cached_frame_invalidated = true;
        }
        if aggressive {
            self.viewports.retire_pending(&self.device);
        }
    }

    /// Imports a borrowed Apple `IOSurfaceRef` zero-copy into `handle`.
    ///
    /// # Safety
    /// Caller upholds `iosurface` and `release_cb` safety invariants from
    /// [`super::viewport::ViewportRegistry::import_apple_iosurface`].
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::import_apple_iosurface`] errors.
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_viewport_apple_iosurface(
        &mut self,
        handle: RaviaViewportHandle,
        iosurface: *const c_void,
        expected_width: u32,
        expected_height: u32,
        flags: u32,
        release_cb: Option<ExternalReleaseCallback>,
        release_ctx: *mut c_void,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        // SAFETY: Caller upholds `iosurface` and `release_cb` invariants.
        let res = unsafe {
            self.viewports.import_apple_iosurface(
                &self.device,
                &self.queue,
                &self.standalone_image_layout,
                handle,
                iosurface,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
                &mut invalidated,
            )
        };
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Imports an Android `AHardwareBuffer*` via GPU-only Vulkan copy into `handle`.
    ///
    /// # Safety
    /// Caller upholds `ahb_ptr` and `release_cb` invariants from
    /// [`super::viewport::ViewportRegistry::import_android_hardware_buffer`].
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::import_android_hardware_buffer`] errors.
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_viewport_android_hardware_buffer(
        &mut self,
        handle: RaviaViewportHandle,
        ahb_ptr: *const c_void,
        fence_fd: i32,
        expected_width: u32,
        expected_height: u32,
        flags: u32,
        release_cb: Option<ExternalReleaseCallback>,
        release_ctx: *mut c_void,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        // SAFETY: Caller upholds `ahb_ptr` and `release_cb` invariants.
        let res = unsafe {
            self.viewports.import_android_hardware_buffer(
                &self.device,
                &self.queue,
                &self.standalone_image_layout,
                handle,
                ahb_ptr,
                fence_fd,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
                &mut invalidated,
            )
        };
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Uploads tight or strided `RGBA8` pixels into `handle`.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::upload_rgba8`] errors.
    #[allow(clippy::too_many_arguments)]
    pub fn upload_viewport_rgba8(
        &mut self,
        handle: RaviaViewportHandle,
        data: &[u8],
        width: u32,
        height: u32,
        stride_bytes: u32,
        flags: u32,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        let res = self.viewports.upload_rgba8(
            &self.device,
            &self.queue,
            &self.standalone_image_layout,
            handle,
            data,
            width,
            height,
            stride_bytes,
            flags,
            &mut invalidated,
        );
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Clears any external backing on `handle` and synchronously drains GPU retirements.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::clear_external_backing`] errors.
    pub fn clear_viewport_external_backing(
        &mut self,
        handle: RaviaViewportHandle,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        let res = self.viewports.clear_external_backing(
            &self.device,
            &self.queue,
            handle,
            &mut invalidated,
        );
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Polls GPU work completion to trigger retired external viewport release callbacks.
    pub fn poll_viewport_external(&self) {
        self.viewports.poll_external(&self.device);
    }

    /// Compiles and registers a custom WGSL render pipeline for offscreen viewport passes.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::create_pipeline`] errors.
    pub fn create_viewport_pipeline(
        &mut self,
        desc: &RaviaGpuPipelineDesc,
    ) -> Result<RaviaGpuPipelineHandle, RaviaStatus> {
        self.viewports.create_pipeline(&self.device, desc)
    }

    /// Destroys a previously created custom WGSL render pipeline.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::destroy_pipeline`] errors.
    pub fn destroy_viewport_pipeline(
        &mut self,
        handle: RaviaGpuPipelineHandle,
    ) -> Result<(), RaviaStatus> {
        self.viewports.destroy_pipeline(handle)
    }

    /// Creates a persistent GPU vertex or index buffer.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::create_buffer`] errors.
    pub fn create_viewport_buffer(
        &mut self,
        usage: u32,
        size_bytes: u32,
        initial_data: Option<&[u8]>,
    ) -> Result<RaviaGpuBufferHandle, RaviaStatus> {
        self.viewports
            .create_buffer(&self.device, &self.queue, usage, size_bytes, initial_data)
    }

    /// Updates a 4-byte-aligned byte slice of an existing GPU vertex/index buffer.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::update_buffer`] errors.
    pub fn update_viewport_buffer(
        &self,
        handle: RaviaGpuBufferHandle,
        offset_bytes: u32,
        data: &[u8],
    ) -> Result<(), RaviaStatus> {
        self.viewports
            .update_buffer(&self.queue, handle, offset_bytes, data)
    }

    /// Destroys a previously created GPU vertex or index buffer.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::destroy_buffer`] errors.
    pub fn destroy_viewport_buffer(
        &mut self,
        handle: RaviaGpuBufferHandle,
    ) -> Result<(), RaviaStatus> {
        self.viewports.destroy_buffer(handle)
    }

    /// Executes a batched custom offscreen render pass into `handle`.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::execute_pass`] errors.
    pub fn execute_viewport_pass(
        &mut self,
        handle: RaviaViewportHandle,
        pass_desc: &RaviaViewportPassDesc,
        commands: &[RaviaGpuDrawCmd],
        inline_uniforms: &[u8],
    ) -> Result<(), RaviaStatus> {
        if self.viewports.execute_pass(
            &self.device,
            &self.queue,
            handle,
            pass_desc,
            commands,
            inline_uniforms,
        )? {
            self.cached_frame_invalidated = true;
        }
        Ok(())
    }

    /// Returns `true` when this renderer's GPU device supports WGSL compute shaders.
    #[must_use]
    pub const fn viewport_supports_compute(&self) -> bool {
        self.viewports.supports_compute()
    }

    #[cfg(any(test, feature = "test-support"))]
    pub const fn override_viewport_compute_support(&mut self, supported: bool) {
        self.viewports.override_compute_support(supported);
    }

    /// Compiles and registers a custom WGSL compute pipeline on the shared GPU device.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::create_compute_pipeline`] errors.
    pub fn create_viewport_compute_pipeline(
        &mut self,
        desc: &RaviaGpuComputePipelineDesc,
    ) -> Result<RaviaGpuComputePipelineHandle, RaviaStatus> {
        self.viewports.create_compute_pipeline(&self.device, desc)
    }

    /// Destroys a previously compiled custom WGSL compute pipeline.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::destroy_compute_pipeline`] errors.
    pub fn destroy_viewport_compute_pipeline(
        &mut self,
        handle: RaviaGpuComputePipelineHandle,
    ) -> Result<(), RaviaStatus> {
        self.viewports.destroy_compute_pipeline(handle)
    }

    /// Immediately validates and dispatches a custom WGSL compute shader on the shared GPU device.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::dispatch_compute`] errors.
    pub fn dispatch_viewport_compute(
        &mut self,
        cmd: &RaviaGpuComputeDispatchCmd,
        inline_uniforms: &[u8],
    ) -> Result<(), RaviaStatus> {
        self.viewports
            .dispatch_compute(&self.device, &self.queue, cmd, inline_uniforms)
    }
}
