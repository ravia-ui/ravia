//! Device bindings and budgeted attachments shared by the shadow passes.
use crate::budget::{BudgetPool, Reservation};
use crate::pipelines::{pop_error_scope, uniform_buffer, uniform_entry};
use crate::shadow_abi::Projection;
use crate::shadow_atlas::{Plan, Size, CAP, EDGE};
use crate::textures::Textures;
use wgpu::{BindingResource as Resource, TextureFormat as Format, TextureViewDimension as Dim};

pub const DEPTH: Format = Format::Depth32Float;
pub const RG: Format = Format::Rg16Float;
pub const RGB: Format = Format::Rgba8Unorm;

pub const fn texture_entry(binding: u32, depth: bool, array: bool) -> wgpu::BindGroupLayoutEntry {
    wgpu::BindGroupLayoutEntry {
        binding,
        visibility: wgpu::ShaderStages::FRAGMENT,
        ty: wgpu::BindingType::Texture {
            multisampled: false,
            sample_type: if depth {
                wgpu::TextureSampleType::Depth
            } else {
                wgpu::TextureSampleType::Float { filterable: true }
            },
            view_dimension: if array { Dim::D2Array } else { Dim::D2 },
        },
        count: None,
    }
}
pub const fn sampler_entry(binding: u32, comparison: bool) -> wgpu::BindGroupLayoutEntry {
    wgpu::BindGroupLayoutEntry {
        binding,
        visibility: wgpu::ShaderStages::FRAGMENT,
        ty: wgpu::BindingType::Sampler(if comparison {
            wgpu::SamplerBindingType::Comparison
        } else {
            wgpu::SamplerBindingType::Filtering
        }),
        count: None,
    }
}
pub fn layout(
    device: &wgpu::Device,
    entries: &[wgpu::BindGroupLayoutEntry],
) -> wgpu::BindGroupLayout {
    device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
        label: Some("shadow layout"),
        entries,
    })
}
pub fn group<const N: usize>(
    device: &wgpu::Device,
    layout: &wgpu::BindGroupLayout,
    resources: [Resource<'_>; N],
) -> wgpu::BindGroup {
    let mut binding = 0;
    let entries = resources.map(|resource| {
        let entry = wgpu::BindGroupEntry { binding, resource };
        binding += 1;
        entry
    });
    device.create_bind_group(&wgpu::BindGroupDescriptor {
        label: Some("shadow bindings"),
        layout,
        entries: &entries,
    })
}
fn image(
    device: &wgpu::Device,
    format: Format,
    [width, height, depth_or_array_layers]: [u32; 3],
) -> wgpu::Texture {
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some("shadow attachment"),
        size: wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::RENDER_ATTACHMENT,
        view_formats: &[],
    })
}
fn view(texture: &wgpu::Texture, array: bool, layer: u32) -> wgpu::TextureView {
    texture.create_view(&wgpu::TextureViewDescriptor {
        dimension: Some(if array { Dim::D2Array } else { Dim::D2 }),
        base_array_layer: layer,
        array_layer_count: if array { None } else { Some(1) },
        ..Default::default()
    })
}

pub struct Bindings {
    env_layouts: [wgpu::BindGroupLayout; 2],
    pub layout: wgpu::BindGroupLayout,
    pub empty_layout: wgpu::BindGroupLayout,
    pub empty: wgpu::BindGroup,
    pub face: wgpu::BindGroupLayout,
    pub metadata: wgpu::Buffer,
    pub rects: wgpu::Buffer,
    pub linear: wgpu::Sampler,
    compare: [wgpu::Sampler; 2],
    fallback: [wgpu::TextureView; 3],
    pub placeholder: wgpu::BindGroup,
}

impl Bindings {
    pub fn new(device: &wgpu::Device) -> Self {
        let empty_layout = layout(device, &[]);
        let empty = group(device, &empty_layout, []);
        let face = layout(device, &[uniform_entry(0, true, 256)]);
        let plain = layout(
            device,
            &[
                uniform_entry(0, false, 16384),
                uniform_entry(1, false, 12288),
                texture_entry(2, true, false),
                sampler_entry(3, true),
                texture_entry(4, false, false),
                sampler_entry(5, false),
                texture_entry(6, false, true),
            ],
        );
        let env_layouts = [Dim::D2, Dim::Cube].map(|dim| {
            let mut env = texture_entry(7, false, false);
            if let wgpu::BindingType::Texture { view_dimension, .. } = &mut env.ty {
                *view_dimension = dim;
            }
            layout(
                device,
                &[
                    uniform_entry(0, false, 16384),
                    uniform_entry(1, false, 12288),
                    texture_entry(2, true, false),
                    sampler_entry(3, true),
                    texture_entry(4, false, false),
                    sampler_entry(5, false),
                    texture_entry(6, false, true),
                    env,
                    sampler_entry(8, false),
                ],
            )
        });
        let layout = plain;
        let metadata = uniform_buffer(device, "shadow metadata", 16384);
        let rects = uniform_buffer(device, "shadow tiles", 12288);
        let linear = device.create_sampler(&wgpu::SamplerDescriptor {
            min_filter: wgpu::FilterMode::Linear,
            mag_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });
        let compare = [wgpu::FilterMode::Nearest, wgpu::FilterMode::Linear].map(|filter| {
            device.create_sampler(&wgpu::SamplerDescriptor {
                min_filter: filter,
                mag_filter: filter,
                compare: Some(wgpu::CompareFunction::LessEqual),
                ..Default::default()
            })
        });
        let fallback =
            [DEPTH, RG, RGB].map(|format| view(&image(device, format, [1; 3]), format == RGB, 0));
        let placeholder = group(
            device,
            &layout,
            [
                metadata.as_entire_binding(),
                rects.as_entire_binding(),
                Resource::TextureView(&fallback[0]),
                Resource::Sampler(&compare[0]),
                Resource::TextureView(&fallback[1]),
                Resource::Sampler(&linear),
                Resource::TextureView(&fallback[2]),
            ],
        );
        Self {
            env_layouts,
            layout,
            empty_layout,
            empty,
            face,
            metadata,
            rects,
            linear,
            compare,
            fallback,
            placeholder,
        }
    }
}

pub struct Attachments {
    cookies: Option<wgpu::TextureView>,
    pub size: Size,
    pub depth: Option<wgpu::TextureView>,
    pub blur: Option<[wgpu::TextureView; 2]>,
    pub layers: Vec<wgpu::TextureView>,
    pub groups: [wgpu::BindGroup; 2],
    pub sources: Option<[wgpu::BindGroup; 2]>,
    _reservation: Reservation,
}

impl Attachments {
    fn new(
        device: &wgpu::Device,
        b: &Bindings,
        size: Size,
        reservation: Reservation,
    ) -> Option<Self> {
        device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let [w, h] = size.depth;
        let depth = (w > 0).then(|| view(&image(device, DEPTH, [w, h, 1]), false, 0));
        let blur = size
            .vsm
            .then(|| std::array::from_fn(|_| view(&image(device, RG, [w, h, 1]), false, 0)));
        let array = (size.maps[2] > 0).then(|| image(device, RGB, size.maps));
        let layers = array
            .as_ref()
            .map(|t| (0..size.maps[2]).map(|i| view(t, false, i)).collect())
            .unwrap_or_default();
        let cookies = array.as_ref().map(|t| view(t, true, 0));
        let groups = std::array::from_fn(|i| {
            group(
                device,
                &b.layout,
                [
                    b.metadata.as_entire_binding(),
                    b.rects.as_entire_binding(),
                    Resource::TextureView(depth.as_ref().unwrap_or(&b.fallback[0])),
                    Resource::Sampler(&b.compare[i]),
                    Resource::TextureView(
                        blur.as_ref()
                            .map_or(&b.fallback[1], |pair: &[wgpu::TextureView; 2]| &pair[1]),
                    ),
                    Resource::Sampler(&b.linear),
                    Resource::TextureView(cookies.as_ref().unwrap_or(&b.fallback[2])),
                ],
            )
        });
        if pop_error_scope(device) | pop_error_scope(device) {
            return None;
        }
        Some(Self {
            size,
            cookies,
            depth,
            blur,
            layers,
            groups,
            sources: None,
            _reservation: reservation,
        })
    }
}

/// Only retain resources whose construction completed without a device error.
pub fn checked<T>(device: &wgpu::Device, create: impl FnOnce() -> T) -> Option<T> {
    device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
    device.push_error_scope(wgpu::ErrorFilter::Validation);
    let value = create();
    if pop_error_scope(device) | pop_error_scope(device) {
        None
    } else {
        Some(value)
    }
}

pub struct Cache {
    env_groups:
        std::collections::HashMap<(u64, bool, crate::textures::SamplerKey), wgpu::BindGroup>,
    pub plan: Plan,
    pub images: Option<Attachments>,
    pub flags: u32,
    pub passes: crate::shadow_pass::Passes,
    pub filters: crate::shadow_filter::Filters,
    pool: &'static BudgetPool,
    pub cap: Option<u64>,
    refused: Vec<Size>,
    request: Vec<[u32; 5]>,
    pub allocations: u64,
    #[cfg(test)]
    pub refuse_above: Option<u64>,
    #[cfg(test)]
    pub fail_output: bool,
}

impl Cache {
    pub fn new(pool: &'static BudgetPool) -> Self {
        Self {
            pool,
            env_groups: std::collections::HashMap::new(),
            cap: None,
            refused: Vec::new(),
            request: Vec::new(),
            allocations: 0,
            #[cfg(test)]
            refuse_above: None,
            #[cfg(test)]
            fail_output: false,
            plan: Plan::default(),
            images: None,
            flags: 0,
            passes: crate::shadow_pass::Passes::default(),
            filters: crate::shadow_filter::Filters::default(),
        }
    }
    pub fn bytes(&self) -> u64 {
        self.images.as_ref().map_or(0, |t| t.size.bytes())
    }
    pub fn discard(&mut self) {
        self.env_groups.clear();
        self.images = None;
        self.flags = 0;
        self.filters.invalidate();
    }
    pub fn reset(&mut self) {
        self.discard();
        self.passes = crate::shadow_pass::Passes::default();
        self.filters = crate::shadow_filter::Filters::default();
        self.refused.clear();
    }
    pub fn ensure(
        &mut self,
        device: &wgpu::Device,
        b: &Bindings,
        scene: u64,
        projections: &[Projection],
        vsm: bool,
        textures: &Textures,
    ) {
        let others = self.pool.reserved().saturating_sub(self.bytes());
        let mut bytes = CAP
            .min(self.cap.unwrap_or(u64::MAX).saturating_sub(scene))
            .min(self.pool.budget().saturating_sub(others));
        let edge = EDGE.min(device.limits().max_texture_dimension_2d);
        let requested = projections.iter().map(|p| {
            let s = &p.shadow;
            let source = textures.get(s.map_slot);
            [
                s.width,
                s.height,
                if p.depth {
                    s.face_count + u32::from(vsm) * 8
                } else {
                    0
                },
                source.map_or(0, |t| t.width),
                source.map_or(0, |t| t.height),
            ]
        });
        if !self.request.iter().copied().eq(requested.clone()) {
            self.request.clear();
            self.request.extend(requested);
            self.refused.clear();
        }
        let mut pressure = None;
        loop {
            self.plan.build(projections, vsm, textures, edge, bytes);
            self.plan.budget = *pressure.get_or_insert(self.plan.budget);
            let size = self.plan.size;
            if self.refused.contains(&size) {
                bytes = size.bytes() - 1;
                continue;
            }
            if self.images.as_ref().is_some_and(|a| a.size == size) {
                break;
            }
            self.discard();
            if size.bytes() == 0 {
                break;
            }
            let Some(reservation) = self.pool.try_reserve(size.bytes()) else {
                self.plan.build(projections, vsm, textures, edge, 0);
                break;
            };
            #[cfg(test)]
            let refused = self.refuse_above.is_some_and(|limit| size.bytes() > limit);
            #[cfg(not(test))]
            let refused = false;
            self.allocations += 1;
            if !refused {
                self.images = Attachments::new(device, b, size, reservation);
            }
            if self.images.is_some() {
                break;
            }
            bytes = size.bytes() - 1;
            self.refused.push(size);
        }
    }
}

impl Bindings {
    pub fn for_environment(&self, kind: u8) -> &wgpu::BindGroupLayout {
        if kind == 0 {
            &self.layout
        } else {
            &self.env_layouts[usize::from(kind == 1)]
        }
    }
}
impl Cache {
    pub fn forget_environments(&mut self) {
        self.env_groups.clear();
    }
    pub fn bind_environment(
        &mut self,
        device: &wgpu::Device,
        b: &Bindings,
        mode: u32,
        t: &crate::textures::TextureSlot,
    ) -> &wgpu::BindGroup {
        let images = self.images.as_ref();
        self.env_groups
            .entry((t.id, mode == 2, t.sampler))
            .or_insert_with(|| {
                let sampler = device.create_sampler(&t.sampler.descriptor());
                group(
                    device,
                    &b.env_layouts[usize::from(t.cube)],
                    [
                        b.metadata.as_entire_binding(),
                        b.rects.as_entire_binding(),
                        Resource::TextureView(
                            images
                                .and_then(|i| i.depth.as_ref())
                                .unwrap_or(&b.fallback[0]),
                        ),
                        Resource::Sampler(&b.compare[usize::from(mode == 2)]),
                        Resource::TextureView(
                            images
                                .and_then(|i| i.blur.as_ref())
                                .map_or(&b.fallback[1], |pair| &pair[1]),
                        ),
                        Resource::Sampler(&b.linear),
                        Resource::TextureView(
                            images
                                .and_then(|i| i.cookies.as_ref())
                                .unwrap_or(&b.fallback[2]),
                        ),
                        Resource::TextureView(&t.view),
                        Resource::Sampler(&sampler),
                    ],
                )
            })
    }
}
