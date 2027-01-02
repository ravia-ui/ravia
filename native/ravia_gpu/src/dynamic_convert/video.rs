//! Reuse one private YUV input and convert exactly once per changed video frame.
use super::Surface;
use crate::{pipeline::create_video_bind_group_layout, video::VideoRegistry};
use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_video::{RaviaVideoFrameMeta, RaviaVideoHandle};
use std::sync::{
    atomic::{AtomicU32, Ordering},
    Arc,
};

/// One reusable YUV input, with conversions ordered before any subsequent overwrite.
pub struct Video {
    registry: VideoRegistry,
    handle: RaviaVideoHandle,
    layout: wgpu::BindGroupLayout,
    pipelines: [wgpu::RenderPipeline; 2],
    options: wgpu::Buffer,
    group: wgpu::BindGroup,
    pending: Arc<AtomicU32>,
}

/// Plane addresses and Apple pixel buffers are valid during submission only.
#[derive(Clone, Copy)]
pub enum Frame<'a> {
    /// Luma, chroma and byte strides.
    Planes(&'a [u8], &'a [u8], u32, u32),
    /// Borrowed `CVPixelBuffer` reference.
    Apple(*const std::ffi::c_void),
}

impl Video {
    /// Creates a private registry and the conversion pipeline.
    ///
    /// # Errors
    /// Reports registry exhaustion.
    pub fn new(device: &wgpu::Device) -> Result<Self, RaviaStatus> {
        let mut registry = VideoRegistry::new(device);
        let handle = registry.create_video()?;
        let layout = create_video_bind_group_layout(device);
        let params = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia dynamic conversion params"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
            ],
        });
        let pipelines = super::pipelines(
            device,
            Some(
                &device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
                    label: Some("ravia dynamic yuv"),
                    bind_group_layouts: &[&params, &layout],
                    push_constant_ranges: &[],
                }),
            ),
            "video",
        );
        let options = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia dynamic video options"),
            size: 16,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..wgpu::SamplerDescriptor::default()
        });
        let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia dynamic conversion params"),
            layout: &params,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: options.as_entire_binding(),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Sampler(&sampler),
                },
            ],
        });
        Ok(Self {
            registry,
            handle,
            layout,
            pipelines,
            options,
            group,
            pending: Arc::default(),
        })
    }

    /// Uploads or imports one permitted frame without an RGBA readback.
    ///
    /// # Errors
    /// Rejects invalid planes, unsupported metadata or exhaustion of the conversion permits.
    ///
    /// # Safety
    /// An Apple frame is a live borrowed pixel buffer through this call.
    pub unsafe fn upload(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        meta: RaviaVideoFrameMeta,
        frame: Frame<'_>,
        max: (u32, u32),
    ) -> Result<(u32, u32), RaviaStatus> {
        device.poll(wgpu::Maintain::Poll);
        if self.pending.load(Ordering::Acquire) >= 3 {
            return Err(RaviaStatus::BudgetExceeded);
        }
        let (w, h) = (u64::from(max.0), u64::from(max.1));
        self.registry
            .set_budget_bytes(2 * w * h + 4 * w.div_ceil(2) * h.div_ceil(2));
        let mut changed = false;
        match frame {
            Frame::Planes(y, uv, ys, uvs) => {
                if meta.pixel_format == 1
                    && !device
                        .features()
                        .contains(wgpu::Features::TEXTURE_FORMAT_16BIT_NORM)
                {
                    return Err(RaviaStatus::UnsupportedFormat);
                }
                if meta.width > max.0 || meta.height > max.1 {
                    return Err(RaviaStatus::BudgetExceeded);
                }
                self.registry.submit_yuv_planes(
                    device,
                    queue,
                    &self.layout,
                    self.handle,
                    meta,
                    y,
                    uv,
                    ys,
                    uvs,
                    &mut changed,
                )?;
            }
            Frame::Apple(pb) => {
                if pb.is_null()
                    || meta.pixel_format > 1
                    || meta.color_space > 3
                    || meta.color_range > 2
                    || meta.transfer_fn > 3
                    || meta.flags > 1
                    || meta.reserved != 0
                {
                    return Err(RaviaStatus::InvalidArgument);
                }
                // SAFETY: The FFI caller retains the borrowed pixel buffer until this method returns.
                unsafe {
                    self.registry.import_apple_pixel_buffer(
                        device,
                        queue,
                        &self.layout,
                        self.handle,
                        pb,
                        Some(meta),
                        &mut changed,
                    )?;
                }
            }
        }
        let v = self
            .registry
            .resolve_for_composite(self.handle)
            .ok_or(RaviaStatus::UnsupportedFormat)?;
        if v.coded_width > max.0 || v.coded_height > max.1 {
            queue.submit([]);
            return Err(RaviaStatus::BudgetExceeded);
        }
        Ok((v.coded_width, v.coded_height))
    }

    /// Converts the current input and releases its permit after GPU completion.
    ///
    /// # Errors
    /// Returns an invalid-handle error when no active buffer exists.
    pub fn draw(
        &self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        flags: u32,
        stage: &Surface,
    ) -> Result<(), RaviaStatus> {
        let v = self
            .registry
            .resolve_for_composite(self.handle)
            .ok_or(RaviaStatus::InvalidHandle)?;
        let params = [
            flags ^ u32::from(v.flip_y),
            v.coded_width,
            v.coded_height,
            0,
        ];
        queue.write_buffer(&self.options, 0, bytemuck::bytes_of(&params));
        super::convert(
            device,
            queue,
            &stage.view,
            &self.pipelines[super::format_index(flags)],
            &self.group,
            Some(v.bind_group),
        );
        let outstanding = Arc::clone(&self.pending);
        outstanding.fetch_add(1, Ordering::AcqRel);
        queue.on_submitted_work_done(move || {
            outstanding.fetch_sub(1, Ordering::AcqRel);
        });
        Ok(())
    }

    /// Retires retained buffers on cold teardown.
    pub fn purge(&mut self, device: &wgpu::Device, queue: &wgpu::Queue) {
        self.registry.purge_videos(device, queue, true);
    }
}
