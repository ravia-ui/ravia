//! Rules of the patched `gpu-alloc` copy that `wgpu` uses for Vulkan memory (`native/third_party/gpu-alloc/RAVIA.md`).

use std::borrow::Cow;
use std::cell::{Cell, RefCell};
use std::collections::VecDeque;
use std::ptr::NonNull;

use gpu_alloc::{
    AllocationError, AllocationFlags, Config, DeviceMapError, DeviceProperties, GpuAllocator,
    MappedMemoryRange, MemoryBlock, MemoryDevice, MemoryHeap, MemoryPropertyFlags, MemoryType,
    OutOfMemory, Request, UsageFlags,
};

const KIB: u64 = 1024;
const MIB: u64 = 1024 * KIB;

/// Backs every live block with ordinary memory instead of talking to a GPU.
#[derive(Default)]
struct FakeDevice {
    next: Cell<usize>,
    live: RefCell<Vec<(usize, Vec<u8>)>>,
    allocations: Cell<u32>,
    /// Bytes the device can hand out; no limit if unset.
    capacity: Cell<Option<u64>>,
    /// Makes mapping fail for lack of memory.
    map_fails: Cell<bool>,
}

impl FakeDevice {
    fn live_sizes(&self) -> Vec<u64> {
        let mut sizes: Vec<u64> = self
            .live
            .borrow()
            .iter()
            .map(|(_, memory)| memory.len() as u64)
            .collect();
        sizes.sort_unstable();
        sizes
    }
}

impl MemoryDevice<usize> for FakeDevice {
    unsafe fn allocate_memory(
        &self,
        size: u64,
        _memory_type: u32,
        _flags: AllocationFlags,
    ) -> Result<usize, OutOfMemory> {
        let used: u64 = self.live_sizes().iter().sum();
        if self.capacity.get().is_some_and(|c| used + size > c) {
            return Err(OutOfMemory::OutOfDeviceMemory);
        }
        let id = self.next.get();
        self.next.set(id + 1);
        self.allocations.set(self.allocations.get() + 1);
        let size = usize::try_from(size).expect("test blocks fit in memory");
        self.live.borrow_mut().push((id, vec![0; size]));
        Ok(id)
    }

    unsafe fn deallocate_memory(&self, memory: usize) {
        self.live.borrow_mut().retain(|(id, _)| *id != memory);
    }

    unsafe fn map_memory(
        &self,
        memory: &mut usize,
        offset: u64,
        _size: u64,
    ) -> Result<NonNull<u8>, DeviceMapError> {
        assert_eq!(offset, 0, "the allocator maps whole blocks");
        if self.map_fails.get() {
            return Err(DeviceMapError::OutOfHostMemory);
        }
        // The allocator does pointer arithmetic on this, so it must point at real memory that lives as long as the block.
        let mut live = self.live.borrow_mut();
        let block = live.iter_mut().find(|(id, _)| id == memory);
        let bytes = &mut block.expect("a mapped block is live").1;
        NonNull::new(bytes.as_mut_ptr()).ok_or(DeviceMapError::MapFailed)
    }

    unsafe fn unmap_memory(&self, _memory: &mut usize) {}

    unsafe fn invalidate_memory_ranges(
        &self,
        _ranges: &[MappedMemoryRange<'_, usize>],
    ) -> Result<(), OutOfMemory> {
        Ok(())
    }

    unsafe fn flush_memory_ranges(
        &self,
        _ranges: &[MappedMemoryRange<'_, usize>],
    ) -> Result<(), OutOfMemory> {
        Ok(())
    }
}

/// The values `wgpu-hal` 24 passes for `MemoryHints::MemoryUsage`, on one host-visible memory type like a phone's.
fn allocator() -> GpuAllocator<usize> {
    allocator_with_blocks(4096)
}

/// [`allocator`] on a device that allows only `max_blocks` live blocks.
fn allocator_with_blocks(max_blocks: u32) -> GpuAllocator<usize> {
    GpuAllocator::new(
        Config {
            starting_free_list_chunk: 8 * MIB,
            final_free_list_chunk: 64 * MIB,
            minimal_buddy_size: 1,
            initial_buddy_dedicated_size: 8 * MIB,
            dedicated_threshold: 8 * MIB,
            preferred_dedicated_threshold: MIB,
            transient_dedicated_threshold: 16 * MIB,
        },
        DeviceProperties {
            memory_types: Cow::Owned(vec![MemoryType {
                heap: 0,
                props: MemoryPropertyFlags::DEVICE_LOCAL
                    | MemoryPropertyFlags::HOST_VISIBLE
                    | MemoryPropertyFlags::HOST_COHERENT,
            }]),
            memory_heaps: Cow::Owned(vec![MemoryHeap { size: 8192 * MIB }]),
            max_memory_allocation_count: max_blocks,
            max_memory_allocation_size: u64::MAX,
            non_coherent_atom_size: 64,
            buffer_device_address: false,
        },
    )
}

fn alloc(
    allocator: &mut GpuAllocator<usize>,
    device: &FakeDevice,
    size: u64,
    usage: UsageFlags,
) -> MemoryBlock<usize> {
    try_alloc(allocator, device, size, usage).expect("the fake device has memory left")
}

fn try_alloc(
    allocator: &mut GpuAllocator<usize>,
    device: &FakeDevice,
    size: u64,
    usage: UsageFlags,
) -> Result<MemoryBlock<usize>, AllocationError> {
    let request = Request {
        size,
        align_mask: 255,
        usage,
        memory_types: 1,
    };
    // SAFETY: `FakeDevice` is the only device used with this allocator.
    unsafe { allocator.alloc(device, request) }
}

fn free(allocator: &mut GpuAllocator<usize>, device: &FakeDevice, block: MemoryBlock<usize>) {
    // SAFETY: the block came from this allocator and device.
    unsafe { allocator.dealloc(device, block) };
}

/// Ends a test: with every block freed, cleaning up must return all memory to the device.
fn close(mut allocator: GpuAllocator<usize>, device: &FakeDevice) {
    // SAFETY: `FakeDevice` is the only device used with this allocator.
    unsafe { allocator.cleanup(device) };
    assert!(device.live_sizes().is_empty(), "memory left after cleanup");
}

const UPLOAD: UsageFlags = UsageFlags::UPLOAD.union(UsageFlags::TRANSIENT);
const RESIDENT: UsageFlags = UsageFlags::FAST_DEVICE_ACCESS;

/// Frames after which the blocks of a repeating upload are kept.
const WARM_UP: u32 = 12;

#[test]
fn a_small_page_takes_one_small_block_of_each_kind() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let resident = alloc(&mut allocator, &device, 256 * KIB, RESIDENT);
    let upload = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
    assert_eq!(device.live_sizes(), [MIB, MIB]);
    free(&mut allocator, &device, resident);
    free(&mut allocator, &device, upload);
    close(allocator, &device);
}

#[test]
fn resources_from_one_mib_up_get_their_exact_size() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let texture = alloc(&mut allocator, &device, 5 * MIB + 4 * KIB, RESIDENT);
    assert_eq!(device.live_sizes(), [5 * MIB + 4 * KIB]);
    free(&mut allocator, &device, texture);
    assert!(device.live_sizes().is_empty());
    close(allocator, &device);
}

/// Uploads as small as a frame's uniforms, each freed before the next.
fn small_uploads(allocator: &mut GpuAllocator<usize>, device: &FakeDevice, count: u32) {
    for _ in 0..count {
        let block = alloc(allocator, device, 4 * KIB, UPLOAD);
        free(allocator, device, block);
    }
}

#[test]
fn a_one_off_large_upload_gives_its_block_back_at_once() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let large = alloc(&mut allocator, &device, 12 * MIB, UPLOAD);
    assert_eq!(device.live_sizes(), [12 * MIB]);
    free(&mut allocator, &device, large);
    assert!(device.live_sizes().is_empty());
    small_uploads(&mut allocator, &device, 1);
    assert_eq!(device.live_sizes(), [MIB]);
    close(allocator, &device);
}

/// Seen on a phone: a page that loads several textures of one size and then draws little.
#[test]
fn loading_a_page_leaves_no_large_block_behind() {
    for in_flight in 1..=3 {
        let (mut allocator, device) = (allocator(), FakeDevice::default());
        let mut pending = VecDeque::new();
        for frame in 0..14 {
            let size = if frame < 4 { 12 * MIB } else { 4 * KIB };
            pending.push_back(alloc(&mut allocator, &device, size, UPLOAD));
            if pending.len() == in_flight {
                free(&mut allocator, &device, pending.pop_front().unwrap());
            }
        }
        assert_eq!(device.live_sizes(), [MIB], "{in_flight} in flight");
        for block in pending {
            free(&mut allocator, &device, block);
        }
        close(allocator, &device);
    }
}

#[test]
fn a_streamed_texture_keeps_its_block_until_streaming_stops() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    for _ in 0..100 {
        let frame = alloc(&mut allocator, &device, 9 * MIB, UPLOAD);
        free(&mut allocator, &device, frame);
        small_uploads(&mut allocator, &device, 1);
    }
    assert_eq!(device.live_sizes(), [MIB, 9 * MIB]);
    small_uploads(&mut allocator, &device, 70);
    assert_eq!(device.live_sizes(), [MIB]);
    close(allocator, &device);
}

#[test]
fn small_uploads_do_not_hold_on_to_a_large_block() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    for _ in 0..WARM_UP {
        let texture = alloc(&mut allocator, &device, 9 * MIB, UPLOAD);
        free(&mut allocator, &device, texture);
    }
    assert_eq!(device.live_sizes(), [9 * MIB]);
    // Two frames in flight: there is always a small upload the GPU still uses.
    let mut pending = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
    for _ in 0..1100 {
        let next = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
        free(
            &mut allocator,
            &device,
            std::mem::replace(&mut pending, next),
        );
    }
    assert_eq!(device.live_sizes(), [MIB]);
    free(&mut allocator, &device, pending);
    close(allocator, &device);
}

#[test]
fn one_small_block_is_left_when_uploads_shrink() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let blocks: Vec<_> = (0..20)
        .map(|_| alloc(&mut allocator, &device, 900 * KIB, UPLOAD))
        .collect();
    let mut pending = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
    for block in blocks {
        free(&mut allocator, &device, block);
    }
    for _ in 0..1100 {
        let next = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
        free(
            &mut allocator,
            &device,
            std::mem::replace(&mut pending, next),
        );
    }
    assert_eq!(device.live_sizes().len(), 1);
    free(&mut allocator, &device, pending);
    close(allocator, &device);
}

#[test]
fn a_new_texture_size_replaces_the_blocks_of_the_old_one() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let mut play = |uploads: &[u64], count: u32| {
        let before = device.allocations.get();
        for _ in 0..count {
            let frame: Vec<_> = uploads
                .iter()
                .map(|size| alloc(&mut allocator, &device, *size, UPLOAD))
                .collect();
            for block in frame {
                free(&mut allocator, &device, block);
            }
        }
        device.allocations.get() - before
    };
    play(&[12 * MIB; 5], WARM_UP);
    play(&[13 * MIB, 4 * KIB], WARM_UP);
    assert_eq!(play(&[13 * MIB, 4 * KIB], 50), 0);
    assert!(device.live_sizes().contains(&(13 * MIB)));
    assert!(device.live_sizes().iter().sum::<u64>() <= 68 * MIB);
    close(allocator, &device);
}

#[test]
fn empty_recurring_blocks_stay_within_their_limit() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    for _ in 0..WARM_UP {
        let frame: Vec<_> = (0..8)
            .map(|_| alloc(&mut allocator, &device, 12 * MIB, UPLOAD))
            .collect();
        for block in frame {
            free(&mut allocator, &device, block);
        }
    }
    assert_eq!(device.live_sizes(), [12 * MIB; 5]);
    close(allocator, &device);
}

#[test]
fn block_doubling_stops_at_four_mib() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let blocks: Vec<_> = (0..40)
        .map(|_| alloc(&mut allocator, &device, 900 * KIB, UPLOAD))
        .collect();
    assert_eq!(device.live_sizes().last(), Some(&(4 * MIB)));
    for block in blocks {
        free(&mut allocator, &device, block);
    }
    assert!(device.live_sizes().iter().sum::<u64>() <= 4 * MIB);
    close(allocator, &device);
}

#[test]
fn steady_uploads_reuse_one_block() {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    for _ in 0..100 {
        let frame = alloc(&mut allocator, &device, 600 * KIB, UPLOAD);
        free(&mut allocator, &device, frame);
    }
    assert_eq!(device.allocations.get(), 1);
    close(allocator, &device);
}

/// Plays `count` identical frames, each making `uploads` in order. The GPU returns a frame's uploads, oldest first, once
/// `in_flight` frames are pending. Reports how many blocks were allocated in the first and in the second half.
fn play(uploads: &[u64], in_flight: usize, count: u32) -> (u32, u32) {
    let (mut allocator, device) = (allocator(), FakeDevice::default());
    let (mut pending, mut half) = (VecDeque::new(), 0);
    for frame in 0..count {
        if frame == count / 2 {
            half = device.allocations.get();
        }
        let blocks: Vec<_> = uploads
            .iter()
            .map(|size| alloc(&mut allocator, &device, *size, UPLOAD))
            .collect();
        pending.push_back(blocks);
        if pending.len() == in_flight {
            for block in pending.pop_front().into_iter().flatten() {
                free(&mut allocator, &device, block);
            }
        }
    }
    for block in pending.into_iter().flatten() {
        free(&mut allocator, &device, block);
    }
    let total = device.allocations.get();
    close(allocator, &device);
    (half, total - half)
}

#[test]
fn repeating_frames_stop_allocating() {
    let uniform = 4 * KIB;
    let mut texture_then_writes = vec![9 * MIB];
    texture_then_writes.extend([uniform; 40]);
    let mut writes_then_texture = vec![uniform; 40];
    writes_then_texture.push(9 * MIB);
    let mut texture_then_many_writes = vec![9 * MIB];
    texture_then_many_writes.extend(vec![uniform; 3000]);
    let sequences: [(&str, Vec<u64>); 9] = [
        ("texture, uniform", vec![9 * MIB, uniform]),
        ("uniform, texture", vec![uniform, 9 * MIB]),
        ("texture, 40 writes", texture_then_writes),
        ("40 writes, texture", writes_then_texture),
        ("texture, 3,000 writes", texture_then_many_writes),
        // Y, UV and uniform of one NV12 frame.
        ("1440p video", vec![2560 * 1440, 2560 * 720, uniform]),
        ("4K video", vec![3840 * 2160, 3840 * 1080, uniform]),
        ("two textures", vec![9 * MIB, 5 * MIB, uniform]),
        ("three small textures", vec![3 * MIB, 3 * MIB, 3 * MIB]),
    ];
    let mut wrong = Vec::new();
    for (name, uploads) in &sequences {
        for in_flight in 1..=3 {
            let (warm_up, steady) = play(uploads, in_flight, 160);
            if steady != 0 || warm_up > 100 {
                wrong.push(format!(
                    "{name}, {in_flight} in flight: {warm_up} then {steady}"
                ));
            }
        }
    }
    assert!(wrong.is_empty(), "{wrong:#?}");
}

/// A device that has no room for a second block: by count, or by size.
fn full_after_one_block(by_count: bool) -> (GpuAllocator<usize>, FakeDevice) {
    let device = FakeDevice::default();
    if by_count {
        return (allocator_with_blocks(1), device);
    }
    device.capacity.set(Some(9 * MIB));
    (allocator(), device)
}

#[test]
fn a_full_device_serves_small_uploads_from_a_large_block() {
    for by_count in [true, false] {
        let (mut allocator, device) = full_after_one_block(by_count);
        for _ in 0..WARM_UP {
            let texture = alloc(&mut allocator, &device, 9 * MIB, UPLOAD);
            free(&mut allocator, &device, texture);
        }
        // Half of the block is in use, so it cannot be given back to make room.
        let texture = alloc(&mut allocator, &device, 5 * MIB, UPLOAD);
        let uniform = alloc(&mut allocator, &device, 4 * KIB, UPLOAD);
        assert_eq!(device.live_sizes(), [9 * MIB]);
        free(&mut allocator, &device, texture);
        free(&mut allocator, &device, uniform);
        close(allocator, &device);
    }
}

#[test]
fn a_full_device_gets_empty_blocks_back_before_an_allocation_fails() {
    for usage in [UPLOAD, RESIDENT] {
        for by_count in [true, false] {
            let (mut allocator, device) = full_after_one_block(by_count);
            for _ in 0..WARM_UP {
                let texture = alloc(&mut allocator, &device, 7 * MIB, UPLOAD);
                free(&mut allocator, &device, texture);
            }
            assert_eq!(device.live_sizes(), [7 * MIB]);
            let larger = alloc(&mut allocator, &device, 8 * MIB, usage);
            assert_eq!(device.live_sizes(), [8 * MIB]);
            assert!(try_alloc(&mut allocator, &device, 8 * MIB, usage).is_err());
            free(&mut allocator, &device, larger);
            close(allocator, &device);
        }
    }
}

#[test]
fn a_block_that_cannot_be_mapped_is_given_back() {
    for usage in [UPLOAD, RESIDENT] {
        let (mut allocator, device) = (allocator(), FakeDevice::default());
        device.map_fails.set(true);
        assert!(try_alloc(&mut allocator, &device, 4 * KIB, usage).is_err());
        assert!(device.live_sizes().is_empty());
        close(allocator, &device);
    }
}
