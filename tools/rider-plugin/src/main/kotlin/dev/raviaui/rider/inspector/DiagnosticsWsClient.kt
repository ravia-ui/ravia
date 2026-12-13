package dev.raviaui.rider.inspector

import com.google.gson.Gson
import com.google.gson.GsonBuilder
import com.google.gson.JsonElement
import java.io.Closeable
import java.net.URI
import java.net.http.HttpClient
import java.net.http.WebSocket
import java.time.Duration
import java.util.concurrent.CompletableFuture
import java.util.concurrent.CompletionStage
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference

internal class DiagnosticsRpcException(
    val code: Int,
    override val message: String
) : RuntimeException(message)

internal interface DiagnosticsPushListener {
    fun onFrameUpdated(event: DiagnosticsFrameUpdatedEvent) {}
    fun onNodePicked(event: DiagnosticsNodePickedEvent) {}
    fun onStyleOverrideChanged(event: DiagnosticsStyleOverrideChangedEvent) {}
    fun onDisconnected(reason: String) {}
}

/**
 * Native JDK 21 [java.net.http.WebSocket] JSON-RPC 2.0 client speaking Ravia.Diagnostics' loopback protocol.
 * Always issues [WebSocket.request](1) per fragment, enforces a 32 MiB cap, dispatches push events on a
 * single-thread FIFO executor so callbacks can safely invoke RPCs, and closes [HttpClient] cleanly on dispose.
 */
internal class DiagnosticsWsClient private constructor(
    val endpoint: URI,
    private val httpClient: HttpClient,
    private val socket: WebSocket,
    private val listener: DiagnosticsPushListener?
) : Closeable {

    private val nextId = AtomicLong(0L)
    private val pending = ConcurrentHashMap<Long, CompletableFuture<JsonElement?>>()
    private val closed = AtomicBoolean(false)
    private val sendLock = Any()
    private var sendChain: CompletableFuture<*> = CompletableFuture.completedFuture(null)
    private val eventExecutor: ExecutorService = Executors.newSingleThreadExecutor { r ->
        Thread(r, "RaviaDiagnosticsPushDispatch").apply { isDaemon = true }
    }

    val isOpen: Boolean
        get() = !closed.get() && !socket.isOutputClosed && !socket.isInputClosed

    fun getServerInfo(): CompletableFuture<DiagnosticsServerInfo> =
        call("diagnostics.getServerInfo", null, DiagnosticsServerInfo::class.java)

    fun getTree(): CompletableFuture<UiTreeSnapshot> =
        call("driver.getTree", null, UiTreeSnapshot::class.java)

    fun inspectElement(target: UiTarget): CompletableFuture<DiagnosticsElementInspection?> =
        callNullable("diagnostics.inspectElement", mapOf("target" to target), DiagnosticsElementInspection::class.java)

    fun setOverlay(options: DiagnosticsOverlayOptions): CompletableFuture<Unit> =
        callRaw("diagnostics.setOverlay", options).thenApply { }

    fun setStyleOverride(target: UiTarget, patch: StyleOverridePatch): CompletableFuture<Unit> =
        callRaw("diagnostics.setStyleOverride", mapOf("target" to target, "patch" to patch)).thenApply { }

    fun clearStyleOverride(target: UiTarget): CompletableFuture<Unit> =
        callRaw("diagnostics.clearStyleOverride", mapOf("target" to target)).thenApply { }

    fun clearAllStyleOverrides(): CompletableFuture<Int> =
        call("diagnostics.clearAllStyleOverrides", null, RpcClearStyleOverridesResult::class.java)
            .thenApply { it.clearedCount }

    fun listActiveOverrides(): CompletableFuture<List<DiagnosticsActiveOverrideInfo>> =
        call("diagnostics.listActiveOverrides", null, RpcListActiveOverridesResult::class.java)
            .thenApply { it.overrides }

    fun setTheme(mode: String): CompletableFuture<Unit> =
        callRaw("driver.setTheme", mapOf("mode" to mode)).thenApply { }

    fun subscribe(options: DiagnosticsSubscribeOptions = DiagnosticsSubscribeOptions()): CompletableFuture<DiagnosticsSubscriptionResult> =
        call("diagnostics.subscribe", options, DiagnosticsSubscriptionResult::class.java)

    fun unsubscribe(events: List<String>? = null): CompletableFuture<DiagnosticsSubscriptionResult> =
        call("diagnostics.unsubscribe", mapOf("events" to events), DiagnosticsSubscriptionResult::class.java)

    fun getProfilerFrames(limit: Int = 120, sinceSequence: Long = 0L): CompletableFuture<DiagnosticsProfilerFramesSnapshot> =
        call("profiler.getFrames", mapOf("limit" to limit, "sinceSequence" to sinceSequence), DiagnosticsProfilerFramesSnapshot::class.java)

    fun getMemoMisses(limit: Int = 100, sinceSequence: Long = 0L): CompletableFuture<DiagnosticsMemoMissSnapshot> =
        call("profiler.getMemoMisses", mapOf("limit" to limit, "sinceSequence" to sinceSequence), DiagnosticsMemoMissSnapshot::class.java)

    fun getVramBreakdown(): CompletableFuture<DiagnosticsVramBreakdown> =
        call("profiler.getVram", null, DiagnosticsVramBreakdown::class.java)

    fun resetProfiler(): CompletableFuture<Unit> =
        callRaw("profiler.reset", null).thenApply { }

    fun getNetworkRequests(limit: Int = 100, sinceSequence: Long = 0L): CompletableFuture<DiagnosticsNetworkSnapshot> =
        call("network.getRequests", mapOf("limit" to limit, "sinceSequence" to sinceSequence), DiagnosticsNetworkSnapshot::class.java)

    fun clearNetworkRequests(): CompletableFuture<Unit> =
        callRaw("network.clear", null).thenApply { }

    fun <T> call(method: String, params: Any?, resultClass: Class<T>): CompletableFuture<T> =
        callRaw(method, params).thenApply { el ->
            if (el == null || el.isJsonNull) {
                throw IllegalStateException("RPC '$method' returned null.")
            }
            gson.fromJson(el, resultClass)
        }

    fun <T> callNullable(method: String, params: Any?, resultClass: Class<T>): CompletableFuture<T?> =
        callRaw(method, params).thenApply { el ->
            if (el == null || el.isJsonNull) null else gson.fromJson(el, resultClass)
        }

    fun callRaw(method: String, params: Any?): CompletableFuture<JsonElement?> {
        if (closed.get()) {
            return CompletableFuture.failedFuture(IllegalStateException("Diagnostics WebSocket client is closed."))
        }

        val id = nextId.incrementAndGet()
        val future = CompletableFuture<JsonElement?>()
        val payload = try {
            gson.toJson(JsonRpcRequest(id = id, method = method, params = params))
        } catch (t: Throwable) {
            return CompletableFuture.failedFuture(t)
        }

        pending[id] = future
        try {
            synchronized(sendLock) {
                // Serialize outbound WebSocket.sendText calls so JDK 21 never throws "Send pending" on concurrent RPCs.
                sendChain = sendChain.handle { _, _ -> null }.thenCompose {
                    if (closed.get()) {
                        pending.remove(id)?.completeExceptionally(IllegalStateException("Diagnostics WebSocket client is closed."))
                        CompletableFuture.completedFuture(null)
                    } else {
                        socket.sendText(payload, true).whenComplete { _, err ->
                            if (err != null) {
                                pending.remove(id)?.completeExceptionally(err)
                            }
                        }
                    }
                }
            }
        } catch (t: Throwable) {
            pending.remove(id)?.completeExceptionally(t)
        }
        return future
    }

    internal fun handleIncomingJson(json: String) {
        val msg = try {
            parseIncomingMessage(json)
        } catch (_: Throwable) {
            return
        } ?: return

        val idEl = msg.id
        if (idEl != null && !idEl.isJsonNull && idEl.isJsonPrimitive && idEl.asJsonPrimitive.isNumber) {
            val id = idEl.asLong
            val future = pending.remove(id) ?: return
            if (msg.error != null) {
                future.completeExceptionally(DiagnosticsRpcException(msg.error.code, msg.error.message))
            } else {
                future.complete(msg.result)
            }
            return
        }

        val method = msg.method
        val params = msg.params
        if (!method.isNullOrBlank() && params != null && !params.isJsonNull && listener != null) {
            dispatchNotificationAsync(method, params)
        }
    }

    private fun dispatchNotificationAsync(method: String, params: JsonElement) {
        if (closed.get()) return
        try {
            eventExecutor.execute {
                try {
                    when (method) {
                        "diagnostics.frameUpdated" ->
                            listener?.onFrameUpdated(gson.fromJson(params, DiagnosticsFrameUpdatedEvent::class.java))
                        "diagnostics.nodePicked" ->
                            listener?.onNodePicked(gson.fromJson(params, DiagnosticsNodePickedEvent::class.java))
                        "diagnostics.styleOverrideChanged" ->
                            listener?.onStyleOverrideChanged(gson.fromJson(params, DiagnosticsStyleOverrideChangedEvent::class.java))
                    }
                } catch (_: Throwable) {
                    // Keep FIFO event pump alive on handler/parse errors.
                }
            }
        } catch (_: RejectedExecutionException) {
            // Client closed concurrently.
        }
    }

    private fun failAllPending(reason: String, cause: Throwable? = null) {
        val ex = cause ?: IllegalStateException(reason)
        val keys = pending.keys.toList()
        for (k in keys) {
            pending.remove(k)?.completeExceptionally(ex)
        }
        if (closed.compareAndSet(false, true)) {
            try {
                eventExecutor.execute {
                    try {
                        listener?.onDisconnected(reason)
                    } catch (_: Throwable) {
                    }
                }
            } catch (_: Throwable) {
            }
        }
    }

    override fun close() {
        val wasOpen = closed.compareAndSet(false, true)
        if (wasOpen) {
            val keys = pending.keys.toList()
            val ex = IllegalStateException("Diagnostics client closed.")
            for (k in keys) {
                pending.remove(k)?.completeExceptionally(ex)
            }
        }
        try {
            if (!socket.isOutputClosed) {
                socket.sendClose(WebSocket.NORMAL_CLOSURE, "Inspector closing").get(250, TimeUnit.MILLISECONDS)
            }
        } catch (_: Throwable) {
            try {
                socket.abort()
            } catch (_: Throwable) {
            }
        }
        eventExecutor.shutdownNow()
        try {
            httpClient.close()
        } catch (_: Throwable) {
        }
    }

    companion object {
        private const val MAX_MESSAGE_CHARS = 32 * 1024 * 1024
        internal val gson: Gson = GsonBuilder().create()

        internal fun parseIncomingMessage(json: String): JsonRpcMessage? =
            gson.fromJson(json, JsonRpcMessage::class.java)

        fun connect(
            endpoint: URI,
            authToken: String? = null,
            timeoutMs: Long = 4000L,
            listener: DiagnosticsPushListener? = null
        ): CompletableFuture<DiagnosticsWsClient> {
            val httpClient = HttpClient.newBuilder()
                .connectTimeout(Duration.ofMillis(timeoutMs))
                .build()
            val clientRef = AtomicReference<DiagnosticsWsClient?>(null)
            val earlyTermination = AtomicReference<Pair<String, Throwable?>?>(null)
            val buffer = StringBuilder(8192)
            var oversized = false

            val wsListener = object : WebSocket.Listener {
                override fun onOpen(webSocket: WebSocket) {
                    // Defer webSocket.request(1) until after clientRef is published so early frames are never dropped.
                }

                override fun onText(webSocket: WebSocket, data: CharSequence, last: Boolean): CompletionStage<*>? {
                    if (!oversized) {
                        if (buffer.length + data.length > MAX_MESSAGE_CHARS) {
                            oversized = true
                            buffer.setLength(0)
                        } else {
                            buffer.append(data)
                        }
                    }

                    if (last) {
                        if (oversized) {
                            oversized = false
                            buffer.setLength(0)
                            clientRef.get()?.failAllPending("Diagnostics WebSocket message exceeded 32 MiB cap.")
                            webSocket.abort()
                            return null
                        }
                        val full = buffer.toString()
                        buffer.setLength(0)
                        if (full.isNotEmpty()) {
                            clientRef.get()?.handleIncomingJson(full)
                        }
                    }

                    webSocket.request(1)
                    return null
                }

                override fun onClose(webSocket: WebSocket, statusCode: Int, reason: String?): CompletionStage<*>? {
                    val msg = reason?.takeIf { it.isNotBlank() } ?: "Server closed connection ($statusCode)."
                    // Publish earlyTermination before reading clientRef to avoid Dekker lost-termination race with handle().
                    earlyTermination.compareAndSet(null, msg to null)
                    clientRef.get()?.failAllPending(msg)
                    return null
                }

                override fun onError(webSocket: WebSocket, error: Throwable) {
                    val msg = error.message ?: "WebSocket error."
                    // Publish earlyTermination before reading clientRef to avoid Dekker lost-termination race with handle().
                    earlyTermination.compareAndSet(null, msg to error)
                    clientRef.get()?.failAllPending(msg, error)
                }
            }

            val builder = httpClient.newWebSocketBuilder()
                .connectTimeout(Duration.ofMillis(timeoutMs))
            if (!authToken.isNullOrBlank()) {
                builder.header("Authorization", "Bearer ${authToken.trim()}")
            }

            return builder.buildAsync(endpoint, wsListener).handle { ws, err ->
                if (err != null) {
                    try {
                        httpClient.close()
                    } catch (_: Throwable) {
                    }
                    throw err
                }
                val created = DiagnosticsWsClient(endpoint, httpClient, ws, listener)
                clientRef.set(created)
                val early = earlyTermination.get()
                if (early != null) {
                    created.failAllPending(early.first, early.second)
                } else {
                    ws.request(1)
                }
                created
            }
        }

        fun probeServerInfo(endpoint: URI, authToken: String? = null, timeoutMs: Long = 650L): DiagnosticsServerInfo? {
            val connectFuture = connect(endpoint, authToken, timeoutMs, null)
            var client: DiagnosticsWsClient? = null
            return try {
                client = connectFuture.get(timeoutMs, TimeUnit.MILLISECONDS)
                client.getServerInfo().get(timeoutMs, TimeUnit.MILLISECONDS)
            } catch (_: Throwable) {
                connectFuture.whenComplete { lateClient, _ ->
                    if (lateClient != null) {
                        try {
                            lateClient.close()
                        } catch (_: Throwable) {
                        }
                    }
                }
                null
            } finally {
                try {
                    client?.close()
                } catch (_: Throwable) {
                }
            }
        }
    }
}
