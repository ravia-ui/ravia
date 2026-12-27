using System.Runtime.CompilerServices;

namespace Ravia;

public static partial class RaviaStyleReloadRegistry
{
    private sealed class ProviderOrigin(ulong originId, bool isFixedRtl)
    {
        public readonly ulong OriginId = originId;
        public readonly bool IsFixedRtl = isFixedRtl;
    }

    private static readonly Lock s_provenanceLock = new();
    private static long s_nextOriginId;
    private static readonly ConditionalWeakTable<ImmutableStyleProvider, ProviderOrigin> s_providerOrigins = new();

    /// <summary>
    /// Allocates a globally unique non-zero provenance identifier for a generated <c>RaviaStyleProviders</c> type.
    /// </summary>
    public static ulong AllocateOriginId() => unchecked((ulong)Interlocked.Increment(ref s_nextOriginId));

    /// <summary>
    /// Associates <paramref name="provider"/> with its originating generated <paramref name="originId"/> and
    /// fixed-RTL mode (<paramref name="isFixedRtl"/>) using weak keys (zero assembly pinning), and returns
    /// <paramref name="provider"/>.
    /// </summary>
    public static ImmutableStyleProvider RegisterGeneratedProvider(
        ImmutableStyleProvider provider,
        ulong originId,
        bool isFixedRtl = false)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (originId != 0UL)
        {
            lock (s_provenanceLock)
            {
                s_providerOrigins.AddOrUpdate(provider, new ProviderOrigin(originId, isFixedRtl));
            }
        }

        return provider;
    }

    /// <summary>
    /// Associates <paramref name="provider"/> with <paramref name="originId"/> and <paramref name="isFixedRtl"/>
    /// only when <paramref name="provider"/> does not already carry provenance metadata, and returns
    /// <paramref name="provider"/>.
    /// </summary>
    public static ImmutableStyleProvider RegisterGeneratedProviderIfUntagged(
        ImmutableStyleProvider provider,
        ulong originId,
        bool isFixedRtl = false)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (originId != 0UL)
        {
            lock (s_provenanceLock)
            {
                if (!s_providerOrigins.TryGetValue(provider, out ProviderOrigin? existingOrigin))
                {
                    _ = existingOrigin;
                    s_providerOrigins.AddOrUpdate(provider, new ProviderOrigin(originId, isFixedRtl));
                }
            }
        }

        return provider;
    }

    /// <summary>
    /// Atomically validates provenance across every provider in <paramref name="candidates"/> and claims all
    /// untagged candidates under <paramref name="expectedOriginId"/> and <paramref name="expectedIsFixedRtl"/>
    /// within a single shared provenance transaction. If any candidate is null or already belongs to a different
    /// origin or fixed-RTL mode, returns <see langword="false"/> with zero partial tags written.
    /// </summary>
    public static bool TryValidateAndClaimReloadProviders(
        ReadOnlySpan<ImmutableStyleProvider> candidates,
        ulong expectedOriginId,
        bool expectedIsFixedRtl)
    {
        bool claimed = TryValidateAndClaimReloadProviders(
            candidates,
            expectedOriginId,
            expectedIsFixedRtl,
            out string? ignoredError);
        _ = ignoredError;
        return claimed;
    }

    /// <summary>
    /// Atomically validates provenance across every provider in <paramref name="candidates"/> and claims all
    /// untagged candidates under <paramref name="expectedOriginId"/> and <paramref name="expectedIsFixedRtl"/>
    /// within a single shared provenance transaction. If any candidate is null or already belongs to a different
    /// origin or fixed-RTL mode, returns <see langword="false"/> with zero partial tags written and populates
    /// <paramref name="error"/>.
    /// </summary>
    public static bool TryValidateAndClaimReloadProviders(
        ReadOnlySpan<ImmutableStyleProvider> candidates,
        ulong expectedOriginId,
        bool expectedIsFixedRtl,
        out string? error)
    {
        if (expectedOriginId == 0UL || candidates.IsEmpty)
        {
            error = "Reloaded provider set requires a non-empty set and a non-zero provenance origin.";
            return false;
        }

        lock (s_provenanceLock)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                ImmutableStyleProvider? candidate = candidates[i];
                if (candidate is null)
                {
                    error = $"Reloaded provider at index {i} is null.";
                    return false;
                }

                if (s_providerOrigins.TryGetValue(candidate, out ProviderOrigin? existingOrigin) &&
                    existingOrigin.OriginId != 0UL)
                {
                    if (existingOrigin.OriginId != expectedOriginId)
                    {
                        error = "Reloaded provider originates from a different generated provider set.";
                        return false;
                    }

                    if (existingOrigin.IsFixedRtl != expectedIsFixedRtl)
                    {
                        error = expectedIsFixedRtl
                            ? "Reloaded provider cannot commit dynamic LTR/RTL providers into a fixed-RTL cache."
                            : "Reloaded provider cannot commit fixed-RTL providers into the dynamic LTR/RTL cache.";
                        return false;
                    }
                }
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                ImmutableStyleProvider candidate = candidates[i];
                if (!s_providerOrigins.TryGetValue(candidate, out ProviderOrigin? existingOrigin) ||
                    existingOrigin.OriginId == 0UL)
                {
                    _ = existingOrigin;
                    s_providerOrigins.AddOrUpdate(candidate, new ProviderOrigin(expectedOriginId, expectedIsFixedRtl));
                }
            }
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Lock-free, 0 B GC check reporting whether <paramref name="provider"/> carries a non-zero generated
    /// <c>RaviaStyleProviders</c> provenance origin.
    /// </summary>
    public static bool HasGeneratedOrigin(IStyleProvider? provider)
    {
        bool has = TryGetProviderOrigin(provider, out ulong originId, out bool isFixedRtl);
        _ = originId;
        _ = isFixedRtl;
        return has;
    }

    /// <summary>
    /// Lock-free, 0 B GC provenance lookup returning whether <paramref name="provider"/> carries generated
    /// <c>RaviaStyleProviders</c> provenance metadata (<paramref name="originId"/> and <paramref name="isFixedRtl"/>).
    /// </summary>
    public static bool TryGetProviderOrigin(
        IStyleProvider? provider,
        out ulong originId,
        out bool isFixedRtl)
    {
        if (provider is ImmutableStyleProvider imm &&
            s_providerOrigins.TryGetValue(imm, out ProviderOrigin? origin) &&
            origin.OriginId != 0UL)
        {
            originId = origin.OriginId;
            isFixedRtl = origin.IsFixedRtl;
            return true;
        }

        originId = 0UL;
        isFixedRtl = false;
        return false;
    }

    /// <summary>
    /// Lock-free, 0 B GC provenance and monotonicity check deciding whether <paramref name="candidate"/>
    /// from <paramref name="snapshot"/> is eligible to replace <paramref name="current"/> during automatic
    /// Hot Reload. Rejects custom non-<see cref="ImmutableStyleProvider"/> instances, untagged candidates
    /// targeting tagged providers or snapshots, different originating generated sets, snapshot/candidate
    /// provenance disagreements, fixed-RTL vs dynamic-RTL mismatches, and stale or equal versions.
    /// </summary>
    public static bool CanReloadReplace(
        IStyleProvider? current,
        ImmutableStyleProvider? candidate,
        in StyleReloadSnapshot snapshot)
    {
        if (current is not ImmutableStyleProvider currentImmutable ||
            candidate is null ||
            !candidate.Id.IsValid ||
            candidate.Version == 0u ||
            currentImmutable.Id != candidate.Id ||
            ReferenceEquals(currentImmutable, candidate))
        {
            return false;
        }

        if (candidate.Version <= currentImmutable.Version)
        {
            return false;
        }

        if (snapshot.Version != 0u && snapshot.Version <= currentImmutable.Version)
        {
            return false;
        }

        bool hasCurrentOrigin = TryGetProviderOrigin(currentImmutable, out ulong currentOriginId, out bool currentIsFixedRtl);
        bool hasCandidateOrigin = TryGetProviderOrigin(candidate, out ulong candidateOriginId, out bool candidateIsFixedRtl);
        ulong snapshotOriginId = snapshot.OriginId;
        bool snapshotIsFixedRtl = snapshot.IsFixedRtl;

        if (hasCurrentOrigin || hasCandidateOrigin || snapshotOriginId != 0UL || snapshotIsFixedRtl)
        {
            return hasCurrentOrigin &&
                   hasCandidateOrigin &&
                   snapshotOriginId != 0UL &&
                   currentOriginId == candidateOriginId &&
                   currentOriginId == snapshotOriginId &&
                   currentIsFixedRtl == candidateIsFixedRtl &&
                   currentIsFixedRtl == snapshotIsFixedRtl;
        }

        // Standalone manual untagged reload path: neither current, snapshot, nor candidate carries generated provenance.
        return true;
    }

    internal static bool IsSnapshotProvenanceConsistent(in StyleReloadSnapshot snapshot)
    {
        ReadOnlySpan<ImmutableStyleProvider> providers = snapshot.AsSpan();
        if (providers.IsEmpty)
        {
            return false;
        }

        if (snapshot.OriginId == 0UL)
        {
            if (snapshot.IsFixedRtl)
            {
                return false;
            }

            for (int i = 0; i < providers.Length; i++)
            {
                ImmutableStyleProvider? provider = providers[i];
                if (provider is null || HasGeneratedOrigin(provider))
                {
                    return false;
                }
            }

            return true;
        }

        for (int i = 0; i < providers.Length; i++)
        {
            if (!TryGetProviderOrigin(providers[i], out ulong candidateOriginId, out bool candidateIsFixedRtl) ||
                candidateOriginId != snapshot.OriginId ||
                candidateIsFixedRtl != snapshot.IsFixedRtl)
            {
                return false;
            }
        }

        return true;
    }
}
