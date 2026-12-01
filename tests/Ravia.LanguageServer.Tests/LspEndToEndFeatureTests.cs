using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LspEndToEndFeatureTests
{
    private const string SampleAppCs = """
        namespace SampleApp;

        /// <summary>Represents a single chat bubble message.</summary>
        public readonly record struct ChatMessage(int Id, string Body, bool IsUser);

        public partial class App
        {
            private readonly ChatMessage[] _messages = new[]
            {
                new ChatMessage(1, "Hello Ravia!", true),
            };

            private string _draftMessage = string.Empty;

            /// <summary>Handles live text updates from the message input box.</summary>
            private void HandleMessageInput(in Ravia.UiEvent e)
            {
                _draftMessage = e.TextValue;
            }

            private void HandleSend()
            {
                _draftMessage = string.Empty;
            }
        }

        public partial class CounterCard : Ravia.RaviaComponent
        {
            [Ravia.Parameter]
            public string Title { get; set; } = string.Empty;
        }

        public enum ChatRole { User, Assistant }
        public interface IChatSink { void Push(string body); }
        """;

    private const string SampleAppRavia = """
        <Col Class="flex-1 p-4 gap-3 bg-base">
            <ScrollView Class="flex-1 flex-col-reverse bg-surface p-3 gap-2">
                @foreach (ChatMessage msg in _messages)
                {
                    @if (msg.IsUser)
                    {
                        <Row @key="msg.Id" Class="justify-end">
                            <Box Class="p-3 bg-accent rounded-xl">
                                <Col Class="gap-1">
                                    <Text Class="text-sm text-white">@msg.Body</Text>
                                </Col>
                            </Box>
                        </Row>
                    }
                }
            </ScrollView>
            <Row Class="gap-2">
                <TextInput Value="@_draftMessage"
                           OnInput="@HandleMessageInput"
                           OnSubmit="@HandleSend"
                           Class="flex-1 h-11 px-3 bg-surface rounded-lg text-primary" />
                <CounterCard Title="@_draftMessage" />
            </Row>
        </Col>
        """;

    private static DirectCompilationWorkspace CreateTestWorkspace(string appPath, string cardPath)
    {
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
        };
        var csFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [appPath + ".cs"] = SampleAppCs,
        };
        var peerRavia = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [cardPath] = "<Box><Text>Card</Text></Box>",
        };
        return new DirectCompilationWorkspace(refs, csFiles, peerRavia);
    }

    private static (OpenDocument Doc, DirectCompilationWorkspace Workspace, string AppPath, string CardPath) CreateOpenSample(string? overrideText = null)
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_e2e_sample");
        string appPath = Path.Combine(root, "App.ravia");
        string cardPath = Path.Combine(root, "CounterCard.ravia");
        string uri = PositionMapper.FilePathToUri(appPath);
        string text = overrideText ?? SampleAppRavia;

        var store = new DocumentStore();
        OpenDocument doc = store.Upsert(uri, 1, text);
        Ravia.Compiler.Parsing.RazorDocumentModel adjustedParsed =
            Ravia.Compiler.Parsing.RazorParser.Parse(appPath, text, "SampleApp", root);
        var adjustedDoc = new OpenDocument
        {
            Uri = doc.Uri,
            FilePath = doc.FilePath,
            Version = doc.Version,
            Text = text,
            Positions = doc.Positions,
            Parsed = adjustedParsed,
            Projected = Projection.VirtualCSharpProjector.Project(adjustedParsed, text),
            RootNamespace = "SampleApp",
            ProjectDirectory = root,
        };

        return (adjustedDoc, CreateTestWorkspace(appPath, cardPath), appPath, cardPath);
    }

    [Fact]
    public async Task DiagnosticsAndCodeAction_PinpointsUnknownTailwindTokenAndPreservesVariantPrefix()
    {
        string broken = """
            <Col Class="flex-1 bg-acccent hover:bg-acccent p-4">
                <Text>Hi</Text>
            </Col>
            """;

        (OpenDocument doc, DirectCompilationWorkspace ws, _, _) = CreateOpenSample(broken);
        using (ws)
        {
            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, ws, CancellationToken.None);
            List<LspDiagnostic> rav010 = diags.Where(d => d.Code == "RAV010").ToList();
            Assert.Equal(2, rav010.Count);

            // First diagnostic covers ONLY `bg-acccent` (not the entire Class attribute).
            LspDiagnostic first = rav010[0];
            int s0 = doc.Positions.GetOffset(first.Range.Start);
            int e0 = doc.Positions.GetOffset(first.Range.End);
            Assert.Equal("bg-acccent", broken.Substring(s0, e0 - s0));

            // Second diagnostic covers ONLY `hover:bg-acccent`.
            LspDiagnostic second = rav010[1];
            int s1 = doc.Positions.GetOffset(second.Range.Start);
            int e1 = doc.Positions.GetOffset(second.Range.End);
            Assert.Equal("hover:bg-acccent", broken.Substring(s1, e1 - s1));

            // Quick-fix actions replace ONLY the misspelled token and preserve `hover:`.
            List<LspCodeAction> actions = CodeActionHandler.Handle(doc, new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = doc.Uri },
                Range = first.Range,
                Context = new CodeActionContext { Diagnostics = rav010 },
            });
            Assert.Equal(2, actions.Count);
            Assert.Equal("quickfix", actions[0].Kind);
            Assert.Equal("bg-accent", actions[0].Edit!.Changes[doc.Uri][0].NewText);
            Assert.Equal("hover:bg-accent", actions[1].Edit!.Changes[doc.Uri][0].NewText);
        }
    }

    [Fact]
    public async Task Completion_CoversTailwindTagsAttributesCustomParamsIncompleteMemberAccessAndSymbols()
    {
        // 1. Tailwind completion + variant prefix with explicit TextEdit replacement range.
        string tw = "<Col Class=\"flex-1 flex-col-";
        (OpenDocument d1, DirectCompilationWorkspace ws1, _, _) = CreateOpenSample(tw);
        using (ws1)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d1, d1.Positions.GetPosition(tw.Length), ws1, CancellationToken.None);
            LspCompletionItem rev = Assert.Single(list.Items, i => i.Label == "flex-col-reverse");
            Assert.NotNull(rev.TextEdit);
            Assert.Equal("flex-col-reverse", rev.TextEdit!.NewText);
            Assert.Equal(tw.IndexOf("flex-col-", StringComparison.Ordinal), rev.TextEdit.Range.Start.Character);
            Assert.Equal(tw.Length, rev.TextEdit.Range.End.Character);
        }

        string twVar = "<Button Class=\"hover:bg-";
        (OpenDocument d1v, DirectCompilationWorkspace ws1v, _, _) = CreateOpenSample(twVar);
        using (ws1v)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d1v, d1v.Positions.GetPosition(twVar.Length), ws1v, CancellationToken.None);
            LspCompletionItem hoverAccent = Assert.Single(list.Items, i => i.Label == "hover:bg-accent");
            Assert.NotNull(hoverAccent.TextEdit);
            Assert.Equal("hover:bg-accent", hoverAccent.TextEdit!.NewText);
            Assert.Equal(twVar.IndexOf("hover:bg-", StringComparison.Ordinal), hoverAccent.TextEdit.Range.Start.Character);
            Assert.Equal(twVar.Length, hoverAccent.TextEdit.Range.End.Character);
        }

        // Mid-token Tailwind completion replaces the full existing token (`flex-|col-reverse` -> `flex-col`).
        string twMid = "<Col Class=\"flex-1 flex-col-reverse\">";
        int midPos = twMid.IndexOf("flex-col-reverse", StringComparison.Ordinal) + "flex-".Length;
        (OpenDocument d1m, DirectCompilationWorkspace ws1m, _, _) = CreateOpenSample(twMid);
        using (ws1m)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d1m, d1m.Positions.GetPosition(midPos), ws1m, CancellationToken.None);
            LspCompletionItem flexCol = Assert.Single(list.Items, i => i.Label == "flex-col");
            Assert.NotNull(flexCol.TextEdit);
            int tokStart = twMid.IndexOf("flex-col-reverse", StringComparison.Ordinal);
            Assert.Equal(tokStart, flexCol.TextEdit!.Range.Start.Character);
            Assert.Equal(tokStart + "flex-col-reverse".Length, flexCol.TextEdit.Range.End.Character);
        }

        // 2. Tag completion includes Ravia primitives AND peer `.ravia` components.
        string tagSrc = "<Col><C";
        (OpenDocument d2, DirectCompilationWorkspace ws2, _, _) = CreateOpenSample(tagSrc);
        using (ws2)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d2, d2.Positions.GetPosition(tagSrc.Length), ws2, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Col");
            Assert.Contains(list.Items, i => i.Label == "CounterCard");
        }

        // 3. Primitive & custom `[Parameter]` attribute completion.
        string attrPrim = "<TextInput Pl";
        (OpenDocument d3, DirectCompilationWorkspace ws3, _, _) = CreateOpenSample(attrPrim);
        using (ws3)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d3, d3.Positions.GetPosition(attrPrim.Length), ws3, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Placeholder");
        }

        string attrCustom = "<CounterCard Ti";
        (OpenDocument d3c, DirectCompilationWorkspace ws3c, _, _) = CreateOpenSample(attrCustom);
        using (ws3c)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d3c, d3c.Positions.GetPosition(attrCustom.Length), ws3c, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Title");
        }

        // 3b. Custom `[Parameter]` completion honors `SemanticSnapshot.EffectiveNamespace` even when initial Parsed.Namespace differs.
        string widgetMarkup = "<Widget Cap";
        string widgetPath = Path.Combine(Path.GetTempPath(), "ravia_eff_ns", "App.ravia");
        Ravia.Compiler.Parsing.RazorDocumentModel staleParsed =
            Ravia.Compiler.Parsing.RazorParser.Parse(widgetPath, widgetMarkup, "StaleFallbackNs", Path.GetDirectoryName(widgetPath));
        var staleDoc = new OpenDocument
        {
            Uri = PositionMapper.FilePathToUri(widgetPath),
            FilePath = widgetPath,
            Version = 1,
            Text = widgetMarkup,
            Positions = new PositionMapper(widgetMarkup),
            Parsed = staleParsed,
            Projected = Projection.VirtualCSharpProjector.Project(staleParsed, widgetMarkup),
            RootNamespace = "StaleFallbackNs",
            ProjectDirectory = Path.GetDirectoryName(widgetPath)!,
        };
        using var evaluatedNsWs = new EffectiveNamespaceOverrideWorkspace(
            "Demo.Widgets",
            "namespace Demo.Widgets; public partial class Widget : Ravia.RaviaComponent { [Ravia.Parameter] public string Caption { get; set; } = string.Empty; }");
        LspCompletionList widgetAttrs = await CompletionHandler.HandleAsync(
            staleDoc,
            staleDoc.Positions.GetPosition(widgetMarkup.Length),
            evaluatedNsWs,
            CancellationToken.None);
        Assert.Contains(widgetAttrs.Items, i => i.Label == "Caption");

        // 4. Incomplete C# member access (`@msg.` inside `@foreach`!)
        string incompleteMember = """
            <Col>
                @foreach (ChatMessage msg in _messages)
                {
                    <Text>@msg.</Text>
                }
            </Col>
            """;
        int dotCaret = incompleteMember.IndexOf("@msg.", StringComparison.Ordinal) + "@msg.".Length;
        (OpenDocument d4, DirectCompilationWorkspace ws4, _, _) = CreateOpenSample(incompleteMember);
        using (ws4)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d4, d4.Positions.GetPosition(dotCaret), ws4, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Id");
            Assert.Contains(list.Items, i => i.Label == "Body");
            Assert.Contains(list.Items, i => i.Label == "IsUser");
        }

        // 4b. Incomplete C# member access after indexer (`@_messages[0].`)!
        string indexedMember = "<Col><Text>@_messages[0].</Text></Col>";
        int idxDotCaret = indexedMember.IndexOf("@_messages[0].", StringComparison.Ordinal) + "@_messages[0].".Length;
        (OpenDocument d4b, DirectCompilationWorkspace ws4b, _, _) = CreateOpenSample(indexedMember);
        using (ws4b)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d4b, d4b.Positions.GetPosition(idxDotCaret), ws4b, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Id");
            Assert.Contains(list.Items, i => i.Label == "Body");
            Assert.Contains(list.Items, i => i.Label == "IsUser");
        }

        // 5. Event handler method completion (`OnInput="@Handle`).
        string eventPrefix = "<TextInput OnInput=\"@Handle";
        (OpenDocument d5, DirectCompilationWorkspace ws5, _, _) = CreateOpenSample(eventPrefix);
        using (ws5)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d5, d5.Positions.GetPosition(eventPrefix.Length), ws5, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "HandleMessageInput");
            Assert.Contains(list.Items, i => i.Label == "HandleSend");
        }
    }

    [Fact]
    public async Task GoToDefinitionAndHover_ResolveCodeBehindSymbolsPeerComponentsTailwindAndPrimitives()
    {
        (OpenDocument doc, DirectCompilationWorkspace ws, string appPath, string cardPath) = CreateOpenSample();
        using (ws)
        {
            // 1. Go-to-Definition on `ChatMessage` -> `App.ravia.cs`.
            int cmOff = doc.Text.IndexOf("ChatMessage", StringComparison.Ordinal) + 2;
            LspLocation? cmDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(cmOff), ws, CancellationToken.None);
            Assert.NotNull(cmDef);
            Assert.Equal(PositionMapper.FilePathToUri(appPath + ".cs"), cmDef!.Value.Uri);
            Assert.Equal(3, cmDef.Value.Range.Start.Line);

            // 2. Go-to-Definition on `HandleMessageInput` -> `App.ravia.cs` (both mid-token and end-of-identifier caret).
            int hmStart = doc.Text.IndexOf("HandleMessageInput", StringComparison.Ordinal);
            int hmOff = hmStart + 4;
            LspLocation? hmDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(hmOff), ws, CancellationToken.None);
            Assert.NotNull(hmDef);
            Assert.Equal(PositionMapper.FilePathToUri(appPath + ".cs"), hmDef!.Value.Uri);
            Assert.Equal(15, hmDef.Value.Range.Start.Line);

            int hmEnd = hmStart + "HandleMessageInput".Length;
            LspLocation? hmEndDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(hmEnd), ws, CancellationToken.None);
            Assert.NotNull(hmEndDef);
            Assert.Equal(PositionMapper.FilePathToUri(appPath + ".cs"), hmEndDef!.Value.Uri);
            Assert.Equal(15, hmEndDef.Value.Range.Start.Line);

            // 3. Go-to-Definition on `<CounterCard>` -> `CounterCard.ravia`.
            int ccOff = doc.Text.IndexOf("CounterCard", StringComparison.Ordinal) + 3;
            LspLocation? ccDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(ccOff), ws, CancellationToken.None);
            Assert.NotNull(ccDef);
            Assert.Equal(PositionMapper.FilePathToUri(cardPath), ccDef!.Value.Uri);

            // 4. Hover on C# symbol includes signature AND XML `<summary>`.
            LspHover? hmHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(hmOff), ws, CancellationToken.None);
            Assert.NotNull(hmHover);
            Assert.Contains("HandleMessageInput", hmHover!.Contents.Value, StringComparison.Ordinal);
            Assert.Contains("Handles live text updates", hmHover.Contents.Value, StringComparison.Ordinal);

            // 5. Hover on Tailwind token `flex-col-reverse`.
            int twOff = doc.Text.IndexOf("flex-col-reverse", StringComparison.Ordinal) + 5;
            LspHover? twHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(twOff), ws, CancellationToken.None);
            Assert.NotNull(twHover);
            Assert.Contains("flex-col-reverse", twHover!.Contents.Value, StringComparison.Ordinal);

            // 6. Hover on Ravia primitive `<ScrollView`.
            int svOff = doc.Text.IndexOf("ScrollView", StringComparison.Ordinal) + 2;
            LspHover? svHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(svOff), ws, CancellationToken.None);
            Assert.NotNull(svHover);
            Assert.Contains("<ScrollView>", svHover!.Contents.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SemanticTokens_EmitsStrictlySortedNonOverlappingSingleLineTokensForSymbols()
    {
        (OpenDocument doc, DirectCompilationWorkspace ws, _, _) = CreateOpenSample();
        using (ws)
        {
            SemanticTokensResult result = await SemanticTokensHandler.HandleAsync(doc, ws, CancellationToken.None);
            Assert.True(result.Data.Length > 0);
            Assert.Equal(0, result.Data.Length % 5);

            var decoded = new List<(int Line, int Start, int Length, int Type, string Text)>();
            int line = 0;
            int col = 0;
            int prevEndLine = -1;
            int prevEndCol = -1;

            for (int i = 0; i < result.Data.Length; i += 5)
            {
                int dLine = result.Data[i];
                int dStart = result.Data[i + 1];
                int len = result.Data[i + 2];
                int type = result.Data[i + 3];

                Assert.True(dLine >= 0);
                Assert.True(dStart >= 0);
                Assert.True(len > 0);

                line += dLine;
                col = dLine == 0 ? col + dStart : dStart;

                if (line == prevEndLine)
                {
                    Assert.True(col >= prevEndCol, $"Overlap detected at line {line}: col {col} < prevEnd {prevEndCol}");
                }

                int off = doc.Positions.GetOffset(new LspPosition(line, col));
                string slice = doc.Text.Substring(off, len);
                Assert.DoesNotContain('\n', slice);
                decoded.Add((line, col, len, type, slice));

                prevEndLine = line;
                prevEndCol = col + len;
            }

            // Must classify ChatMessage (struct = 2), _messages (field = 7), HandleMessageInput (method = 5).
            Assert.Contains(decoded, t => t.Text == "ChatMessage" && t.Type == 2);
            Assert.Contains(decoded, t => t.Text == "_messages" && t.Type == 7);
            Assert.Contains(decoded, t => t.Text == "HandleMessageInput" && t.Type == 5);
        }
    }

    [Fact]
    public async Task LspServer_FullJsonRpcLifecycleOverPairedStreams()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_lsp_e2e_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string appPath = Path.Combine(tempDir, "App.ravia");
            string appCsPath = appPath + ".cs";
            File.WriteAllText(appCsPath, SampleAppCs.Replace("namespace SampleApp;", $"namespace {Path.GetFileName(tempDir)};"));
            string uri = PositionMapper.FilePathToUri(appPath);
            string csUri = PositionMapper.FilePathToUri(appCsPath);

            var messages = new List<string>
            {
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } }),
                JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "initialized" }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didOpen",
                    @params = new { textDocument = new { uri, languageId = "ravia", version = 1, text = "<Col Class=\"bg-acccent\"><Text>Hi</Text></Col>" } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 2,
                    method = "textDocument/completion",
                    @params = new { textDocument = new { uri }, position = new { line = 0, character = 16 } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 3,
                    method = "textDocument/hover",
                    @params = new { textDocument = new { uri }, position = new { line = 0, character = 2 } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 4,
                    method = "textDocument/semanticTokens/full",
                    @params = new { textDocument = new { uri } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 5,
                    method = "textDocument/codeAction",
                    @params = new
                    {
                        textDocument = new { uri },
                        range = new { start = new { line = 0, character = 12 }, end = new { line = 0, character = 22 } },
                        context = new
                        {
                            diagnostics = new[]
                            {
                                new
                                {
                                    range = new { start = new { line = 0, character = 12 }, end = new { line = 0, character = 22 } },
                                    severity = 1,
                                    code = "RAV010",
                                    source = "ravia",
                                    message = "Unknown Tailwind utility 'bg-acccent'. Did you mean 'bg-accent'?",
                                },
                            },
                        },
                    },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didChange",
                    @params = new
                    {
                        textDocument = new { uri, version = 2 },
                        contentChanges = new[] { new { text = "<Col Class=\"bg-accent\"><Button OnClick=\"@HandleSend\">Go</Button></Col>" } },
                    },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 6,
                    method = "textDocument/definition",
                    @params = new { textDocument = new { uri }, position = new { line = 0, character = 44 } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didSave",
                    @params = new { textDocument = new { uri }, text = "<Col Class=\"bg-accent\"><Text>Saved</Text></Col>" },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "workspace/didChangeWatchedFiles",
                    @params = new { changes = new[] { new { uri = csUri, type = 2 } } },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 7,
                    method = "ravia/nonExistentMethod",
                    @params = new { },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didClose",
                    @params = new { textDocument = new { uri } },
                }),
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 8, method = "shutdown" }),
                JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "exit" }),
            };

            using var c2sServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
            using var c2sClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, c2sServer.ClientSafePipeHandle);
            using var s2cServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
            using var s2cClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, s2cServer.ClientSafePipeHandle);

            MetadataReference[] refs = { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) };
            using var ws = new DirectCompilationWorkspace(extraReferences: refs);
            using var clientTransport = new LspTransport(s2cClient, c2sServer);
            Task<int> serverTask = Task.Run(() => Program.RunAsync(c2sClient, s2cServer, workspace: ws, enableMsBuild: false));

            var received = new List<JsonRpcMessage>();
            async Task SendAndDrainAsync(string json, int? expectedId = null)
            {
                byte[] body = Encoding.UTF8.GetBytes(json);
                byte[] hdr = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
                await c2sServer.WriteAsync(hdr);
                await c2sServer.WriteAsync(body);
                await c2sServer.FlushAsync();

                if (expectedId.HasValue)
                {
                    while (true)
                    {
                        JsonRpcMessage? m = await clientTransport.ReadMessageAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
                        Assert.NotNull(m);
                        received.Add(m!);
                        if (m!.Id.HasValue && m.Id.Value.GetInt32() == expectedId.Value)
                        {
                            break;
                        }
                    }
                }
            }

            foreach (string json in messages)
            {
                using JsonDocument parsedMsg = JsonDocument.Parse(json);
                int? reqId = parsedMsg.RootElement.TryGetProperty("id", out JsonElement idEl) ? idEl.GetInt32() : null;
                await SendAndDrainAsync(json, reqId);
            }

            int code = await serverTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, code);

            Assert.Contains(received, m => m.Id.HasValue && m.Id.Value.GetInt32() == 1 && m.Result is not null);
            Assert.Contains(received, m => m.Method == "textDocument/publishDiagnostics");
            JsonRpcMessage defReply = Assert.Single(received, m => m.Id.HasValue && m.Id.Value.GetInt32() == 6);
            JsonElement defResult = Assert.IsType<JsonElement>(defReply.Result);
            Assert.Equal(JsonValueKind.Array, defResult.ValueKind);
            Assert.Equal(1, defResult.GetArrayLength());
            Assert.Equal(csUri, defResult[0].GetProperty("uri").GetString());
            Assert.Contains(received, m => m.Id.HasValue && m.Id.Value.GetInt32() == 7 && m.Error?.Code == -32601);
            Assert.Contains(received, m => m.Id.HasValue && m.Id.Value.GetInt32() == 8);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class NullWorkspace : IRoslynWorkspace
    {
        public Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default) => Task.FromResult<SemanticSnapshot?>(null);

        public void InvalidateFile(string filePath) { }
        public void Dispose() { }
    }

    private sealed class EffectiveNamespaceOverrideWorkspace : IRoslynWorkspace
    {
        private readonly string _effectiveNs;
        private readonly DirectCompilationWorkspace _inner;

        public EffectiveNamespaceOverrideWorkspace(string effectiveNs, string widgetCs)
        {
            _effectiveNs = effectiveNs;
            _inner = new DirectCompilationWorkspace(
                extraReferences: new[] { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) },
                inMemoryCsFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Widget.cs"] = widgetCs,
                });
        }

        public async Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default)
        {
            SemanticSnapshot? snap = await _inner.GetSemanticSnapshotAsync(document, probeRaviaOffset, probeExpression, ct);
            if (snap is null) return null;
            return new SemanticSnapshot
            {
                SemanticModel = snap.SemanticModel,
                ProjectedTree = snap.ProjectedTree,
                Projected = snap.Projected,
                PeerRaviaFilesByComponent = snap.PeerRaviaFilesByComponent,
                EffectiveNamespace = _effectiveNs,
            };
        }

        public void InvalidateFile(string filePath) => _inner.InvalidateFile(filePath);
        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public async Task RoslynSemanticDiagnostics_MapsUndefinedCSharpIdentifierBackToRaviaSpan()
    {
        const string source = """
            <Col Class="flex-1">
                <Text>@missingSymbolHere</Text>
            </Col>
            """;
        (OpenDocument doc, DirectCompilationWorkspace ws, _, _) = CreateOpenSample(source);
        using (ws)
        {
            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, ws, CancellationToken.None);
            LspDiagnostic csDiag = Assert.Single(diags, d => d.Source == "ravia-csharp" && d.Code == "CS0103");
            int s = doc.Positions.GetOffset(csDiag.Range.Start);
            int e = doc.Positions.GetOffset(csDiag.Range.End);
            Assert.Equal("missingSymbolHere", source.Substring(s, e - s));
        }
    }

    [Fact]
    public async Task NavigationFallbackAndInFileDefinitionAndProjectedCodeCompletion_WorkCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_lsp_fb_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string appPath = Path.Combine(tempDir, "App.ravia");
            string cbPath = appPath + ".cs";
            File.WriteAllText(cbPath, """
                namespace FallbackNs;
                public readonly record struct ItemDto(int Id);
                public partial class App
                {
                    private int _fieldVal;
                    public string PropVal { get; set; } = string.Empty;
                    private void ClickMe() { }
                }
                """);

            string src = """
                <Col>
                    @foreach (ItemDto item in System.Array.Empty<ItemDto>())
                    {
                        <Text>@_fieldVal @PropVal @_localNum</Text>
                    }
                    <Button OnClick="@ClickMe">Go</Button>
                </Col>
                @code {
                    private int _localNum = 1;
                    private void Touch() { _loc }
                }
                """;
            File.WriteAllText(appPath, src);

            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(appPath), 1, src);

            // 1. Syntax fallback definition when workspace snapshot is null (MSBuild warming up).
            using var nullWs = new NullWorkspace();
            foreach (string sym in new[] { "ItemDto", "_fieldVal", "PropVal", "ClickMe" })
            {
                int off = src.IndexOf(sym, StringComparison.Ordinal) + 1;
                LspLocation? loc = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(off), nullWs, CancellationToken.None);
                Assert.NotNull(loc);
                Assert.Equal(PositionMapper.FilePathToUri(cbPath), loc!.Value.Uri);
            }

            // 2. Definition on local `@code` field resolves back inside `.ravia` itself!
            MetadataReference[] refs = { MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location) };
            using var directWs = new DirectCompilationWorkspace(extraReferences: refs);
            int localUse = src.IndexOf("@_localNum", StringComparison.Ordinal) + 2;
            LspLocation? localDef = await NavigationAndHoverHandler.HandleDefinitionAsync(doc, doc.Positions.GetPosition(localUse), directWs, CancellationToken.None);
            Assert.NotNull(localDef);
            Assert.Equal(doc.Uri, localDef!.Value.Uri);

            // 3. Projected C# completion inside `@code` (without `@` trigger) + Tailwind variant list on empty Class.
            int codeCaret = src.IndexOf("_loc }", StringComparison.Ordinal) + 4;
            LspCompletionList codeItems = await CompletionHandler.HandleAsync(doc, doc.Positions.GetPosition(codeCaret), directWs, CancellationToken.None);
            Assert.Contains(codeItems.Items, i => i.Label == "_localNum");

            string emptyClass = "<Box Class=\"";
            (OpenDocument emptyDoc, DirectCompilationWorkspace wsEmpty, _, _) = CreateOpenSample(emptyClass);
            using (wsEmpty)
            {
                LspCompletionList twAll = await CompletionHandler.HandleAsync(emptyDoc, emptyDoc.Positions.GetPosition(emptyClass.Length), wsEmpty, CancellationToken.None);
                Assert.Contains(twAll.Items, i => i.Label == "hover:");
                Assert.Contains(twAll.Items, i => i.Label == "focus:");
                Assert.Contains(twAll.Items, i => i.Label == "active:");
                Assert.Contains(twAll.Items, i => i.Label == "flex-1");
            }

            // 4. Symbol completion covers enum, interface, struct, class, property, field, method.
            string atSym = "<Text>@";
            (OpenDocument atDoc, DirectCompilationWorkspace wsAt, _, _) = CreateOpenSample(atSym);
            using (wsAt)
            {
                LspCompletionList allSyms = await CompletionHandler.HandleAsync(atDoc, atDoc.Positions.GetPosition(atSym.Length), wsAt, CancellationToken.None);
                Assert.Contains(allSyms.Items, i => i.Label == "ChatRole" && i.Kind == LspCompletionItemKind.Enum);
                Assert.Contains(allSyms.Items, i => i.Label == "IChatSink" && i.Kind == LspCompletionItemKind.Interface);
                Assert.Contains(allSyms.Items, i => i.Label == "ChatMessage" && i.Kind == LspCompletionItemKind.Struct);
                Assert.Contains(allSyms.Items, i => i.Label == "CounterCard" && i.Kind == LspCompletionItemKind.Class);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class BlockingWorkspace : IRoslynWorkspace
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        }

        public void InvalidateFile(string filePath) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task LspServer_DoesNotBlockNewerMessagesAndHonorsCancelRequest()
    {
        using var c2sServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        using var c2sClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, c2sServer.ClientSafePipeHandle);
        using var s2cServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        using var s2cClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, s2cServer.ClientSafePipeHandle);

        using var blockingWs = new BlockingWorkspace();
        using var clientTransport = new LspTransport(s2cClient, c2sServer);
        Task<int> serverTask = Task.Run(() => Program.RunAsync(c2sClient, s2cServer, workspace: blockingWs, enableMsBuild: false));

        string uri = PositionMapper.FilePathToUri(Path.Combine(Path.GetTempPath(), "cancel_test", "App.ravia"));

        static async Task SendRawAsync(Stream s, object payload)
        {
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload, LspJson.Options);
            byte[] hdr = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            await s.WriteAsync(hdr);
            await s.WriteAsync(body);
            await s.FlushAsync();
        }

        static async Task<JsonRpcMessage> ReadNextResponseAsync(LspTransport transport)
        {
            while (true)
            {
                JsonRpcMessage? m = await transport.ReadMessageAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotNull(m);
                if (m!.Id.HasValue)
                {
                    return m;
                }
            }
        }

        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
        JsonRpcMessage initReply = await ReadNextResponseAsync(clientTransport);
        Assert.Equal(1, initReply.Id!.Value.GetInt32());

        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            method = "textDocument/didOpen",
            @params = new { textDocument = new { uri, languageId = "ravia", version = 1, text = "<Col Class=\"flex-col-\"><Text>Hi</Text></Col>" } },
        });

        // Start a slow semantic request (id = 10) that blocks inside BlockingWorkspace.
        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            id = 10,
            method = "textDocument/semanticTokens/full",
            @params = new { textDocument = new { uri } },
        });
        await blockingWs.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // While id=10 is blocked, send a fast syntax-tier Tailwind completion (id = 11) — must complete WITHOUT waiting for id=10!
        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            id = 11,
            method = "textDocument/completion",
            @params = new { textDocument = new { uri }, position = new { line = 0, character = 21 } },
        });

        JsonRpcMessage fastReply = await ReadNextResponseAsync(clientTransport);
        Assert.Equal(11, fastReply.Id!.Value.GetInt32());

        // Now cancel the blocked request id = 10 via $/cancelRequest and expect -32800 RequestCancelled!
        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            method = "$/cancelRequest",
            @params = new { id = 10 },
        });

        JsonRpcMessage cancelReply = await ReadNextResponseAsync(clientTransport);
        Assert.Equal(10, cancelReply.Id!.Value.GetInt32());
        Assert.NotNull(cancelReply.Error);
        Assert.Equal(-32800, cancelReply.Error!.Code);

        // Clean shutdown (also verify shutdown completes cleanly while didOpen's diagnostics get cancelled on close).
        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", method = "textDocument/didClose", @params = new { textDocument = new { uri } } });
        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", id = 12, method = "shutdown" });
        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", method = "exit" });

        int exitCode = await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task LspServer_ShutdownCancelsStalledWorkPromptlyWithoutHanging()
    {
        using var c2sServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        using var c2sClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, c2sServer.ClientSafePipeHandle);
        using var s2cServer = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        using var s2cClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, s2cServer.ClientSafePipeHandle);

        using var blockingWs = new BlockingWorkspace();
        using var clientTransport = new LspTransport(s2cClient, c2sServer);
        Task<int> serverTask = Task.Run(() => Program.RunAsync(c2sClient, s2cServer, workspace: blockingWs, enableMsBuild: false));

        string uri = PositionMapper.FilePathToUri(Path.Combine(Path.GetTempPath(), "shutdown_cancel_test", "App.ravia"));

        static async Task SendRawAsync(Stream s, object payload)
        {
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload, LspJson.Options);
            byte[] hdr = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            await s.WriteAsync(hdr);
            await s.WriteAsync(body);
            await s.FlushAsync();
        }

        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
        _ = await clientTransport.ReadMessageAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        // Open a clean doc so diagnostics ALSO enter BlockingWorkspace, plus start a stalled semanticTokens request (id = 20).
        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            method = "textDocument/didOpen",
            @params = new { textDocument = new { uri, languageId = "ravia", version = 1, text = "<Col><Text>Hi</Text></Col>" } },
        });
        await SendRawAsync(c2sServer, new
        {
            jsonrpc = "2.0",
            id = 20,
            method = "textDocument/semanticTokens/full",
            @params = new { textDocument = new { uri } },
        });
        await blockingWs.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Send shutdown WITHOUT closing or cancelling first: server must cancel all stalled work and reply cleanly!
        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", id = 21, method = "shutdown" });
        JsonRpcMessage? shutdownReply = null;
        while (true)
        {
            JsonRpcMessage? m = await clientTransport.ReadMessageAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(m);
            if (m!.Id.HasValue && m.Id.Value.GetInt32() == 21)
            {
                shutdownReply = m;
                break;
            }
        }

        Assert.NotNull(shutdownReply);
        Assert.Null(shutdownReply!.Error);

        await SendRawAsync(c2sServer, new { jsonrpc = "2.0", method = "exit" });
        int exitCode = await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task GpuViewport_CompletionHoverAndVirtualProjection_WorkEndToEnd()
    {
        // 1. Tag completion includes GpuViewport.
        string tagSrc = "<Col><Gpu";
        (OpenDocument d1, DirectCompilationWorkspace ws1, _, _) = CreateOpenSample(tagSrc);
        using (ws1)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d1, d1.Positions.GetPosition(tagSrc.Length), ws1, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "GpuViewport");
        }

        // 2. Attribute completion on <GpuViewport includes Viewport and OnPointerMove.
        string attrVp = "<GpuViewport Vi";
        (OpenDocument d2, DirectCompilationWorkspace ws2, _, _) = CreateOpenSample(attrVp);
        using (ws2)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d2, d2.Positions.GetPosition(attrVp.Length), ws2, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "Viewport");
        }

        string attrMove = "<GpuViewport OnPointerM";
        (OpenDocument d3, DirectCompilationWorkspace ws3, _, _) = CreateOpenSample(attrMove);
        using (ws3)
        {
            LspCompletionList list = await CompletionHandler.HandleAsync(d3, d3.Positions.GetPosition(attrMove.Length), ws3, CancellationToken.None);
            Assert.Contains(list.Items, i => i.Label == "OnPointerMove");
        }

        // 3. Hover on <GpuViewport> returns documentation.
        string hoverSrc = "<GpuViewport Class=\"flex-1\" />";
        int hoverPos = hoverSrc.IndexOf("GpuViewport", StringComparison.Ordinal) + 3;
        (OpenDocument d4, DirectCompilationWorkspace ws4, _, _) = CreateOpenSample(hoverSrc);
        using (ws4)
        {
            LspHover? hover = await NavigationAndHoverHandler.HandleHoverAsync(d4, d4.Positions.GetPosition(hoverPos), ws4, CancellationToken.None);
            Assert.NotNull(hover);
            Assert.Contains("IGpuViewport", hover!.Contents.Value, StringComparison.Ordinal);
        }

        // 4. VirtualCSharpProjector projects Viewport="@_vp" to global::Ravia.IGpuViewport?.
        string projSrc = "<GpuViewport Viewport=\"@_vp\" OnPointerMove=\"@OnMove\"><Text>HUD</Text></GpuViewport>";
        (OpenDocument d5, DirectCompilationWorkspace ws5, _, _) = CreateOpenSample(projSrc);
        using (ws5)
        {
            Assert.Contains("global::Ravia.IGpuViewport?", d5.Projected.ProjectedCode, StringComparison.Ordinal);
            Assert.Contains("_vp", d5.Projected.ProjectedCode, StringComparison.Ordinal);
        }
    }
}
