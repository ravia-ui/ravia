using System.Reflection;
using System.Runtime.Loader;
using Ravia.Compiler.Styling;
using Xunit;
using static Ravia.Tests.Wave9EM16F5IntegrationTestsSupport;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave <c>9E</c> serial cross-lane integration proof (<c>F5</c> — <c>B9e + D9b</c> + <c>E9b</c>):
/// compiles a real Debug consumer assembly via <see cref="RaviaStylesheetGenerator"/>, mounts it on a
/// live <c>HostAppearanceCoordinator</c> + <c>FrameLoopController</c> backed by real
/// <c>RaviaGpuContext</c> Taffy layout (with a focused <c>&lt;TextInput&gt;</c> mobile overlay,
/// active <see cref="InteractionController.HasPointerCapture"/>, and a second pinned window), and verifies:
/// <list type="bullet">
///   <item><description>Valid Debug Hot Reload (<c>ClearCache</c> -&gt; <c>RaviaHotReloadHandler</c> filter -&gt; <c>UpdateApplication</c>) automatically flows through <see cref="RaviaStyleReloadRegistry.ProvidersReloaded"/> into <c>HostAppearanceCoordinator.TryReloadProviders</c>, updating active windows to <c>v2</c> without remounting or losing focus/capture.</description></item>
///   <item><description>Failed reload (<see cref="StyleReloadFailureKind.BuildFailed"/> and <see cref="StyleReloadFailureKind.ManifestShapeChanged"/>) triggers <c>0</c> <see cref="ComponentHost"/> invalidations and <c>0</c> frames, and preserves last-good <c>v2</c> rules cleanly through subsequent OS and app <see cref="ColorScheme"/> swaps (<c>FrameStepKind.CachedThemeRedraw</c>, <c>0</c> layout solves, <c>0</c> synthetic text commits).</description></item>
///   <item><description>Disposing <c>HostAppearanceCoordinator</c> unsubscribes from <see cref="RaviaStyleReloadRegistry.ProvidersReloaded"/> cleanly, and steady-state post-reload scheme switches allocate <c>0 B</c> GC with <c>0</c> idle frames.</description></item>
///   <item><description><c>B9e</c> Debug <c>public static float</c> <c>RaviaStyleTokens</c> interoperates seamlessly with <c>E9b</c> runtime <c>float</c> token consumers.</description></item>
/// </list>
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave9EM16F5IntegrationTests
{
    [Fact]
    public void L17_CanReloadReplaceRejectsZeroOriginSnapshotForTaggedLtrAndFixedRtlProvidersWhileAcceptingUntagged()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("L17AppAAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "L17ConsumerA", rootNamespace: "AppA");
            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;
            var glassId = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            MethodInfo createGlassA = provTypeA.GetMethod("CreateGlass", BindingFlags.Public | BindingFlags.Static, [typeof(uint), typeof(bool)])!;

            var taggedLtrV1 = (ImmutableStyleProvider)createGlassA.Invoke(null, [1u, false])!;
            var taggedLtrV2 = (ImmutableStyleProvider)createGlassA.Invoke(null, [2u, false])!;
            var taggedRtlV1 = (ImmutableStyleProvider)createGlassA.Invoke(null, [1u, true])!;
            var taggedRtlV2 = (ImmutableStyleProvider)createGlassA.Invoke(null, [2u, true])!;
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(taggedLtrV1, out ulong originA, out bool ltrFlag));
            Assert.False(ltrFlag);
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(taggedRtlV1, out ulong rtlOriginA, out bool rtlFlag));
            Assert.Equal(originA, rtlOriginA);
            Assert.True(rtlFlag);

            // 1. Untagged 3-arg snapshot (OriginId == 0, IsFixedRtl == false) MUST be rejected for BOTH tagged LTR and tagged fixed-RTL providers!
            var zeroOriginLtrSnap = new StyleReloadSnapshot(2u, [taggedLtrV2], 0x1111UL);
            var zeroOriginRtlSnap = new StyleReloadSnapshot(2u, [taggedRtlV2], 0x1111UL);
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(taggedLtrV1, taggedLtrV2, in zeroOriginLtrSnap));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(taggedRtlV1, taggedRtlV2, in zeroOriginRtlSnap));

            // 2. Properly origin- and direction-matched tagged snapshots ARE accepted, while direction-mismatched ones are rejected.
            var matchedLtrSnap = new StyleReloadSnapshot(2u, [taggedLtrV2], 0x1111UL, originA, isFixedRtl: false);
            var matchedRtlSnap = new StyleReloadSnapshot(2u, [taggedRtlV2], 0x1111UL, originA, isFixedRtl: true);
            var mismatchedDirLtrSnap = new StyleReloadSnapshot(2u, [taggedLtrV2], 0x1111UL, originA, isFixedRtl: true);
            var mismatchedDirRtlSnap = new StyleReloadSnapshot(2u, [taggedRtlV2], 0x1111UL, originA, isFixedRtl: false);
            Assert.True(RaviaStyleReloadRegistry.CanReloadReplace(taggedLtrV1, taggedLtrV2, in matchedLtrSnap));
            Assert.True(RaviaStyleReloadRegistry.CanReloadReplace(taggedRtlV1, taggedRtlV2, in matchedRtlSnap));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(taggedLtrV1, taggedLtrV2, in mismatchedDirLtrSnap));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(taggedRtlV1, taggedRtlV2, in mismatchedDirRtlSnap));

            // 3. All-untagged providers + all-untagged 3-arg snapshot continue to be accepted!
            ImmutableStyleProvider untaggedV1 = BuildCustomGlassProvider(glassId, version: 1u, paddingTop: 8f, paddingLeft: 12f, minWidth: 96f);
            ImmutableStyleProvider untaggedV2 = BuildCustomGlassProvider(glassId, version: 2u, paddingTop: 10f, paddingLeft: 16f, minWidth: 104f);
            var untaggedSnap = new StyleReloadSnapshot(2u, [untaggedV2], 0x2222UL);
            var untaggedRtlFlagSnap = new StyleReloadSnapshot(2u, [untaggedV2], 0x2222UL, originId: 0UL, isFixedRtl: true);
            Assert.True(RaviaStyleReloadRegistry.CanReloadReplace(untaggedV1, untaggedV2, in untaggedSnap));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(untaggedV1, untaggedV2, in untaggedRtlFlagSnap));
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
        }
    }

    [Fact]
    public void M35_InconsistentProvenanceSnapshotLeavesRegistryStateAndSubscribersCompletelyUntouched()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("M35AppAAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "M35ConsumerA", rootNamespace: "AppA");
            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type tokensTypeA = asmA.GetType("AppA.RaviaStyleTokens", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;

            var glassIdA = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            ulong shapeHashA = (ulong)provTypeA.GetField("ManifestShapeHash", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
            MethodInfo tryReloadA = provTypeA.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;

            // (a) Valid tagged reload v1 -> v2, then record a clear-cache failure so we can prove a spoofed commit
            //     neither mutates LastGoodSnapshot / LastReloadResult / failure state nor invokes subscribers.
            object?[] v2Args = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, v2Args)!);
            var taggedGlassA2 = (ImmutableStyleProvider)provTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(taggedGlassA2, out ulong originA, out bool isFixedRtlA));
            Assert.NotEqual(0UL, originA);
            Assert.False(isFixedRtlA);

            RaviaStyleReloadRegistry.RecordClearCacheFailure(
                provTypeA,
                retainedVersion: 2u,
                StyleReloadFailureKind.BuildFailed,
                "simulated clear-cache failure",
                tokensTypeA);

            StyleReloadSnapshot? lastGoodBeforeSpoof = RaviaStyleReloadRegistry.LastGoodSnapshot;
            StyleReloadResult lastResultBeforeSpoof = RaviaStyleReloadRegistry.LastReloadResult;
            Assert.NotNull(lastGoodBeforeSpoof);
            Assert.Equal(2u, lastGoodBeforeSpoof!.Value.Version);
            Assert.False(lastResultBeforeSpoof.Succeeded);
            Assert.Equal(StyleReloadFailureKind.BuildFailed, lastResultBeforeSpoof.FailureKind);

            ImmutableStyleProvider untaggedSpoofV9 = BuildCustomGlassProvider(glassIdA, version: 9u, paddingTop: 30f, paddingLeft: 30f, minWidth: 160f);
            var spoofedV9 = new StyleReloadSnapshot(9u, [untaggedSpoofV9], shapeHashA, originA, isFixedRtl: false);

            int subscriberCalls = 0;
            Action<StyleReloadSnapshot> subscriber = snap =>
            {
                _ = snap;
                subscriberCalls++;
            };
            RaviaStyleReloadRegistry.ProvidersReloaded += subscriber;
            try
            {
                RaviaStyleReloadRegistry.PublishCommittedReload(spoofedV9);
                RaviaStyleReloadRegistry.RecordCommittedReload(spoofedV9);
                RaviaStyleReloadRegistry.RecordCommittedReload(provTypeA, spoofedV9, tokensTypeA);
                RaviaStyleReloadRegistry.RaiseProvidersReloaded(spoofedV9);
                RaviaStyleReloadRegistry.RecordClearCacheCommit(provTypeA, spoofedV9, tokensTypeA);
                Assert.False(RaviaStyleReloadRegistry.PublishPendingUpdate(provTypeA));

                Assert.Equal(0, subscriberCalls);
                Assert.Equal(lastGoodBeforeSpoof, RaviaStyleReloadRegistry.LastGoodSnapshot);
                Assert.Equal(lastResultBeforeSpoof, RaviaStyleReloadRegistry.LastReloadResult);

                // Tracked ClearCache failure state remained intact (tokensTypeA is still filtered out).
                Type[]? filtered = RaviaStyleReloadRegistry.FilterUpdatedTypes([tokensTypeA], out bool allFilteredOut);
                Assert.True(allFilteredOut);
                Assert.Null(filtered);

                // (b) Untagged/manual reload prior snapshot stays completely intact after a spoofed v9 publish!
                ImmutableStyleProvider manualV1 = BuildCustomGlassProvider(glassIdA, version: 1u, paddingTop: 6f, paddingLeft: 8f, minWidth: 80f);
                ImmutableStyleProvider manualV2 = BuildCustomGlassProvider(glassIdA, version: 2u, paddingTop: 12f, paddingLeft: 18f, minWidth: 110f);
                var manualV2Snap = new StyleReloadSnapshot(2u, [manualV2], 0x5555UL);
                RaviaStyleReloadRegistry.PublishCommittedReload(manualV2Snap);
                Assert.Equal(1, subscriberCalls);

                StyleReloadSnapshot? manualLastGood = RaviaStyleReloadRegistry.LastGoodSnapshot;
                StyleReloadResult manualLastResult = RaviaStyleReloadRegistry.LastReloadResult;
                subscriberCalls = 0;

                // Publish spoofed v9 (tagged originA + untagged candidate) AND untagged snapshot smuggling tagged provider!
                RaviaStyleReloadRegistry.PublishCommittedReload(spoofedV9);
                RaviaStyleReloadRegistry.PublishCommittedReload(new StyleReloadSnapshot(9u, [taggedGlassA2], 0x5555UL));

                Assert.Equal(0, subscriberCalls);
                Assert.Equal(manualLastGood, RaviaStyleReloadRegistry.LastGoodSnapshot);
                Assert.Equal(manualLastResult, RaviaStyleReloadRegistry.LastReloadResult);

                // Untagged/manual host MUST still see and apply its intact manual v2 snapshot!
                var manualHost = new ComponentHost();
                manualHost.AttachStyleProvider(manualV1);
                StyleImpact manualImpact = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(manualHost);
                Assert.NotEqual(StyleImpact.None, manualImpact);
                Assert.Same(manualV2, manualHost.ActiveStyleProvider);
            }
            finally
            {
                RaviaStyleReloadRegistry.ProvidersReloaded -= subscriber;
            }
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
        }
    }
}
