using System.Collections.ObjectModel;

namespace Ravia;

/// <summary>
/// Categorizes the failure reason when a Debug stylesheet Hot Reload attempt does not commit.
/// </summary>
public enum StyleReloadFailureKind : byte
{
    /// <summary>The most recent reload attempt succeeded (or no reload has been attempted yet).</summary>
    None = 0,

    /// <summary>Building one or more replacement <see cref="ImmutableStyleProvider"/> instances threw an exception.</summary>
    BuildFailed = 1,

    /// <summary>The rebuilt provider set failed validation (null, empty, duplicate IDs, version mismatch, or missing systems).</summary>
    ValidationFailed = 2,

    /// <summary>
    /// The compiled stylesheet manifest shape changed (added/removed/renamed systems, public classes,
    /// variants, scopes, targets, parts, or <c>@theme</c> token names); a full rebuild is required.
    /// </summary>
    ManifestShapeChanged = 3,
}

/// <summary>
/// Immutable atomic snapshot of the last committed <see cref="ImmutableStyleProvider"/> set produced by a
/// generated <c>RaviaStyleProviders</c> Debug Hot Reload transaction.
/// </summary>
public readonly record struct StyleReloadSnapshot
{
    private readonly ImmutableStyleProvider[]? _providers;
    private readonly ReadOnlyCollection<ImmutableStyleProvider>? _readOnlyProviders;

    /// <summary>
    /// Creates an immutable <see cref="StyleReloadSnapshot"/> from <paramref name="providers"/>, defensively
    /// cloning the input array so caller or subscriber mutations cannot corrupt cached reload state.
    /// </summary>
    public StyleReloadSnapshot(
        uint version,
        ImmutableStyleProvider[] providers,
        ulong manifestShapeHash)
        : this(version, providers, manifestShapeHash, originId: 0UL, isFixedRtl: false)
    {
    }

    /// <summary>
    /// Creates an immutable provenance-tagged <see cref="StyleReloadSnapshot"/> from <paramref name="providers"/>,
    /// defensively cloning the input array so caller or subscriber mutations cannot corrupt cached reload state.
    /// </summary>
    public StyleReloadSnapshot(
        uint version,
        ImmutableStyleProvider[] providers,
        ulong manifestShapeHash,
        ulong originId,
        bool isFixedRtl = false)
    {
        Version = version;
        ManifestShapeHash = manifestShapeHash;
        OriginId = originId;
        IsFixedRtl = isFixedRtl;
        if (providers is null || providers.Length == 0)
        {
            _providers = Array.Empty<ImmutableStyleProvider>();
            _readOnlyProviders = ReadOnlyCollection<ImmutableStyleProvider>.Empty;
        }
        else
        {
            var copy = new ImmutableStyleProvider[providers.Length];
            Array.Copy(providers, copy, providers.Length);
            _providers = copy;
            _readOnlyProviders = Array.AsReadOnly(copy);
        }
    }

    /// <summary>Monotonic provider version committed by this reload.</summary>
    public uint Version { get; }

    /// <summary>Immutable read-only view of replacement providers for all selectable design systems.</summary>
    public IReadOnlyList<ImmutableStyleProvider> Providers =>
        _readOnlyProviders ?? ReadOnlyCollection<ImmutableStyleProvider>.Empty;

    /// <summary>64-bit hash of the public stylesheet manifest shape.</summary>
    public ulong ManifestShapeHash { get; }

    /// <summary>
    /// Non-zero provenance identifier linking this snapshot to the originating generated
    /// <c>RaviaStyleProviders</c> type (<c>0</c> for manually constructed untagged snapshots).
    /// </summary>
    public ulong OriginId { get; }

    /// <summary>
    /// <see langword="true"/> when the snapshot carries fixed-RTL providers created with <c>isRtl: true</c>;
    /// <see langword="false"/> for standard LTR / dynamic-RTL providers.
    /// </summary>
    public bool IsFixedRtl { get; }

    /// <summary>Returns a zero-allocation read-only span over the immutable provider set.</summary>
    public ReadOnlySpan<ImmutableStyleProvider> AsSpan() => _providers;
}

/// <summary>
/// Diagnostic outcome of the most recent stylesheet Hot Reload attempt.
/// </summary>
/// <param name="Succeeded">True when the reload committed atomically; false when the last-good providers were retained.</param>
/// <param name="Version">Active committed version after the reload attempt (retained on failure).</param>
/// <param name="FailureKind">Structured failure category (<see cref="StyleReloadFailureKind.None"/> on success).</param>
/// <param name="ErrorMessage">Human-readable failure detail when <paramref name="Succeeded"/> is false; otherwise null.</param>
public readonly record struct StyleReloadResult(
    bool Succeeded,
    uint Version,
    StyleReloadFailureKind FailureKind,
    string? ErrorMessage);

/// <summary>
/// Thread-safe, reflection-free coordination hub connecting generated <c>RaviaStyleProviders</c>
/// Debug Hot Reload transactions, <see cref="RaviaHotReloadHandler"/> filtering, and host appearance
/// coordinators (<c>HostAppearanceCoordinator</c> / <see cref="ComponentHost"/>).
/// </summary>
/// <remarks>
/// Reading <see cref="LastGoodSnapshot"/>, <see cref="LastReloadResult"/>, <see cref="IsTrackedProviderType"/>,
/// <see cref="CanReloadReplace"/>, and executing steady-state <see cref="ApplyLatestProviderOnUiThread"/>
/// are lock-free and allocate 0 bytes. Tracked generated types are held via <see cref="WeakReference{T}"/>
/// so collectible assemblies unload cleanly without calling test reset hooks.
/// </remarks>
public static partial class RaviaStyleReloadRegistry
{
    private sealed class SnapshotBox(StyleReloadSnapshot snapshot)
    {
        public readonly StyleReloadSnapshot Snapshot = snapshot;
    }

    private sealed class ResultBox(StyleReloadResult result)
    {
        public readonly StyleReloadResult Result = result;
    }

    private sealed class TrackedGroup(WeakReference<Type> providerTypeRef, WeakReference<Type>? tokensRootTypeRef)
    {
        public readonly WeakReference<Type> ProviderTypeRef = providerTypeRef;
        public WeakReference<Type>? TokensRootTypeRef = tokensRootTypeRef;
        public int LastClearCacheFailed;
        public bool HasPendingSnapshot;
        public StyleReloadSnapshot PendingSnapshot;
    }

    private sealed class OriginSnapshotEntry(
        ulong originId,
        bool isFixedRtl,
        WeakReference<Type>? ownerTypeRef,
        SnapshotBox box)
    {
        public readonly ulong OriginId = originId;
        public readonly bool IsFixedRtl = isFixedRtl;
        public readonly WeakReference<Type>? OwnerTypeRef = ownerTypeRef;
        public SnapshotBox Box = box;
    }

    private static readonly Lock s_lock = new();
    private static SnapshotBox? s_lastGoodBox;
    private static ResultBox? s_lastResultBox;
    private static TrackedGroup[] s_trackedGroups = Array.Empty<TrackedGroup>();
    private static OriginSnapshotEntry[] s_originSnapshots = Array.Empty<OriginSnapshotEntry>();

    /// <summary>
    /// Last atomically committed provider snapshot, or <see langword="null"/> if no reload has committed yet.
    /// Reading this property is lock-free and allocates 0 bytes.
    /// </summary>
    public static StyleReloadSnapshot? LastGoodSnapshot => Volatile.Read(ref s_lastGoodBox)?.Snapshot;

    /// <summary>
    /// Outcome of the most recent reload attempt (default when none has occurred).
    /// Reading this property is lock-free and allocates 0 bytes.
    /// </summary>
    public static StyleReloadResult LastReloadResult => Volatile.Read(ref s_lastResultBox)?.Result ?? default;

    /// <summary>
    /// Raised outside internal locks whenever a replacement <see cref="StyleReloadSnapshot"/> commits.
    /// Per-subscriber exceptions are isolated so a faulty listener never interrupts appearance updates.
    /// </summary>
    public static event Action<StyleReloadSnapshot>? ProvidersReloaded;

    /// <summary>
    /// Validates a candidate set of rebuilt <see cref="ImmutableStyleProvider"/> instances before atomic commit.
    /// Rejects null/empty arrays, null elements, invalid <see cref="DesignSystemId.None"/> entries,
    /// duplicate system IDs, and system-ID set mismatches against <paramref name="expectedSystemIds"/>.
    /// </summary>
    public static bool TryValidateProviderSet(
        ImmutableStyleProvider[]? candidates,
        ReadOnlySpan<DesignSystemId> expectedSystemIds,
        out string? error)
    {
        if (candidates is null || candidates.Length == 0)
        {
            error = "Reloaded provider set must not be null or empty.";
            return false;
        }

        if (!expectedSystemIds.IsEmpty && candidates.Length != expectedSystemIds.Length)
        {
            error = $"Reloaded provider count ({candidates.Length}) does not match expected design system count ({expectedSystemIds.Length}).";
            return false;
        }

        for (int i = 0; i < candidates.Length; i++)
        {
            ImmutableStyleProvider? candidate = candidates[i];
            if (candidate is null)
            {
                error = $"Reloaded provider at index {i} is null.";
                return false;
            }

            if (!candidate.Id.IsValid)
            {
                error = $"Reloaded provider '{candidate.Name}' has invalid DesignSystemId.None.";
                return false;
            }

            for (int j = 0; j < i; j++)
            {
                if (candidates[j].Id == candidate.Id)
                {
                    error = $"Duplicate reloaded provider for DesignSystemId 0x{candidate.Id.Value:X16} ('{candidate.Name}').";
                    return false;
                }
            }
        }

        if (!expectedSystemIds.IsEmpty)
        {
            for (int i = 0; i < expectedSystemIds.Length; i++)
            {
                DesignSystemId expected = expectedSystemIds[i];
                bool found = false;
                for (int j = 0; j < candidates.Length; j++)
                {
                    if (candidates[j].Id == expected)
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    error = $"Reloaded provider set is missing expected DesignSystemId 0x{expected.Value:X16}.";
                    return false;
                }
            }
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Idempotently marks <paramref name="providerType"/> (and its optional associated
    /// <paramref name="tokensRootType"/>) as a generated style-reload group using weak references so
    /// collectible assemblies unload cleanly without calling <see cref="ResetForTests"/>.
    /// </summary>
    public static void RegisterTrackedProviderType(Type providerType, Type? tokensRootType = null)
    {
        ArgumentNullException.ThrowIfNull(providerType);

        TrackedGroup[] current = Volatile.Read(ref s_trackedGroups);
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i].ProviderTypeRef.TryGetTarget(out Type? existing) && existing == providerType)
            {
                if (tokensRootType is null ||
                    (current[i].TokensRootTypeRef is { } tokRef &&
                     tokRef.TryGetTarget(out Type? existingTok) &&
                     existingTok == tokensRootType))
                {
                    return;
                }

                break;
            }
        }

        lock (s_lock)
        {
            _ = GetOrAddTrackedGroupLocked(providerType, tokensRootType);
        }
    }

    /// <summary>
    /// Lock-free, 0 B GC check reporting whether <paramref name="type"/> is a registered style-provider type.
    /// </summary>
    public static bool IsTrackedProviderType(Type type)
    {
        if (type is null)
        {
            return false;
        }

        TrackedGroup[] current = Volatile.Read(ref s_trackedGroups);
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i].ProviderTypeRef.TryGetTarget(out Type? target) && target == type)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Single-pass, race-free filter used by <see cref="RaviaHotReloadHandler.UpdateApplication"/>:
    /// snapshots tracked style groups and their failed-reload flags once, always filters tracked
    /// <c>RaviaStyleProviders</c> types, and filters nested/root <c>RaviaStyleTokens</c> types when
    /// their owning style-reload transaction failed so concurrent reloads never cause index mismatch
    /// or <see langword="null"/> entries.
    /// </summary>
    internal static Type[]? FilterUpdatedTypes(Type[] updatedTypes, out bool allFilteredOut)
    {
        TrackedGroup[] groups = Volatile.Read(ref s_trackedGroups);
        if (groups.Length == 0)
        {
            allFilteredOut = false;
            return updatedTypes;
        }

        bool[] groupFailedSnapshot = new bool[groups.Length];
        for (int g = 0; g < groups.Length; g++)
        {
            groupFailedSnapshot[g] = Volatile.Read(ref groups[g].LastClearCacheFailed) != 0;
        }

        Type[]? kept = null;
        int keptCount = 0;
        bool anyFiltered = false;
        bool anyNonNull = false;

        for (int i = 0; i < updatedTypes.Length; i++)
        {
            Type? t = updatedTypes[i];
            if (t is null)
            {
                continue;
            }

            anyNonNull = true;
            if (ShouldFilterUpdatedTypeFromSnapshot(t, groups, groupFailedSnapshot))
            {
                if (!anyFiltered)
                {
                    anyFiltered = true;
                    if (keptCount > 0)
                    {
                        kept = new Type[updatedTypes.Length - 1];
                        int writeIdx = 0;
                        for (int j = 0; j < i; j++)
                        {
                            Type? prev = updatedTypes[j];
                            if (prev is not null)
                            {
                                kept[writeIdx++] = prev;
                            }
                        }
                    }
                }

                continue;
            }

            if (anyFiltered)
            {
                kept ??= new Type[updatedTypes.Length - 1];
                kept[keptCount++] = t;
            }
            else
            {
                keptCount++;
            }
        }

        if (!anyFiltered)
        {
            allFilteredOut = false;
            return updatedTypes;
        }

        if (!anyNonNull || keptCount == 0)
        {
            allFilteredOut = true;
            return null;
        }

        if (keptCount == kept!.Length)
        {
            allFilteredOut = false;
            return kept;
        }

        var exact = new Type[keptCount];
        Array.Copy(kept, exact, keptCount);
        allFilteredOut = false;
        return exact;
    }

    private static bool ShouldFilterUpdatedTypeFromSnapshot(
        Type type,
        TrackedGroup[] groups,
        bool[] groupFailedSnapshot)
    {
        Type root = type;
        while (root.DeclaringType is not null)
        {
            root = root.DeclaringType;
        }

        for (int i = 0; i < groups.Length; i++)
        {
            TrackedGroup group = groups[i];
            if (group.ProviderTypeRef.TryGetTarget(out Type? provTarget) && provTarget == type)
            {
                return true;
            }

            if (group.TokensRootTypeRef is { } tokRef &&
                tokRef.TryGetTarget(out Type? tokTarget) &&
                tokTarget == root)
            {
                return groupFailedSnapshot[i];
            }
        }

        return false;
    }

    /// <summary>
    /// Records an atomic commit performed during <c>RaviaStyleProviders.ClearCache</c>, updating
    /// <see cref="LastGoodSnapshot"/> and staging <paramref name="snapshot"/> for publication in
    /// <see cref="PublishPendingUpdate"/>.
    /// </summary>
    public static void RecordClearCacheCommit(
        Type providerType,
        StyleReloadSnapshot snapshot,
        Type? tokensRootType = null)
    {
        ArgumentNullException.ThrowIfNull(providerType);
        if (!IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        var snapBox = new SnapshotBox(snapshot);
        var resBox = new ResultBox(new StyleReloadResult(true, snapshot.Version, StyleReloadFailureKind.None, null));
        lock (s_lock)
        {
            TrackedGroup group = GetOrAddTrackedGroupLocked(providerType, tokensRootType);
            Volatile.Write(ref group.LastClearCacheFailed, 0);
            group.PendingSnapshot = snapshot;
            group.HasPendingSnapshot = true;
            Volatile.Write(ref s_lastGoodBox, snapBox);
            Volatile.Write(ref s_lastResultBox, resBox);
            UpsertOriginSnapshotLocked(snapshot, snapBox, group.ProviderTypeRef);
        }
    }

    /// <summary>
    /// Records a failed reload during <c>RaviaStyleProviders.ClearCache</c>, retaining
    /// <see cref="LastGoodSnapshot"/> untouched and clearing any pending publication so
    /// <see cref="PublishPendingUpdate"/> performs zero work and nested token types in the failed
    /// style group are filtered out of <see cref="RaviaHotReloadHandler"/>.
    /// </summary>
    public static void RecordClearCacheFailure(
        Type providerType,
        uint retainedVersion,
        StyleReloadFailureKind kind,
        string errorMessage,
        Type? tokensRootType = null)
    {
        ArgumentNullException.ThrowIfNull(providerType);

        var resBox = new ResultBox(new StyleReloadResult(false, retainedVersion, kind, errorMessage));
        lock (s_lock)
        {
            TrackedGroup group = GetOrAddTrackedGroupLocked(providerType, tokensRootType);
            Volatile.Write(ref group.LastClearCacheFailed, 1);
            group.HasPendingSnapshot = false;
            group.PendingSnapshot = default;
            Volatile.Write(ref s_lastResultBox, resBox);
        }
    }

    /// <summary>
    /// Publishes the stashed snapshot committed by <see cref="RecordClearCacheCommit"/> for
    /// <paramref name="providerType"/> during <c>UpdateApplication</c>. Returns <see langword="false"/>
    /// without invoking <see cref="ProvidersReloaded"/> if no commit is pending (including after failure).
    /// </summary>
    public static bool PublishPendingUpdate(Type providerType)
    {
        ArgumentNullException.ThrowIfNull(providerType);

        StyleReloadSnapshot pending;
        lock (s_lock)
        {
            TrackedGroup? group = FindTrackedGroupLocked(providerType);
            if (group is null || !group.HasPendingSnapshot)
            {
                return false;
            }

            pending = group.PendingSnapshot;
            group.HasPendingSnapshot = false;
            group.PendingSnapshot = default;
        }

        if (!IsSnapshotProvenanceConsistent(in pending))
        {
            return false;
        }

        InvokeProvidersReloaded(pending);
        return true;
    }

    /// <summary>
    /// Atomically updates <see cref="LastGoodSnapshot"/> and <see cref="LastReloadResult"/> without
    /// firing <see cref="ProvidersReloaded"/> (callers invoke <see cref="RaiseProvidersReloaded"/>
    /// outside their own reload locks so concurrent reloads never clobber newer versions).
    /// </summary>
    public static void RecordCommittedReload(StyleReloadSnapshot snapshot)
    {
        if (!IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        var snapBox = new SnapshotBox(snapshot);
        var resBox = new ResultBox(new StyleReloadResult(true, snapshot.Version, StyleReloadFailureKind.None, null));
        lock (s_lock)
        {
            Volatile.Write(ref s_lastGoodBox, snapBox);
            Volatile.Write(ref s_lastResultBox, resBox);
            UpsertOriginSnapshotLocked(snapshot, snapBox, ownerTypeRef: null);
        }
    }

    /// <summary>
    /// Atomically updates <see cref="LastGoodSnapshot"/> and <see cref="LastReloadResult"/> for a tracked
    /// generated <paramref name="providerType"/>, clearing any prior failed-reload filter state for its group.
    /// </summary>
    public static void RecordCommittedReload(
        Type providerType,
        StyleReloadSnapshot snapshot,
        Type? tokensRootType = null)
    {
        ArgumentNullException.ThrowIfNull(providerType);
        if (!IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        var snapBox = new SnapshotBox(snapshot);
        var resBox = new ResultBox(new StyleReloadResult(true, snapshot.Version, StyleReloadFailureKind.None, null));
        lock (s_lock)
        {
            TrackedGroup group = GetOrAddTrackedGroupLocked(providerType, tokensRootType);
            Volatile.Write(ref group.LastClearCacheFailed, 0);
            Volatile.Write(ref s_lastGoodBox, snapBox);
            Volatile.Write(ref s_lastResultBox, resBox);
            UpsertOriginSnapshotLocked(snapshot, snapBox, group.ProviderTypeRef);
        }
    }

    /// <summary>
    /// Raises <see cref="ProvidersReloaded"/> for an already-committed <paramref name="snapshot"/>
    /// outside internal locks.
    /// </summary>
    public static void RaiseProvidersReloaded(StyleReloadSnapshot snapshot)
    {
        if (!IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        InvokeProvidersReloaded(snapshot);
    }

    /// <summary>
    /// Atomically updates <see cref="LastGoodSnapshot"/> and raises <see cref="ProvidersReloaded"/>
    /// outside internal locks (used by direct explicit <c>TryReload</c> invocations).
    /// </summary>
    public static void PublishCommittedReload(StyleReloadSnapshot snapshot)
    {
        if (!IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        RecordCommittedReload(snapshot);
        RaiseProvidersReloaded(snapshot);
    }

    /// <summary>
    /// Records a failed explicit reload attempt without modifying <see cref="LastGoodSnapshot"/>
    /// and without firing <see cref="ProvidersReloaded"/>.
    /// </summary>
    public static void RecordFailedReload(uint retainedVersion, StyleReloadFailureKind kind, string errorMessage)
    {
        var resBox = new ResultBox(new StyleReloadResult(false, retainedVersion, kind, errorMessage));
        lock (s_lock)
        {
            Volatile.Write(ref s_lastResultBox, resBox);
        }
    }

    /// <summary>
    /// Records a failed explicit reload attempt for a tracked generated <paramref name="providerType"/>
    /// without modifying <see cref="LastGoodSnapshot"/> and without firing <see cref="ProvidersReloaded"/>.
    /// </summary>
    public static void RecordFailedReload(
        Type providerType,
        uint retainedVersion,
        StyleReloadFailureKind kind,
        string errorMessage,
        Type? tokensRootType = null)
    {
        ArgumentNullException.ThrowIfNull(providerType);

        var resBox = new ResultBox(new StyleReloadResult(false, retainedVersion, kind, errorMessage));
        lock (s_lock)
        {
            TrackedGroup group = GetOrAddTrackedGroupLocked(providerType, tokensRootType);
            Volatile.Write(ref group.LastClearCacheFailed, 1);
            Volatile.Write(ref s_lastResultBox, resBox);
        }
    }

    /// <summary>
    /// Applies the latest committed provider matching <paramref name="host"/>'s active
    /// <see cref="DesignSystemId"/>, provenance origin, and layout direction on the UI thread via
    /// <see cref="ComponentHost.SwitchStyleProvider"/>, enforcing strict monotonic version progression
    /// (<c>candidate.Version &gt; current.Version</c>). Lock-free and allocates 0 bytes in steady state.
    /// </summary>
    public static StyleImpact ApplyLatestProviderOnUiThread(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.ActiveStyleProvider is not ImmutableStyleProvider current)
        {
            return StyleImpact.None;
        }

        if (s_providerOrigins.TryGetValue(current, out ProviderOrigin? currentOrigin) &&
            currentOrigin.OriginId != 0UL)
        {
            OriginSnapshotEntry[] entries = Volatile.Read(ref s_originSnapshots);
            for (int e = 0; e < entries.Length; e++)
            {
                OriginSnapshotEntry entry = entries[e];
                if (entry.OriginId != currentOrigin.OriginId || entry.IsFixedRtl != currentOrigin.IsFixedRtl)
                {
                    continue;
                }

                StyleReloadSnapshot snap = Volatile.Read(ref entry.Box).Snapshot;
                return TryApplyFromSnapshot(host, current, in snap);
            }

            return StyleImpact.None;
        }

        SnapshotBox? box = Volatile.Read(ref s_lastGoodBox);
        if (box is null)
        {
            return StyleImpact.None;
        }

        StyleReloadSnapshot lastGood = box.Snapshot;
        if (lastGood.OriginId != 0UL || lastGood.IsFixedRtl)
        {
            return StyleImpact.None;
        }

        return TryApplyFromSnapshot(host, current, in lastGood);
    }

    internal static void ResetForTests()
    {
        lock (s_lock)
        {
            Volatile.Write(ref s_lastGoodBox, null);
            Volatile.Write(ref s_lastResultBox, null);
            Volatile.Write(ref s_trackedGroups, Array.Empty<TrackedGroup>());
            Volatile.Write(ref s_originSnapshots, Array.Empty<OriginSnapshotEntry>());
            ProvidersReloaded = null;
        }
    }

    private static StyleImpact TryApplyFromSnapshot(
        ComponentHost host,
        ImmutableStyleProvider current,
        in StyleReloadSnapshot snapshot)
    {
        ReadOnlySpan<ImmutableStyleProvider> providers = snapshot.AsSpan();
        for (int i = 0; i < providers.Length; i++)
        {
            ImmutableStyleProvider? candidate = providers[i];
            if (candidate is null || candidate.Id != current.Id)
            {
                continue;
            }

            return CanReloadReplace(current, candidate, in snapshot)
                ? host.SwitchStyleProvider(candidate)
                : StyleImpact.None;
        }

        return StyleImpact.None;
    }

    private static TrackedGroup? FindTrackedGroupLocked(Type providerType)
    {
        TrackedGroup[] current = s_trackedGroups;
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i].ProviderTypeRef.TryGetTarget(out Type? target) && target == providerType)
            {
                return current[i];
            }
        }

        return null;
    }

    private static TrackedGroup GetOrAddTrackedGroupLocked(Type providerType, Type? tokensRootType)
    {
        TrackedGroup[] current = s_trackedGroups;
        TrackedGroup? existing = null;
        List<TrackedGroup>? live = null;
        bool hadDead = false;

        for (int i = 0; i < current.Length; i++)
        {
            TrackedGroup entry = current[i];
            if (entry.ProviderTypeRef.TryGetTarget(out Type? target))
            {
                live ??= new List<TrackedGroup>(current.Length + 1);
                live.Add(entry);
                if (target == providerType)
                {
                    existing = entry;
                }
            }
            else
            {
                hadDead = true;
            }
        }

        if (existing is not null)
        {
            if (tokensRootType is not null &&
                (existing.TokensRootTypeRef is null ||
                 !existing.TokensRootTypeRef.TryGetTarget(out Type? curTok) ||
                 curTok != tokensRootType))
            {
                existing.TokensRootTypeRef = new WeakReference<Type>(tokensRootType);
            }

            if (hadDead)
            {
                Volatile.Write(ref s_trackedGroups, live is null ? Array.Empty<TrackedGroup>() : live.ToArray());
            }

            return existing;
        }

        var added = new TrackedGroup(
            new WeakReference<Type>(providerType),
            tokensRootType is not null ? new WeakReference<Type>(tokensRootType) : null);
        if (live is null)
        {
            Volatile.Write(ref s_trackedGroups, new[] { added });
        }
        else
        {
            live.Add(added);
            Volatile.Write(ref s_trackedGroups, live.ToArray());
        }

        return added;
    }

    private static void UpsertOriginSnapshotLocked(
        StyleReloadSnapshot snapshot,
        SnapshotBox snapBox,
        WeakReference<Type>? ownerTypeRef)
    {
        if (snapshot.OriginId == 0UL || !IsSnapshotProvenanceConsistent(in snapshot))
        {
            return;
        }

        OriginSnapshotEntry[] current = s_originSnapshots;
        OriginSnapshotEntry? existing = null;
        List<OriginSnapshotEntry>? live = null;
        bool hadDead = false;

        for (int i = 0; i < current.Length; i++)
        {
            OriginSnapshotEntry entry = current[i];
            if (entry.OwnerTypeRef is not null && !entry.OwnerTypeRef.TryGetTarget(out Type? ownerType))
            {
                _ = ownerType;
                hadDead = true;
                continue;
            }

            live ??= new List<OriginSnapshotEntry>(current.Length + 1);
            live.Add(entry);
            if (entry.OriginId == snapshot.OriginId && entry.IsFixedRtl == snapshot.IsFixedRtl)
            {
                existing = entry;
            }
        }

        if (existing is not null)
        {
            Volatile.Write(ref existing.Box, snapBox);
            if (hadDead)
            {
                Volatile.Write(ref s_originSnapshots, live is null ? Array.Empty<OriginSnapshotEntry>() : live.ToArray());
            }

            return;
        }

        var added = new OriginSnapshotEntry(snapshot.OriginId, snapshot.IsFixedRtl, ownerTypeRef, snapBox);
        if (live is null)
        {
            Volatile.Write(ref s_originSnapshots, new[] { added });
        }
        else
        {
            live.Add(added);
            Volatile.Write(ref s_originSnapshots, live.ToArray());
        }
    }

    private static void InvokeProvidersReloaded(StyleReloadSnapshot snapshot)
    {
        Action<StyleReloadSnapshot>? listeners = ProvidersReloaded;
        if (listeners is null)
        {
            return;
        }

        foreach (Delegate handler in listeners.GetInvocationList())
        {
            try
            {
                ((Action<StyleReloadSnapshot>)handler)(snapshot);
            }
            catch
            {
                // Isolate observer faults so reload notification delivery stays deterministic.
            }
        }
    }
}
