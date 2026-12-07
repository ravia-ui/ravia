using System.Text;
using Ravia.A2Ui;
using Xunit;

namespace Ravia.Tests.A2Ui;

public sealed class A2UiProtocolAndDataModelTests
{
    [Fact]
    public void MustFail1_CreateUpdateDelete_StrictV10_AndChunkedJsonlStreaming()
    {
        var errors = new List<A2UiProtocolError>();
        var session = new A2UiSession();
        session.ProtocolErrorOccurred += err => errors.Add(err);

        // Reject unsupported version != "1.0"
        Assert.False(session.IngestMessage("""{"version":"0.9","createSurface":{"surfaceId":"s1"}}"""u8, out A2UiProtocolError vErr));
        Assert.Equal(A2UiErrorCode.UnsupportedVersion, vErr.Code);

        // Atomic createSurface with inline dataModel before components
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "catalogId": "https://a2ui.org/specification/v1_0/catalogs/basic/catalog.json",
            "sendDataModel": true,
            "dataModel": {
              "user": { "name": "Alice", "a/b": "slash", "c~d": "tilde" },
              "items": [ { "id": "i1", "label": "First" }, { "id": "i2", "label": "Second" }, { "id": "i3", "label": "Third" } ]
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["title", "missing_later"] },
              { "id": "title", "component": "Text", "text": { "@path": "/user/name" } }
            ]
          }
        }
        """u8));

        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.NotNull(state);
        Assert.True(state!.SendDataModel);

        // RFC 6901 ~1 and ~0 unescaping
        Assert.True(state.DataModel.TryGetValue("/user/a~1b", out A2UiValue slashVal, out _));
        Assert.Equal("slash", slashVal.StringValue);
        Assert.True(state.DataModel.TryGetValue("/user/c~0d", out A2UiValue tildeVal, out _));
        Assert.Equal("tilde", tildeVal.StringValue);
        Assert.Equal("a~1b~0c", A2UiPointer.EscapeSegment("a/b~c"));

        // Strict v1.0 updateDataModel rejects omitted "value"
        Assert.False(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/user/name"}}"""u8, out A2UiProtocolError missingValErr));
        Assert.Equal(A2UiErrorCode.SchemaViolation, missingValErr.Code);

        // Strict v1.0 updateDataModel rejects non-object root "/" replacement
        Assert.False(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/","value":123}}"""u8, out A2UiProtocolError rootErr));
        Assert.Equal(A2UiErrorCode.SchemaViolation, rootErr.Code);

        // Explicit null deletes object key
        Assert.True(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/user/a~1b","value":null}}"""u8));
        Assert.False(state.DataModel.TryGetValue("/user/a~1b", out _, out _));

        // Explicit null splices array item and preserves surviving item StableNodeId
        Assert.True(state.DataModel.TryGetValue("/items/2", out A2UiValue thirdBefore, out _));
        uint thirdStableId = thirdBefore.StableNodeId;
        Assert.NotEqual(0u, thirdStableId);
        Assert.True(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/items/1","value":null}}"""u8));
        Assert.True(state.DataModel.TryGetValue("/items", out A2UiValue arrVal, out _));
        Assert.Equal(2, state.DataModel.GetArrayLength(arrVal.ContainerHandle));
        Assert.True(state.DataModel.TryGetValue("/items/1", out A2UiValue thirdAfter, out _));
        Assert.Equal(thirdStableId, thirdAfter.StableNodeId);

        // Auto-vivify missing intermediate objects on deep updateDataModel
        Assert.True(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/deep/nested/key","value":"ok"}}"""u8));
        Assert.True(state.DataModel.TryGetValue("/deep/nested/key", out A2UiValue deepVal, out _));
        Assert.Equal("ok", deepVal.StringValue);

        // updateComponents upsert
        Assert.True(session.IngestMessage("""
        {"version":"1.0","updateComponents":{"surfaceId":"s1","components":[{"id":"missing_later","component":"Text","text":"Arrived"}]}}
        """u8));
        Assert.True(state.TryGetComponent("missing_later", out A2UiComponentRecord? rec));
        Assert.NotNull(rec);

        // deleteSurface tears down surface & notifies handle
        A2UiSurfaceHandle handle = session.GetSurfaceHandle("s1");
        uint genBefore = handle.Generation;
        Assert.True(session.IngestMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"s1"}}"""u8));
        Assert.False(session.TryGetSurface("s1", out _));
        Assert.Null(handle.State);
        Assert.True(handle.Generation > genBefore);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public async Task MustFail1_BackgroundChunkedJsonlStream_AndFreeListReclamation()
    {
        var limits = new A2UiLimits { MaxDataNodesPerSurface = 64, MaxMessageBytes = 4096 };
        var session = new A2UiSession(limits: limits);
        A2UiSurfaceHandle handle = session.GetSurfaceHandle("stream_s");

        string jsonl =
            """{"version":"1.0","createSurface":{"surfaceId":"stream_s","dataModel":{"obj":{"a":1}},"components":[{"id":"root","component":"Text","text":{"@path":"/obj/a"}}]}}""" + "\n" +
            """{"agent_to_renderer":{"version":"1.0","updateDataModel":{"surfaceId":"stream_s","path":"/obj/a","value":"Updated ✨"}}}""" + "\n";

        // Split into tiny 5-byte chunks (splitting multi-byte UTF-8 emoji and JSON tokens!)
        byte[] allBytes = Encoding.UTF8.GetBytes(jsonl);
        static async IAsyncEnumerable<ReadOnlyMemory<byte>> SplitAsync(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i += 5)
            {
                int len = Math.Min(5, bytes.Length - i);
                await Task.Yield();
                yield return new ReadOnlyMemory<byte>(bytes, i, len);
            }
        }

        int count = await Task.Run(() => session.IngestAsync(SplitAsync(allBytes)));
        Assert.Equal(2, count);
        Assert.Equal(2, session.PendingMessageCount);

        // Flush on UI thread (suppressing handle self-notify)
        int flushed = session.FlushPending(suppressNotifyHandle: handle);
        Assert.Equal(2, flushed);
        Assert.Equal(0, session.PendingMessageCount);
        Assert.NotNull(handle.State);
        Assert.True(handle.State!.DataModel.TryGetValue("/obj/a", out A2UiValue val, out _));
        Assert.Equal("Updated ✨", val.StringValue);

        // Free-list subtree reclamation: 2,000 nested object overwrites never hit MaxDataNodesPerSurface = 64!
        byte[] overwrite = """{"version":"1.0","updateDataModel":{"surfaceId":"stream_s","path":"/obj","value":{"nested":{"x":1,"arr":[1,2,3]}}}}"""u8.ToArray();
        for (int i = 0; i < 2000; i++)
        {
            Assert.True(session.IngestMessage(overwrite, out A2UiProtocolError err), err.Message);
        }

        Assert.True(handle.State.DataModel.LiveNodeCount <= 10);

        // Oversized message rejected cleanly
        byte[] huge = new byte[limits.MaxMessageBytes + 128];
        Array.Fill(huge, (byte)' ');
        Assert.False(session.IngestMessage(huge, out A2UiProtocolError sizeErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, sizeErr.Code);
    }

    [Fact]
    public async Task MustFail8_BidirectionalRpc_CallRendererFunction_AndCallAgentFunction()
    {
        var outbound = new List<A2UiClientMessage>();
        var catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddFunction(new EchoRendererFunction())
            .Build();
        var session = new A2UiSession(catalog);
        session.ClientMessageProduced += msg => outbound.Add(msg);

        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"rpc1","dataModel":{"x":42}}}"""u8));

        // 1. Agent -> Renderer callRendererFunction
        Assert.True(session.IngestMessage("""
        {"version":"1.0","callRendererFunction":{"surfaceId":"rpc1","functionCallId":"fc_r1","call":{"@call":"echoValue","args":{"value":{"@path":"/x"}}}}}
        """u8));

        A2UiClientMessage resp = Assert.Single(outbound);
        Assert.Equal(A2UiClientMessageKind.RendererFunctionResponse, resp.Kind);
        Assert.Equal("fc_r1", resp.FunctionCallId);
        Assert.False(resp.HasError);
        Assert.Equal(42d, resp.ReturnValue.NumberValue);

        string respJson = A2UiProtocolSerializer.SerializeToString(in resp);
        Assert.Contains("\"rendererFunctionResponse\"", respJson, StringComparison.Ordinal);
        Assert.Contains("\"fc_r1\"", respJson, StringComparison.Ordinal);

        // 2. Renderer -> Agent callAgentFunction + agentFunctionResponse
        outbound.Clear();
        var call = new A2UiFunctionCall("verifyInventory", null, Array.Empty<A2UiNamedArg>());
        Task<A2UiAgentFunctionResult> pending = session.CallAgentFunctionAsync(
            "rpc1",
            call,
            [new A2UiResolvedProperty("flightId", A2UiValue.FromString("UA418"))]);

        A2UiClientMessage req = Assert.Single(outbound);
        Assert.Equal(A2UiClientMessageKind.CallAgentFunction, req.Kind);
        Assert.NotNull(req.FunctionCallId);
        string reqJson = A2UiProtocolSerializer.SerializeToString(in req);
        Assert.Contains("\"callAgentFunction\"", reqJson, StringComparison.Ordinal);
        Assert.Contains("\"verifyInventory\"", reqJson, StringComparison.Ordinal);

        Assert.True(session.IngestMessage(
            $$$"""{"version":"1.0","agentFunctionResponse":{"functionCallId":"{{{req.FunctionCallId}}}","value":"confirmed"}}"""));

        A2UiAgentFunctionResult completed = await pending;
        Assert.True(completed.Succeeded);
        Assert.Equal("confirmed", completed.Value.StringValue);
    }

    private sealed class EchoRendererFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "echoValue",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false);

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context) =>
            context.EvaluateArg(args, "value");
    }
}
