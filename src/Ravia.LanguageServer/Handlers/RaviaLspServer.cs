using System.Collections.Concurrent;
using System.Text.Json;
using Ravia.Compiler.Routing;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

/// <summary>
/// Core LSP 3.17 JSON-RPC request/notification dispatcher for <c>.ravia</c> and <c>.razor</c> files.
/// Keeps document state mutations strictly ordered on the read loop while dispatching slow workspace
/// requests and semantic diagnostics concurrently with full <c>$/cancelRequest</c> support.
/// </summary>
internal sealed class RaviaLspServer : IDisposable
{
    private const int RequestCancelledErrorCode = -32800;

    private readonly LspTransport _transport;
    private readonly IRoslynWorkspace _workspace;
    private readonly DocumentStore _documents = new();
    private readonly TextWriter? _logWriter;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _requestCtsById = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _diagCtsByUri = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, Task> _inFlightTasks = new();
    private readonly SemaphoreSlim _diagPublishLock = new(1, 1);
    private long _nextTaskId;
    private bool _shutdownRequested;

    public RaviaLspServer(LspTransport transport, IRoslynWorkspace workspace, TextWriter? logWriter = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _logWriter = logWriter;
        _workspace.AttachOpenDocumentProvider(SnapshotOpenDocumentTexts);
    }

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            JsonRpcMessage? message;
            try
            {
                message = await _transport.ReadMessageAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logWriter?.WriteLine($"[ravia-lsp] Transport read error: {ex.Message}");
                break;
            }

            if (message is null)
            {
                break;
            }

            if (string.Equals(message.Method, "exit", StringComparison.Ordinal))
            {
                CancelAllInFlightWork();
                await DrainInFlightTasksAsync().ConfigureAwait(false);
                return _shutdownRequested ? 0 : 1;
            }

            await DispatchAsync(message, ct).ConfigureAwait(false);
        }

        CancelAllInFlightWork();
        await DrainInFlightTasksAsync().ConfigureAwait(false);
        return 0;
    }

    private async Task DispatchAsync(JsonRpcMessage message, CancellationToken ct)
    {
        string method = message.Method ?? string.Empty;
        try
        {
            switch (method)
            {
                case "initialize":
                    if (message.Id.HasValue)
                    {
                        await _transport.SendResponseAsync(message.Id.Value, BuildInitializeResult(), ct).ConfigureAwait(false);
                    }

                    break;

                case "initialized":
                case "$/setTrace":
                    break;

                case "$/cancelRequest":
                    HandleCancelRequest(message.Params);
                    break;

                case "shutdown":
                    _shutdownRequested = true;
                    CancelAllInFlightWork();
                    await DrainInFlightTasksAsync().ConfigureAwait(false);
                    if (message.Id.HasValue)
                    {
                        await _transport.SendResponseAsync(message.Id.Value, null, ct).ConfigureAwait(false);
                    }

                    break;

                case "textDocument/didOpen":
                    await HandleDidOpenAsync(message.Params, ct).ConfigureAwait(false);
                    break;

                case "textDocument/didChange":
                    await HandleDidChangeAsync(message.Params, ct).ConfigureAwait(false);
                    break;

                case "textDocument/didSave":
                    await HandleDidSaveAsync(message.Params, ct).ConfigureAwait(false);
                    break;

                case "textDocument/didClose":
                    await HandleDidCloseAsync(message.Params, ct).ConfigureAwait(false);
                    break;

                case "workspace/didChangeWatchedFiles":
                    await HandleWatchedFilesChangedAsync(message.Params, ct).ConfigureAwait(false);
                    break;

                case "textDocument/completion":
                    StartRequestTask<TextDocumentPositionParams, LspCompletionList>(
                        message,
                        p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                        (doc, p, token) => doc is not null
                            ? CompletionHandler.HandleAsync(doc, p.Position, _workspace, token)
                            : Task.FromResult(new LspCompletionList()),
                        ct);
                    break;

                case "textDocument/hover":
                    StartRequestTask<TextDocumentPositionParams, LspHover?>(
                        message,
                        p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                        (doc, p, token) => doc is not null
                            ? NavigationAndHoverHandler.HandleHoverAsync(doc, p.Position, _workspace, token)
                            : Task.FromResult<LspHover?>(null),
                        ct);
                    break;

                case "textDocument/definition":
                    StartRequestTask<TextDocumentPositionParams, List<LspLocation>>(
                        message,
                        p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                        (doc, p, token) => doc is not null
                            ? NavigationAndHoverHandler.HandleDefinitionsAsync(doc, p.Position, _workspace, token)
                            : Task.FromResult(new List<LspLocation>()),
                        ct);
                    break;

                case "textDocument/prepareRename":
                    {
                        IReadOnlyDictionary<string, string> openTextsSnapshot = SnapshotOpenDocumentTexts();
                        StartRequestTask<TextDocumentPositionParams, PrepareRenameResult?>(
                            message,
                            p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                            (doc, p, token) => doc is not null
                                ? StylesheetRenameHandler.HandlePrepareRenameAsync(doc, p.Position, _workspace, openTextsSnapshot, token)
                                : Task.FromResult<PrepareRenameResult?>(null),
                            ct);
                        break;
                    }

                case "textDocument/rename":
                    {
                        IReadOnlyDictionary<string, string> openTextsSnapshot = SnapshotOpenDocumentTexts();
                        StartRequestTask<RenameParams, LspWorkspaceEdit>(
                            message,
                            p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                            (doc, p, token) => doc is not null
                                ? StylesheetRenameHandler.HandleRenameAsync(doc, p, _workspace, openTextsSnapshot, token)
                                : throw new LspRequestException(-32602, $"Document not open: {p.TextDocument.Uri}"),
                            ct);
                        break;
                    }

                case "textDocument/semanticTokens/full":
                    StartRequestTask<SemanticTokensParams, SemanticTokensResult>(
                        message,
                        p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                        (doc, _, token) => doc is not null
                            ? SemanticTokensHandler.HandleAsync(doc, _workspace, token)
                            : Task.FromResult(new SemanticTokensResult()),
                        ct);
                    break;

                case "textDocument/codeAction":
                    StartRequestTask<CodeActionParams, List<LspCodeAction>>(
                        message,
                        p => _documents.TryGet(p.TextDocument.Uri, out OpenDocument doc) ? doc : null,
                        (doc, p, _) => Task.FromResult(doc is not null
                            ? CodeActionHandler.Handle(doc, p)
                            : new List<LspCodeAction>()),
                        ct);
                    break;

                default:
                    if (message.Id.HasValue)
                    {
                        await _transport.SendErrorAsync(message.Id.Value, -32601, $"Method not found: {method}", ct).ConfigureAwait(false);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            _logWriter?.WriteLine($"[ravia-lsp] Error handling '{method}': {ex.Message}");
            if (message.Id.HasValue)
            {
                await _transport.SendErrorAsync(message.Id.Value, -32603, ex.Message, ct).ConfigureAwait(false);
            }
        }
    }

    private void StartRequestTask<TParams, TResult>(
        JsonRpcMessage message,
        Func<TParams, OpenDocument?> snapshotSelector,
        Func<OpenDocument?, TParams, CancellationToken, Task<TResult>> handler,
        CancellationToken serverCt)
    {
        if (!message.Id.HasValue)
        {
            return;
        }

        JsonElement id = message.Id.Value.Clone();
        string idKey = NormalizeIdKey(id);
        string method = message.Method ?? string.Empty;
        TParams? p = Deserialize<TParams>(message.Params);
        OpenDocument? docSnapshot = p is not null ? snapshotSelector(p) : null;

        var reqCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
        _requestCtsById[idKey] = reqCts;

        TrackBackgroundTask(async () =>
        {
            try
            {
                if (p is null)
                {
                    await _transport.SendResponseAsync(id, null, serverCt).ConfigureAwait(false);
                    return;
                }

                TResult result = await handler(docSnapshot, p, reqCts.Token).ConfigureAwait(false);
                if (reqCts.Token.IsCancellationRequested && !serverCt.IsCancellationRequested)
                {
                    await _transport.SendErrorAsync(id, RequestCancelledErrorCode, "Request cancelled", serverCt).ConfigureAwait(false);
                    return;
                }

                await _transport.SendResponseAsync(id, result, serverCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!serverCt.IsCancellationRequested)
            {
                await _transport.SendErrorAsync(id, RequestCancelledErrorCode, "Request cancelled", serverCt).ConfigureAwait(false);
            }
            catch (LspRequestException reqEx)
            {
                if (!serverCt.IsCancellationRequested)
                {
                    await _transport.SendErrorAsync(id, reqEx.ErrorCode, reqEx.Message, serverCt).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logWriter?.WriteLine($"[ravia-lsp] Error handling '{method}': {ex.Message}");
                if (!serverCt.IsCancellationRequested)
                {
                    await _transport.SendErrorAsync(id, -32603, ex.Message, serverCt).ConfigureAwait(false);
                }
            }
            finally
            {
                if (_requestCtsById.TryRemove(idKey, out CancellationTokenSource? removed))
                {
                    removed.Dispose();
                }
            }
        });
    }

    private void HandleCancelRequest(JsonElement? rawParams)
    {
        CancelRequestParams? p = Deserialize<CancelRequestParams>(rawParams);
        if (p is null || p.Id.ValueKind == JsonValueKind.Undefined)
        {
            return;
        }

        string idKey = NormalizeIdKey(p.Id);
        if (_requestCtsById.TryGetValue(idKey, out CancellationTokenSource? cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Request already completed.
            }
        }
    }

    private async Task HandleDidOpenAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DidOpenTextDocumentParams? p = Deserialize<DidOpenTextDocumentParams>(rawParams);
        if (p is null)
        {
            return;
        }

        OpenDocument doc;
        await _diagPublishLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            doc = _documents.Upsert(p.TextDocument.Uri, p.TextDocument.Version, p.TextDocument.Text);
            ScheduleDiagnosticsLocked(doc, ct);
            if (StylesheetProjectHelper.IsStylesheetOrThemeFile(doc.FilePath))
            {
                ReschedulePeerProjectDiagnosticsLocked(doc, ct);
            }
            else if (doc.Kind == OpenDocumentKind.RaviaMarkup && doc.Parsed.IsImportsFile)
            {
                RefreshDependentImportsDocumentsLocked(doc.FilePath, doc.Uri, ct);
            }
        }
        finally
        {
            _diagPublishLock.Release();
        }
    }

    private async Task HandleDidChangeAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DidChangeTextDocumentParams? p = Deserialize<DidChangeTextDocumentParams>(rawParams);
        if (p is null || p.ContentChanges.Count == 0)
        {
            return;
        }

        string latestText = p.ContentChanges[p.ContentChanges.Count - 1].Text;
        await _diagPublishLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OpenDocument? prior = _documents.TryGet(p.TextDocument.Uri, out OpenDocument existing) ? existing : null;
            OpenDocument doc = _documents.Upsert(p.TextDocument.Uri, p.TextDocument.Version, latestText);
            ScheduleDiagnosticsLocked(doc, ct);
            if (StylesheetProjectHelper.IsStylesheetOrThemeFile(doc.FilePath))
            {
                ReschedulePeerProjectDiagnosticsLocked(doc, ct);
            }
            else if (doc.Kind == OpenDocumentKind.RaviaMarkup && doc.Parsed.IsImportsFile)
            {
                RefreshDependentImportsDocumentsLocked(doc.FilePath, doc.Uri, ct);
            }
            else if (doc.Kind == OpenDocumentKind.RaviaMarkup && HavePageDirectivesChanged(prior, doc))
            {
                ReschedulePeerProjectDiagnosticsLocked(doc, ct);
            }
        }
        finally
        {
            _diagPublishLock.Release();
        }
    }

    private async Task HandleDidSaveAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DidSaveTextDocumentParams? p = Deserialize<DidSaveTextDocumentParams>(rawParams);
        if (p is null)
        {
            return;
        }

        string path = PositionMapper.UriToFilePath(p.TextDocument.Uri);
        Dictionary<string, IReadOnlySet<string>?> evaluatedRefs = SnapshotEvaluatedRefsForOpenDocuments();
        ProjectDiscovery.Invalidate(path);
        _workspace.InvalidateFile(path);

        await _diagPublishLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OpenDocument? prior = _documents.TryGet(p.TextDocument.Uri, out OpenDocument existingBeforeSave) ? existingBeforeSave : null;
            List<OpenDocument> affectedDocs = _documents.RefreshMetadata(
                path,
                filePath => evaluatedRefs.TryGetValue(filePath, out IReadOnlySet<string>? refs) ? refs : null);
            bool pagesChangedOrPresent = false;
            if (_documents.TryGet(p.TextDocument.Uri, out OpenDocument doc))
            {
                if (p.Text is not null)
                {
                    doc = _documents.Upsert(doc.Uri, doc.Version, p.Text);
                }

                pagesChangedOrPresent = doc.Kind == OpenDocumentKind.RaviaMarkup &&
                    (HavePageDirectivesChanged(prior, doc) || !doc.Parsed.Pages.IsEmpty);
                ScheduleDiagnosticsLocked(doc, ct);
            }

            if (ProjectDiscovery.IsImportsOrThemeFile(path) ||
                StylesheetProjectHelper.IsStylesheetOrThemeFile(path) ||
                pagesChangedOrPresent)
            {
                for (int i = 0; i < affectedDocs.Count; i++)
                {
                    if (!string.Equals(affectedDocs[i].Uri, p.TextDocument.Uri, StringComparison.Ordinal))
                    {
                        ScheduleDiagnosticsLocked(affectedDocs[i], ct);
                    }
                }
            }
        }
        finally
        {
            _diagPublishLock.Release();
        }
    }

    private async Task HandleDidCloseAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DidCloseTextDocumentParams? p = Deserialize<DidCloseTextDocumentParams>(rawParams);
        if (p is null)
        {
            return;
        }

        await _diagPublishLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OpenDocument? closedDoc = _documents.TryGet(p.TextDocument.Uri, out OpenDocument existing) ? existing : null;
            CancelDiagnosticsForUri(p.TextDocument.Uri);
            _documents.Remove(p.TextDocument.Uri);
            bool closedImports = closedDoc is not null &&
                closedDoc.Kind == OpenDocumentKind.RaviaMarkup &&
                closedDoc.Parsed.IsImportsFile;
            if (closedImports)
            {
                RefreshDependentImportsDocumentsLocked(closedDoc!.FilePath, closedDoc.Uri, ct);
            }

            await _transport.SendNotificationAsync(
                "textDocument/publishDiagnostics",
                new PublishDiagnosticsParams { Uri = p.TextDocument.Uri, Diagnostics = new List<LspDiagnostic>() },
                ct).ConfigureAwait(false);
            if (closedDoc is not null &&
                !closedImports &&
                (StylesheetProjectHelper.IsStylesheetOrThemeFile(closedDoc.FilePath) ||
                 (closedDoc.Kind == OpenDocumentKind.RaviaMarkup && !closedDoc.Parsed.Pages.IsEmpty)))
            {
                ReschedulePeerProjectDiagnosticsLocked(closedDoc, ct);
            }
        }
        finally
        {
            _diagPublishLock.Release();
        }
    }

    private async Task HandleWatchedFilesChangedAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DidChangeWatchedFilesParams? p = Deserialize<DidChangeWatchedFilesParams>(rawParams);
        if (p is null || p.Changes.Count == 0)
        {
            return;
        }

        Dictionary<string, IReadOnlySet<string>?> evaluatedRefs = SnapshotEvaluatedRefsForOpenDocuments();
        var uniquePaths = new HashSet<string>(StylesheetPathComparer.ExactComparer);
        for (int i = 0; i < p.Changes.Count; i++)
        {
            string changedPath = PositionMapper.UriToFilePath(p.Changes[i].Uri);
            if (uniquePaths.Add(changedPath))
            {
                ProjectDiscovery.Invalidate(changedPath);
                _workspace.InvalidateFile(changedPath);
            }
        }

        await _diagPublishLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<OpenDocument> affectedDocs = _documents.RefreshMetadata(
                uniquePaths,
                filePath => evaluatedRefs.TryGetValue(filePath, out IReadOnlySet<string>? refs) ? refs : null);
            for (int i = 0; i < affectedDocs.Count; i++)
            {
                ScheduleDiagnosticsLocked(affectedDocs[i], ct);
            }
        }
        finally
        {
            _diagPublishLock.Release();
        }
    }

    private Dictionary<string, string> SnapshotOpenDocumentTexts()
    {
        var map = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);
        foreach (OpenDocument d in _documents.AllOpenDocuments)
        {
            map[d.FilePath] = d.Text;
        }

        return map;
    }

    private static bool HavePageDirectivesChanged(OpenDocument? prior, OpenDocument current)
    {
        if (current.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return false;
        }

        if (prior is null || prior.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return !current.Parsed.Pages.IsEmpty;
        }

        if (prior.Parsed.Pages.IsEmpty && current.Parsed.Pages.IsEmpty)
        {
            return false;
        }

        return !PageComponentInput.FromDocument(prior.Parsed).Equals(PageComponentInput.FromDocument(current.Parsed));
    }

    private void RefreshDependentImportsDocumentsLocked(string importsFilePath, string importsUri, CancellationToken ct)
    {
        List<OpenDocument> affected = _documents.RefreshMetadata(importsFilePath);
        for (int i = 0; i < affected.Count; i++)
        {
            if (!string.Equals(affected[i].Uri, importsUri, StringComparison.Ordinal))
            {
                ScheduleDiagnosticsLocked(affected[i], ct);
            }
        }
    }

    private void ReschedulePeerProjectDiagnosticsLocked(OpenDocument changedDoc, CancellationToken ct)
    {
        foreach (OpenDocument peer in _documents.AllOpenDocuments)
        {
            if (string.Equals(peer.Uri, changedDoc.Uri, StringComparison.Ordinal))
            {
                continue;
            }

            if (StylesheetPathComparer.DirectoryPathsEqual(peer.ProjectDirectory, changedDoc.ProjectDirectory))
            {
                ScheduleDiagnosticsLocked(peer, ct);
            }
        }
    }

    private Dictionary<string, IReadOnlySet<string>?> SnapshotEvaluatedRefsForOpenDocuments()
    {
        var map = new Dictionary<string, IReadOnlySet<string>?>(StylesheetPathComparer.ExactComparer);
        foreach (OpenDocument doc in _documents.AllOpenDocuments)
        {
            if (!map.ContainsKey(doc.FilePath))
            {
                map[doc.FilePath] = _workspace.TryGetEvaluatedReferencedProjectDirectories(doc.FilePath);
            }
        }

        return map;
    }

    private void ScheduleDiagnosticsLocked(OpenDocument doc, CancellationToken serverCt)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
        if (_diagCtsByUri.TryGetValue(doc.Uri, out CancellationTokenSource? previous))
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Previous publish already finished.
            }
        }

        _diagCtsByUri[doc.Uri] = cts;

        TrackBackgroundTask(async () =>
        {
            try
            {
                List<LspDiagnostic> all = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, _workspace, cts.Token).ConfigureAwait(false);
                if (cts.Token.IsCancellationRequested)
                {
                    return;
                }

                await _diagPublishLock.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    if (cts.Token.IsCancellationRequested ||
                        !_documents.TryGet(doc.Uri, out OpenDocument latest) ||
                        !ReferenceEquals(latest, doc))
                    {
                        return;
                    }

                    await _transport.SendNotificationAsync(
                        "textDocument/publishDiagnostics",
                        new PublishDiagnosticsParams { Uri = doc.Uri, Version = doc.Version, Diagnostics = all },
                        serverCt).ConfigureAwait(false);
                }
                finally
                {
                    _diagPublishLock.Release();
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer edit, closed document, or shutdown.
            }
            catch (Exception ex)
            {
                _logWriter?.WriteLine($"[ravia-lsp] Diagnostics publish error: {ex.Message}");
            }
            finally
            {
                _diagCtsByUri.TryRemove(new KeyValuePair<string, CancellationTokenSource>(doc.Uri, cts));
                cts.Dispose();
            }
        });
    }

    private void CancelDiagnosticsForUri(string uri)
    {
        if (_diagCtsByUri.TryRemove(uri, out CancellationTokenSource? cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }
        }
    }

    private void TrackBackgroundTask(Func<Task> work)
    {
        long taskId = Interlocked.Increment(ref _nextTaskId);
        Task task = Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            finally
            {
                _ = ((IDictionary<long, Task>)_inFlightTasks).Remove(taskId);
            }
        });
        _inFlightTasks[taskId] = task;
        if (task.IsCompleted)
        {
            _ = ((IDictionary<long, Task>)_inFlightTasks).Remove(taskId);
        }
    }

    private void CancelAllInFlightWork()
    {
        foreach (CancellationTokenSource cts in _requestCtsById.Values)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }

        foreach (CancellationTokenSource cts in _diagCtsByUri.Values)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private async Task DrainInFlightTasksAsync()
    {
        Task[] snapshot = _inFlightTasks.Values.ToArray();
        if (snapshot.Length > 0)
        {
            await Task.WhenAll(snapshot).ConfigureAwait(false);
        }
    }

    private static string NormalizeIdKey(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => "s:" + id.GetString(),
        _ => "r:" + id.GetRawText(),
    };

    private static T? Deserialize<T>(JsonElement? rawParams) =>
        rawParams.HasValue
            ? JsonSerializer.Deserialize<T>(rawParams.Value.GetRawText(), LspJson.Options)
            : default;

    private static object BuildInitializeResult() => new
    {
        capabilities = new
        {
            textDocumentSync = new
            {
                openClose = true,
                change = 1, // Full sync
                save = new { includeText = true },
            },
            completionProvider = new
            {
                triggerCharacters = new[] { "<", " ", "\"", ".", ":", "@", "-" },
            },
            hoverProvider = true,
            definitionProvider = true,
            renameProvider = new
            {
                prepareProvider = true,
            },
            codeActionProvider = new
            {
                codeActionKinds = new[] { "quickfix" },
            },
            semanticTokensProvider = new
            {
                legend = new
                {
                    tokenTypes = SemanticTokensHandler.TokenTypes,
                    tokenModifiers = SemanticTokensHandler.TokenModifiers,
                },
                full = true,
            },
        },
        serverInfo = new
        {
            name = "Ravia.LanguageServer",
            version = "0.1.0",
        },
    };

    public void Dispose()
    {
        foreach (CancellationTokenSource cts in _requestCtsById.Values)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        _requestCtsById.Clear();

        foreach (CancellationTokenSource cts in _diagCtsByUri.Values)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        _diagCtsByUri.Clear();
        _diagPublishLock.Dispose();
        _workspace.Dispose();
        _transport.Dispose();
    }
}
