//! Cross-platform validation rules for Android Vulkan `AHardwareBuffer` import (`M6a.2`).

use ravia_frame::abi::RaviaStatus;

/// Android NDK `AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM` (`1`).
pub const AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM: u32 = 1;

/// Android NDK `AHARDWAREBUFFER_FORMAT_R8G8B8X8_UNORM` (`2`).
pub const AHARDWAREBUFFER_FORMAT_R8G8B8X8_UNORM: u32 = 2;

/// Vulkan 1.1 packed API version (`VK_MAKE_API_VERSION(0, 1, 1, 0)`).
pub const VK_API_VERSION_1_1_PACKED: u32 = (1 << 22) | (1 << 12);

/// Vulkan `VK_FORMAT_FEATURE_TRANSFER_SRC_BIT` (`0x0000_4000`).
pub const VK_FORMAT_FEATURE_TRANSFER_SRC_BIT_MASK: u32 = 0x0000_4000;

/// Mandatory Vulkan device extension for importing `AHardwareBuffer` memory.
pub const EXT_ANDROID_AHB: &str = "VK_ANDROID_external_memory_android_hardware_buffer";

/// Mandatory Vulkan prerequisite extension for `VK_ANDROID_external_memory_android_hardware_buffer`.
pub const EXT_QUEUE_FAMILY_FOREIGN: &str = "VK_EXT_queue_family_foreign";

/// Optional Vulkan device extension for importing Android `SYNC_FD` fences into `VkSemaphore`.
pub const EXT_EXTERNAL_SEMAPHORE_FD: &str = "VK_KHR_external_semaphore_fd";

/// Validates Android `AHardwareBuffer` pixel format and physical dimensions against caller expectations
/// and GPU `max_texture_dim`. Returns `(width, height, estimated_byte_size)` on success.
///
/// # Errors
/// Returns [`RaviaStatus::UnsupportedFormat`] for non-RGBA8/RGBX8 formats and
/// [`RaviaStatus::InvalidArgument`] for zero, mismatched, or oversized dimensions.
pub const fn validate_ahb_dimensions_and_format(
    width: u32,
    height: u32,
    format: u32,
    expected_width: u32,
    expected_height: u32,
    max_texture_dim: u32,
) -> Result<(u32, u32, u64), RaviaStatus> {
    if format != AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM
        && format != AHARDWAREBUFFER_FORMAT_R8G8B8X8_UNORM
    {
        return Err(RaviaStatus::UnsupportedFormat);
    }
    if width == 0
        || height == 0
        || width > max_texture_dim
        || height > max_texture_dim
        || (expected_width != 0 && expected_width != width)
        || (expected_height != 0 && expected_height != height)
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    let Some(bytes) = (width as u64).checked_mul(height as u64) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    let Some(total_bytes) = bytes.checked_mul(4) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    Ok((width, height, total_bytes))
}

/// Returns `true` when the Vulkan physical device advertises Vulkan 1.1+ along with both mandatory
/// extensions (`VK_ANDROID_external_memory_android_hardware_buffer` and `VK_EXT_queue_family_foreign`).
#[must_use]
pub fn supports_android_ahb_extensions(api_version: u32, supported_exts: &[&str]) -> bool {
    if api_version < VK_API_VERSION_1_1_PACKED {
        return false;
    }
    let has_ahb = supported_exts.contains(&EXT_ANDROID_AHB);
    let has_foreign = supported_exts.contains(&EXT_QUEUE_FAMILY_FOREIGN);
    has_ahb && has_foreign
}

/// Returns `true` when `VK_KHR_external_semaphore_fd` is advertised for `SYNC_FD` fence import.
#[must_use]
pub fn has_external_semaphore_fd(supported_exts: &[&str]) -> bool {
    supported_exts.contains(&EXT_EXTERNAL_SEMAPHORE_FD)
}

/// Selects the lowest valid Vulkan memory type index from `memory_type_bits`, or `None` if zero.
#[must_use]
pub const fn select_memory_type_index(memory_type_bits: u32) -> Option<u32> {
    if memory_type_bits == 0 {
        None
    } else {
        Some(memory_type_bits.trailing_zeros())
    }
}

/// Returns `true` when `format_features` advertises `VK_FORMAT_FEATURE_TRANSFER_SRC_BIT`.
#[must_use]
pub const fn has_transfer_src_feature(format_features: u32) -> bool {
    (format_features & VK_FORMAT_FEATURE_TRANSFER_SRC_BIT_MASK) != 0
}

/// Vulkan `VK_QUEUE_FAMILY_FOREIGN_EXT` sentinel (`!2u32 = 0xFFFF_FFFD`).
pub const VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX: u32 = !2u32;

/// Queue-family ownership transfer endpoints for an imported `AHardwareBuffer` image.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct AhbQueueOwnershipTransfer {
    /// Source queue family index.
    pub src_queue_family: u32,
    /// Destination queue family index.
    pub dst_queue_family: u32,
}

/// Builds the acquire ownership transfer (`VK_QUEUE_FAMILY_FOREIGN_EXT` -> graphics queue)
/// recorded before `vkCmdCopyImage` reads an imported `AHardwareBuffer`.
#[must_use]
pub const fn ahb_foreign_acquire_transfer(graphics_queue_family: u32) -> AhbQueueOwnershipTransfer {
    AhbQueueOwnershipTransfer {
        src_queue_family: VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX,
        dst_queue_family: graphics_queue_family,
    }
}

/// Builds the release ownership transfer (graphics queue -> `VK_QUEUE_FAMILY_FOREIGN_EXT`).
///
/// Recorded after `vkCmdCopyImage` so the external producer (`ImageReader`/`Camera2`/EGL) may
/// safely reuse the `AHardwareBuffer` once the copy fence signals.
#[must_use]
pub const fn ahb_foreign_release_transfer(graphics_queue_family: u32) -> AhbQueueOwnershipTransfer {
    AhbQueueOwnershipTransfer {
        src_queue_family: graphics_queue_family,
        dst_queue_family: VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX,
    }
}
