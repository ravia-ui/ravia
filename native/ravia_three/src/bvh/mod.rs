//! Immutable local-space broad phase. Exact intersections stay in the managed kernel.
//! Leaves hold original index-buffer offsets, independent of partition and traversal order.

#[cfg(test)]
mod tests;

#[derive(Clone, Copy)]
struct Node {
    lo: [f32; 3],
    hi: [f32; 3],
    first: u32,
    // Zero denotes a pair of adjacent child nodes.
    count: u32,
}

impl Node {
    const EMPTY: Self = Self {
        lo: [f32::INFINITY; 3],
        hi: [f32::NEG_INFINITY; 3],
        first: 0,
        count: 0,
    };

    // Widen in f64 and leave a margin for the f32 subtraction and shear in Ray.IntersectTriangle.
    fn overlaps(self, ray: &[f32; 6]) -> bool {
        let mut enter = 0.0_f64;
        let mut exit = f64::INFINITY;
        for axis in 0..3 {
            let origin = f64::from(ray[axis]);
            let direction = f64::from(ray[axis + 3]);
            let lo = f64::from(self.lo[axis]);
            let hi = f64::from(self.hi[axis]);
            let margin =
                32.0 * f64::from(f32::EPSILON) * origin.abs().max(lo.abs()).max(hi.abs()).max(1.0);
            let low = lo - margin - origin;
            let high = hi + margin - origin;
            if direction == 0.0 {
                if low > 0.0 || high < 0.0 {
                    return false;
                }
            } else {
                let a = low / direction;
                let b = high / direction;
                enter = enter.max(a.min(b));
                exit = exit.min(a.max(b));
                if exit < enter {
                    return false;
                }
            }
        }
        true
    }
}

/// A bounded triangle hierarchy. Its input slices are borrowed only during construction.
pub struct Bvh {
    nodes: Vec<Node>,
    offsets: Vec<u32>,
}

struct Source<'a> {
    xyz: &'a [f32],
    indices: &'a [u32],
}

impl Source<'_> {
    fn corners(&self, offset: u32) -> impl Iterator<Item = &[f32]> {
        self.indices[offset as usize..][..3]
            .iter()
            .map(|&index| &self.xyz[index as usize * 3..][..3])
    }

    fn centroid_sum(&self, offset: u32, axis: usize) -> f64 {
        self.corners(offset).map(|p| f64::from(p[axis])).sum()
    }
}

impl Bvh {
    /// Returns None for malformed, oversized or non-finite snapshots.
    #[must_use]
    pub fn build(xyz: &[f32], indices: &[u32]) -> Option<Self> {
        if xyz.len() > 3 * 1024 * 1024
            || indices.len() > 3 * 1024 * 1024
            || indices.is_empty()
            || !xyz.len().is_multiple_of(3)
            || !indices.len().is_multiple_of(3)
            || xyz.iter().any(|x| !x.is_finite())
            || indices.iter().any(|&i| i as usize >= xyz.len() / 3)
        {
            return None;
        }
        let triangles = indices.len() / 3;
        // Every non-root leaf has at least four triangles. Balanced halves bound depth to 18.
        let mut nodes = Vec::with_capacity(triangles / 2 + 1);
        nodes.push(Node::EMPTY);
        let mut tree = Self {
            nodes,
            offsets: (0..indices.len() as u32).step_by(3).collect(),
        };
        tree.partition(&Source { xyz, indices }, 0, 0, triangles);
        Some(tree)
    }

    fn partition(&mut self, src: &Source<'_>, slot: usize, first: usize, end: usize) {
        let mut node = Node::EMPTY;
        let range = &mut self.offsets[first..end];
        for &offset in range.iter() {
            for p in src.corners(offset) {
                for (axis, &x) in p.iter().enumerate() {
                    node.lo[axis] = node.lo[axis].min(x);
                    node.hi[axis] = node.hi[axis].max(x);
                }
            }
        }
        if range.len() <= 8 {
            node.first = first as u32;
            node.count = range.len() as u32;
        } else {
            let mut axis = 0;
            for k in 1..3 {
                if node.hi[k] - node.lo[k] > node.hi[axis] - node.lo[axis] {
                    axis = k;
                }
            }
            let mid = range.len() / 2;
            range.select_nth_unstable_by(mid, |&a, &b| {
                src.centroid_sum(a, axis)
                    .total_cmp(&src.centroid_sum(b, axis))
                    .then(a.cmp(&b))
            });
            let left = self.nodes.len();
            node.first = left as u32;
            self.nodes.extend([Node::EMPTY; 2]);
            self.partition(src, left, first, first + mid);
            self.partition(src, left + 1, first + mid, end);
        }
        self.nodes[slot] = node;
    }

    /// Returns required offset count. Insufficient capacity leaves output untouched.
    /// A nonfinite or zero ray returns None so the caller can fall back to exact picking.
    pub fn query(&self, ray: &[f32; 6], output: &mut [u32]) -> Option<usize> {
        if ray.iter().any(|x| !x.is_finite()) || ray[3..].iter().all(|&x| x == 0.0) {
            return None;
        }
        let mut count = 0;
        self.visit(0, ray, &mut |leaf| count += leaf.len());
        if count <= output.len() && count != 0 {
            let mut at = 0;
            self.visit(0, ray, &mut |leaf| {
                output[at..at + leaf.len()].copy_from_slice(leaf);
                at += leaf.len();
            });
            output[..count].sort_unstable();
        }
        Some(count)
    }

    fn visit(&self, index: usize, ray: &[f32; 6], f: &mut impl FnMut(&[u32])) {
        let node = self.nodes[index];
        if node.overlaps(ray) {
            let first = node.first as usize;
            if node.count == 0 {
                self.visit(first, ray, f);
                self.visit(first + 1, ray, f);
            } else {
                f(&self.offsets[first..first + node.count as usize]);
            }
        }
    }
}
