using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Samples;

/// <summary>Route 32 (plan m10c F3a-3 K18): every format and the Basis file load, purge and remount recover.</summary>
public sealed class LoaderKtx2RouteTests
{
    [Fact]
    public async Task EveryFormatAndTheBasisFileLoad()
    {
        long retained = AssetWorker.Retained.Used;
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
        {
            LogicalWidth = 960,
            LogicalHeight = 540,
            EnableGpuRendering = true
        });

        async Task<string?> Expect(Func<string?, bool> done)
        {
            long until = Environment.TickCount64 + 5000;
            string? actual;
            do
            {
                _ = host.AdvanceTime(1f / 60);
                actual = (await host.FindByKeyAsync("ktx2-result"))?.Text;
                if (done(actual)) return actual;
                Thread.Sleep(2);
            }
            while (Environment.TickCount64 < until);
            Assert.Fail($"Unexpected route text: {actual}");
            return actual;
        }

        static bool Loaded(string? text) => text?.Contains(" · uastc→", StringComparison.Ordinal) == true;

        await host.TapAsync(UiTarget.ByKey("route-loader-ktx2"));
        string? loaded = await Expect(Loaded);
        Assert.StartsWith("Astc4x4 7L · Bc7 7L · Etc2Rgba8 7L · Rgba8 7L · uastc→", loaded, StringComparison.Ordinal);
        Assert.Matches(@"uastc→\w+ 7L$", loaded);
        await host.TapAsync(UiTarget.ByKey("ktx2-purge"));
        await Expect(static t => t?.StartsWith("Purged", StringComparison.Ordinal) == true);
        await host.TapAsync(UiTarget.ByKey("ktx2-reload"));
        await Expect(Loaded);
        await host.TapAsync(UiTarget.ByKey("route-seams"));
        Assert.Null(await host.FindByKeyAsync("ktx2-result"));
        await host.TapAsync(UiTarget.ByKey("route-loader-ktx2"));
        await Expect(Loaded);
        await host.TapAsync(UiTarget.ByKey("route-seams"));
        for (int i = 0; i < 4; i++) _ = host.AdvanceTime(1f / 60);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>
    /// The routes serve the committed GLB as parts, because the mobile loader refuses a file of 8 MiB or more; the parts
    /// are exactly the GLB's binary chunk.
    /// </summary>
    [Fact]
    public void TheHelmetPartsFitTheMobileFileLimitAndCoverTheBinaryChunk()
    {
        byte[] glb = File.ReadAllBytes(SciFiHelmet.Locate());
        var bin = new MemoryStream();
        foreach (string part in new[] { "helmet.gltf", "helmet-0.bin", "helmet-1.bin" })
        {
            using Stream stream = SciFiHelmet.Open("SciFiHelmet", part)!;
            Assert.InRange(stream.Length, 1, (8 << 20) - 1);
            if (part.EndsWith(".bin", StringComparison.Ordinal)) stream.CopyTo(bin);
            Assert.Equal(1, stream.Seek(1, SeekOrigin.Begin));
            Assert.InRange(stream.ReadByte(), 0, 255);
        }

        Assert.Null(SciFiHelmet.Open("SciFiHelmet", "other.bin"));
        Assert.True(glb.AsSpan(glb.Length - (int)bin.Length).SequenceEqual(bin.ToArray()));
    }

    /// <summary>Every buffer view and accessor of the phone layout reads the bytes it reads in the GLB, from one part.</summary>
    [Fact]
    public void EveryViewAndAccessorOfThePhoneLayoutReadsItsOwnBytes()
    {
        byte[] glb = File.ReadAllBytes(SciFiHelmet.Locate());
        int length = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        JsonNode source = JsonNode.Parse(glb.AsSpan(20, length))!;
        ReadOnlySpan<byte> bin = glb.AsSpan(28 + length);
        JsonNode split = JsonNode.Parse(Read("helmet.gltf"))!;
        byte[][] parts = [Read("helmet-0.bin"), Read("helmet-1.bin")];
        Assert.Equal(parts.Select(static p => p.Length), split["buffers"]!.AsArray().Select(static b => (int)b!["byteLength"]!));
        JsonArray views = split["bufferViews"]!.AsArray(), old = source["bufferViews"]!.AsArray();
        Assert.Equal(old.Count, views.Count);
        for (int i = 0; i < views.Count; i++)
        {
            int size = (int)views[i]!["byteLength"]!;
            Assert.Equal((int)old[i]!["byteLength"]!, size);
            Assert.True(parts[(int)views[i]!["buffer"]!].AsSpan(At(views[i]!), size).SequenceEqual(bin.Slice(At(old[i]!), size)), $"view {i}");
        }

        foreach (JsonNode? accessor in split["accessors"]!.AsArray())
        {
            JsonNode view = views[(int)accessor!["bufferView"]!]!;
            int lanes = (string)accessor["type"]! switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, _ => 4 };
            Assert.InRange(At(accessor) + ((int)accessor["count"]! * lanes * 4), 1, (int)view["byteLength"]!);
            Assert.Equal(0, At(view) % 4);
        }

        static int At(JsonNode node) => (int?)node["byteOffset"] ?? 0;

        static byte[] Read(string part)
        {
            using Stream stream = SciFiHelmet.Open("SciFiHelmet", part)!;
            var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
    }

    [Fact]
    public void ModelsThatCannotBeCutAreRefusedWithAReason()
    {
        static string Json(string views, string images = """[{"bufferView":0},{"bufferView":1}]""") =>
            $$"""{"buffers":[{"byteLength":32}],"bufferViews":{{views}},"images":{{images}}}""";

        // A missing byteOffset is 0.
        (byte[] gltf, int middle, int end) = SciFiHelmet.Split(Encoding.UTF8.GetBytes(Json("""[{"buffer":0,"byteLength":16},{"buffer":0,"byteOffset":16,"byteLength":16}]""")));
        Assert.Equal((16, 32), (middle, end));
        Assert.Equal((1, 0), ((int)JsonNode.Parse(gltf)!["bufferViews"]![1]!["buffer"]!, (int)JsonNode.Parse(gltf)!["bufferViews"]![1]!["byteOffset"]!));

        foreach ((string json, string why) in new[]
        {
            (Json("""[{"byteLength":17},{"byteOffset":16,"byteLength":16}]"""), "buffer view 0 crosses"),
            (Json("""[{"byteLength":16},{"byteOffset":16,"byteLength":17}]"""), "buffer view 1 crosses"),
            (Json("""[{"byteLength":14},{"byteOffset":14,"byteLength":16}]"""), "aligned"),
            (Json("""[{"byteLength":16},{"byteLength":16}]"""), "aligned"),
            (Json("""[{"byteLength":16}]""", """[{"bufferView":0}]"""), "no second image"),
            (Json("""[{"byteLength":16}]""", """[{"bufferView":0},{"uri":"a.png"}]"""), "no second image"),
        })
        {
            Assert.Contains(why, Assert.Throws<InvalidDataException>(() => SciFiHelmet.Split(Encoding.UTF8.GetBytes(json))).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PartStreamsRejectNegativePositions()
    {
        using Stream stream = SciFiHelmet.Open("SciFiHelmet", "helmet-1.bin")!;
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Seek(-1, SeekOrigin.Begin));
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Seek(-stream.Length - 1, SeekOrigin.End));
        Assert.Equal(stream.Length - 1, stream.Seek(-1, SeekOrigin.End));
        Assert.Equal(stream.Length - 2, stream.Seek(-1, SeekOrigin.Current));
        stream.Position = stream.Length + 5;
        Assert.Equal(0, stream.Read(new byte[4]));
    }

    /// <summary>The SciFiHelmet toggle loads the ASTC model, hides it again and returns every byte.</summary>
    [Ravia.Three.Tests.Rendering.MacOsGoldenFact]
    public async Task TheHelmetToggleLoadsAndReleases()
    {
        long retained = AssetWorker.Retained.Used;
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
        {
            LogicalWidth = 960,
            LogicalHeight = 540,
            EnableGpuRendering = true
        });

        async Task<string?> Expect(string key, Func<string?, bool> done)
        {
            long until = Environment.TickCount64 + 10000;
            string? actual;
            do
            {
                _ = host.AdvanceTime(1f / 60);
                actual = (await host.FindByKeyAsync(key))?.Text;
                if (done(actual)) return actual;
                Thread.Sleep(2);
            }
            while (Environment.TickCount64 < until);
            Assert.Fail($"Unexpected route text: {actual}");
            return actual;
        }

        await host.TapAsync(UiTarget.ByKey("route-loader-ktx2"));
        await Expect("ktx2-result", static t => t?.Contains(" · uastc→", StringComparison.Ordinal) == true);
        // A refused load says why; the next tap loads it.
        long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        Assert.True(AssetWorker.Transient.TryReserve(held));
        try
        {
            await host.TapAsync(UiTarget.ByKey("ktx2-helmet"));
            await Expect("ktx2-helmet-result", static t => t?.StartsWith("SciFiHelmet failed · Limit", StringComparison.Ordinal) == true);
        }
        finally
        {
            AssetWorker.Transient.Release(held);
        }

        await host.TapAsync(UiTarget.ByKey("ktx2-helmet"));
        string? shown = await Expect("ktx2-helmet-result", static t => t?.StartsWith("SciFiHelmet · GPU", StringComparison.Ordinal) == true);
        // Read after the helmet's upload was committed, so its four 2,048 px ASTC chains are in the figure.
        var figure = System.Text.RegularExpressions.Regex.Match(shown!, @"GPU textures ([\d.]+) MiB$");
        Assert.True(figure.Success, shown);
        Assert.InRange(double.Parse(figure.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 5, 64);
        await host.TapAsync(UiTarget.ByKey("ktx2-helmet"));
        Assert.Null(await host.FindByKeyAsync("ktx2-helmet-result"));
        await host.TapAsync(UiTarget.ByKey("ktx2-helmet"));
        await Expect("ktx2-helmet-result", static t => t?.StartsWith("SciFiHelmet · GPU", StringComparison.Ordinal) == true);
        await host.TapAsync(UiTarget.ByKey("route-seams"));
        for (int i = 0; i < 4; i++) _ = host.AdvanceTime(1f / 60);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }
}
