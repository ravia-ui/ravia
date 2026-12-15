//! Deterministic shelf packing with a whole-light floor and a separate projector prefix.
use crate::shadow_abi::Projection;
use crate::textures::Textures;

pub const MOBILE: bool = cfg!(any(target_os = "ios", target_os = "android"));
pub const CAP: u64 = if MOBILE { 16 << 20 } else { 64 << 20 };
pub const EDGE: u32 = if MOBILE { 2048 } else { 4096 };

#[derive(Default, Copy, Clone, PartialEq, Eq, Debug)]
pub struct Size {
    pub depth: [u32; 2],
    pub vsm: bool,
    pub maps: [u32; 3],
}
impl Size {
    pub fn bytes(self) -> u64 {
        let [w, h] = self.depth;
        let [x, y, layers] = self.maps;
        u64::from(w) * u64::from(h) * if self.vsm { 12 } else { 4 }
            + 4 * u64::from(x) * u64::from(y) * u64::from(layers)
    }
}

#[derive(Default, Copy, Clone, Debug)]
pub struct Tile {
    pub index: usize,
    pub rect: [u32; 4],
}

#[derive(Default)]
pub struct Plan {
    pub size: Size,
    pub tiles: Vec<Tile>,
    pub slots: Vec<u32>,
    pub budget: bool,
    pub reduced_maps: bool,
}

fn scaled(n: u32, shift: u32) -> u32 {
    (n >> shift).max(n.min(64))
}

impl Plan {
    fn pack(&mut self, edge: u32) -> Option<[u32; 2]> {
        self.tiles.sort_unstable_by_key(|t| {
            (
                std::cmp::Reverse(t.rect[3]),
                std::cmp::Reverse(t.rect[2]),
                t.index,
            )
        });
        let widest = self.tiles.iter().map(|t| t.rect[2]).max()?;
        if widest > edge {
            return None;
        }
        let mut width = widest.next_power_of_two().min(edge);
        let mut best = None;
        loop {
            let [w, h] = self.place(width);
            let key = (u64::from(w) * u64::from(h), w, width);
            if h <= edge && best.is_none_or(|old| key < old) {
                best = Some(key);
            }
            if width == edge {
                break;
            }
            width = (2 * width).min(edge);
        }
        best.map(|(_, _, shelf)| self.place(shelf))
    }

    fn place(&mut self, width: u32) -> [u32; 2] {
        let (mut x, mut y, mut right, mut bottom) = (0, 0, 0, 0);
        for tile in &mut self.tiles {
            let [_, _, w, h] = tile.rect;
            if x + w > width {
                x = 0;
                y = bottom;
            }
            tile.rect = [x, y, w, h];
            x += w;
            right = right.max(x);
            bottom = bottom.max(y + h);
        }
        [right, bottom]
    }

    pub fn build(
        &mut self,
        projections: &[Projection],
        vsm: bool,
        textures: &Textures,
        edge: u32,
        bytes: u64,
    ) {
        self.budget = false;
        self.size = Size::default();
        self.reduced_maps = false;
        self.slots.clear();
        let mut end = projections.len();
        let mut shift = 0;
        loop {
            self.tiles.clear();
            let mut can_reduce = false;
            let mut blur = false;
            for (i, p) in projections[..end]
                .iter()
                .enumerate()
                .filter(|(_, p)| p.depth)
            {
                let s = &p.shadow;
                let w = scaled(s.width, shift);
                let h = scaled(s.height, shift);
                can_reduce |= w > 64 || h > 64;
                blur |= vsm && s.face_count == 1;
                for face in 0..s.face_count as usize {
                    self.tiles.push(Tile {
                        index: 6 * i + face,
                        rect: [0, 0, w, h],
                    });
                }
            }
            if self.tiles.is_empty() {
                break;
            }
            if let Some(depth) = self.pack(edge) {
                let size = Size {
                    depth,
                    vsm: blur,
                    maps: [0; 3],
                };
                if size.bytes() <= bytes {
                    self.size = size;
                    break;
                }
                self.budget = true;
            }
            if can_reduce {
                shift += 1;
            } else {
                end = projections[..end]
                    .iter()
                    .rposition(|p| p.depth)
                    .unwrap_or(0);
            }
        }
        let limit = edge.min(if MOBILE { 512 } else { 1024 });
        for p in projections {
            let slot = p.shadow.map_slot;
            if slot != u32::MAX && self.slots.len() < 4 && !self.slots.contains(&slot) {
                self.slots.push(slot);
            }
        }
        let mut count = self.slots.len();
        while count > 0 {
            let (mut w, mut h) = (0, 0);
            for slot in &self.slots[..count] {
                if let Some(t) = textures.get(*slot) {
                    w = w.max(t.width.min(limit));
                    h = h.max(t.height.min(limit));
                }
            }
            if w == 0 || h == 0 {
                break;
            }
            let mut level = 0;
            loop {
                let (x, y) = (scaled(w, level), scaled(h, level));
                let size = Size {
                    maps: [x, y, count as u32],
                    ..self.size
                };
                if size.bytes() <= bytes {
                    self.size = size;
                    self.reduced_maps = level != 0;
                    return;
                }
                self.budget = true;
                if x <= 64 && y <= 64 {
                    break;
                }
                level += 1;
            }
            count -= 1;
        }
    }
}
