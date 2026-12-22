# Why this copy exists

This is [`gpu-alloc` 0.6.2](https://github.com/zakarumych/gpu-alloc) (MIT OR Apache-2.0), used here under Apache-2.0. `wgpu-hal` 24 uses it to
hand out Vulkan memory on Android and Linux. `native/Cargo.toml` swaps it in with `[patch.crates-io]`.

`wgpu` has no setting for what we need. `MemoryHints::Manual` only makes the first blocks smaller, and it raises the size
from which a texture gets its own allocation from 8 to 32 MiB. The copy changes seven things; search for `Ravia change`:

| Upstream, with `MemoryHints::MemoryUsage` | Here |
|---|---|
| First block of each kind is 8 MiB | 1 MiB |
| Textures and buffers under 8 MiB are rounded up to a power of two inside a block twice that size | From 1 MiB up, each gets its exact size |
| Upload blocks double up to 64 MiB, and the last one is never freed | Doubling stops at 4 MiB. The block of at most 4 MiB that was used last is kept. Others are freed once empty, unless their size keeps coming back |
| An upload takes the newest free space it fits in | The smallest, and never one in a block above 4 MiB and twice its own size, unless the device has no memory for a new one |
| Running out of memory is an error at once | Empty upload blocks are given back first, and the allocation is tried once more |
| A resource with its own block ignores the driver's limit on the number of blocks | It respects it |
| A block that cannot be mapped for lack of memory is never freed | It is freed |

"Keeps coming back" means that blocks of the same size were allocated 9 times, each within 16,384 frees of the last use of the one
before. Such a block is kept until it goes unused for twice that gap, and for at least 64 frees. At most 64 MiB of them are kept, the
most recently used first. So images uploaded while a page loads leave nothing behind, and a video or streamed texture stops
allocating GPU memory after its first frames, also when its size changes.

`native/ravia_native/src/tests_gpu_alloc.rs` tests these rules. Remove this copy when `wgpu` is upgraded to a version that no longer
uses `gpu-alloc`, and measure Android memory again.
