//! `SharedRenderer` delegation methods for offscreen `<GpuViewport>` resources and passes.

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc, RaviaViewportStats,
};

#[cfg(test)]
use super::viewport::ViewportAllocFault;
use super::viewport::ViewportProducer;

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

    /// Attaches an internal Rust [`ViewportProducer`] to a viewport handle (`M3b`/`M3c`).
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::set_producer`] errors.
    pub fn set_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        producer: Box<dyn ViewportProducer>,
    ) -> Result<(), RaviaStatus> {
        self.viewports.set_producer(handle, producer)
    }

    /// Executes an attached Rust [`ViewportProducer`] directly into the viewport's offscreen texture.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::execute_producer`] errors.
    pub fn execute_viewport_producer(
        &mut self,
        handle: RaviaViewportHandle,
        dpi_scale: f32,
    ) -> Result<(), RaviaStatus> {
        if self
            .viewports
            .execute_producer(&self.device, &self.queue, handle, dpi_scale)?
        {
            self.cached_frame_invalidated = true;
        }
        Ok(())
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

    #[cfg(test)]
    pub(crate) const fn inject_viewport_alloc_fault(&mut self, fault: ViewportAllocFault) {
        self.viewports.inject_alloc_fault(fault);
    }

    #[cfg(test)]
    pub(crate) const fn viewport_pending_retirement_bytes(&self) -> u64 {
        self.viewports.pending_retirement_bytes()
    }

    #[cfg(test)]
    pub(crate) const fn viewport_retire_wait_count(&self) -> u64 {
        self.viewports.retire_wait_count()
    }

    /// Destroys a viewport handle and frees its offscreen textures immediately.
    ///
    /// # Errors
    /// Propagates [`super::viewport::ViewportRegistry::destroy_viewport`] errors.
    pub fn destroy_viewport(&mut self, handle: RaviaViewportHandle) -> Result<(), RaviaStatus> {
        if self.viewports.destroy_viewport(handle)? {
            self.cached_frame_invalidated = true;
        }
        Ok(())
    }

    /// Purges all allocated offscreen viewport textures (mobile background / critical memory hook).
    pub fn purge_viewports(&mut self, aggressive: bool) {
        if self.viewports.purge_textures(aggressive) {
            self.cached_frame_invalidated = true;
        }
        if aggressive {
            self.viewports.retire_pending(&self.device);
        }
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
}
