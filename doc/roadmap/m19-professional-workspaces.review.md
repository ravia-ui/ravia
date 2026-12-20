## Verdict
Sound with fixes before Wave 12 starts.

## Findings
1. **[Major]** The persistence allowlist omits split axes and tree structure. Identical panel ordering and ratios can describe different workspaces. Encode node tags, axes and child boundaries. Round-trip nested mixed-axis splits.
2. **[Major]** `IRestorationState` registers save participants. `CaptureSnapshot()` returns bytes without guaranteeing durable storage. `RestorationOptions.PersistAcrossDesktopLaunches` defaults to false. Specify sample opt-in, host save triggers and last-good retention after quota or write failures.
3. **[Major]** `IRaviaDriver` exposes gesture-level calls and `SendKeyAsync` without independent modifier transitions or clock advancement. Assign E12b a test-host replay adapter and capability checks. Reject unsupported traces before dispatch.
4. **[Major]** B12a runs alongside C12b and before D12b. It cannot verify interactive Web docking or restore against the previous merged base. Limit B12a to model and fallback fixtures. Assign integrated browser tests explicitly to E12d.

## Missed or underexplored
- `AddCommand.cs` already has 904 lines. Delegate component handling to a separate file.

## Path options
### A — Freeze contracts at M19.0 (recommended)
- Include transfer transactions, tree fixtures and replay capabilities. Preserve parallelism with early fixture work.

### B — Serialize integration
- Move browser validation after D12b. Simpler dependencies lengthen the schedule.

## Questions for you
- Which desktop hosts must demonstrate durable restart recovery?
