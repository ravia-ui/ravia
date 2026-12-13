using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Ravia.Cli;
using Ravia.NativeModules.Generated;
using Ravia.Rust;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public enum LiveBridgeMode : int
{
    Standard = 1,
    Turbo = 2,
}

[RaviaNativeModule(
    Name = "LiveSwiftBridge",
    AppleLibrary = "RaviaLaneBW5LiveSwift",
    Target = NativeModuleTarget.Apple,
    AsyncPoolCapacity = 8,
    EventPoolCapacity = 8,
    SkipDllImportResolver = true)]
public sealed partial class LiveSwiftBridgeModule
{
    [RaviaNativeMethod]
    public partial int PingSync(int seed);

    [RaviaNativeMethod]
    public partial bool ToggleMode(bool flag, LiveBridgeMode mode);

    [RaviaNativeMethod]
    public partial int HashUtf8(string input);

    [RaviaNativeMethod]
    public partial string FormatLarge(string prefix, int repeatCount);

    [RaviaNativeMethod]
    public partial int GetFormatLargeCallCount();

    [RaviaNativeMethod]
    public partial int ChecksumBytes(ReadOnlySpan<byte> payload);

    [RaviaNativeMethod]
    public partial ValueTask NotifyAsync(int code, CancellationToken cancellationToken = default);

    [RaviaNativeMethod]
    public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

    [RaviaNativeMethod]
    public partial ValueTask<string> GreetAsync(string name, CancellationToken cancellationToken = default);

    [RaviaNativeMethod]
    public partial ValueTask<int> FailAsync(int errorCode, string message, CancellationToken cancellationToken = default);

    [RaviaNativeMethod]
    public partial void SetUnregisteredForTest(bool unregistered);

    [RaviaNativeMethod]
    public partial void TriggerTicks(ulong token, int count);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
}

public sealed class LaneBW5NativeModuleRuntimeTests
{
    private const string LiveSwiftModuleDeclSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Ravia;

        namespace Ravia.Tests;

        public enum LiveBridgeMode : int { Standard = 1, Turbo = 2 }

        [RaviaNativeModule(
            Name = "LiveSwiftBridge",
            AppleLibrary = "RaviaLaneBW5LiveSwift",
            Target = NativeModuleTarget.Apple,
            AsyncPoolCapacity = 8,
            EventPoolCapacity = 8,
            SkipDllImportResolver = true)]
        public sealed partial class LiveSwiftBridgeModule
        {
            [RaviaNativeMethod]
            public partial int PingSync(int seed);

            [RaviaNativeMethod]
            public partial bool ToggleMode(bool flag, LiveBridgeMode mode);

            [RaviaNativeMethod]
            public partial int HashUtf8(string input);

            [RaviaNativeMethod]
            public partial string FormatLarge(string prefix, int repeatCount);

            [RaviaNativeMethod]
            public partial int GetFormatLargeCallCount();

            [RaviaNativeMethod]
            public partial int ChecksumBytes(ReadOnlySpan<byte> payload);

            [RaviaNativeMethod]
            public partial ValueTask NotifyAsync(int code, CancellationToken cancellationToken = default);

            [RaviaNativeMethod]
            public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

            [RaviaNativeMethod]
            public partial ValueTask<string> GreetAsync(string name, CancellationToken cancellationToken = default);

            [RaviaNativeMethod]
            public partial ValueTask<int> FailAsync(int errorCode, string message, CancellationToken cancellationToken = default);

            [RaviaNativeMethod]
            public partial void SetUnregisteredForTest(bool unregistered);

            [RaviaNativeMethod]
            public partial void TriggerTicks(ulong token, int count);

            [RaviaNativeEvent]
            public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

            [RaviaNativeEvent]
            public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
        }
        """;

    private const string CustomSwiftTestImpl = """
        import Foundation

        public final class DefaultLiveSwiftBridgeImpl: LiveSwiftBridgeImpl, @unchecked Sendable {
            private let lock = NSLock()
            private var formatCalls: Int32 = 0
            private var subscribers: [UInt64: @Sendable (Int32, Double) -> Void] = [:]

            public init() {}

            public func pingSync(seed: Int32) -> Int32 {
                seed &* 2 &+ 1
            }

            public func toggleMode(flag: Bool, mode: Int32) -> Bool {
                !flag && mode == 2
            }

            public func hashUtf8(input: String) -> Int32 {
                var h: Int32 = 17
                for b in input.utf8 {
                    h = (h &* 31) &+ Int32(b)
                }
                return h
            }

            public func formatLarge(prefix: String, repeatCount: Int32) -> String {
                lock.lock()
                formatCalls += 1
                lock.unlock()
                let count = max(0, Int(repeatCount))
                return prefix + String(repeating: "A", count: count)
            }

            public func getFormatLargeCallCount() -> Int32 {
                lock.lock()
                defer { lock.unlock() }
                return formatCalls
            }

            public func checksumBytes(payload: Data) -> Int32 {
                var sum: Int32 = 0
                for b in payload {
                    sum &+= Int32(b)
                }
                return sum
            }

            public func notifyAsync(code: Int32, completion: @escaping @Sendable (Result<Void, Error>) -> Void) {
                if code < 0 {
                    completion(.failure(LiveSwiftBridgeNativeError(code: code, message: "negative code")))
                } else {
                    completion(.success(()))
                }
            }

            public func pingAsync(seed: Int32, completion: @escaping @Sendable (Result<Int32, Error>) -> Void) {
                completion(.success(seed &+ 100))
            }

            public func greetAsync(name: String, completion: @escaping @Sendable (Result<String, Error>) -> Void) {
                completion(.success("Hello, \(name)!"))
            }

            public func failAsync(errorCode: Int32, message: String, completion: @escaping @Sendable (Result<Int32, Error>) -> Void) {
                completion(.failure(LiveSwiftBridgeNativeError(code: errorCode, message: message)))
            }

            public func setUnregisteredForTest(unregistered: Bool) {
                if unregistered {
                    LiveSwiftBridgeBridge.register(nil)
                } else {
                    LiveSwiftBridgeBridge.resetToDefault()
                }
            }

            public func triggerTicks(token: UInt64, count: Int32) {
                lock.lock()
                let emitter = subscribers[token]
                lock.unlock()
                guard let emitter else { return }
                let n = max(0, Int(count))
                for i in 0..<n {
                    emitter(Int32(i), Double(i) * 0.5)
                }
            }

            public func subscribeTicks(token: UInt64, emit: @escaping @Sendable (Int32, Double) -> Void) {
                lock.lock()
                subscribers[token] = emit
                lock.unlock()
            }

            public func unsubscribeTicks(token: UInt64) {
                lock.lock()
                subscribers.removeValue(forKey: token)
                lock.unlock()
            }
        }
        """;

    private static int s_fallbackRegistered;

    // Must-Fail #5
    [Fact]
    public async Task LiveSwiftDylib_SyncSingleCallStringAsyncErrorAndStreaming_RoundTripAndZeroGc()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // 1. Generate Swift 6 bridge from ACTUAL SwiftStubEmitter via NativeModuleDiscovery.DiscoverFromSources.
        List<MetadataReference> refs = CollectRuntimeReferences();
        (string bridgeSwift, string defaultImplSwift) = NativeModuleCodegenHelper.EmitSwiftStubsFromSource(
            "LiveSwiftBridgeModule.cs",
            LiveSwiftModuleDeclSource,
            refs);

        // Verify 1:1 ABI parity between generated C# GeneratedEntryPoints and emitted Swift @_cdecl symbols.
        foreach (string ep in LiveSwiftBridgeModule.GeneratedEntryPoints)
        {
            Assert.Contains($"@_cdecl(\"{ep}\")", bridgeSwift, StringComparison.Ordinal);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-b5-swift-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 2a. Prove untouched generated Default<Name>Impl.swift compiles cleanly under Swift 6 strict concurrency.
            string defaultBridgePath = Path.Combine(tempDir, "LiveSwiftBridgeBridge.generated.swift");
            string defaultImplPath = Path.Combine(tempDir, "LiveSwiftBridgeImpl.swift");
            string defaultDylibPath = Path.Combine(tempDir, "libDefaultCheck.dylib");
            File.WriteAllText(defaultBridgePath, bridgeSwift);
            File.WriteAllText(defaultImplPath, defaultImplSwift);

            (int defExit, string defOut, string defErr) = RunSwiftc(
                ["-swift-version", "6", "-emit-library", "-O", defaultBridgePath, defaultImplPath, "-o", defaultDylibPath],
                tempDir);
            Assert.True(defExit == 0, $"Default Swift 6 stub failed to compile ({defExit}):\nSTDOUT:\n{defOut}\nSTDERR:\n{defErr}");

            // 2b. Compile the EXACT generated bridge with our live test implementation.
            string testImplPath = Path.Combine(tempDir, "TestLiveSwiftBridgeImpl.swift");
            string liveDylibPath = Path.Combine(tempDir, "libRaviaLaneBW5LiveSwift.dylib");
            File.WriteAllText(testImplPath, CustomSwiftTestImpl);

            (int liveExit, string liveOut, string liveErr) = RunSwiftc(
                ["-swift-version", "6", "-emit-library", "-O", defaultBridgePath, testImplPath, "-o", liveDylibPath],
                tempDir);
            Assert.True(liveExit == 0, $"Live Swift 6 test dylib failed to compile ({liveExit}):\nSTDOUT:\n{liveOut}\nSTDERR:\n{liveErr}");
            Assert.True(File.Exists(liveDylibPath));

            // 3. Wire __RaviaNativeModuleResolver through RustNativeLibraryResolver fallback (coexistence test).
            if (Interlocked.Exchange(ref s_fallbackRegistered, 1) == 0)
            {
                RustNativeLibraryResolver.RegisterFallbackResolver(
                    typeof(LaneBW5NativeModuleRuntimeTests).Assembly,
                    __RaviaNativeModuleResolver.Resolve);
            }

            __RaviaNativeModuleResolver.RegisterOverride("RaviaLaneBW5LiveSwift", liveDylibPath);
            var module = new LiveSwiftBridgeModule();

            // 4. Sync int, bool + enum, UTF-8 input, single-call >512 B UTF-8 output, ReadOnlySpan<byte>.
            Assert.Equal(43, module.PingSync(21));
            Assert.True(module.ToggleMode(false, LiveBridgeMode.Turbo));
            Assert.False(module.ToggleMode(true, LiveBridgeMode.Turbo));
            Assert.NotEqual(0, module.HashUtf8("hello-ravia-utf8"));

            int callsBefore = module.GetFormatLargeCallCount();
            string large = module.FormatLarge("B5:", 1024);
            int callsAfter = module.GetFormatLargeCallCount();
            Assert.Equal(3 + 1024, large.Length);
            Assert.StartsWith("B5:AAAA", large, StringComparison.Ordinal);
            Assert.Equal(callsBefore + 1, callsAfter); // Single-call writer executes native impl EXACTLY ONCE!

            ReadOnlySpan<byte> bytes = [1, 2, 3, 4, 5, 10];
            Assert.Equal(25, module.ChecksumBytes(bytes));

            // 5. Async ValueTask, ValueTask<int>, ValueTask<string>, and cross-assembly ExternalException error UTF-8.
            await module.NotifyAsync(1);
            Assert.Equal(142, await module.PingAsync(42));
            Assert.Equal("Hello, Ravia!", await module.GreetAsync("Ravia"));

            ExternalException err = await Assert.ThrowsAnyAsync<ExternalException>(async () =>
                await module.FailAsync(42, "swift utf8 failure 🚀"));
            Assert.Equal(42, err.ErrorCode);
            Assert.Equal("swift utf8 failure 🚀", err.Message);

            // 6. Streaming events: non-generic Action + zero-GC generic <TState>.
            int simpleCount = 0;
            double simpleSum = 0.0;
            using (LiveSwiftBridgeModule.EventSubscription sub = module.SubscribeTicks((seq, ts) =>
            {
                simpleCount++;
                simpleSum += seq + ts;
            }))
            {
                Assert.True(sub.IsValid);
                module.TriggerTicks(sub.Token, 4);
            }

            Assert.Equal(4, simpleCount);
            Assert.Equal(9.0, simpleSum, precision: 6);

            // 7. 0 B steady-state GC across 1,000 sync + UTF-8 <= 256 B + ReadOnlySpan<byte> + pooled ValueTask<int> + streaming TState iterations!
            var acc = new TickAccumulator();
            using (LiveSwiftBridgeModule.EventSubscription stateSub = module.SubscribeTicks(
                acc,
                static (TickAccumulator state, int seq, double ts) =>
                {
                    state.Count++;
                    state.LastSeq = seq;
                    state.Sum += ts;
                }))
            {
                byte[] payloadBuf = [10, 20, 30, 40, 50, 60, 70, 80];
                const string shortUtf8 = "ravia-zero-gc-utf8-key-under-256-bytes";

                // Warmup JIT, pools, and native bindings.
                for (int w = 0; w < 16; w++)
                {
                    _ = module.PingSync(w);
                    _ = module.HashUtf8(shortUtf8);
                    _ = module.ChecksumBytes(payloadBuf);
                    Assert.Equal(w + 100, await module.PingAsync(w));
                    module.TriggerTicks(stateSub.Token, 1);
                }

                acc.Count = 0;
                acc.Sum = 0.0;

                ZeroGcAssert.AssertZeroAllocations(
                    () =>
                    {
                        for (int i = 0; i < 1000; i++)
                        {
                            int s = module.PingSync(i);
                            int h = module.HashUtf8(shortUtf8);
                            int c = module.ChecksumBytes(payloadBuf);
                            if (s != (i * 2) + 1 || h == 0 || c != 360)
                            {
                                throw new InvalidOperationException("Unexpected sync result.");
                            }

                            ValueTask<int> vt = module.PingAsync(i);
                            int asyncResult = vt.IsCompletedSuccessfully ? vt.Result : vt.AsTask().GetAwaiter().GetResult();
                            if (asyncResult != i + 100)
                            {
                                throw new InvalidOperationException("Unexpected async result.");
                            }

                            module.TriggerTicks(stateSub.Token, 1);
                        }
                    },
                    warmupIterations: 2,
                    measuredIterations: 3,
                    label: "LaneBW5LiveSwiftSyncAsyncAndStreaming1000");

                Assert.True(acc.Count >= 3000);
            }

            // 8. Unregistered Swift impl invokes callback immediately with error (never deadlocks).
            module.SetUnregisteredForTest(true);
            ExternalException missingErr = await Assert.ThrowsAnyAsync<ExternalException>(async () =>
                await module.PingAsync(1));
            Assert.Equal(-1, missingErr.ErrorCode);
            Assert.Contains("not registered", missingErr.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            __RaviaNativeModuleResolver.ClearOverride("RaviaLaneBW5LiveSwift");
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // Must-Fail #6
    [Fact]
    public async Task AsyncPool_CancelUnregisterRaceDoubleAwaitAndOverflow_SafeAndAbaFree()
    {
        // 1. Concurrent CancellationToken cancel + late stale-generation callback (ABA-safe).
        var pool = new RaviaNativeAsyncPool<int>(capacity: 4);
        for (int round = 0; round < 200; round++)
        {
            using var cts = new CancellationTokenSource();
            ValueTask<int> vt1 = pool.Rent(cts.Token, out ulong token1);
            Assert.NotEqual(0UL, token1);

            Task cancelTask = Task.Run(() => cts.Cancel());
            Task completeTask = Task.Run(() => pool.TrySetResult(token1, round));
            await Task.WhenAll(cancelTask, completeTask);

            try
            {
                int val = await vt1;
                Assert.Equal(round, val);
            }
            catch (OperationCanceledException)
            {
                // Valid outcome when cancel won the race.
            }

            // Rent the recycled slot (generation G + 1) and fire a stale G callback — MUST NOT complete G + 1!
            ValueTask<int> vt2 = pool.Rent(CancellationToken.None, out ulong token2);
            Assert.NotEqual(token1, token2);
            Assert.False(pool.TrySetResult(token1, -9999));
            Assert.False(vt2.IsCompleted);
            Assert.True(pool.TrySetResult(token2, 777));
            Assert.Equal(777, await vt2);
        }

        // 2. Illegal double-await throws InvalidOperationException without corrupting the recycled slot.
        ValueTask<int> dbl = pool.Rent(CancellationToken.None, out ulong dblToken);
        Assert.True(pool.TrySetResult(dblToken, 123));
        Assert.Equal(123, await dbl);

        // Rent next slot BEFORE illegal second await to prove active slot is untouched.
        ValueTask<int> nextLive = pool.Rent(CancellationToken.None, out ulong nextToken);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => _ = await dbl);

        Assert.False(nextLive.IsCompleted);
        Assert.True(pool.TrySetResult(nextToken, 456));
        Assert.Equal(456, await nextLive);

        // Same double-await guard on void pool.
        var voidPool = new RaviaNativeAsyncVoidPool(capacity: 2);
        ValueTask voidVt = voidPool.Rent(CancellationToken.None, out ulong voidTok);
        Assert.True(voidPool.TrySetCompleted(voidTok));
        await voidVt;
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await voidVt);

        // 3. Burst > AsyncPoolCapacity (24 concurrent rents on a 4-slot pool) succeeds via overflow fallback.
        const int burstCount = 24;
        var tasks = new ValueTask<int>[burstCount];
        var tokens = new ulong[burstCount];
        for (int i = 0; i < burstCount; i++)
        {
            tasks[i] = pool.Rent(CancellationToken.None, out tokens[i]);
            Assert.NotEqual(0UL, tokens[i]);
        }

        for (int i = burstCount - 1; i >= 0; i--)
        {
            Assert.True(pool.TrySetResult(tokens[i], i * 10));
        }

        for (int i = 0; i < burstCount; i++)
        {
            Assert.Equal(i * 10, await tasks[i]);
        }

        // 4. Verify steady-state 0 B GC after burst drains.
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < 128; i++)
                {
                    ValueTask<int> vt = pool.Rent(CancellationToken.None, out ulong t);
                    pool.TrySetResult(t, i);
                    int r = vt.Result;
                    if (r != i)
                    {
                        throw new InvalidOperationException("Unexpected pooled value.");
                    }
                }
            },
            warmupIterations: 2,
            measuredIterations: 4,
            label: "RaviaNativeAsyncPoolSteadyStateZeroGc");
    }

    // Must-Fail #8
    [Fact]
    public void M3aNativeModuleSelfCheck_ZeroGcDrawCallBudgetAndAotCompatible()
    {
        string repoRoot = FindRepoRoot();
        string m3aCsproj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "Ravia.Samples.M3a.csproj");
        string m3aExe = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "bin", "Debug", "net11.0", "Ravia.Samples.M3a");
        if (!File.Exists(m3aExe))
        {
            (int buildCode, string buildOut, string buildErr) = RunProcess(
                "dotnet",
                ["build", m3aCsproj, "-c", "Debug", "--no-restore", "-nr:false"],
                repoRoot);
            if (buildCode != 0)
            {
                (buildCode, buildOut, buildErr) = RunProcess(
                    "dotnet",
                    ["build", m3aCsproj, "-c", "Debug", "-nr:false"],
                    repoRoot);
            }

            Assert.True(buildCode == 0, $"Failed to build Ravia.Samples.M3a:{Environment.NewLine}{buildOut}{Environment.NewLine}{buildErr}");
        }

        Assert.True(File.Exists(m3aExe), $"Expected Debug AppHost binary at '{m3aExe}'.");
        (int exitCode, string stdout, string stderr) = RunProcess(m3aExe, ["--check-native-module"], repoRoot);
        Assert.True(exitCode == 0, $"M3a --check-native-module failed (exit {exitCode}):{Environment.NewLine}{stdout}{Environment.NewLine}{stderr}");
        Assert.Contains("native-module-check=ok", stdout, StringComparison.Ordinal);
        Assert.Contains("syncAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("poolAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("eventAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("drawCallsOk=true", stdout, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test output directory.");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, string[] args, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        for (int i = 0; i < args.Length; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }

    // Round 1 Regression: EventTable concurrent subscribe/dispose/fire ABA safety & overflow table coverage.
    [Fact]
    public async Task EventTable_ConcurrentSubscribeDisposeFire_IsAbaSafeAndHandlesOverflow()
    {
        var table = new RaviaNativeEventTable<TestEventSlot>(capacity: 2);
        var freeList = new System.Collections.Concurrent.ConcurrentStack<TestEventSlot>();

        TestEventSlot RentSlot(int expectedId)
        {
            if (!freeList.TryPop(out TestEventSlot? slot))
            {
                slot = new TestEventSlot(freeList);
            }

            slot.OwnerId = expectedId;
            return slot;
        }

        int mismatches = 0;
        long totalInvokes = 0;
        long staleTokens = 0;
        ulong sharedToken = 0UL;

        using var cts = new CancellationTokenSource();

        // Writer thread rapidly subscribes & disposes recycling the same 2 table slots and pooled slot objects.
        Task writer = Task.Run(() =>
        {
            for (int iter = 1; iter <= 2000; iter++)
            {
                TestEventSlot slot = RentSlot(iter);
                ulong tok = table.Register(slot);
                Volatile.Write(ref sharedToken, tok);
                if ((iter & 7) == 0)
                {
                    Thread.SpinWait(20);
                }

                if (table.TryRemove(tok, out TestEventSlot? removed))
                {
                    removed.MarkDisposed();
                }

                // Stale token lookup after remove MUST fail.
                if (table.TryEnterInvoke(tok, out TestEventSlot? stale))
                {
                    stale.ExitInvoke();
                    Interlocked.Increment(ref staleTokens);
                }
            }

            cts.Cancel();
        });

        // Reader threads continuously try to fire the current (and slightly stale) tokens.
        Task[] readers = new Task[3];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    ulong tok = Volatile.Read(ref sharedToken);
                    if (tok == 0UL)
                    {
                        continue;
                    }

                    if (table.TryEnterInvoke(tok, out TestEventSlot? live))
                    {
                        try
                        {
                            // ActiveToken MUST match tok while invoked, and OwnerId MUST remain non-zero (never cleared while active).
                            if (Volatile.Read(ref live.ActiveToken) != tok || live.OwnerId <= 0)
                            {
                                Interlocked.Increment(ref mismatches);
                            }

                            Interlocked.Increment(ref totalInvokes);
                        }
                        finally
                        {
                            live.ExitInvoke();
                        }
                    }
                }
            });
        }

        await writer;
        await Task.WhenAll(readers);

        Assert.Equal(0, mismatches);
        Assert.Equal(0L, staleTokens);
        Assert.True(totalInvokes >= 0L);

        // Overflow (> capacity) registration, TryEnterInvoke, and TryRemove coverage.
        var overflowTable = new RaviaNativeEventTable<TestEventSlot>(capacity: 2);
        var tokens = new ulong[8];
        for (int i = 0; i < tokens.Length; i++)
        {
            tokens[i] = overflowTable.Register(new TestEventSlot(freeList) { OwnerId = i + 100 });
            Assert.NotEqual(0UL, tokens[i]);
        }

        Assert.NotEqual(0UL, tokens[2] & (1UL << 63));
        for (int i = 0; i < tokens.Length; i++)
        {
            Assert.True(overflowTable.TryEnterInvoke(tokens[i], out TestEventSlot? slot));
            Assert.Equal(i + 100, slot.OwnerId);
            slot.ExitInvoke();
        }

        for (int i = 0; i < tokens.Length; i++)
        {
            Assert.True(overflowTable.TryRemove(tokens[i], out TestEventSlot? removed));
            removed.MarkDisposed();
            Assert.False(overflowTable.TryEnterInvoke(tokens[i], out _));
            Assert.False(overflowTable.TryRemove(tokens[i], out _));
        }
    }

    // Round 1 Regression: Disposed-CTS Rent + Abandon(StateCompleted) race & RaviaNativeAsyncVoidPool cancel/exception/overflow.
    [Fact]
    public async Task AsyncPools_DisposedCtsAbandonRaceAndVoidPoolCoverage_ZeroSlotLeak()
    {
        const ulong OverflowBit = 1UL << 63;

        // 1. Disposed non-canceled CTS must NOT leak pooled slots on either RaviaNativeAsyncPool<T> or RaviaNativeAsyncVoidPool.
        var intPool = new RaviaNativeAsyncPool<int>(capacity: 2);
        var voidPool = new RaviaNativeAsyncVoidPool(capacity: 2);

        for (int i = 0; i < 16; i++)
        {
            CancellationToken disposedCt;
            using (var cts = new CancellationTokenSource())
            {
                disposedCt = cts.Token;
            }

            ValueTask<int> ivt = intPool.Rent(disposedCt, out ulong iTok);
            Assert.Equal(0UL, iTok & OverflowBit);
            Assert.True(intPool.TrySetResult(iTok, i));
            Assert.Equal(i, await ivt);

            ValueTask vvt = voidPool.Rent(disposedCt, out ulong vTok);
            Assert.Equal(0UL, vTok & OverflowBit);
            Assert.True(voidPool.TrySetCompleted(vTok));
            await vvt;
        }

        // 2. Abandon() AFTER StateCompleted (e.g. concurrent cancel won before native call threw) must return the slot cleanly.
        for (int i = 0; i < 16; i++)
        {
            using var cts1 = new CancellationTokenSource();
            _ = intPool.Rent(cts1.Token, out ulong iTok);
            Assert.Equal(0UL, iTok & OverflowBit);
            cts1.Cancel();
            intPool.Abandon(iTok);

            using var cts2 = new CancellationTokenSource();
            _ = voidPool.Rent(cts2.Token, out ulong vTok);
            Assert.Equal(0UL, vTok & OverflowBit);
            cts2.Cancel();
            voidPool.Abandon(vTok);

            // Also Abandon after TrySetResult / TrySetCompleted before caller returns.
            _ = intPool.Rent(CancellationToken.None, out ulong iTok2);
            Assert.Equal(0UL, iTok2 & OverflowBit);
            Assert.True(intPool.TrySetResult(iTok2, 99));
            intPool.Abandon(iTok2);

            _ = voidPool.Rent(CancellationToken.None, out ulong vTok2);
            Assert.Equal(0UL, vTok2 & OverflowBit);
            Assert.True(voidPool.TrySetCompleted(vTok2));
            voidPool.Abandon(vTok2);
        }

        // 3. RaviaNativeAsyncVoidPool cancel, exception, and overflow (> capacity) burst coverage.
        using (var cancelCts = new CancellationTokenSource())
        {
            ValueTask canceledVt = voidPool.Rent(cancelCts.Token, out ulong cancelTok);
            Assert.NotEqual(0UL, cancelTok);
            cancelCts.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await canceledVt);
        }

        ValueTask faultedVt = voidPool.Rent(CancellationToken.None, out ulong faultTok);
        Assert.True(voidPool.TrySetException(faultTok, new ExternalException("void fault", -42)));
        ExternalException faultEx = await Assert.ThrowsAsync<ExternalException>(async () => await faultedVt);
        Assert.Equal(-42, faultEx.ErrorCode);

        const int burst = 12;
        var voidTasks = new ValueTask[burst];
        var voidTokens = new ulong[burst];
        for (int i = 0; i < burst; i++)
        {
            voidTasks[i] = voidPool.Rent(CancellationToken.None, out voidTokens[i]);
            Assert.NotEqual(0UL, voidTokens[i]);
        }

        Assert.NotEqual(0UL, voidTokens[burst - 1] & OverflowBit);
        for (int i = 0; i < burst; i++)
        {
            if (i == burst - 1)
            {
                Assert.True(voidPool.TrySetException(voidTokens[i], new InvalidOperationException("overflow err")));
            }
            else
            {
                Assert.True(voidPool.TrySetCompleted(voidTokens[i]));
            }
        }

        for (int i = 0; i < burst - 1; i++)
        {
            await voidTasks[i];
        }

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await voidTasks[burst - 1]);
    }

    // Round 3 Regression (neon-b5-r3 #1): Inline SynchronizationContext.Post executing GetResult synchronously
    // inside _core.SetResult/_core.SetException/OnCancel MUST NOT spin-deadlock on StateCompleting and must recycle slots cleanly.
    [Fact]
    public async Task AsyncPools_InlineSynchronizationContext_DoesNotDeadlockAndRecyclesSlots()
    {
        Task run = Task.Run(static () =>
        {
            SynchronizationContext? prev = SynchronizationContext.Current;
            var inlineCtx = new InlineSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(inlineCtx);
            try
            {
                var pool = new RaviaNativeAsyncPool<int>(capacity: 2);
                var voidPool = new RaviaNativeAsyncVoidPool(capacity: 2);

                for (int i = 0; i < 16; i++)
                {
                    // 1. Generic pool: inline continuation on TrySetResult
                    ValueTask<int> vt = pool.Rent(CancellationToken.None, out ulong tok);
                    int observed = -1;
                    Task awaiter = AwaitValueAsync(vt, v => observed = v);
                    Assert.True(pool.TrySetResult(tok, i + 100));
                    Assert.True(awaiter.IsCompletedSuccessfully);
                    Assert.Equal(i + 100, observed);

                    // 2. Generic pool: inline continuation on TrySetException
                    ValueTask<int> errVt = pool.Rent(CancellationToken.None, out ulong errTok);
                    Exception? observedErr = null;
                    Task errAwaiter = AwaitValueErrorAsync(errVt, ex => observedErr = ex);
                    Assert.True(pool.TrySetException(errTok, new InvalidOperationException("inline boom")));
                    Assert.True(errAwaiter.IsCompletedSuccessfully);
                    Assert.IsType<InvalidOperationException>(observedErr);

                    // 3. Generic pool: inline continuation on CancellationToken cancel
                    using (var cts = new CancellationTokenSource())
                    {
                        ValueTask<int> cancelVt = pool.Rent(cts.Token, out ulong cancelTok);
                        bool canceled = false;
                        Task cancelAwaiter = AwaitValueCancelAsync(cancelVt, () => canceled = true);
                        cts.Cancel();
                        Assert.True(cancelAwaiter.IsCompletedSuccessfully);
                        Assert.True(canceled);
                        Assert.False(pool.TrySetResult(cancelTok, -1));
                    }

                    // 4. Void pool: inline continuation on TrySetCompleted, TrySetException, and cancel
                    ValueTask vvt = voidPool.Rent(CancellationToken.None, out ulong vtok);
                    bool voidDone = false;
                    Task vAwaiter = AwaitVoidAsync(vvt, () => voidDone = true);
                    Assert.True(voidPool.TrySetCompleted(vtok));
                    Assert.True(vAwaiter.IsCompletedSuccessfully);
                    Assert.True(voidDone);

                    ValueTask verrVt = voidPool.Rent(CancellationToken.None, out ulong verrTok);
                    Exception? vObservedErr = null;
                    Task verrAwaiter = AwaitVoidErrorAsync(verrVt, ex => vObservedErr = ex);
                    Assert.True(voidPool.TrySetException(verrTok, new InvalidOperationException("inline void boom")));
                    Assert.True(verrAwaiter.IsCompletedSuccessfully);
                    Assert.IsType<InvalidOperationException>(vObservedErr);

                    using (var vcts = new CancellationTokenSource())
                    {
                        ValueTask vcVt = voidPool.Rent(vcts.Token, out ulong vcTok);
                        bool vCanceled = false;
                        Task vcAwaiter = AwaitVoidCancelAsync(vcVt, () => vCanceled = true);
                        vcts.Cancel();
                        Assert.True(vcAwaiter.IsCompletedSuccessfully);
                        Assert.True(vCanceled);
                        Assert.False(voidPool.TrySetCompleted(vcTok));
                    }
                }

                // Verify all slots recycled cleanly (no overflow bit on subsequent rents).
                const ulong overflowBit = 1UL << 63;
                ValueTask<int> finalVt = pool.Rent(CancellationToken.None, out ulong finalTok);
                Assert.Equal(0UL, finalTok & overflowBit);
                Assert.True(pool.TrySetResult(finalTok, 999));
                Assert.Equal(999, finalVt.Result);

                ValueTask finalVoidVt = voidPool.Rent(CancellationToken.None, out ulong finalVoidTok);
                Assert.Equal(0UL, finalVoidTok & overflowBit);
                Assert.True(voidPool.TrySetCompleted(finalVoidTok));
                finalVoidVt.GetAwaiter().GetResult();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prev);
            }
        });

        Task completed = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(run, completed);
        await run;
    }

    private static async Task AwaitValueAsync(ValueTask<int> vt, Action<int> onResult) => onResult(await vt);

    private static async Task AwaitValueErrorAsync(ValueTask<int> vt, Action<Exception> onError)
    {
        try
        {
            _ = await vt;
        }
        catch (Exception ex)
        {
            onError(ex);
        }
    }

    private static async Task AwaitValueCancelAsync(ValueTask<int> vt, Action onCanceled)
    {
        try
        {
            _ = await vt;
        }
        catch (OperationCanceledException)
        {
            onCanceled();
        }
    }

    private static async Task AwaitVoidAsync(ValueTask vt, Action onDone)
    {
        await vt;
        onDone();
    }

    private static async Task AwaitVoidErrorAsync(ValueTask vt, Action<Exception> onError)
    {
        try
        {
            await vt;
        }
        catch (Exception ex)
        {
            onError(ex);
        }
    }

    private static async Task AwaitVoidCancelAsync(ValueTask vt, Action onCanceled)
    {
        try
        {
            await vt;
        }
        catch (OperationCanceledException)
        {
            onCanceled();
        }
    }

    private sealed class InlineSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    private sealed class TestEventSlot(System.Collections.Concurrent.ConcurrentStack<TestEventSlot> pool) : RaviaNativeEventSlotBase
    {
        public int OwnerId;

        internal override void ReturnToPool()
        {
            OwnerId = 0;
            pool.Push(this);
        }
    }

    private sealed class TickAccumulator
    {
        public int Count;
        public int LastSeq;
        public double Sum;
    }

    private static List<MetadataReference> CollectRuntimeReferences()
    {
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fileName = Path.GetFileName(dll);
                if ((fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                     fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                     fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase)) &&
                    File.Exists(dll) &&
                    seen.Add(dll))
                {
                    refs.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        return refs;
    }

    private static (int ExitCode, string Stdout, string Stderr) RunSwiftc(string[] args, string workingDir)
    {
        var psi = new ProcessStartInfo("/usr/bin/swiftc")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        for (int i = 0; i < args.Length; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start swiftc.");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }
}
