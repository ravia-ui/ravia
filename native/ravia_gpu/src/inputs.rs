//! Borrowed post-layout inputs for [`crate::SharedRenderer`], [`crate::RaviaHeadless`], and
//! [`crate::RaviaSurface`].

use ravia_frame::abi::ValidatedFramePacket;
use ravia_images::image_cache::ImageStagingStore;
use ravia_text::atlas::GlyphAtlas;

/// Borrowed post-layout frame packet and context-owned services required to render one frame on
/// `ravia_gpu` with zero cache cloning and zero `RaviaContext` dependency.
pub struct PreparedRenderFrame<'services, 'frame, 'arena> {
    /// Validated frame packet with solved `layout_boxes_out`.
    pub packet: &'frame ValidatedFramePacket<'arena>,
    /// Monotonic identifier of the owning context (namespaces per-context GPU atlas & image caches).
    pub context_id: u64,
    /// Live glyph atlas and text shaper owned by the caller's context.
    pub atlas: &'services mut GlyphAtlas,
    /// Live CPU image staging store owned by the caller's context.
    pub images: &'services mut ImageStagingStore,
}

/// Internal split of [`PreparedRenderFrame`] holding only the mutable service borrows so
/// `packet` can be borrowed independently across recursive instance-emission passes.
pub(crate) struct RenderServices<'a> {
    pub context_id: u64,
    pub atlas: &'a mut GlyphAtlas,
    pub images: &'a mut ImageStagingStore,
}
