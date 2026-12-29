//! `M9` surface descriptor layout.

use std::mem::{align_of, offset_of, size_of};

use crate::abi::RaviaSurfaceDesc;
use crate::abi_surface::{
    RAVIA_SURFACE_DESC_ALIGN_32, RAVIA_SURFACE_DESC_ALIGN_64, RAVIA_SURFACE_DESC_SIZE_32,
    RAVIA_SURFACE_DESC_SIZE_64, SURFACE_KIND_ANDROID_NATIVE_WINDOW,
    SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE, SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32,
    SURFACE_KIND_X11,
};

#[test]
fn m9_surface_desc_layout_and_kind_values_are_frozen() {
    assert_eq!(SURFACE_KIND_NONE, 0);
    assert_eq!(SURFACE_KIND_CORE_ANIMATION_LAYER, 1);
    assert_eq!(SURFACE_KIND_ANDROID_NATIVE_WINDOW, 2);
    assert_eq!(SURFACE_KIND_WIN32, 3);
    assert_eq!(SURFACE_KIND_WAYLAND, 4);
    assert_eq!(SURFACE_KIND_X11, 5);
    assert_eq!(RAVIA_SURFACE_DESC_SIZE_64, 40);
    assert_eq!(RAVIA_SURFACE_DESC_ALIGN_64, 8);
    assert_eq!(RAVIA_SURFACE_DESC_SIZE_32, 32);
    assert_eq!(RAVIA_SURFACE_DESC_ALIGN_32, 4);

    #[cfg(target_pointer_width = "64")]
    {
        assert_eq!(size_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_SIZE_64);
        assert_eq!(align_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_ALIGN_64);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_primary), 0);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_secondary), 8);
        assert_eq!(offset_of!(RaviaSurfaceDesc, kind), 16);
        assert_eq!(offset_of!(RaviaSurfaceDesc, present_mode), 20);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_width), 24);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_height), 28);
        assert_eq!(offset_of!(RaviaSurfaceDesc, dpi_scale), 32);
        assert_eq!(offset_of!(RaviaSurfaceDesc, flags), 36);
    }

    #[cfg(target_pointer_width = "32")]
    {
        assert_eq!(size_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_SIZE_32);
        assert_eq!(align_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_ALIGN_32);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_primary), 0);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_secondary), 4);
        assert_eq!(offset_of!(RaviaSurfaceDesc, kind), 8);
        assert_eq!(offset_of!(RaviaSurfaceDesc, present_mode), 12);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_width), 16);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_height), 20);
        assert_eq!(offset_of!(RaviaSurfaceDesc, dpi_scale), 24);
        assert_eq!(offset_of!(RaviaSurfaceDesc, flags), 28);
    }
}
