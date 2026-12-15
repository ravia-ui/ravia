//! Single-use handoff between the UI-thread producer and a validated frame.
use crate::{abi::RaviaThreeTexture, resources::MAX_SLOTS, Renderer};

struct Stage {
    ticket: u32,
    kind: u32,
    slot: u32,
    serial: u32,
    texture: wgpu::Texture,
}

/// Stage references are never retained across managed submissions.
#[derive(Default)]
pub(crate) struct Stages(Vec<Option<Stage>>);

impl Stages {
    pub(crate) fn clear(&mut self) {
        self.0.clear();
    }
}

impl Renderer {
    /// Gets the shared device only for the matching renderer generation.
    #[must_use]
    pub fn dynamic_device(&self, epoch: u32) -> Option<(wgpu::Device, wgpu::Queue)> {
        if self.resync_epoch() != epoch {
            return None;
        }
        self.gpu
            .as_ref()
            .map(|g| (g.device.clone(), g.queue.clone()))
    }

    /// Checks slot exclusivity before any conversion writes to the reusable stage.
    #[must_use]
    pub fn can_stage_dynamic(&self, epoch: u32, slot: u32) -> bool {
        self.resync_epoch() == epoch
            && self.gpu.is_some()
            && slot < MAX_SLOTS
            && self.dynamic.0.len() < MAX_SLOTS as usize
            && self.dynamic.0.iter().flatten().all(|s| s.slot != slot)
    }

    /// Enqueues one converted texture for a single submit, returning an opaque nonzero ticket.
    pub fn stage_dynamic(
        &mut self,
        epoch: u32,
        slot: u32,
        serial: u32,
        kind: u32,
        texture: wgpu::Texture,
    ) -> Option<u32> {
        static NEXT: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(1);
        if !matches!(kind, 1 | 2) || serial == 0 || !self.can_stage_dynamic(epoch, slot) {
            return None;
        }
        let ticket = loop {
            let n = NEXT.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
            if n != 0 && self.dynamic.0.iter().flatten().all(|s| s.ticket != n) {
                break n;
            }
        };
        self.dynamic.0.push(Some(Stage {
            ticket,
            kind,
            slot,
            serial,
            texture,
        }));
        Some(ticket)
    }

    pub(crate) fn valid_stage(&self, row: &crate::environment_abi::Record) -> bool {
        let ticket = row.d;
        self.dynamic.0.iter().flatten().any(|s| {
            s.ticket == ticket
                && s.slot == row.slot
                && s.serial == row.c
                && s.kind == row.flags
                && s.texture.width() == row.a
                && s.texture.height() == row.b
        })
    }

    /// Abandons remaining tickets without touching any published frame.
    pub fn clear_dynamic(&mut self) {
        self.dynamic.clear();
    }

    pub(crate) fn publish_dynamic(
        &mut self,
        slot: u32,
        serial: u32,
        ordinal: u32,
        rec: &RaviaThreeTexture,
    ) -> bool {
        let Some(gpu) = self.gpu.as_ref() else {
            return false;
        };
        let Some(entry) = self.dynamic.0.iter_mut().find(|s| {
            s.as_ref()
                .is_some_and(|s| s.ticket == ordinal && s.slot == slot && s.serial == serial)
        }) else {
            return false;
        };
        let Some(stage) = entry.take() else {
            return false;
        };
        stage.slot == slot
            && stage.serial == serial
            && rec.slot == slot
            && self
                .textures
                .copy_dynamic(&gpu.device, &gpu.queue, rec, &stage.texture)
    }
}
