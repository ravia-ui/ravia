//! Device memory measurement for tests (plan m10c F3a-3 iPhone memory delta): the bytes the GPU
//! device has allocated. The route-33 ledger reads the same Metal counter through the iOS head.

/// `MTLDevice.currentAllocatedSize` of `device` when it is a Metal device, else `0`.
pub fn device_allocated_bytes(device: &wgpu::Device) -> u64 {
    #[cfg(target_vendor = "apple")]
    {
        // SAFETY: `as_hal` only lends the hal device to the callback, which reads one property
        // under the hal device's own lock and stores nothing; no wgpu state is mutated.
        unsafe {
            device.as_hal::<wgpu::hal::api::Metal, _, _>(|hal| {
                hal.map_or(0, |d| d.raw_device().lock().current_allocated_size())
            })
        }
    }
    #[cfg(not(target_vendor = "apple"))]
    {
        let _ = device;
        0
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn device_bytes_follow_allocations_on_metal_and_are_zero_elsewhere() {
        let (device, _queue) = crate::tests::device();
        let before = super::device_allocated_bytes(&device);
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ledger probe"),
            size: wgpu::Extent3d {
                width: 1024,
                height: 1024,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            view_formats: &[],
        });
        let after = super::device_allocated_bytes(&device);
        if cfg!(target_vendor = "apple") && device_is_metal(&device) {
            assert!(after >= before + 4 * 1024 * 1024, "{before} -> {after}");
        } else {
            assert_eq!((before, after), (0, 0));
        }
        drop(texture);
    }

    fn device_is_metal(device: &wgpu::Device) -> bool {
        #[cfg(target_vendor = "apple")]
        {
            // SAFETY: only checks whether the hal device is Metal.
            unsafe { device.as_hal::<wgpu::hal::api::Metal, _, _>(|d| d.is_some()) }
        }
        #[cfg(not(target_vendor = "apple"))]
        {
            let _ = device;
            false
        }
    }
}
