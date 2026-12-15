//! Private offscreen Canvas renderer isolated from the mounted host's packet and caches.
use super::Surface;
use crate::abi::{RaviaStatus, ThemePalette, ValidatedFramePacket};
use crate::abi_m5b1::{CANVAS_OP_IMAGE_RECT, CANVAS_OP_PATH, ELEMENT_KIND_CANVAS};
use crate::gpu::SharedRenderer;
use crate::layout::RaviaContext;

/// One per UI bridge with an active Canvas source.
pub struct Canvas {
    renderer: SharedRenderer,
    ctx: RaviaContext,
    target: Option<(Surface, [wgpu::BindGroup; 2])>,
    pipelines: [wgpu::RenderPipeline; 2],
    options: wgpu::Buffer,
}

fn bindings(
    device: &wgpu::Device,
    pipeline: &wgpu::RenderPipeline,
    options: &wgpu::Buffer,
    raw: &Surface,
) -> wgpu::BindGroup {
    device.create_bind_group(&wgpu::BindGroupDescriptor {
        label: Some("three canvas normalize"),
        layout: &pipeline.get_bind_group_layout(0),
        entries: &[
            wgpu::BindGroupEntry {
                binding: 0,
                resource: options.as_entire_binding(),
            },
            wgpu::BindGroupEntry {
                binding: 2,
                resource: wgpu::BindingResource::TextureView(&raw.view),
            },
        ],
    })
}

/// Verifies an isolated Canvas root and its admitted path budget.
///
/// # Errors
/// Rejects external image references, nested nodes, invalid extents or a missing budget flag.
pub fn validate(
    packet: &ValidatedFramePacket<'_>,
    flags: u32,
    width: u32,
    height: u32,
) -> Result<(), RaviaStatus> {
    if !matches!(packet.nodes,[n] if n.kind==ELEMENT_KIND_CANVAS && n.child_count==0)
        || packet.root_node_index != 0
        || packet.dpi_scale.to_bits() != 1_f32.to_bits()
        || packet.logical_width.to_bits() != (width as f32).to_bits()
        || packet.logical_height.to_bits() != (height as f32).to_bits()
        || !packet.visual_effects.is_empty()
        || !packet.node_effects.is_empty()
        || packet
            .canvas_commands
            .iter()
            .any(|c| c.op == CANVAS_OP_IMAGE_RECT)
        || packet
            .canvas_commands
            .iter()
            .any(|c| c.op == CANVAS_OP_PATH)
            != (flags & 16 != 0)
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

impl Canvas {
    /// Initializes a private layout and renderer on the shared device.
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue, w: u32, h: u32) -> Self {
        let mut renderer = SharedRenderer::new(
            device.clone(),
            queue.clone(),
            wgpu::TextureFormat::Rgba8Unorm,
            false,
        );
        renderer.vector_cache.enforce_private_limit();
        let raw = Surface::new(device, w, h, 0);
        let pipelines = super::pipelines(device, None, "canvas");
        let options = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("three canvas options"),
            size: 16,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let groups = pipelines
            .each_ref()
            .map(|pipeline| bindings(device, pipeline, &options, &raw));
        Self {
            renderer,
            ctx: RaviaContext::new(),
            target: Some((raw, groups)),
            pipelines,
            options,
        }
    }

    /// Renders the packet and normalizes its alpha and orientation.
    ///
    /// # Errors
    /// Propagates layout failure or a pinned-layer overflow without publishing the candidate.
    pub fn draw(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
        palette: &ThemePalette,
        flags: u32,
        stage: &Surface,
    ) -> Result<(), RaviaStatus> {
        let (w, h) = (stage.texture.width(), stage.texture.height());
        let renderer = &mut self.renderer;
        renderer.set_theme(palette);
        let result = renderer.prepare_frame(&mut self.ctx, packet, w, h);
        if result.is_err() || renderer.vector_cache.over_private_limit() {
            renderer.queue.submit([]);
            result?;
            return Err(RaviaStatus::BudgetExceeded);
        }
        // Grow along each axis and normalize only the requested rectangle. Alternating
        // differently-sized canvases share one warmed target without allocation or waits.
        let (raw, _) = self.target.as_ref().ok_or(RaviaStatus::InvalidHandle)?;
        let raw_width = raw.texture.width().max(w);
        let raw_height = raw.texture.height().max(h);
        if !raw.matches(raw_width, raw_height, 0) {
            // Both the group and its texture must retire before allocating the larger surface.
            self.target = None;
            renderer.device.poll(wgpu::Maintain::Wait);
            let surface = Surface::new(&renderer.device, raw_width, raw_height, 0);
            let bindings = self
                .pipelines
                .each_ref()
                .map(|pipeline| bindings(&renderer.device, pipeline, &self.options, &surface));
            self.target = Some((surface, bindings));
        }
        let (surface, groups) = self.target.as_ref().ok_or(RaviaStatus::InvalidHandle)?;
        let _ = renderer.render_to_view(&surface.view, raw_width, raw_height);
        renderer
            .queue
            .write_buffer(&self.options, 0, bytemuck::bytes_of(&[flags, w, h, 0]));
        let index = super::format_index(flags);
        super::convert(
            &renderer.device,
            &renderer.queue,
            &stage.view,
            &self.pipelines[index],
            &groups[index],
            None,
        );
        Ok(())
    }
}
