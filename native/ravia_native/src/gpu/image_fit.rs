//! Image aspect-fit, `M5a.2` focal-point/zoom/`SourceRect` UV crop, and content-clip math
//! delegated to [`crate::paint_common`].

pub(super) use crate::paint_common::{compute_content_clip, compute_fitted_image_rect_and_uv};
