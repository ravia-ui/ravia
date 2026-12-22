//! Memoryless scene attachments (plan m10c F3a-3 iPhone memory delta, M2–M5): on Apple GPUs the 4×
//! colour and depth targets live only in tile memory, which saves 48 of the 56 bytes per pixel.
//!
//! A memoryless texture has no backing store, so it is only legal while every pass clears it and
//! discards it. Two things break that: `autoClear = false` (the next frame loads the contents) and
//! a scene with so much geometry that the GPU must spill the tiles midway (Metal fails that command
//! buffer). [`Backing`] keeps both on ordinary textures.

/// Most triangles per frame rendered into memoryless attachments; heavier scenes keep ordinary
/// textures because Metal cannot spill a memoryless attachment when its geometry buffer fills up.
///
/// An unmeasured proxy for the real limit (the size of Metal's geometry buffer, which also depends on
/// vertex count and on how many tiles each triangle touches): an M-series Mac draws 16 million
/// without failing, and no phone was driven to failure. The count is `count / 3` per recorded draw
/// and side. Every scene draw has exactly one instance today (`mesh_pass.rs` passes `0..1`);
/// instanced draws must multiply by their instance count.
pub const MAX_TRIANGLES: u64 = 250_000;

/// Which backing the multisampled attachments may use. `Ordinary` is sticky for the renderer's life:
/// after one frame that needed it, for example one heavy model, the renderer keeps paying the extra
/// 48 bytes per pixel until it is dropped. That trades memory for never reallocating back and forth
/// (one reallocation in its life, plan M3).
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq)]
pub enum Backing {
    /// Memoryless where the GPU supports it, ordinary elsewhere.
    #[default]
    Transient,
    /// Always ordinary textures.
    Ordinary,
}

impl Backing {
    /// The backing after a frame with these needs.
    #[must_use]
    pub const fn after(self, auto_clear: bool, triangles: u64) -> Self {
        if auto_clear && triangles <= MAX_TRIANGLES {
            self
        } else {
            Self::Ordinary
        }
    }
}

/// `RAVIA_THREE_NO_MEMORYLESS=1` turns the path off (diagnostics).
#[cfg(all(target_vendor = "apple", not(target_abi = "sim")))]
fn disabled() -> bool {
    static OFF: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *OFF.get_or_init(|| {
        std::env::var_os("RAVIA_THREE_NO_MEMORYLESS").is_some_and(|value| value == "1")
    })
}

/// A multisampled attachment without backing memory, or `None` where the platform, the GPU or the
/// kill switch rules it out (the caller then creates an ordinary texture).
#[cfg(all(target_vendor = "apple", not(target_abi = "sim")))]
pub fn attachment(
    device: &wgpu::Device,
    desc: &wgpu::TextureDescriptor<'_>,
) -> Option<wgpu::Texture> {
    use wgpu::hal::api::Metal;
    if disabled() || desc.sample_count < 2 || desc.usage != wgpu::TextureUsages::RENDER_ATTACHMENT {
        return None;
    }
    // The formats wgpu-hal maps these to on every Apple-family GPU. It uses `Depth24Unorm_Stencil8`
    // only where the device supports that, which no Apple-family GPU does; a test compares both with
    // the textures wgpu itself creates.
    let format = match desc.format {
        wgpu::TextureFormat::Rgba16Float => metal::MTLPixelFormat::RGBA16Float,
        wgpu::TextureFormat::Depth24Plus => metal::MTLPixelFormat::Depth32Float,
        _ => return None,
    };
    let raw_type = metal::MTLTextureType::D2Multisample;
    // SAFETY: `as_hal` lends the hal device to the callback, which retains the
    // `MTLDevice` (thread-safe) just long enough to create one texture.
    let raw = unsafe {
        device.as_hal::<Metal, _, _>(|hal| {
            let raw_device = hal?.raw_device().lock().clone();
            // Intel Macs report no Apple family; they have no tile memory.
            if !raw_device.supports_family(metal::MTLGPUFamily::Apple4) {
                return None;
            }
            let raw_desc = metal::TextureDescriptor::new();
            raw_desc.set_texture_type(raw_type);
            raw_desc.set_sample_count(u64::from(desc.sample_count));
            raw_desc.set_width(u64::from(desc.size.width));
            raw_desc.set_height(u64::from(desc.size.height));
            raw_desc.set_pixel_format(format);
            raw_desc.set_usage(metal::MTLTextureUsage::RenderTarget);
            raw_desc.set_storage_mode(metal::MTLStorageMode::Memoryless);
            let texture = raw_device.new_texture(&raw_desc);
            // `newTextureWithDescriptor:` returns nil on failure and the bindings do not check it.
            if metal::foreign_types::ForeignType::as_ptr(&texture).is_null() {
                std::mem::forget(texture);
                return None;
            }
            texture.set_label(desc.label.unwrap_or_default());
            Some(texture)
        })
    }?;
    // SAFETY: `raw` was created on this device with the type, format, mip and layer counts passed
    // here and in `desc`. wgpu tracks it as uninitialised and would try to clear it before a pass that
    // loads it, which a memoryless texture does not allow. The scene pass, its only user, therefore
    // always clears and discards it (`Renderer::render`); it is never sampled, copied, loaded or stored.
    Some(unsafe {
        let hal = wgpu::hal::metal::Device::texture_from_raw(
            raw,
            desc.format,
            raw_type,
            1,
            1,
            wgpu::hal::CopyExtent {
                width: desc.size.width,
                height: desc.size.height,
                depth: 1,
            },
        );
        device.create_texture_from_hal::<Metal>(hal, desc)
    })
}

/// Memoryless attachments exist only on Apple GPUs (and not in the Simulator).
#[cfg(not(all(target_vendor = "apple", not(target_abi = "sim"))))]
pub const fn attachment(
    _device: &wgpu::Device,
    _desc: &wgpu::TextureDescriptor<'_>,
) -> Option<wgpu::Texture> {
    None
}
