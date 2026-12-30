//! Font fallback telemetry and opt-out through the engine ABI.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::RaviaStatus;
use crate::ffi_m5a::{ravia_font_get_fallback_stats, ravia_font_set_os_fallback_enabled};
use crate::layout::RaviaContext;
use crate::system_font_fallback::RaviaFontFallbackStats;

#[test]
fn ffi_fallback_stats_and_enable_toggle_validate_abi_and_null_pointers() {
    assert_eq!(size_of::<RaviaFontFallbackStats>(), 20);
    assert_eq!(align_of::<RaviaFontFallbackStats>(), 4);

    let mut ctx = RaviaContext::new();
    let mut stats = RaviaFontFallbackStats::default();

    // SAFETY: Testing null-pointer rejection on FFI entrypoints.
    unsafe {
        assert_eq!(
            ravia_font_get_fallback_stats(ptr::null(), &raw mut stats),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_set_os_fallback_enabled(ptr::null_mut(), 0),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 1);
        assert_eq!(stats.os_query_count, 0);

        assert_eq!(
            ravia_font_set_os_fallback_enabled(&raw mut ctx, 0),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 0);

        assert_eq!(
            ravia_font_set_os_fallback_enabled(&raw mut ctx, 1),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 1);
    }
}
