//! `M14` CPU buffer math, renderer options and adapter flag validation.

use crate::abi::{RaviaStatus, SURFACE_FLAG_ENABLE_EDR};
use crate::abi_m14::{
    checked_cpu_buffer_bytes, validate_software_renderer_options, validate_surface_adapter_flags,
    RaviaSoftwareRendererOptions, CPU_MAX_BUFFER_BYTES, CPU_MAX_DIMENSION,
    CPU_PIXEL_FORMAT_BGRA8_PREMUL, CPU_PIXEL_FORMAT_RGBA8_STRAIGHT,
    SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER, SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};

#[test]
fn m14_checked_cpu_buffer_bounds_and_options_validation() {
    assert_eq!(checked_cpu_buffer_bytes(960, 620), Ok((3840, 2_380_800)));
    assert_eq!(
        checked_cpu_buffer_bytes(3840, 2160),
        Ok((15_360, 33_177_600))
    );
    assert_eq!(
        checked_cpu_buffer_bytes(8192, 4096),
        Ok((32_768, CPU_MAX_BUFFER_BYTES))
    );

    assert_eq!(
        checked_cpu_buffer_bytes(0, 620),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(960, 0),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(CPU_MAX_DIMENSION + 1, 16),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(16, CPU_MAX_DIMENSION + 1),
        Err(RaviaStatus::InvalidArgument)
    );
    // 8192 * 4097 * 4 > 128 MiB -> BudgetExceeded
    assert_eq!(
        checked_cpu_buffer_bytes(8192, 4097),
        Err(RaviaStatus::BudgetExceeded)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(16_384, 16_384),
        Err(RaviaStatus::BudgetExceeded)
    );

    let valid_opts = RaviaSoftwareRendererOptions {
        width: 960,
        height: 620,
        preferred_format: CPU_PIXEL_FORMAT_BGRA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    assert!(validate_software_renderer_options(&valid_opts).is_ok());

    let bad_format = RaviaSoftwareRendererOptions {
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_STRAIGHT + 1,
        ..valid_opts
    };
    assert_eq!(
        validate_software_renderer_options(&bad_format),
        Err(RaviaStatus::InvalidArgument)
    );

    let bad_flags = RaviaSoftwareRendererOptions {
        flags: 1,
        ..valid_opts
    };
    assert_eq!(
        validate_software_renderer_options(&bad_flags),
        Err(RaviaStatus::InvalidArgument)
    );
}

#[test]
fn m14_surface_adapter_flags_validation() {
    assert_eq!(validate_surface_adapter_flags(0), Ok(()));
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_ENABLE_EDR),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(
            SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER
                | SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER
        ),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        validate_surface_adapter_flags(1 << 31),
        Err(RaviaStatus::InvalidArgument)
    );
}
