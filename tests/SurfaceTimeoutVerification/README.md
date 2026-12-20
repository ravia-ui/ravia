# Surface timeout verification

These are isolated test heads. Build one project and one owner at a time. Never include these projects in shipping references. Run only the stages authorized for the current slot. The commands below assume the repository root, an existing local SDK, installed workloads, offline caches and a quiet Mac. Do not fetch missing packages. Stop on contention.

## Compile

```sh
export CARGO_NET_OFFLINE=true CARGO_BUILD_JOBS=1 DOTNET_PROCESSOR_COUNT=1
export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true MSBUILDDISABLENODEREUSE=1
fixture="$PWD/tests/SurfaceTimeoutVerification"
platform=Mac
mode=Embedded
nice -n 15 dotnet build "$fixture/$platform" -c Debug -m:1 --disable-build-servers \
  -p:RestoreSources="$HOME/.nuget/packages" -p:NuGetAudit=false -p:RestoreDisableParallel=true \
  -p:VerificationHost="$mode"
```

Choose Window or Embedded explicitly. For iOS add `-r iossimulator-arm64 -p:RaviaExcludeDesktopNativeLib=true -p:RaviaIosUseXcframework=false`. For Android add `-r android-arm64 -p:RaviaExcludeDesktopNativeLib=true -p:RaviaBuildAndroidNativeRust=true`. For managed compile-only checks use `-t:Compile -p:RaviaPackNuGet=true` and omit RaviaBuildAndroidNativeRust. This uses the repository's managed-only path without building, linking or packaging the native library. Never use these compile-only outputs for an app run. Packaging, installation and running are separate steps. Mobile app IDs are dev.raviaui.verification.timeout.window and dev.raviaui.verification.timeout.embedded. Check final signed metadata and installed hashes before use. Never replace an occupied ID. Follow repository host Vulkan guidance and inspect adb devices before any authorized emulator work.

For clean Release use a fresh output tree and Release configuration without any observer properties or allocation self-check. Check evaluated compile inputs and the actual packaged GPU and Host assemblies for absence of diagnostic types and injection properties. Inspect build warnings, native load path and architecture. Never infer successful arming from an app screenshot.

## Paired Debug copies

```sh
nice -n 15 python3 -B "$fixture/validate_evidence.py" --self-check
nice -n 15 python3 -B "$fixture/prepare_observer.py" Mac cached2 --configuration Debug
nice -n 15 python3 -B "$fixture/prepare_observer.py" Mac cached2 --configuration Debug --armed
```

Each invocation requires an unused destination. Archive each output before removal under the run's cleanup policy. Review observer.diff against the pinned source. Compare manifest.json normalized SHA-256 values across control and armed. Only Count and Follow may differ in SurfaceSubmission.cs. Regenerate after any observer or targets change. The fixture propagates its project path via direct references. The precompile guard recomputes the selected manifest, generated inputs and diff with prepare_observer.py --verify and rejects a different fixture. In the two-panel trial, request demand on the nonselected panel first. Require no arm or injection on the selected panel until its own request. Reattach both before delayed delivery and after requesting but before admission. Require cancellation of old requests and no second arm after success. Exercise stale producer delivery separately with a controlled stale callback and record its actual routing. A different owner requires an explicit --owner ordinal, starting at 1 for the first created GPU surface. Never arm every surface.

Add the following properties to the Debug command above for **one** generated directory. Select fresh artifacts for each combination of case, mode, owner and arming. Check actual resolved paths and stop on output reuse. Generate separate copies for each platform.

```sh
copies="$fixture/Mac/obj/Verification/cached2-armed1"
# Additional dotnet build arguments
# -p:CustomAfterMicrosoftCommonTargets="$fixture/Observer.targets"
# -p:TimeoutFixture=Ravia.Verification.Timeout.Mac
# -p:TimeoutCopies="$copies"
# -p:ArtifactsPath="$copies/$mode/diagnostic-artifacts"
```

`first1` and `first2` arm on first full attempt. After a successful baseline, later1 through later3 arm on Press sentinel. `cached1` through `cached3` arm in the deferred viewport action after Redraw viewport. Each case consumes one fault per submission. Cached arms the full counter only after the actual cached fault. A matched control takes the same route with zero counts. Require a later display boundary before retry, then park on second failure. A third failure consumes the first user probe. Check two seconds without demand, first fresh activation, no spontaneous cooldown post, and separately a burst coalesced to one probe at least one second after failed probe. Only new input after release may increment the press count. Reject any intervening acquisition after arm request or any full fallback in a cached trial.

## Observation and scope

With separate debugger authorization use the **ordinary Debug build** for literal arming. Break at surface creation before the timed interval, or at a settled boundary before new demand, set the current surface's InjectFullTimeouts and InjectCachedTimeouts and resume. Do not stop a timed step. For cached plus full, set both counts together and reject intervening presentations. Initializer and copied-source results never substitute for literal arming.

In diagnostic runs inspect both Ravia.Gpu.TimeoutObserver and Ravia.Host.TimeoutObserver buffers after the interval. Preserve Entries (or Buffer through s_count), Frequency and Overflow/WrongThread. Correlate timestamps, selected surface ordinal, pump owner and epoch, active ticket, step start and actual native outcome. Use only one targeted owner and verify association independently with the call stack. Reject lost events, wrong thread, overflow, unmatched owners or intervening-attempt. An attempt timestamp is downstream of eligibility. Use independent evidence for exact admission, driver callback boundaries, ordinary producer posts and OS delivery. Without it mark the corresponding claims blocked. No timed debugger pauses, live polling or per-frame logging.

The 250 ms redraw is one explicit UI action to let input layout settle. Check the actual cached path, with no intervening demand. Each embedded view exposes Controller.CachedRedrawCount and FullRenderCount. Expect +1 and unchanged respectively in a clean control, and one viewport callback. Color change alone cannot distinguish full fallback. Use a separate build with VerifyAllocations=true for fixture callback checks. Drive each callback ten times to warm and 120 more times by explicit demand. Samples.Verify rejects nonzero deltas at completion. Inspect counts for both sample sets. The parent test suite separately checks recovery, parked input and idle allocations.

### One-shot diagnostic export

Only the matched Debug copies accept the export command. Before each launch create a **fresh private** temporary directory for the Mac process under /private/tmp/ftolive- with TMPDIR set to that directory, or use the freshly installed fixture's own tmp directory on Simulator or private files directory on Android. Use a new sandbox for each trial. Require no existing output, partial output or command path. Create ftolive-export.fifo with mkfifo mode 0600 as the fixture user. Check the directory and FIFO owner, type and permissions before launch. Never reuse an occupied path. If unavailable, block the export.

After the measured interval send one ASCII E byte to that FIFO with a bounded writer. A single background reader posts to the UI queue once. Read ftolive-events.json only after publication, inside the verified fixture directory. Preserve the raw file and SHA-256 with the package and source pins. Run validate_evidence.py --raw-export FILE. Check the cutoff against the measured interval. Each row contains owner, epoch, timestamp, fixed event name, ticket and detail in that order. Reject missing, stale, partial, overflowing or wrong-thread records. No other command, UI action or demand is issued by the export. It does not prove OS display turns, eligibility, or exact native admission. Stop the process before removing owned temporary files.

## Interaction checklist

- The editor starts with the literal seed. Use HasExpectedText(false) outside measurement before and after cancelling marked text. In a separate dirty trial append !, confirm HasExpectedText(true) after blur, one Change and one Blur. Check actual native marked ranges or Android composing spans before failure and their removal on cancellation, including delayed callbacks from the old session. Record counters on the root and actual displayed content. For held contact or preedit, use RequestFull or RequestCached on the settled UI thread under debugger authorization to avoid changing focus with a control tap. ChangedBytes and SubmittedBytes track length only. Use synthetic input. Test raw held keys, repeats, unmapped releases, multiple contacts, cancellation, focus transfer and a successful new press. Marked text cancellation must produce zero Input and Change. Previously committed dirty editing changes once on blur. Correlate native editor visibility and composition with the managed counters.
- Press sentinel moves the nonshrinking markers across the clipping edge. Check a 260-point parent against 300 points of total content, then the 24-point margin shift. Toggle blocker intersects the overlay. SetPending(true) before blocking and SetPending(false) to simulate listener completion. Check visibility, clipping, hit counts, responder state and placement through parking and held release. Record genuine OS snapshots separately. Mac Embedded has only the underlay and native sibling.
- Check temporary Retry display root, stale actions, real assistive activation and rebuilt targets. Android Activity must consume blocked legacy and predictive Back through the terminal phase without wake. The embedded owner retains system Back outside Ravia.
- Exercise background, resume, rotation, changing scale, hidden or zero bounds, attach replacement and stale callback rejection. Under separately approved debugger control use the embedded Reattach helpers on the UI thread outside timed sections. Mac Embedded accepts --two-panels to isolate panel budgets. Close its owned window and verify stop, panel detach, disposal and normal process return. Verify clean Release interaction, editing, placement, redraw, resume and demand idle for each owner.
- Record simulator, emulator and physical Apple and Vulkan Android results separately. Never change device permissions. Close only owned processes, detach before disposal, remove only owned temporary apps and stop only owned virtual devices.

## Normalized records

The validator checks structural consistency only. Human verification of raw evidence is still required. Use three independent reports. Never treat a synthetic check as evidence of actual recovery.

- Diagnostic records use `python3 -B validate_evidence.py --pins inventory.json diagnostic.json`. See synthetic_cell for the exact JSON shape. Each host has 14 trials, with separate control and armed runs for each. The 8 standard cases have additional callback/under-lock expiry and no-post expiry trials for later1 and cached1 and no-demand trials for later3 and cached3. Each pair uses a distinct run ID and raw digest per member, matching owner, environment, scale, OS, GPU and frequency, identical normalized manifests and different package hashes. The fixture identity on desktop is the executable name. On mobile it is the signed package ID. Preserve both hostTrace and gpuTrace overflow and wrongThread flags.
- Each normalized event is [kind, integer ticks, ticket or zero, attachment epoch, display turn, due tick or zero]. Retain raw pump and GPU dumps plus independent driver evidence. Arm records the explicit arm boundary or first-surface setup. Start is the outer step start. For deferred cached demand, record arm at the deferred action. For initial demand the diagnostic armed log appears at Before, so use the preselected initial configuration as setup evidence. F/C denote injected admission and full/cached denote successful admission followed by a confirmed native result. Commit requires an actual successful presentation. Consume needs a later turn than post. Correct deadline expiry has no retry admission. Use no-post when the first failure returns too late to request an automatic ticket. Use expiry when the ticket expires at entry or before the final under-lock admission. A burst posts once at the failed-probe completion plus exactly one frequency. Park uses failure completion, including the controller's recorded probe due minus one frequency for failed probe cooldown. Keep two seconds of silence before first wake. Record a coalesced burst before the cooldown elapses or a separate quiet trial. No intermediate success, cancellation, unsolicited wake or ambiguous timestamp can be silently removed. Record lifecycle cancellations separately.
- The independent live checklist uses `--acceptance --pins inventory.json live.json`. For each physical host and each iOS Simulator or Android emulator host include every literal debugger script, a clean zero/zero Debug control and a clean Release cell. Each injected trial needs recovery evidence and each three-failure trial has distinct noDemand and burst digests. Both clean rows and cached trials need viewport and actual cachedPath proof. Keep unobservable paths blocked. Use status pass, blocked or fail. Only a complete set passes. Each live row includes identity fields as above, target, method (debugger or clean), build, script (control or release for clean), observer=false, actual injection flag, status and per-check SHA-256 evidence references as specified by acceptance(). A platform lacking an action needs an explicit reviewed applicability record in its evidence. Never assign pass to missing hardware.
- The inventory is a separately reviewed, read-only mapping from unique run IDs to source, package, raw, record and (for diagnostics) manifest SHA-256 plus verified=true only after independent verification. Hash canonical records and manifests with fingerprint(). Verify raw dumps, installed identity, actual loaded module and source checksums, approved source pins, normalized control diff, signed package where applicable and trace-to-boundary correlation before freezing those records. Do not generate the inventory from the report under test. Missing or uncertain proof stays blocked. The validator cannot authenticate the provenance of the inventory itself.

The optional --startup JSON file uses the separate 16-launch schema in self_check. Preserve AB, BA, BA, AB order and immediate repeats, with unique process-run keys, stable binaries, verified exports and raw smoke exits. A failed gate, contaminated pair or missing first launch cannot be replaced with a warm pass. The local comparison shares system caches and is never a pristine OS measurement. No startup collection is performed by this validator.
