//! Scene-target byte budget (plan F1b B11, operator decision L4).
//!
//! One process-wide [`BudgetPool`] (default 256 MiB, `ravia_three_set_target_budget`) is shared by
//! every renderer in the process: first come, first served. A renderer reserves the bytes of its
//! target set when it allocates it and releases them when the set is dropped (shrink, device change,
//! renderer drop) — a [`Reservation`] is RAII. A later renderer that does not fit walks its own
//! quality ladder ([`crate::targets`]); nobody is ever evicted.

use std::sync::atomic::{AtomicU64, Ordering};

/// Default process-wide target budget in bytes (desktop; C# pushes 80 MiB on iOS/Android).
pub const DEFAULT_PROCESS_BUDGET: u64 = 256 * 1024 * 1024;

/// A shared byte budget with a reserved-bytes counter.
#[derive(Debug)]
pub struct BudgetPool {
    budget: AtomicU64,
    reserved: AtomicU64,
    peak: AtomicU64,
    releases: AtomicU64,
}

/// The process-wide pool used by [`crate::Renderer::new`].
static PROCESS: BudgetPool = BudgetPool::new(DEFAULT_PROCESS_BUDGET);

impl BudgetPool {
    /// Creates a pool with `budget` bytes and nothing reserved.
    #[must_use]
    pub const fn new(budget: u64) -> Self {
        Self {
            budget: AtomicU64::new(budget),
            reserved: AtomicU64::new(0),
            peak: AtomicU64::new(0),
            releases: AtomicU64::new(0),
        }
    }

    /// The process-wide pool shared by every renderer created with [`crate::Renderer::new`].
    #[must_use]
    pub fn process() -> &'static Self {
        &PROCESS
    }

    /// Sets the budget. Existing reservations are kept (no eviction); renderers re-run their ladder
    /// at their next render because the budget is part of their target request.
    pub fn set_budget(&self, bytes: u64) {
        self.budget.store(bytes, Ordering::Release);
    }

    /// The budget in bytes.
    #[must_use]
    pub fn budget(&self) -> u64 {
        self.budget.load(Ordering::Acquire)
    }

    /// Bytes currently reserved by all renderers of this pool.
    #[must_use]
    pub fn reserved(&self) -> u64 {
        self.reserved.load(Ordering::Acquire)
    }

    /// Highest reserved total observed since the last [`BudgetPool::reset_peak`] (drop-before-
    /// allocate checks).
    #[must_use]
    pub fn peak(&self) -> u64 {
        self.peak.load(Ordering::Acquire)
    }

    /// Resets [`BudgetPool::peak`] to the current reserved total.
    pub fn reset_peak(&self) {
        self.peak.store(self.reserved(), Ordering::Release);
    }

    /// Number of reservations released so far (degraded renderers retry their ladder when it moves).
    #[must_use]
    pub fn releases(&self) -> u64 {
        self.releases.load(Ordering::Acquire)
    }

    /// Bytes still available to a new reservation.
    #[must_use]
    pub fn available(&self) -> u64 {
        self.budget().saturating_sub(self.reserved())
    }

    /// Reserves `bytes` if they fit in the remaining budget (compare-and-swap, so concurrent
    /// renderers can never jointly exceed it).
    #[must_use]
    pub fn try_reserve(&'static self, bytes: u64) -> Option<Reservation> {
        let budget = self.budget();
        let mut current = self.reserved.load(Ordering::Acquire);
        loop {
            let next = current.checked_add(bytes).filter(|n| *n <= budget)?;
            match self.reserved.compare_exchange_weak(
                current,
                next,
                Ordering::AcqRel,
                Ordering::Acquire,
            ) {
                Ok(_) => {
                    self.peak.fetch_max(next, Ordering::AcqRel);
                    return Some(Reservation { pool: self, bytes });
                }
                Err(actual) => current = actual,
            }
        }
    }

    /// Reserves `bytes` unconditionally (the ladder floor is allocated even when over budget,
    /// with `over_budget` reported — never omitted).
    #[must_use]
    pub fn reserve_forced(&'static self, bytes: u64) -> Reservation {
        let next = self
            .reserved
            .fetch_add(bytes, Ordering::AcqRel)
            .saturating_add(bytes);
        self.peak.fetch_max(next, Ordering::AcqRel);
        Reservation { pool: self, bytes }
    }
}

/// Bytes held in a [`BudgetPool`]; released on drop.
#[derive(Debug)]
pub struct Reservation {
    pool: &'static BudgetPool,
    bytes: u64,
}

impl Reservation {
    /// Reserved bytes.
    #[must_use]
    pub const fn bytes(&self) -> u64 {
        self.bytes
    }
}

impl Drop for Reservation {
    fn drop(&mut self) {
        self.pool.reserved.fetch_sub(self.bytes, Ordering::AcqRel);
        self.pool.releases.fetch_add(1, Ordering::AcqRel);
    }
}
