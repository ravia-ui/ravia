//! Physical sizes shared by text shaping, measurement and hit testing.

/// Sanitizes logical font size, line height, weight, and DPI into physical `cosmic-text` parameters.
#[must_use]
pub fn sanitize_physical_text_params(
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
) -> (f32, f32, f32, f32, u16, f32) {
    let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
        dpi_scale
    } else {
        1.0
    };
    let safe_logical_size = if font_size.is_finite() {
        font_size.clamp(6.0, 256.0)
    } else {
        14.0
    };
    let safe_logical_line_height = if line_height.is_finite() && line_height > 0.0 {
        line_height.clamp(1.0, 1024.0)
    } else {
        (safe_logical_size * 1.35).ceil()
    };
    let safe_size_px = (safe_logical_size * safe_dpi).clamp(6.0, 512.0);
    let safe_line_height_px = (safe_logical_line_height * safe_dpi).clamp(1.0, 2048.0);
    let clamped_weight = font_weight.clamp(100, 900);
    (
        safe_logical_size,
        safe_logical_line_height,
        safe_size_px,
        safe_line_height_px,
        clamped_weight,
        safe_dpi,
    )
}

/// Computes the exact physical wrap width used by both rendered `<Text>` and multi-line `<TextArea>`
/// (`(max_width_logical * dpi_scale).ceil() + 2.0`), guaranteeing 1:1 line-break parity.
#[must_use]
pub fn wrap_width_px(max_width_logical: f32, dpi_scale: f32) -> Option<f32> {
    if max_width_logical.is_finite() && max_width_logical > 0.0 {
        Some((max_width_logical * dpi_scale).ceil() + 2.0)
    } else {
        None
    }
}
