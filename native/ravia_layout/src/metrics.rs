//! Borrowed measurement contracts decoupling [`crate::LayoutState`] and [`crate::LayoutCache`]
//! from concrete typography and image services.

use ravia_frame::abi::RaviaImageHandle;
use ravia_frame::ExtTextRequest;

/// Read-only image metadata queried by the layout solver and [`crate::LayoutCache`].
///
/// Implementations must validate `handle.generation` against live entries so stale, evicted, or
/// released handles return `None` instead of reusing outdated dimensions.
pub trait ImageMetrics {
    /// Returns the natural logical `(width, height)` for a live generation-matched image handle,
    /// or `None` when the handle is invalid, missing, released, evicted, or stale-generation.
    fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)>;
}

/// Borrowed text measurement interface queried by the layout solver during `taffy` leaf sizing.
///
/// Implementations decide between simple and extended/rich shaping pipelines based on `request`
/// and `rich`.
pub trait TextMetrics {
    /// Measures logical `(width, height)` for `text` under `request`.
    ///
    /// When `min_content` is `true`, returns the CSS `min-content` intrinsic dimensions (longest
    /// unbreakable word width).
    fn measure(
        &mut self,
        text: &str,
        request: ExtTextRequest<'_>,
        rich: bool,
        min_content: bool,
    ) -> (f32, f32);
}
