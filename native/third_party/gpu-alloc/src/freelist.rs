use {
    crate::{
        align_down, align_up,
        error::AllocationError,
        heap::Heap,
        util::{arc_unwrap, is_arc_unique},
        MemoryBounds,
    },
    alloc::{sync::Arc, vec::Vec},
    core::{cmp::Ordering, ptr::NonNull},
    gpu_alloc_types::{AllocationFlags, DeviceMapError, MemoryDevice, MemoryPropertyFlags},
};

unsafe fn opt_ptr_add(ptr: Option<NonNull<u8>>, size: u64) -> Option<NonNull<u8>> {
    ptr.map(|ptr| {
        // Size is within memory region started at `ptr`.
        // size is within `chunk_size` that fits `isize`.
        NonNull::new_unchecked(ptr.as_ptr().offset(size as isize))
    })
}

#[derive(Debug)]
pub(super) struct FreeList<M> {
    array: Vec<FreeListRegion<M>>,
    counter: u64,
}

impl<M> FreeList<M> {
    pub fn new() -> Self {
        FreeList {
            array: Vec::new(),
            counter: 0,
        }
    }

    pub fn get_block_from_new_memory(
        &mut self,
        memory: Arc<M>,
        memory_size: u64,
        ptr: Option<NonNull<u8>>,
        align_mask: u64,
        size: u64,
    ) -> FreeListBlock<M> {
        debug_assert!(size <= memory_size);

        self.counter += 1;
        self.array.push(FreeListRegion {
            memory,
            ptr,
            chunk: self.counter,
            start: 0,
            end: memory_size,
        });
        self.get_block_at(self.array.len() - 1, align_mask, size)
    }

    /// Ravia change: only looks in chunks that `allowed` accepts.
    pub fn get_block(
        &mut self,
        align_mask: u64,
        size: u64,
        allowed: impl Fn(u64) -> bool,
    ) -> Option<FreeListBlock<M>> {
        // Ravia change: the smallest region that fits, so a small upload does not take the block a large one is about to
        // reuse. Upstream takes the newest.
        let fits = |region: &FreeListRegion<M>| match region.end.checked_sub(size) {
            Some(start) => {
                let aligned_start = align_down(start, align_mask);
                aligned_start >= region.start
            }
            None => false,
        };
        let (index, _) = self
            .array
            .iter()
            .enumerate()
            .rev()
            .filter(|(_, region)| fits(region) && allowed(region.chunk))
            .min_by_key(|(_, region)| region.end - region.start)?;

        Some(self.get_block_at(index, align_mask, size))
    }

    fn get_block_at(&mut self, index: usize, align_mask: u64, size: u64) -> FreeListBlock<M> {
        let region = &mut self.array[index];

        let start = region.end - size;
        let aligned_start = align_down(start, align_mask);

        if aligned_start > region.start {
            let block = FreeListBlock {
                offset: aligned_start,
                size: region.end - aligned_start,
                chunk: region.chunk,
                ptr: unsafe { opt_ptr_add(region.ptr, aligned_start - region.start) },
                memory: region.memory.clone(),
            };

            region.end = aligned_start;

            block
        } else {
            debug_assert_eq!(aligned_start, region.start);
            let region = self.array.remove(index);
            region.into_block()
        }
    }

    pub fn insert_block(&mut self, block: FreeListBlock<M>) {
        match self.array.binary_search_by(|b| b.cmp(&block)) {
            Ok(_) => {
                panic!("Overlapping block found in free list");
            }
            Err(index) if self.array.len() > index => match &mut self.array[..=index] {
                [] => unreachable!(),
                [next] => {
                    debug_assert!(!next.is_suffix_block(&block));

                    if next.is_prefix_block(&block) {
                        next.merge_prefix_block(block);
                    } else {
                        self.array.insert(0, FreeListRegion::from_block(block));
                    }
                }
                [.., prev, next] => {
                    debug_assert!(!prev.is_prefix_block(&block));
                    debug_assert!(!next.is_suffix_block(&block));

                    if next.is_prefix_block(&block) {
                        next.merge_prefix_block(block);

                        if prev.consecutive(&*next) {
                            let next = self.array.remove(index);
                            let prev = &mut self.array[index - 1];
                            prev.merge(next);
                        }
                    } else if prev.is_suffix_block(&block) {
                        prev.merge_suffix_block(block);
                    } else {
                        self.array.insert(index, FreeListRegion::from_block(block));
                    }
                }
            },
            Err(_) => match &mut self.array[..] {
                [] => self.array.push(FreeListRegion::from_block(block)),
                [.., prev] => {
                    debug_assert!(!prev.is_prefix_block(&block));
                    if prev.is_suffix_block(&block) {
                        prev.merge_suffix_block(block);
                    } else {
                        self.array.push(FreeListRegion::from_block(block));
                    }
                }
            },
        }
    }

    /// Ravia change: `keep` picks the empty blocks to keep, from their chunk. Upstream always keeps the last one.
    pub fn drain(
        &mut self,
        mut keep: impl FnMut(u64) -> bool,
    ) -> Option<impl Iterator<Item = (M, u64)> + '_> {
        // Time to deallocate

        let len = self.array.len();

        let mut del = 0;
        {
            let regions = &mut self.array[..];

            for i in 0..len {
                let region = &mut regions[i];
                if is_arc_unique(&mut region.memory) && !keep(region.chunk) {
                    del += 1;
                } else if del > 0 {
                    regions.swap(i - del, i);
                }
            }
        }

        if del > 0 {
            Some(self.array.drain(len - del..).map(move |region| {
                debug_assert_eq!(region.start, 0);
                (unsafe { arc_unwrap(region.memory) }, region.end)
            }))
        } else {
            None
        }
    }
}

#[derive(Debug)]
struct FreeListRegion<M> {
    memory: Arc<M>,
    ptr: Option<NonNull<u8>>,
    chunk: u64,
    start: u64,
    end: u64,
}

unsafe impl<M> Sync for FreeListRegion<M> where M: Sync {}
unsafe impl<M> Send for FreeListRegion<M> where M: Send {}

impl<M> FreeListRegion<M> {
    pub fn cmp(&self, block: &FreeListBlock<M>) -> Ordering {
        debug_assert_eq!(
            Arc::ptr_eq(&self.memory, &block.memory),
            self.chunk == block.chunk
        );

        if self.chunk == block.chunk {
            debug_assert_eq!(
                Ord::cmp(&self.start, &block.offset),
                Ord::cmp(&self.end, &(block.offset + block.size)),
                "Free region {{ start: {}, end: {} }} overlaps with block {{ offset: {}, size: {} }}",
                self.start,
                self.end,
                block.offset,
                block.size,
            );
        }

        Ord::cmp(&self.chunk, &block.chunk).then(Ord::cmp(&self.start, &block.offset))
    }

    fn from_block(block: FreeListBlock<M>) -> Self {
        FreeListRegion {
            memory: block.memory,
            chunk: block.chunk,
            ptr: block.ptr,
            start: block.offset,
            end: block.offset + block.size,
        }
    }

    fn into_block(self) -> FreeListBlock<M> {
        FreeListBlock {
            memory: self.memory,
            chunk: self.chunk,
            ptr: self.ptr,
            offset: self.start,
            size: self.end - self.start,
        }
    }

    fn consecutive(&self, other: &Self) -> bool {
        if self.chunk != other.chunk {
            return false;
        }

        debug_assert!(Arc::ptr_eq(&self.memory, &other.memory));

        debug_assert_eq!(
            Ord::cmp(&self.start, &other.start),
            Ord::cmp(&self.end, &other.end)
        );

        self.end == other.start
    }

    fn merge(&mut self, next: FreeListRegion<M>) {
        debug_assert!(self.consecutive(&next));
        self.end = next.end;
    }

    fn is_prefix_block(&self, block: &FreeListBlock<M>) -> bool {
        if self.chunk != block.chunk {
            return false;
        }

        debug_assert!(Arc::ptr_eq(&self.memory, &block.memory));

        debug_assert_eq!(
            Ord::cmp(&self.start, &block.offset),
            Ord::cmp(&self.end, &(block.offset + block.size))
        );

        self.start == (block.offset + block.size)
    }

    fn merge_prefix_block(&mut self, block: FreeListBlock<M>) {
        debug_assert!(self.is_prefix_block(&block));
        self.start = block.offset;
        self.ptr = block.ptr;
    }

    fn is_suffix_block(&self, block: &FreeListBlock<M>) -> bool {
        if self.chunk != block.chunk {
            return false;
        }

        debug_assert!(Arc::ptr_eq(&self.memory, &block.memory));

        debug_assert_eq!(
            Ord::cmp(&self.start, &block.offset),
            Ord::cmp(&self.end, &(block.offset + block.size))
        );

        self.end == block.offset
    }

    fn merge_suffix_block(&mut self, block: FreeListBlock<M>) {
        debug_assert!(self.is_suffix_block(&block));
        self.end += block.size;
    }
}

#[derive(Debug)]
pub struct FreeListBlock<M> {
    pub memory: Arc<M>,
    pub ptr: Option<NonNull<u8>>,
    pub chunk: u64,
    pub offset: u64,
    pub size: u64,
}

unsafe impl<M> Sync for FreeListBlock<M> where M: Sync {}
unsafe impl<M> Send for FreeListBlock<M> where M: Send {}

/// Ravia change: largest block that can stay allocated for good while empty, and the largest size that block doubling reaches.
///
/// Upstream doubles every new block up to 64 MiB and always keeps the last one, so one burst of image uploads left the app
/// holding a large empty block for good. Bigger uploads still work: they get a block of their own.
const MAX_IDLE_BLOCK: u64 = 4 * 1024 * 1024;

/// Ravia change: a block repeats an earlier one of its size that was last used at most this many frees ago.
const REPEAT_FREES: u64 = 16 * 1024;

/// Ravia change: after this many repeats a block size counts as recurring, like a video frame's. A page that loads a few textures
/// of one size must not reach it: if it then draws little, too few frees follow to give their blocks back.
const RECURRING_REPEATS: u32 = 8;

/// Ravia change: a recurring block is kept while it goes unused for twice the frees between its last two uses, and for at
/// least this many.
const MIN_KEEP_FREES: u64 = 64;

/// Ravia change: most memory that empty recurring blocks may hold. As much as upstream's one block can.
const MAX_IDLE_RECURRING: u64 = 64 * 1024 * 1024;

/// Ravia change: how many blocks given back to the device are remembered.
const RELEASED_SIZES: usize = 32;

/// Ravia change: what is known about one block of device memory.
#[derive(Debug)]
struct Chunk {
    id: u64,
    size: u64,
    /// `total_deallocations` when it was last used.
    used: u64,
    /// How many blocks of its size came before it, each soon after the last.
    repeats: u32,
    /// How many frees it may go unused before it is given back, if its size recurs.
    keep_for: u64,
}

impl Chunk {
    /// A small upload must not land in a large block: it would keep all of it allocated.
    fn accepts(&self, size: u64) -> bool {
        self.size <= MAX_IDLE_BLOCK || size >= self.size / 2
    }
}

/// Ravia change: whether to keep the empty chunk `id`: if it is the small chunk used last, or if it recurs, was used recently and
/// fits MAX_IDLE_RECURRING together with the recurring chunks used after it.
fn stays(chunks: &[Chunk], id: u64, now: u64) -> bool {
    let small = chunks.iter().rev().find(|c| c.size <= MAX_IDLE_BLOCK);
    if small.map_or(false, |c| c.id == id) {
        return true;
    }
    let mut total = 0;
    for chunk in chunks.iter().rev().filter(|c| c.repeats >= RECURRING_REPEATS) {
        total += chunk.size;
        if chunk.id == id {
            return now - chunk.used < chunk.keep_for && total <= MAX_IDLE_RECURRING;
        }
    }
    false
}

#[derive(Debug)]
pub(crate) struct FreeListAllocator<M> {
    freelist: FreeList<M>,
    chunk_size: u64,
    final_chunk_size: u64,
    memory_type: u32,
    props: MemoryPropertyFlags,
    atom_mask: u64,

    total_allocations: u64,
    total_deallocations: u64,

    /// Ravia change: the last chunks given back to the device.
    released: Vec<Chunk>,
    /// Ravia change: every live chunk, the most recently used last.
    chunks: Vec<Chunk>,
}

impl<M> Drop for FreeListAllocator<M> {
    fn drop(&mut self) {
        match Ord::cmp(&self.total_allocations, &self.total_deallocations) {
            Ordering::Equal => {}
            Ordering::Greater => {
                report_error_on_drop!("Not all blocks were deallocated")
            }
            Ordering::Less => {
                report_error_on_drop!("More blocks deallocated than allocated")
            }
        }

        if !self.freelist.array.is_empty() {
            report_error_on_drop!(
                "FreeListAllocator has free blocks on drop. Allocator should be cleaned"
            );
        }
    }
}

impl<M> FreeListAllocator<M>
where
    M: MemoryBounds + 'static,
{
    pub fn new(
        starting_chunk_size: u64,
        final_chunk_size: u64,
        memory_type: u32,
        props: MemoryPropertyFlags,
        atom_mask: u64,
    ) -> Self {
        debug_assert_eq!(
            align_down(starting_chunk_size, atom_mask),
            starting_chunk_size
        );

        let starting_chunk_size = min(starting_chunk_size, isize::max_value());

        debug_assert_eq!(align_down(final_chunk_size, atom_mask), final_chunk_size);
        let final_chunk_size = min(final_chunk_size, isize::max_value());

        FreeListAllocator {
            freelist: FreeList::new(),
            chunk_size: starting_chunk_size,
            final_chunk_size,
            memory_type,
            props,
            atom_mask,

            total_allocations: 0,
            total_deallocations: 0,
            released: Vec::new(),
            chunks: Vec::new(),
        }
    }

    #[cfg_attr(feature = "tracing", tracing::instrument(skip(self, device)))]
    pub unsafe fn alloc(
        &mut self,
        device: &impl MemoryDevice<M>,
        size: u64,
        align_mask: u64,
        flags: AllocationFlags,
        heap: &mut Heap,
        allocations_remains: &mut u32,
    ) -> Result<FreeListBlock<M>, AllocationError> {
        debug_assert!(
            self.final_chunk_size >= size,
            "GpuAllocator must not request allocations equal or greater to chunks size"
        );

        let size = align_up(size, self.atom_mask).expect(
            "Any value not greater than final chunk size (which is aligned) has to fit for alignment",
        );

        let align_mask = align_mask | self.atom_mask;

        // Ravia change: a block can be larger than `chunk_size`, so always look.
        let chunks = &self.chunks;
        let allowed = |id| chunks.iter().any(|c| c.id == id && c.accepts(size));
        if let Some(block) = self.freelist.get_block(align_mask, size, allowed) {
            self.total_allocations += 1;
            return Ok(block);
        }

        // New allocation is required.
        // Ravia change: a large request gets a block of its own size and does not enlarge later blocks.
        let new_chunk_size = if size > self.chunk_size {
            size
        } else {
            self.chunk_size
        };

        // Ravia change: with no memory for a new block, use free space in any block, also one that is too large for `size`.
        let new_memory =
            self.allocate_mapped(device, new_chunk_size, flags, heap, allocations_remains);
        let (memory, ptr) = match new_memory {
            Ok(new_memory) => new_memory,
            Err(err) => {
                let block = self.freelist.get_block(align_mask, size, |_| true);
                self.total_allocations += block.is_some() as u64;
                return block.ok_or(err);
            }
        };

        let memory = Arc::new(memory);
        let block =
            self.freelist
                .get_block_from_new_memory(memory, new_chunk_size, ptr, align_mask, size);

        // Ravia change: find out whether this block repeats one that was given back.
        let now = self.total_deallocations;
        let (mut repeats, mut keep_for) = (0, 0);
        if let Some(index) = self
            .released
            .iter()
            .rposition(|c| c.size == new_chunk_size && now - c.used < REPEAT_FREES)
        {
            let last = self.released.remove(index);
            repeats = last.repeats.saturating_add(1);
            keep_for = MIN_KEEP_FREES.max(2 * (now - last.used));
        }
        self.chunks.push(Chunk {
            id: block.chunk,
            size: new_chunk_size,
            used: now,
            repeats,
            keep_for,
        });

        // Ravia change: doubling stops at MAX_IDLE_BLOCK.
        let limit = self.final_chunk_size.min(MAX_IDLE_BLOCK);
        if new_chunk_size == self.chunk_size && self.chunk_size < limit {
            // Double next chunk size
            // Limit to final value.
            self.chunk_size = (self.chunk_size * 2).min(limit);
        }

        self.total_allocations += 1;
        Ok(block)
    }

    /// Ravia change: moved out of `alloc`. Upstream keeps a block that cannot be mapped for lack of memory allocated for good.
    unsafe fn allocate_mapped(
        &self,
        device: &impl MemoryDevice<M>,
        size: u64,
        flags: AllocationFlags,
        heap: &mut Heap,
        allocations_remains: &mut u32,
    ) -> Result<(M, Option<NonNull<u8>>), AllocationError> {
        if *allocations_remains == 0 {
            return Err(AllocationError::TooManyObjects);
        }

        let mut memory = device.allocate_memory(size, self.memory_type, flags)?;

        // Map host visible allocations
        let ptr = if self.host_visible() {
            match device.map_memory(&mut memory, 0, size) {
                Ok(ptr) => Some(ptr),
                Err(err) => {
                    #[cfg(feature = "tracing")]
                    tracing::error!("Failed to map host-visible memory in linear allocator");
                    device.deallocate_memory(memory);

                    return Err(match err {
                        DeviceMapError::OutOfDeviceMemory => AllocationError::OutOfDeviceMemory,
                        DeviceMapError::OutOfHostMemory | DeviceMapError::MapFailed => {
                            AllocationError::OutOfHostMemory
                        }
                    });
                }
            }
        } else {
            None
        };

        *allocations_remains -= 1;
        heap.alloc(size);
        Ok((memory, ptr))
    }

    #[cfg_attr(feature = "tracing", tracing::instrument(skip(self, device)))]
    pub unsafe fn dealloc(
        &mut self,
        device: &impl MemoryDevice<M>,
        block: FreeListBlock<M>,
        heap: &mut Heap,
        allocations_remains: &mut u32,
    ) {
        debug_assert_ne!(block.size, 0);
        let chunk = block.chunk;
        self.freelist.insert_block(block);
        self.total_deallocations += 1;

        // Ravia change: keep one small block, and the recurring ones that were used last.
        let now = self.total_deallocations;
        if let Some(index) = self.chunks.iter().position(|c| c.id == chunk) {
            let mut used = self.chunks.remove(index);
            used.used = now;
            self.chunks.push(used);
        }
        let (chunks, released) = (&mut self.chunks, &mut self.released);
        let keep = |id| {
            let keep = stays(chunks, id, now);
            if let (false, Some(index)) = (keep, chunks.iter().position(|c| c.id == id)) {
                let chunk = chunks.remove(index);
                if released.len() == RELEASED_SIZES {
                    released.remove(0);
                }
                released.push(chunk);
            }
            keep
        };
        if let Some(memory) = self.freelist.drain(keep) {
            memory.for_each(|(memory, size)| {
                device.deallocate_memory(memory);
                *allocations_remains += 1;
                heap.dealloc(size);
            });
        }
    }

    /// Deallocates leftover memory objects.
    /// Should be used before dropping.
    ///
    /// # Safety
    ///
    /// * `device` must be one with `DeviceProperties` that were provided to create this `GpuAllocator` instance
    /// * Same `device` instance must be used for all interactions with one `GpuAllocator` instance
    ///   and memory blocks allocated from it
    #[cfg_attr(feature = "tracing", tracing::instrument(skip(self, device)))]
    pub unsafe fn cleanup(
        &mut self,
        device: &impl MemoryDevice<M>,
        heap: &mut Heap,
        allocations_remains: &mut u32,
    ) {
        let chunks = &mut self.chunks;
        let keep = |id| {
            chunks.retain(|c| c.id != id);
            false
        };
        if let Some(memory) = self.freelist.drain(keep) {
            memory.for_each(|(memory, size)| {
                device.deallocate_memory(memory);
                *allocations_remains += 1;
                heap.dealloc(size);
            });
        }

        #[cfg(feature = "tracing")]
        {
            if self.total_allocations == self.total_deallocations && !self.freelist.array.is_empty()
            {
                tracing::error!(
                    "Some regions were not deallocated on cleanup, although all blocks are free.
                        This is a bug in `FreeBlockAllocator`.
                        See array of free blocks left:
                        {:#?}",
                    self.freelist.array,
                );
            }
        }
    }

    fn host_visible(&self) -> bool {
        self.props.contains(MemoryPropertyFlags::HOST_VISIBLE)
    }
}

fn min<L, R>(l: L, r: R) -> L
where
    R: core::convert::TryInto<L>,
    L: Ord,
{
    match r.try_into() {
        Ok(r) => core::cmp::min(l, r),
        Err(_) => l,
    }
}
