//! Bounded multi-adapter `wgpu` enumeration, deterministic priority ordering, and structured
//! selection report population (`M14` Wave 7B, Closed Decision `A7b-4`).

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_m14::{
    RaviaAdapterAttemptInfo, RaviaGpuSelectionReport, ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
    ADAPTER_ATTEMPT_FLAG_SUCCEEDED, FAILURE_STAGE_ADAPTER_ENUMERATION, FAILURE_STAGE_NONE,
    FAILURE_STAGE_SURFACE_CREATION, RENDERER_BACKEND_HARDWARE_GPU,
    RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU, RENDERER_BACKEND_UNKNOWN,
    SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER, SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};

/// Hard upper bound on adapter creation probes per startup call (`0` same-adapter retries).
pub const MAX_ADAPTER_ATTEMPTS: usize = 8;

/// Numeric `wgpu::DeviceType::Other` ABI code.
pub const WGPU_DEVICE_TYPE_OTHER: u32 = 0;
/// Numeric `wgpu::DeviceType::IntegratedGpu` ABI code.
pub const WGPU_DEVICE_TYPE_INTEGRATED_GPU: u32 = 1;
/// Numeric `wgpu::DeviceType::DiscreteGpu` ABI code.
pub const WGPU_DEVICE_TYPE_DISCRETE_GPU: u32 = 2;
/// Numeric `wgpu::DeviceType::VirtualGpu` ABI code.
pub const WGPU_DEVICE_TYPE_VIRTUAL_GPU: u32 = 3;
/// Numeric `wgpu::DeviceType::Cpu` ABI code.
pub const WGPU_DEVICE_TYPE_CPU: u32 = 4;

/// Bounded native selection report plus up to [`MAX_ADAPTER_ATTEMPTS`] recorded attempt entries.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct SelectionOutcome {
    /// Summary selection report (`attempt_count` reflects `recorded_count` before caller truncation).
    pub report: RaviaGpuSelectionReport,
    /// Fixed-size array of per-attempt telemetry (`0` heap allocations).
    pub attempts: [RaviaAdapterAttemptInfo; MAX_ADAPTER_ATTEMPTS],
    /// Number of valid entries in [`Self::attempts`] (`0..=MAX_ADAPTER_ATTEMPTS`).
    pub recorded_count: usize,
}

impl Default for SelectionOutcome {
    fn default() -> Self {
        Self {
            report: RaviaGpuSelectionReport::default(),
            attempts: [RaviaAdapterAttemptInfo::default(); MAX_ADAPTER_ATTEMPTS],
            recorded_count: 0,
        }
    }
}

/// Lightweight, testable adapter metadata decoupled from live `wgpu::Adapter` handles.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AdapterCandidateMeta {
    /// Numeric `wgpu::DeviceType` code (`0=Other`, `1=IntegratedGpu`, `2=DiscreteGpu`,
    /// `3=VirtualGpu`, `4=Cpu`).
    pub wgpu_device_type: u32,
    /// Adapter PCI vendor ID (`0` when unavailable).
    pub vendor_id: u32,
    /// Adapter PCI device ID (`0` when unavailable).
    pub device_id: u32,
    /// `true` when `wgpu::DeviceType::Cpu`.
    pub is_cpu: bool,
}

/// Maps `wgpu::DeviceType` to Ravia's stable numeric ABI code.
#[must_use]
pub const fn wgpu_device_type_code(device_type: wgpu::DeviceType) -> u32 {
    match device_type {
        wgpu::DeviceType::Other => WGPU_DEVICE_TYPE_OTHER,
        wgpu::DeviceType::IntegratedGpu => WGPU_DEVICE_TYPE_INTEGRATED_GPU,
        wgpu::DeviceType::DiscreteGpu => WGPU_DEVICE_TYPE_DISCRETE_GPU,
        wgpu::DeviceType::VirtualGpu => WGPU_DEVICE_TYPE_VIRTUAL_GPU,
        wgpu::DeviceType::Cpu => WGPU_DEVICE_TYPE_CPU,
    }
}

#[inline]
const fn hardware_sort_priority(wgpu_device_type: u32) -> u8 {
    match wgpu_device_type {
        WGPU_DEVICE_TYPE_INTEGRATED_GPU => 0,
        WGPU_DEVICE_TYPE_DISCRETE_GPU => 1,
        WGPU_DEVICE_TYPE_VIRTUAL_GPU => 2,
        WGPU_DEVICE_TYPE_OTHER => 3,
        _ => 4,
    }
}

/// Constructs a single-attempt failure [`SelectionOutcome`] (e.g., pre-instance surface/dimension
/// validation or zero matching adapters).
#[must_use]
pub fn single_failure_outcome(
    backend_kind: u32,
    failure_stage: u32,
    status: RaviaStatus,
    wgpu_device_type: u32,
    flags: u32,
) -> SelectionOutcome {
    let mut outcome = SelectionOutcome::default();
    outcome.attempts[0] = RaviaAdapterAttemptInfo {
        attempt_index: 0,
        backend_kind,
        failure_stage,
        status: status as u32,
        wgpu_device_type,
        vendor_id: 0,
        device_id: 0,
        flags,
    };
    outcome.recorded_count = 1;
    outcome.report = RaviaGpuSelectionReport {
        selected_backend_kind: RENDERER_BACKEND_UNKNOWN,
        failure_stage,
        attempt_count: 1,
        selected_wgpu_device_type: 0,
        selected_vendor_id: 0,
        selected_device_id: 0,
    };
    outcome
}

fn empty_candidates_outcome(
    force_sw: bool,
    surface_rejected_all: bool,
) -> (RaviaStatus, SelectionOutcome) {
    let stage = if surface_rejected_all {
        FAILURE_STAGE_SURFACE_CREATION
    } else {
        FAILURE_STAGE_ADAPTER_ENUMERATION
    };
    if force_sw {
        let status = if surface_rejected_all {
            RaviaStatus::GpuInitFailed
        } else {
            RaviaStatus::Unsupported
        };
        return (
            status,
            single_failure_outcome(
                RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU,
                stage,
                status,
                WGPU_DEVICE_TYPE_CPU,
                ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
            ),
        );
    }
    (
        RaviaStatus::GpuInitFailed,
        single_failure_outcome(
            RENDERER_BACKEND_HARDWARE_GPU,
            stage,
            RaviaStatus::GpuInitFailed,
            WGPU_DEVICE_TYPE_OTHER,
            0,
        ),
    )
}

/// Selects and initializes an adapter from `candidates` using deterministic priority order,
/// bounded strictly to [`MAX_ADAPTER_ATTEMPTS`] probes with zero same-adapter retries.
///
/// Priority rules:
/// - `ForceSystemSoftwareAdapter`: only `is_cpu == true` candidates (`(vendor_id, device_id, idx)`).
///   Empty set yields `RaviaStatus::Unsupported` (or `GpuInitFailed` / `SurfaceCreation` when
///   `surface_rejected_all` is true).
/// - `DisallowSystemSoftwareAdapter`: only `is_cpu == false` candidates (`IntegratedGpu ->
///   DiscreteGpu -> VirtualGpu -> Other`, tie-broken by `(vendor_id, device_id, idx)`).
/// - Default (`flags == 0`): hardware candidates in priority order followed by `Cpu` candidates.
pub fn select_adapter_bounded<T, F>(
    candidates: &[AdapterCandidateMeta],
    flags: u32,
    surface_rejected_all: bool,
    mut try_create: F,
) -> (Result<T, RaviaStatus>, SelectionOutcome)
where
    F: FnMut(usize, &AdapterCandidateMeta) -> Result<T, (u32, RaviaStatus)>,
{
    let force_sw = (flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0;
    let disallow_sw = (flags & SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER) != 0;

    let mut ordered: Vec<usize> = candidates
        .iter()
        .enumerate()
        .filter_map(|(idx, meta)| {
            if (force_sw && !meta.is_cpu) || (disallow_sw && meta.is_cpu) {
                None
            } else {
                Some(idx)
            }
        })
        .collect();

    ordered.sort_by_key(|&idx| {
        let m = candidates[idx];
        let tier = u8::from(m.is_cpu);
        let hw_prio = if m.is_cpu {
            0
        } else {
            hardware_sort_priority(m.wgpu_device_type)
        };
        (tier, hw_prio, m.vendor_id, m.device_id, idx)
    });

    if ordered.is_empty() {
        let (status, outcome) = empty_candidates_outcome(force_sw, surface_rejected_all);
        return (Err(status), outcome);
    }

    let mut outcome = SelectionOutcome::default();
    let mut last_stage = FAILURE_STAGE_ADAPTER_ENUMERATION;
    let mut last_status = RaviaStatus::GpuInitFailed;

    for &cand_idx in ordered.iter().take(MAX_ADAPTER_ATTEMPTS) {
        let meta = candidates[cand_idx];
        let attempt_slot = outcome.recorded_count;
        let backend_kind = if meta.is_cpu {
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        } else {
            RENDERER_BACKEND_HARDWARE_GPU
        };
        let base_flags = if meta.is_cpu {
            ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER
        } else {
            0
        };

        match try_create(cand_idx, &meta) {
            Ok(value) => {
                outcome.attempts[attempt_slot] = RaviaAdapterAttemptInfo {
                    attempt_index: attempt_slot as u32,
                    backend_kind,
                    failure_stage: FAILURE_STAGE_NONE,
                    status: RaviaStatus::Ok as u32,
                    wgpu_device_type: meta.wgpu_device_type,
                    vendor_id: meta.vendor_id,
                    device_id: meta.device_id,
                    flags: base_flags | ADAPTER_ATTEMPT_FLAG_SUCCEEDED,
                };
                outcome.recorded_count = attempt_slot + 1;
                outcome.report = RaviaGpuSelectionReport {
                    selected_backend_kind: backend_kind,
                    failure_stage: FAILURE_STAGE_NONE,
                    attempt_count: outcome.recorded_count as u32,
                    selected_wgpu_device_type: meta.wgpu_device_type,
                    selected_vendor_id: meta.vendor_id,
                    selected_device_id: meta.device_id,
                };
                return (Ok(value), outcome);
            }
            Err((stage, status)) => {
                outcome.attempts[attempt_slot] = RaviaAdapterAttemptInfo {
                    attempt_index: attempt_slot as u32,
                    backend_kind,
                    failure_stage: stage,
                    status: status as u32,
                    wgpu_device_type: meta.wgpu_device_type,
                    vendor_id: meta.vendor_id,
                    device_id: meta.device_id,
                    flags: base_flags,
                };
                outcome.recorded_count = attempt_slot + 1;
                last_stage = stage;
                last_status = status;
            }
        }
    }

    outcome.report = RaviaGpuSelectionReport {
        selected_backend_kind: RENDERER_BACKEND_UNKNOWN,
        failure_stage: last_stage,
        attempt_count: outcome.recorded_count as u32,
        selected_wgpu_device_type: 0,
        selected_vendor_id: 0,
        selected_device_id: 0,
    };
    (Err(last_status), outcome)
}

/// Enumerates live `wgpu` adapters compatible with `backends`, optional `surface`, and `flags`.
///
/// Returns `(candidates, surface_rejected_all)`:
/// - `surface_rejected_all` is `true` when at least one flag-eligible adapter was enumerated but
///   every eligible adapter returned `false` for `adapter.is_surface_supported(surface)`.
/// - When [`SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER`] yields `0` `Cpu` adapters during
///   enumeration, probes `instance.request_adapter(force_fallback_adapter: true)` and accepts it
///   **only if** `info.device_type == wgpu::DeviceType::Cpu`.
#[must_use]
pub fn enumerate_wgpu_candidates(
    instance: &wgpu::Instance,
    backends: wgpu::Backends,
    surface: Option<&wgpu::Surface<'_>>,
    flags: u32,
) -> (Vec<(wgpu::Adapter, AdapterCandidateMeta)>, bool) {
    let force_sw = (flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0;
    let disallow_sw = (flags & SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER) != 0;

    let mut eligible = Vec::new();
    let mut any_flag_eligible_before_surface = false;

    for adapter in instance.enumerate_adapters(backends) {
        let info = adapter.get_info();
        let is_cpu = info.device_type == wgpu::DeviceType::Cpu;
        if (force_sw && !is_cpu) || (disallow_sw && is_cpu) {
            continue;
        }
        any_flag_eligible_before_surface = true;
        if let Some(surf) = surface {
            if !adapter.is_surface_supported(surf) {
                continue;
            }
        }
        let meta = AdapterCandidateMeta {
            wgpu_device_type: wgpu_device_type_code(info.device_type),
            vendor_id: info.vendor,
            device_id: info.device,
            is_cpu,
        };
        eligible.push((adapter, meta));
    }

    if force_sw && eligible.is_empty() && !any_flag_eligible_before_surface {
        if let Some(adapter) =
            pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
                power_preference: wgpu::PowerPreference::LowPower,
                compatible_surface: surface,
                force_fallback_adapter: true,
            }))
        {
            let info = adapter.get_info();
            if info.device_type == wgpu::DeviceType::Cpu {
                any_flag_eligible_before_surface = true;
                let supported = surface.is_none_or(|surf| adapter.is_surface_supported(surf));
                if supported {
                    let meta = AdapterCandidateMeta {
                        wgpu_device_type: WGPU_DEVICE_TYPE_CPU,
                        vendor_id: info.vendor,
                        device_id: info.device,
                        is_cpu: true,
                    };
                    eligible.push((adapter, meta));
                }
            }
        }
    }

    let surface_rejected_all =
        surface.is_some() && eligible.is_empty() && any_flag_eligible_before_surface;
    (eligible, surface_rejected_all)
}

/// Copies up to `attempts_cap` recorded [`RaviaAdapterAttemptInfo`] entries into `attempts_out`
/// and populates `out_report` (when non-null) with `attempt_count = written`.
///
/// # Safety
/// Caller must ensure:
/// - When `attempts_cap > 0`, `attempts_out` is non-null, aligned, and points to at least
///   `attempts_cap` writable [`RaviaAdapterAttemptInfo`] slots.
/// - When `out_report` is non-null, it is aligned and points to a writable
///   [`RaviaGpuSelectionReport`].
pub unsafe fn write_selection_report(
    attempts_out: *mut RaviaAdapterAttemptInfo,
    attempts_cap: u32,
    out_report: *mut RaviaGpuSelectionReport,
    outcome: &SelectionOutcome,
) {
    let written = if attempts_cap > 0 && !attempts_out.is_null() {
        let count = outcome.recorded_count.min(attempts_cap as usize);
        if count > 0 {
            // SAFETY: Caller verified `attempts_out` has capacity >= `attempts_cap >= count`.
            unsafe {
                std::ptr::copy_nonoverlapping(outcome.attempts.as_ptr(), attempts_out, count);
            }
        }
        count as u32
    } else {
        0
    };

    if !out_report.is_null() {
        let mut report = outcome.report;
        report.attempt_count = written;
        // SAFETY: Caller verified `out_report` is non-null and aligned.
        unsafe {
            *out_report = report;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ravia_frame::abi_m14::FAILURE_STAGE_DEVICE_CREATION;

    fn meta(device_type: u32, vendor: u32, device: u32) -> AdapterCandidateMeta {
        AdapterCandidateMeta {
            wgpu_device_type: device_type,
            vendor_id: vendor,
            device_id: device,
            is_cpu: device_type == WGPU_DEVICE_TYPE_CPU,
        }
    }

    #[test]
    fn deterministic_priority_orders_integrated_discrete_virtual_other_cpu() {
        let candidates = [
            meta(WGPU_DEVICE_TYPE_CPU, 0x1000, 0x0001),
            meta(WGPU_DEVICE_TYPE_OTHER, 0x2000, 0x0002),
            meta(WGPU_DEVICE_TYPE_DISCRETE_GPU, 0x10DE, 0x2684),
            meta(WGPU_DEVICE_TYPE_VIRTUAL_GPU, 0x1AF4, 0x1050),
            meta(WGPU_DEVICE_TYPE_INTEGRATED_GPU, 0x106B, 0x0001),
        ];
        let mut visited = Vec::new();
        let (res, outcome): (Result<(), RaviaStatus>, _) =
            select_adapter_bounded(&candidates, 0, false, |idx, m| {
                visited.push((idx, m.wgpu_device_type));
                Err((FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))
            });
        assert_eq!(res, Err(RaviaStatus::GpuInitFailed));
        assert_eq!(
            visited,
            vec![
                (4, WGPU_DEVICE_TYPE_INTEGRATED_GPU),
                (2, WGPU_DEVICE_TYPE_DISCRETE_GPU),
                (3, WGPU_DEVICE_TYPE_VIRTUAL_GPU),
                (1, WGPU_DEVICE_TYPE_OTHER),
                (0, WGPU_DEVICE_TYPE_CPU),
            ]
        );
        assert_eq!(outcome.recorded_count, 5);
        assert_eq!(outcome.report.attempt_count, 5);
        assert_eq!(
            outcome.report.selected_backend_kind,
            RENDERER_BACKEND_UNKNOWN
        );
        assert_eq!(outcome.report.failure_stage, FAILURE_STAGE_DEVICE_CREATION);
        assert_eq!(
            outcome.attempts[4].backend_kind,
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        );
        assert_eq!(
            outcome.attempts[4].flags,
            ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER
        );
    }

    #[test]
    fn failed_first_device_advances_to_second_adapter_and_succeeds() {
        let candidates = [
            meta(WGPU_DEVICE_TYPE_INTEGRATED_GPU, 0x8086, 0x1111),
            meta(WGPU_DEVICE_TYPE_DISCRETE_GPU, 0x10DE, 0x2222),
        ];
        let (res, outcome) = select_adapter_bounded(&candidates, 0, false, |idx, _m| {
            if idx == 0 {
                Err((FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))
            } else {
                Ok(42_u32)
            }
        });
        assert_eq!(res, Ok(42));
        assert_eq!(outcome.recorded_count, 2);
        assert_eq!(outcome.report.attempt_count, 2);
        assert_eq!(
            outcome.report.selected_backend_kind,
            RENDERER_BACKEND_HARDWARE_GPU
        );
        assert_eq!(outcome.report.failure_stage, FAILURE_STAGE_NONE);
        assert_eq!(
            outcome.report.selected_wgpu_device_type,
            WGPU_DEVICE_TYPE_DISCRETE_GPU
        );
        assert_eq!(outcome.report.selected_vendor_id, 0x10DE);
        assert_eq!(outcome.report.selected_device_id, 0x2222);
        assert_eq!(outcome.attempts[0].attempt_index, 0);
        assert_eq!(
            outcome.attempts[0].failure_stage,
            FAILURE_STAGE_DEVICE_CREATION
        );
        assert_eq!(outcome.attempts[0].flags, 0);
        assert_eq!(outcome.attempts[1].attempt_index, 1);
        assert_eq!(outcome.attempts[1].failure_stage, FAILURE_STAGE_NONE);
        assert_eq!(outcome.attempts[1].flags, ADAPTER_ATTEMPT_FLAG_SUCCEEDED);
    }

    #[test]
    fn empty_candidates_default_and_surface_rejected_all_report_exact_stages() {
        let (res_empty, out_empty): (Result<(), RaviaStatus>, _) =
            select_adapter_bounded(&[], 0, false, |_, _| unreachable!());
        assert_eq!(res_empty, Err(RaviaStatus::GpuInitFailed));
        assert_eq!(out_empty.recorded_count, 1);
        assert_eq!(
            out_empty.report.failure_stage,
            FAILURE_STAGE_ADAPTER_ENUMERATION
        );
        assert_eq!(
            out_empty.attempts[0].backend_kind,
            RENDERER_BACKEND_HARDWARE_GPU
        );

        let (res_surf, out_surf): (Result<(), RaviaStatus>, _) =
            select_adapter_bounded(&[], 0, true, |_, _| unreachable!());
        assert_eq!(res_surf, Err(RaviaStatus::GpuInitFailed));
        assert_eq!(out_surf.recorded_count, 1);
        assert_eq!(
            out_surf.report.failure_stage,
            FAILURE_STAGE_SURFACE_CREATION
        );
        assert_eq!(
            out_surf.attempts[0].failure_stage,
            FAILURE_STAGE_SURFACE_CREATION
        );
    }

    #[test]
    fn force_system_software_adapter_selects_cpu_or_reports_unsupported() {
        let hw_only = [meta(WGPU_DEVICE_TYPE_INTEGRATED_GPU, 0x106B, 0x0001)];
        let (res_missing, out_missing): (Result<(), RaviaStatus>, _) = select_adapter_bounded(
            &hw_only,
            SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
            false,
            |_, _| unreachable!(),
        );
        assert_eq!(res_missing, Err(RaviaStatus::Unsupported));
        assert_eq!(out_missing.recorded_count, 1);
        assert_eq!(
            out_missing.report.selected_backend_kind,
            RENDERER_BACKEND_UNKNOWN
        );
        assert_eq!(
            out_missing.report.failure_stage,
            FAILURE_STAGE_ADAPTER_ENUMERATION
        );
        assert_eq!(
            out_missing.attempts[0].backend_kind,
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        );
        assert_eq!(
            out_missing.attempts[0].wgpu_device_type,
            WGPU_DEVICE_TYPE_CPU
        );
        assert_eq!(
            out_missing.attempts[0].flags,
            ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER
        );

        let with_cpu = [
            meta(WGPU_DEVICE_TYPE_INTEGRATED_GPU, 0x106B, 0x0001),
            meta(WGPU_DEVICE_TYPE_CPU, 0x1414, 0x008C),
        ];
        let (res_ok, out_ok) = select_adapter_bounded(
            &with_cpu,
            SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
            false,
            |idx, m| {
                assert_eq!(idx, 1);
                assert!(m.is_cpu);
                Ok("warp")
            },
        );
        assert_eq!(res_ok, Ok("warp"));
        assert_eq!(out_ok.recorded_count, 1);
        assert_eq!(
            out_ok.report.selected_backend_kind,
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        );
        assert_eq!(
            out_ok.report.selected_wgpu_device_type,
            WGPU_DEVICE_TYPE_CPU
        );
        assert_eq!(out_ok.report.selected_vendor_id, 0x1414);
        assert_eq!(out_ok.report.selected_device_id, 0x008C);
        assert_eq!(
            out_ok.attempts[0].flags,
            ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER | ADAPTER_ATTEMPT_FLAG_SUCCEEDED
        );
    }

    #[test]
    fn disallow_system_software_rejects_cpu_only_adapters() {
        let cpu_only = [meta(WGPU_DEVICE_TYPE_CPU, 0x1000, 0x0001)];
        let (res, out): (Result<(), RaviaStatus>, _) = select_adapter_bounded(
            &cpu_only,
            SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER,
            false,
            |_, _| unreachable!(),
        );
        assert_eq!(res, Err(RaviaStatus::GpuInitFailed));
        assert_eq!(out.recorded_count, 1);
        assert_eq!(out.report.failure_stage, FAILURE_STAGE_ADAPTER_ENUMERATION);
        assert_eq!(out.attempts[0].backend_kind, RENDERER_BACKEND_HARDWARE_GPU);
    }

    #[test]
    fn bounded_loop_caps_at_max_adapter_attempts_without_duplicates() {
        let candidates: Vec<_> = (0..12_u32)
            .map(|i| meta(WGPU_DEVICE_TYPE_DISCRETE_GPU, 0x1000, i))
            .collect();
        let mut probed = Vec::new();
        let (res, out): (Result<(), RaviaStatus>, _) =
            select_adapter_bounded(&candidates, 0, false, |idx, _m| {
                probed.push(idx);
                Err((FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))
            });
        assert_eq!(res, Err(RaviaStatus::GpuInitFailed));
        assert_eq!(probed.len(), MAX_ADAPTER_ATTEMPTS);
        assert_eq!(out.recorded_count, MAX_ADAPTER_ATTEMPTS);
        assert_eq!(out.report.attempt_count, MAX_ADAPTER_ATTEMPTS as u32);
        for (i, &idx) in probed.iter().enumerate() {
            assert_eq!(idx, i);
            assert_eq!(out.attempts[i].attempt_index, i as u32);
            assert_eq!(out.attempts[i].device_id, i as u32);
        }
    }

    #[test]
    fn write_selection_report_respects_caller_capacity_and_null_report() {
        let candidates = [
            meta(WGPU_DEVICE_TYPE_INTEGRATED_GPU, 1, 10),
            meta(WGPU_DEVICE_TYPE_DISCRETE_GPU, 2, 20),
            meta(WGPU_DEVICE_TYPE_CPU, 3, 30),
        ];
        let (_res, outcome) = select_adapter_bounded(&candidates, 0, false, |idx, _| {
            if idx < 2 {
                Err((FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))
            } else {
                Ok(())
            }
        });
        assert_eq!(outcome.recorded_count, 3);

        let mut buf = [RaviaAdapterAttemptInfo::default(); 2];
        let mut report = RaviaGpuSelectionReport::default();
        // SAFETY: `buf` has capacity 2 and `report` is a valid local variable.
        unsafe {
            write_selection_report(buf.as_mut_ptr(), 2, &raw mut report, &outcome);
        }
        assert_eq!(report.attempt_count, 2);
        assert_eq!(
            report.selected_backend_kind,
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        );
        assert_eq!(buf[0].device_id, 10);
        assert_eq!(buf[1].device_id, 20);

        // Zero capacity + null report is a safe no-op.
        // SAFETY: Null pointers with `attempts_cap == 0` are permitted by contract.
        unsafe {
            write_selection_report(std::ptr::null_mut(), 0, std::ptr::null_mut(), &outcome);
        }
    }
}
