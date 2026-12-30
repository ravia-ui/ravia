use crate::atlas::GlyphAtlas;
use crate::icon_paths::{lookup_builtin_icon, BUILTIN_ICON_COUNT};

#[test]
fn icon_atlas_all_builtins_svg_arcs_malformed_and_reset() {
    let mut atlas = GlyphAtlas::embedded();

    for id in 1..=(BUILTIN_ICON_COUNT as u32) {
        assert!(
            lookup_builtin_icon(id).is_some(),
            "missing builtin icon {id}"
        );
        let entry = atlas
            .get_or_rasterize_icon(id, "", 24, 24, 24.0, 0.0)
            .unwrap_or_else(|| panic!("builtin icon {id} failed to rasterize"));
        assert!(entry.width > 0 && entry.height > 0);
    }

    let complex_svg =
        "M 2 12 L 6 4 H 10 V 8 C 12 4 16 4 18 8 S 22 12 20 16 Q 16 22 12 18 T 4 18 A 4 4 0 1 0 2 12 Z";
    let filled = atlas
        .get_or_rasterize_icon(0, complex_svg, 32, 32, 24.0, 0.0)
        .expect("complex SVG fill rasterized");
    assert!(filled.width > 0);
    let stroked = atlas
        .get_or_rasterize_icon(0, complex_svg, 32, 32, 24.0, 2.0)
        .expect("complex SVG stroke rasterized");
    assert!(stroked.width > 0);

    // Malformed / oversized / unknown IDs fail safely with None (zero panics).
    assert!(atlas
        .get_or_rasterize_icon(0, "", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(9999, "", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "M NaN Inf L 10 10", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "X 1 2 3", 24, 24, 24.0, 0.0)
        .is_none());
    let oversized = "M 0 0 ".repeat(2000);
    assert!(atlas
        .get_or_rasterize_icon(0, &oversized, 24, 24, 24.0, 0.0)
        .is_none());
    // Huge arc radii and overflowing relative coordinates are rejected without NaN/Inf.
    assert!(atlas
        .get_or_rasterize_icon(0, "M 0 0 A 1e20 1e20 0 0 1 10 10", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "M 3.4e38 0 l 3.4e38 0", 24, 24, 24.0, 0.0)
        .is_none());

    // Atlas reset clears cached icon entries and re-rasterizes cleanly.
    atlas.grow_or_reset();
    let after_reset = atlas
        .get_or_rasterize_icon(1, "", 24, 24, 24.0, 0.0)
        .expect("re-rasterizes after atlas reset");
    assert!(after_reset.width > 0);
}
