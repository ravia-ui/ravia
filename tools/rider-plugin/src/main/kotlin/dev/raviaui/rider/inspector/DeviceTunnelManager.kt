package dev.raviaui.rider.inspector

import com.google.gson.JsonElement
import com.google.gson.JsonParser
import java.io.Closeable
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.URI
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit

internal enum class TargetKind {
    LOCAL_ENDPOINT,
    IOS_SIMULATOR,
    ANDROID_DEVICE,
    IOS_PHYSICAL
}

internal data class InspectorTarget(
    val kind: TargetKind,
    val label: String,
    val endpointUri: String? = null,
    val deviceId: String? = null,
    val detail: String? = null
) {
    override fun toString(): String = label
}

internal data class ActiveTunnel(
    val endpoint: URI,
    val description: String,
    private val cleanup: () -> Unit
) : Closeable {
    override fun close() {
        try {
            cleanup()
        } catch (_: Throwable) {
        }
    }
}

internal data class CommandResult(
    val exitCode: Int,
    val stdout: String,
    val stderr: String
)

/**
 * Parallel, bounded-timeout device discovery and port-forwarding manager for Desktop, iOS Simulators,
 * Android Emulators/USB (`adb forward tcp:0 tcp:5921`), and physical iOS USB devices (`iproxy`).
 * Uses zero shell interpolation and strict `[A-Za-z0-9_.:-]+` identifier validation.
 */
internal class DeviceTunnelManager(
    private val commandRunner: (List<String>, Long) -> CommandResult? = ::runProcessBounded,
    private val serverProber: (URI, String?) -> DiagnosticsServerInfo? = { uri, token ->
        DiagnosticsWsClient.probeServerInfo(uri, token, 650L)
    },
    private val isMacOs: Boolean = System.getProperty("os.name", "").contains("Mac", ignoreCase = true)
) {
    fun discoverTargets(authToken: String? = null): List<InspectorTarget> {
        val localFuture = CompletableFuture.supplyAsync { probeLocalEndpoints(authToken) }
        val androidFuture = CompletableFuture.supplyAsync { discoverAndroidTargets() }
        val simFuture = CompletableFuture.supplyAsync { if (isMacOs) discoverIosSimulators() else emptyList() }
        val iosUsbFuture = CompletableFuture.supplyAsync { discoverPhysicalIosTargets() }

        val locals = safeGet(localFuture)
        val sims = safeGet(simFuture)
        val androids = safeGet(androidFuture)
        val iosUsbs = safeGet(iosUsbFuture)

        val targets = mutableListOf<InspectorTarget>()
        if (locals.isEmpty()) {
            targets.add(
                InspectorTarget(
                    kind = TargetKind.LOCAL_ENDPOINT,
                    label = "Local Desktop / Simulator (127.0.0.1:5921)",
                    endpointUri = "ws://127.0.0.1:5921/"
                )
            )
        } else {
            targets.addAll(locals)
        }

        // Show booted iOS Simulators only as explicit hint entries when no local endpoint was discovered yet,
        // or attach them to the first discovered local port if multiple apps are running.
        for (sim in sims) {
            val defaultUri = locals.firstOrNull()?.endpointUri ?: "ws://127.0.0.1:5921/"
            targets.add(sim.copy(endpointUri = defaultUri))
        }
        targets.addAll(androids)
        targets.addAll(iosUsbs)
        return targets
    }

    fun prepareTunnel(target: InspectorTarget, devicePort: Int = DEFAULT_PORT): ActiveTunnel {
        return when (target.kind) {
            TargetKind.LOCAL_ENDPOINT, TargetKind.IOS_SIMULATOR -> {
                val uri = URI(target.endpointUri ?: "ws://127.0.0.1:$devicePort/")
                ActiveTunnel(uri, target.label) {}
            }
            TargetKind.ANDROID_DEVICE -> startAndroidForward(target.deviceId ?: error("Missing Android serial"), devicePort)
            TargetKind.IOS_PHYSICAL -> startIosUsbProxy(target.deviceId ?: error("Missing iOS UDID"), devicePort)
        }
    }

    private fun probeLocalEndpoints(authToken: String?): List<InspectorTarget> {
        val futures = (DEFAULT_PORT..DEFAULT_PORT + 4).map { port ->
            CompletableFuture.supplyAsync {
                val uri = URI("ws://127.0.0.1:$port/")
                val info = serverProber(uri, authToken) ?: return@supplyAsync null
                InspectorTarget(
                    kind = TargetKind.LOCAL_ENDPOINT,
                    label = "${info.applicationTitle} (127.0.0.1:$port)",
                    endpointUri = uri.toString(),
                    detail = "v${info.serverVersion}"
                )
            }
        }
        return futures.mapNotNull { safeGetNullable(it) }
    }

    private fun discoverAndroidTargets(): List<InspectorTarget> {
        val res = commandRunner(listOf("adb", "devices", "-l"), PROBE_TIMEOUT_MS) ?: return emptyList()
        if (res.exitCode != 0) return emptyList()
        return parseAdbDevices(res.stdout)
    }

    private fun discoverIosSimulators(): List<InspectorTarget> {
        val res = commandRunner(listOf("xcrun", "simctl", "list", "devices", "--json"), PROBE_TIMEOUT_MS) ?: return emptyList()
        if (res.exitCode != 0) return emptyList()
        return parseSimctlBootedDevices(res.stdout)
    }

    private fun discoverPhysicalIosTargets(): List<InspectorTarget> {
        if (isMacOs) {
            val res = commandRunner(
                listOf("xcrun", "devicectl", "list", "devices", "--quiet", "--json-output", "-"),
                PROBE_TIMEOUT_MS
            )
            if (res != null && res.exitCode == 0) {
                return parseDevicectlJson(res.stdout)
            }
        }

        val fallback = commandRunner(listOf("idevice_id", "-l"), PROBE_TIMEOUT_MS) ?: return emptyList()
        if (fallback.exitCode != 0) return emptyList()
        return parseIdeviceIdOutput(fallback.stdout)
    }

    private fun startAndroidForward(serial: String, devicePort: Int): ActiveTunnel {
        validateSafeIdentifier(serial, "Android serial", allowColon = true)
        val args = buildAdbForwardArgs(serial, devicePort)
        val res = commandRunner(args, PROBE_TIMEOUT_MS)
            ?: throw IOException("Could not run 'adb'. Ensure Android Platform Tools are installed on PATH.")
        if (res.exitCode != 0) {
            val detail = res.stderr.ifBlank { res.stdout }.trim()
            throw IOException("adb forward failed (exit ${res.exitCode}): $detail")
        }
        val assignedPort = res.stdout.trim().lines().firstNotNullOfOrNull { it.trim().toIntOrNull() }
            ?: throw IOException("adb forward did not return an assigned local port (stdout='${res.stdout.trim()}').")
        val uri = URI("ws://127.0.0.1:$assignedPort/")
        return ActiveTunnel(uri, "Android $serial (127.0.0.1:$assignedPort -> $devicePort)") {
            commandRunner(buildAdbRemoveForwardArgs(serial, assignedPort), PROBE_TIMEOUT_MS)
        }
    }

    private fun startIosUsbProxy(udid: String, devicePort: Int): ActiveTunnel {
        validateSafeIdentifier(udid, "iOS UDID", allowColon = false)
        val localPort = allocateEphemeralLoopbackPort()
        val args = buildIproxyArgs(localPort, devicePort, udid)
        val proc = try {
            ProcessBuilder(args).redirectErrorStream(true).start()
        } catch (ex: IOException) {
            throw IOException(
                "Could not launch 'iproxy'. Install libimobiledevice (e.g., 'brew install libimobiledevice') to inspect physical iOS USB devices.",
                ex
            )
        }

        // Continuously drain iproxy combined stdout/stderr into a capped startup buffer so OS pipe buffers never deadlock.
        val startupBuf = StringBuilder(256)
        val bufLock = Any()
        val drainer = Thread({
            try {
                proc.inputStream.bufferedReader().use { reader ->
                    val chunk = CharArray(512)
                    while (true) {
                        val n = reader.read(chunk)
                        if (n <= 0) break
                        synchronized(bufLock) {
                            val remain = 4096 - startupBuf.length
                            if (remain > 0) {
                                startupBuf.append(chunk, 0, n.coerceAtMost(remain))
                            }
                        }
                    }
                }
            } catch (_: Throwable) {
            }
        }, "RaviaIproxyPipeDrainer").apply { isDaemon = true }
        drainer.start()

        Thread.sleep(150L)
        if (!proc.isAlive) {
            drainer.join(200L)
            val output = synchronized(bufLock) { startupBuf.toString().trim() }
            throw IOException("iproxy exited immediately (code ${proc.exitValue()}): $output")
        }

        val uri = URI("ws://127.0.0.1:$localPort/")
        return ActiveTunnel(uri, "iOS USB $udid (127.0.0.1:$localPort -> $devicePort)") {
            proc.destroy()
            if (!proc.waitFor(500, TimeUnit.MILLISECONDS)) {
                proc.destroyForcibly()
            }
        }
    }

    private fun allocateEphemeralLoopbackPort(): Int =
        ServerSocket(0, 1, InetAddress.getLoopbackAddress()).use { it.localPort }

    companion object {
        internal const val DEFAULT_PORT = 5921
        internal const val PROBE_TIMEOUT_MS = 3500L
        private const val MAX_ID_LENGTH = 256
        private val SAFE_ID_PATTERN = Regex("^[A-Za-z0-9_.-]+$")
        private val SAFE_ID_COLON_PATTERN = Regex("^[A-Za-z0-9_.:-]+$")

        internal fun validateSafeIdentifier(value: String, name: String, allowColon: Boolean = false) {
            require(value.isNotBlank()) { "$name cannot be blank." }
            require(value.length <= MAX_ID_LENGTH) { "$name exceeds $MAX_ID_LENGTH characters." }
            require(!value.startsWith("-")) { "$name must not start with '-' (CLI option injection guard)." }
            val pattern = if (allowColon) SAFE_ID_COLON_PATTERN else SAFE_ID_PATTERN
            require(pattern.matches(value)) { "$name '$value' contains disallowed characters." }
        }

        internal fun buildAdbForwardArgs(serial: String, devicePort: Int): List<String> {
            validateSafeIdentifier(serial, "Android serial", allowColon = true)
            require(devicePort in 1..65535) { "Invalid port: $devicePort" }
            return listOf("adb", "-s", serial, "forward", "tcp:0", "tcp:$devicePort")
        }

        internal fun buildAdbRemoveForwardArgs(serial: String, localPort: Int): List<String> {
            validateSafeIdentifier(serial, "Android serial", allowColon = true)
            require(localPort in 1..65535) { "Invalid port: $localPort" }
            return listOf("adb", "-s", serial, "forward", "--remove", "tcp:$localPort")
        }

        internal fun buildIproxyArgs(localPort: Int, devicePort: Int, udid: String?): List<String> {
            require(localPort in 1..65535 && devicePort in 1..65535) { "Invalid port range." }
            if (!udid.isNullOrBlank()) {
                validateSafeIdentifier(udid, "iOS UDID", allowColon = false)
                return listOf("iproxy", "$localPort:$devicePort", "-u", udid)
            }
            return listOf("iproxy", "$localPort:$devicePort")
        }

        internal fun parseAdbDevices(stdout: String): List<InspectorTarget> {
            val results = mutableListOf<InspectorTarget>()
            for (rawLine in stdout.lineSequence()) {
                val line = rawLine.trim()
                if (line.isEmpty() || line.startsWith("List of devices", ignoreCase = true) || line.startsWith("*")) {
                    continue
                }
                val tokens = line.split(Regex("\\s+"))
                if (tokens.size < 2 || tokens[1] != "device") continue
                val serial = tokens[0]
                val model = tokens.drop(2).firstOrNull { it.startsWith("model:") }?.removePrefix("model:")
                val label = if (model != null) "Android — $model ($serial) [adb forward]" else "Android — $serial [adb forward]"
                results.add(InspectorTarget(TargetKind.ANDROID_DEVICE, label, deviceId = serial, detail = model))
            }
            return results
        }

        internal fun parseSimctlBootedDevices(json: String): List<InspectorTarget> {
            val results = mutableListOf<InspectorTarget>()
            val root = try {
                JsonParser.parseString(json).asJsonObject
            } catch (_: Throwable) {
                return emptyList()
            }
            val devicesObj = root.getAsJsonObject("devices") ?: return emptyList()
            for ((runtimeKey, arrEl) in devicesObj.entrySet()) {
                if (!arrEl.isJsonArray) continue
                val runtime = runtimeKey.removePrefix("com.apple.CoreSimulator.SimRuntime.")
                for (devEl in arrEl.asJsonArray) {
                    if (!devEl.isJsonObject) continue
                    val dev = devEl.asJsonObject
                    val state = dev.stringOrNull("state") ?: continue
                    if (!state.equals("Booted", ignoreCase = true)) continue
                    val name = dev.stringOrNull("name") ?: "iOS Simulator"
                    val udid = dev.stringOrNull("udid") ?: continue
                    results.add(
                        InspectorTarget(
                            kind = TargetKind.IOS_SIMULATOR,
                            label = "iOS Simulator — $name ($runtime)",
                            deviceId = udid,
                            detail = runtime
                        )
                    )
                }
            }
            return results
        }

        internal fun parseDevicectlJson(json: String): List<InspectorTarget> {
            val results = mutableListOf<InspectorTarget>()
            val root = try {
                JsonParser.parseString(json).asJsonObject
            } catch (_: Throwable) {
                return emptyList()
            }
            val devices = root.getAsJsonObject("result")?.getAsJsonArray("devices") ?: return emptyList()
            for (el in devices) {
                if (!el.isJsonObject) continue
                val dev = el.asJsonObject
                val props = dev.getAsJsonObject("properties")
                val hw = dev.getAsJsonObject("hardwareProperties")
                val dp = dev.getAsJsonObject("deviceProperties")
                val platform = props?.stringOrNull("platform") ?: hw?.stringOrNull("platform")
                if (platform != null && !platform.contains("iOS", ignoreCase = true)) continue

                val udid = props?.stringOrNull("udid")
                    ?: props?.stringOrNull("identifier")
                    ?: hw?.stringOrNull("udid")
                    ?: dev.stringOrNull("identifier")
                    ?: continue
                val name = props?.stringOrNull("name") ?: dp?.stringOrNull("name") ?: udid
                val model = props?.stringOrNull("marketingName") ?: hw?.stringOrNull("marketingName")
                val suffix = if (model != null) " ($model)" else ""
                results.add(
                    InspectorTarget(
                        kind = TargetKind.IOS_PHYSICAL,
                        label = "iOS USB — $name$suffix [iproxy]",
                        deviceId = udid,
                        detail = model
                    )
                )
            }
            return results
        }

        internal fun parseIdeviceIdOutput(stdout: String): List<InspectorTarget> =
            stdout.lineSequence()
                .map { it.trim() }
                .filter { it.isNotEmpty() }
                .map { udid ->
                    InspectorTarget(
                        kind = TargetKind.IOS_PHYSICAL,
                        label = "iOS USB — $udid [iproxy]",
                        deviceId = udid
                    )
                }
                .toList()

        private fun com.google.gson.JsonObject.stringOrNull(key: String): String? {
            val el: JsonElement = get(key) ?: return null
            return if (el.isJsonPrimitive && el.asJsonPrimitive.isString) el.asString else null
        }

        private fun <T> safeGet(future: CompletableFuture<List<T>>): List<T> = try {
            future.get(PROBE_TIMEOUT_MS + 1000L, TimeUnit.MILLISECONDS)
        } catch (_: Throwable) {
            emptyList()
        }

        private fun <T> safeGetNullable(future: CompletableFuture<T?>): T? = try {
            future.get(PROBE_TIMEOUT_MS + 1000L, TimeUnit.MILLISECONDS)
        } catch (_: Throwable) {
            null
        }

        private fun runProcessBounded(args: List<String>, timeoutMs: Long): CommandResult? {
            val proc = try {
                ProcessBuilder(args).start()
            } catch (_: IOException) {
                return null
            }
            val stdoutFuture = CompletableFuture.supplyAsync { proc.inputStream.bufferedReader().readText() }
            val stderrFuture = CompletableFuture.supplyAsync { proc.errorStream.bufferedReader().readText() }
            val finished = proc.waitFor(timeoutMs, TimeUnit.MILLISECONDS)
            if (!finished) {
                proc.destroyForcibly()
                proc.waitFor(500, TimeUnit.MILLISECONDS)
                return null
            }
            val stdout = try { stdoutFuture.get(500, TimeUnit.MILLISECONDS) } catch (_: Throwable) { "" }
            val stderr = try { stderrFuture.get(500, TimeUnit.MILLISECONDS) } catch (_: Throwable) { "" }
            return CommandResult(proc.exitValue(), stdout, stderr)
        }
    }
}
