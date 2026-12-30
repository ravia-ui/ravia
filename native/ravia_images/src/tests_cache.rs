//! Exercise the renderer handoff with only a pending-ID scratch buffer.

use ravia_frame::abi::{RaviaImageHandle, RaviaStatus};

use crate::image_cache::ImageStagingStore;
use crate::image_decode::{RaviaDecodedImage, MAX_IMAGE_DIMENSION};

fn frame() -> RaviaDecodedImage {
    RaviaDecodedImage {
        natural_width: 12,
        natural_height: 6,
        decoded_width: 2,
        decoded_height: 1,
        rgba8: vec![255; 8],
    }
}

#[test]
fn cancelled_upload_releases_bytes_and_reports_destruction_once() {
    let mut store = ImageStagingStore::default();
    let cancelled = store.stage(frame());
    let retained = store.stage_raw_rgba8(&[4; 4], 1, 1).unwrap();
    store.release(cancelled);
    store.release(cancelled);
    store.release(RaviaImageHandle::NONE);
    assert_eq!(store.entry_count(), 1);
    assert_eq!(store.natural_dimensions(cancelled), None);
    assert!(store.get_mut(cancelled.id).is_none());

    let mut ids = Vec::new();
    store.take_pending_uploads(&mut ids);
    ids.retain(|&id| store.get_mut(id).is_some());
    assert_eq!(ids, [retained.id]);
    let mut released = Vec::new();
    store.take_released_handles(&mut released);
    assert_eq!(released, [cancelled]);
    store.take_released_handles(&mut released);
    assert!(released.is_empty());
    assert_eq!(store.drain_evicted(&mut [RaviaImageHandle::NONE]), 0);
    assert_eq!(store.drain_failed(&mut [RaviaImageHandle::NONE]), 0);
}

#[test]
fn stale_callbacks_and_updates_cannot_mutate_another_generation() {
    let mut store = ImageStagingStore::new();
    let live = store.stage_standalone(frame());
    let stale = RaviaImageHandle {
        generation: live.generation + 1,
        ..live
    };
    for invalid in [RaviaImageHandle::NONE, stale] {
        assert_eq!(store.natural_dimensions(invalid), None);
        assert_eq!(
            store.update_rgba8(invalid, &[0; 4], 1, 1),
            Err(RaviaStatus::InvalidHandle)
        );
        store.release(invalid);
        store.record_evicted(invalid);
        store.record_failed(invalid);
    }
    assert_eq!(store.natural_dimensions(live), Some((12, 6)));
    assert!(!store.is_failed(live));
    assert_eq!(
        store.get_mut(live.id).unwrap().pending_rgba8.as_deref(),
        Some([255; 8].as_slice())
    );
}

#[test]
fn purge_and_permanent_failure_are_deduplicated_and_drained_in_order() {
    let mut store = ImageStagingStore::new();
    let first = store.stage(frame());
    let second = store.stage(frame());
    let failed = store.stage_standalone(frame());
    for handle in [first, failed, second, first] {
        store.record_evicted(handle);
    }
    store.record_failed(failed);
    store.record_failed(failed);
    assert!(store.is_failed(failed));
    assert_eq!(store.entry_count(), 0);
    assert_eq!(store.drain_failed(&mut []), 0);
    assert_eq!(store.drain_evicted(&mut []), 0);
    let mut slot = [RaviaImageHandle::NONE];
    for expected in [first, second] {
        assert_eq!(store.drain_evicted(&mut slot), 1);
        assert_eq!(slot, [expected]);
    }
    assert_eq!(store.drain_evicted(&mut slot), 0);
    assert_eq!(store.drain_failed(&mut slot), 1);
    assert_eq!(slot, [failed]);
    assert!(!store.is_failed(failed));
    assert_eq!(store.drain_failed(&mut slot), 0);
    assert_eq!(
        store.update_rgba8(failed, &[0; 4], 1, 1),
        Err(RaviaStatus::InvalidHandle)
    );
}

#[test]
fn animation_coalesces_updates_reuses_capacity_and_keeps_intrinsic_size() {
    let mut store = ImageStagingStore::new();
    let handle = store.stage_standalone(frame());
    let mut ids = Vec::new();
    store.take_pending_uploads(&mut ids);
    assert_eq!(ids, [handle.id]);
    let entry = store.get_mut(handle.id).unwrap();
    entry.has_pending_upload = false;
    let backing = entry.pending_rgba8.as_ref().unwrap().as_ptr();
    for color in [3, 5] {
        store.update_rgba8(handle, &[color; 4], 1, 1).unwrap();
    }
    store.take_pending_uploads(&mut ids);
    assert_eq!(ids, [handle.id]);
    assert_eq!(store.natural_dimensions(handle), Some((12, 6)));
    let entry = store.get_mut(handle.id).unwrap();
    assert!(entry.has_pending_upload);
    assert_eq!((entry.decoded_width, entry.decoded_height), (1, 1));
    assert_eq!((entry.physical_width, entry.physical_height), (1, 1));
    let bytes = entry.pending_rgba8.take().unwrap();
    assert_eq!(bytes.as_ptr(), backing);
    assert_eq!(bytes, [5; 4]);

    // Refill when the previous consumer took ownership of the last buffer.
    store.update_rgba8(handle, &[6; 8], 2, 1).unwrap();
    assert_eq!(
        store
            .get_mut(handle.id)
            .unwrap()
            .pending_rgba8
            .take()
            .unwrap(),
        [6; 8]
    );
}

#[test]
fn rejected_lengths_formats_and_sizes_leave_staging_unchanged() {
    let mut store = ImageStagingStore::new();
    let ordinary = store.stage(frame());
    let animated = store.stage_standalone(frame());
    assert_eq!(
        store.update_rgba8(ordinary, &[1; 8], 2, 1),
        Err(RaviaStatus::InvalidArgument)
    );
    for (width, status) in [
        (0, RaviaStatus::ImageDecodeFailed),
        (2, RaviaStatus::InvalidArgument),
        (MAX_IMAGE_DIMENSION + 1, RaviaStatus::ImageTooLarge),
    ] {
        assert_eq!(store.stage_raw_rgba8(&[1; 4], width, 1), Err(status));
        assert_eq!(store.update_rgba8(animated, &[1; 4], width, 1), Err(status));
    }
    assert_eq!(store.entry_count(), 2);
    assert_eq!(
        store
            .get_mut(animated.id)
            .unwrap()
            .pending_rgba8
            .take()
            .unwrap(),
        [255; 8]
    );
}
