use ravia_frame::abi::RaviaStatus;
use wgpu::SurfaceError;

pub(super) fn acquire<T>(
    mut get: impl FnMut() -> Result<T, SurfaceError>,
    configure: impl FnOnce(),
) -> Result<T, RaviaStatus> {
    match get() {
        Ok(texture) => Ok(texture),
        Err(SurfaceError::Timeout) => Err(RaviaStatus::SurfaceTimeout),
        Err(SurfaceError::Lost | SurfaceError::Outdated) => {
            configure();
            get().map_err(|error| match error {
                SurfaceError::Timeout => RaviaStatus::SurfaceTimeout,
                _ => RaviaStatus::SurfaceLost,
            })
        }
        Err(_) => Err(RaviaStatus::RenderFailed),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::Cell;
    use wgpu::SurfaceError::{Lost, Other, OutOfMemory, Outdated, Timeout};

    #[test]
    fn acquisition_preserves_status_and_order() {
        assert_eq!(RaviaStatus::SurfaceTimeout as u32, 17);
        for (first, second, expected) in [
            (Ok(8), None, Ok(8)),
            (Err(Timeout), None, Err(RaviaStatus::SurfaceTimeout)),
            (Err(OutOfMemory), None, Err(RaviaStatus::RenderFailed)),
            (Err(Other), None, Err(RaviaStatus::RenderFailed)),
            (Err(Lost), Some(Ok(9)), Ok(9)),
            (Err(Outdated), Some(Ok(7)), Ok(7)),
            (
                Err(Lost),
                Some(Err(Timeout)),
                Err(RaviaStatus::SurfaceTimeout),
            ),
            (
                Err(Outdated),
                Some(Err(Timeout)),
                Err(RaviaStatus::SurfaceTimeout),
            ),
            (
                Err(Lost),
                Some(Err(OutOfMemory)),
                Err(RaviaStatus::SurfaceLost),
            ),
            (
                Err(Outdated),
                Some(Err(Lost)),
                Err(RaviaStatus::SurfaceLost),
            ),
            (
                Err(Lost),
                Some(Err(Outdated)),
                Err(RaviaStatus::SurfaceLost),
            ),
            (Err(Lost), Some(Err(Other)), Err(RaviaStatus::SurfaceLost)),
        ] {
            let steps = Cell::new(0);
            let expected_steps = if second.is_some() { 3 } else { 1 };
            let mut script = std::iter::once(first).chain(second);
            let result = acquire(
                || {
                    assert!(matches!(steps.get(), 0 | 2));
                    steps.set(steps.get() + 1);
                    script.next().expect("unexpected acquisition")
                },
                || assert_eq!(steps.replace(2), 1),
            );
            assert_eq!(steps.get(), expected_steps);
            assert_eq!(result, expected);
            let mapped = match result.map(drop) {
                Ok(()) => RaviaStatus::Ok,
                Err(status) => status,
            };
            assert_eq!(mapped, expected.err().unwrap_or(RaviaStatus::Ok));
        }
    }
}
