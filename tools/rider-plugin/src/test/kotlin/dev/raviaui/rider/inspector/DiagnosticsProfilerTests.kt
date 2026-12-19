package dev.raviaui.rider.inspector

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DiagnosticsProfilerTests {

    @Test
    fun parsesProfilerFramesMemoMissesVramAndNetworkResponses() {
        val framesJson = """
            {
              "latestSequence": 7,
              "currentFps": 119.8,
              "frames": [
                {
                  "sequence": 7,
                  "frameNumber": 12,
                  "buildMs": 0.45,
                  "layoutMs": 0.35,
                  "gpuMs": 1.20,
                  "totalMs": 2.00,
                  "layoutIncludedInGpu": false,
                  "allocBytes": 0,
                  "drawCalls": 2,
                  "instanceCount": 24,
                  "glyphCount": 14,
                  "nodeCount": 18,
                  "memoHits": 2,
                  "memoMisses": 1,
                  "stepKind": "FullRender",
                  "timestampUtcMs": 1700000000000
                }
              ],
              "vram": {
                "glyphAtlasUsedBytes": 98304,
                "imageCacheResidentBytes": 4194304,
                "imageCacheBudgetBytes": 16777216,
                "imageAtlasCount": 3,
                "imageStandaloneCount": 1,
                "imageAtlasAllocated": true,
                "viewportResidentBytes": 2097152,
                "viewportBudgetBytes": 8388608,
                "activeViewportCount": 1,
                "videoResidentBytes": 0,
                "videoBudgetBytes": 33554432,
                "activeVideoCount": 0,
                "canvasCommandCount": 4,
                "canvasPointCount": 16,
                "canvasStagingBytes": 384,
                "swapchainEstimatedBytes": 4194304,
                "totalGpuEstimatedBytes": 10584448,
                "processFootprintBytes": 40265318
              }
            }
        """.trimIndent()
        val frames = DiagnosticsWsClient.gson.fromJson(framesJson, DiagnosticsProfilerFramesSnapshot::class.java)
        assertEquals(7L, frames.latestSequence)
        assertEquals(1, frames.frames.size)
        assertEquals(0L, frames.frames[0].allocBytes)
        assertEquals(98304L, frames.vram.glyphAtlasUsedBytes)

        val memoJson = """
            {
              "latestSequence": 3,
              "totalMemoMissCount": 3,
              "totalMemoHitCount": 9,
              "misses": [
                {"sequence": 3, "frameNumber": 12, "componentId": 4, "parentComponentId": 1, "componentTypeName": "ProfilerMemoChild", "reason": "PropsChanged", "nodeCount": 5}
              ]
            }
        """.trimIndent()
        val memo = DiagnosticsWsClient.gson.fromJson(memoJson, DiagnosticsMemoMissSnapshot::class.java)
        assertEquals(3L, memo.totalMemoMissCount)
        assertEquals("PropsChanged", memo.misses[0].reason)

        val netJson = """
            {
              "latestSequence": 2,
              "totalCapturedCount": 2,
              "requests": [
                {
                  "sequence": 2,
                  "method": "POST",
                  "url": "https://api.example.com/v1/login?api_key=[REDACTED]",
                  "displayPath": "/v1/login?api_key=[REDACTED]",
                  "statusCode": 200,
                  "isSuccess": true,
                  "durationMs": 22.4,
                  "requestBytes": 64,
                  "responseBytes": 128,
                  "requestHeaders": [{"name": "Authorization", "value": "[REDACTED]"}],
                  "responseHeaders": [{"name": "Content-Type", "value": "application/json"}],
                  "responseBodyPreview": "{\"ok\":true}",
                  "bodyTruncated": false,
                  "startedAtUtc": "2026-01-01T00:00:00Z"
                }
              ]
            }
        """.trimIndent()
        val net = DiagnosticsWsClient.gson.fromJson(netJson, DiagnosticsNetworkSnapshot::class.java)
        assertEquals(1, net.requests.size)
        assertEquals("[REDACTED]", net.requests[0].requestHeaders[0].value)
    }

    @Test
    fun computesFramePhasePercentagesAndBudgetTiers() {
        val fast = DiagnosticsFrameTimingRecord(buildMs = 1.0, layoutMs = 1.0, gpuMs = 2.0, totalMs = 4.0)
        val pctFast = ProfilerMath.computePhasePercentages(fast)
        assertEquals(25.0, pctFast.buildPct, 0.01)
        assertEquals(25.0, pctFast.layoutPct, 0.01)
        assertEquals(50.0, pctFast.gpuPct, 0.01)
        assertTrue(pctFast.isWithin120Hz)
        assertTrue(pctFast.isWithin60Hz)

        val slow = DiagnosticsFrameTimingRecord(buildMs = 5.0, layoutMs = 6.0, gpuMs = 9.0, totalMs = 20.0)
        val pctSlow = ProfilerMath.computePhasePercentages(slow)
        assertFalse(pctSlow.isWithin120Hz)
        assertFalse(pctSlow.isWithin60Hz)
    }

    @Test
    fun formatsVramBytesUtilizationAndNetworkStatusDetails() {
        assertEquals("0 B", VramFormatters.formatBytes(0L))
        assertEquals("512 B", VramFormatters.formatBytes(512L))
        assertEquals("2.0 KiB", VramFormatters.formatBytes(2048L))
        assertEquals("4.00 MiB", VramFormatters.formatBytes(4L * 1024L * 1024L))
        assertEquals(25, VramFormatters.utilizationPercent(4L * 1024L * 1024L, 16L * 1024L * 1024L, 10L * 1024L * 1024L))

        assertEquals("200", NetworkFormatters.formatStatusLabel(200, null))
        assertEquals("ERR", NetworkFormatters.formatStatusLabel(0, "Connection refused"))
        val detail = NetworkFormatters.formatDetailText(
            DiagnosticsHttpRecord(
                method = "GET",
                url = "https://api.example.com/v1/items?token=[REDACTED]",
                statusCode = 200,
                isSuccess = true,
                durationMs = 12.3,
                requestHeaders = listOf(DiagnosticsHttpHeader("Authorization", "[REDACTED]")),
                responseHeaders = listOf(DiagnosticsHttpHeader("Content-Type", "application/json")),
                responseBodyPreview = "{\"items\":[]}",
                bodyTruncated = true
            )
        )
        assertTrue(detail.contains("Authorization: [REDACTED]"))
        assertTrue(detail.contains("Response Body Preview (truncated)"))
    }

    @Test
    fun overlayOptionsOmitNullPerfPillAndDevMenuAndNetworkSelectionPreservesSequence() {
        val optsJson = DiagnosticsWsClient.gson.toJson(DiagnosticsOverlayOptions(showBoxModel = true, showHud = true))
        assertFalse(optsJson.contains("showPerfPill"))
        assertFalse(optsJson.contains("showDevMenu"))

        val records = listOf(
            DiagnosticsHttpRecord(sequence = 12L, url = "https://api.example.com/c"),
            DiagnosticsHttpRecord(sequence = 11L, url = "https://api.example.com/b"),
            DiagnosticsHttpRecord(sequence = 10L, url = "https://api.example.com/a")
        )
        assertEquals(1, NetworkFormatters.resolvePreservedSelectionIndex(records, 11L))
        assertEquals(0, NetworkFormatters.resolvePreservedSelectionIndex(records, 999L))
        assertEquals(-1, NetworkFormatters.resolvePreservedSelectionIndex(emptyList(), 11L))
    }

    @Test
    fun parsesAndFormatsM13FxLightingAndComputeTelemetryWithLegacyDefaults() {
        val legacyFrame = DiagnosticsFrameTimingRecord(frameNumber = 1)
        assertEquals("—", ProfilerMath.formatFxSummary(legacyFrame))
        assertFalse(VramFormatters.hasFxTelemetry(DiagnosticsVramBreakdown()))

        val fxJson = """
            {
              "latestSequence": 9,
              "currentFps": 120.0,
              "frames": [
                {
                  "sequence": 9,
                  "frameNumber": 9,
                  "buildMs": 0.4,
                  "layoutMs": 0.3,
                  "gpuMs": 1.1,
                  "totalMs": 1.8,
                  "allocBytes": 0,
                  "drawCalls": 5,
                  "backdropBlurCount": 2,
                  "liquidGlassCount": 1,
                  "fxCoreCount": 1,
                  "fxProceduralCount": 1,
                  "fxPassCount": 3,
                  "innerShadowCount": 2,
                  "lightSceneCount": 1,
                  "lightSourceCount": 2,
                  "computeDispatchCount": 1
                }
              ],
              "vram": {
                "activeViewportCount": 1,
                "viewportPipelineCount": 2,
                "viewportBufferCount": 4,
                "computeShadersSupported": true,
                "backdropBlurPassCount": 2,
                "fxDescriptorCount": 3,
                "innerShadowCount": 2,
                "lightSceneCount": 1,
                "fxStagingBytes": 5472,
                "computeDispatchCount": 1
              }
            }
        """.trimIndent()
        val snap = DiagnosticsWsClient.gson.fromJson(fxJson, DiagnosticsProfilerFramesSnapshot::class.java)
        assertEquals("fx:3 blr:2 lgt:1 cmp:1", ProfilerMath.formatFxSummary(snap.frames[0]))
        assertTrue(VramFormatters.hasFxTelemetry(snap.vram))
        assertEquals("1 active · 2 pipelines · 4 bufs · WGSL compute", VramFormatters.formatViewportDetail(snap.vram))
        assertEquals("3 fx · 2 blur · 1 light · 2 inner-shadow · 1 compute", VramFormatters.formatFxDetail(snap.vram))
    }

    @Test
    fun parsesAndFormatsM14BuiltInCpuServerInfoAndMemoryBreakdown() {
        val serverInfoJson = """
            {
              "serverVersion": "0.4.1",
              "applicationTitle": "M14 CPU App",
              "boundEndpoint": "ws://127.0.0.1:5921/",
              "activeClientCount": 1,
              "isLiveClockHost": true,
              "canResizeWindow": true,
              "logicalWidth": 960.0,
              "logicalHeight": 620.0,
              "dpiScale": 2.0,
              "renderer": {
                "requestedMode": "SoftwareOnly",
                "activeBackend": "BuiltInCpu",
                "activeCapabilitiesMask": 0,
                "softwareCompiled": true,
                "wgpuInitialized": false,
                "preferSystemSoftwareAdapter": false,
                "ignoredEnvironmentOverride": false,
                "lastFailureStage": "None",
                "startupAttemptCount": 1,
                "wgpuProbed": false,
                "startupAttempts": [
                  {
                    "attemptIndex": 0,
                    "backendKind": "BuiltInCpu",
                    "failureStage": "None",
                    "statusCode": 0,
                    "succeeded": true,
                    "isFallbackAdapter": false
                  }
                ]
              }
            }
        """.trimIndent()
        val info = DiagnosticsWsClient.gson.fromJson(serverInfoJson, DiagnosticsServerInfo::class.java)
        assertEquals("BuiltInCpu", info.renderer?.activeBackend)
        assertEquals("SoftwareOnly", info.renderer?.requestedMode)
        assertEquals(false, info.renderer?.wgpuInitialized)
        assertEquals(1, info.renderer?.startupAttempts?.size)

        val cpuVramJson = """
            {
              "glyphAtlasUsedBytes": 65536,
              "imageCacheResidentBytes": 4194304,
              "imageCacheBudgetBytes": 50331648,
              "imageStandaloneCount": 2,
              "swapchainEstimatedBytes": 0,
              "totalGpuEstimatedBytes": 0,
              "processFootprintBytes": 46137344,
              "activeBackend": "BuiltInCpu",
              "requestedMode": "SoftwareOnly",
              "wgpuInitialized": false,
              "cpuPixelBufferCount": 2,
              "cpuPixelBufferBytes": 4761600
            }
        """.trimIndent()
        val cpuVram = DiagnosticsWsClient.gson.fromJson(cpuVramJson, DiagnosticsVramBreakdown::class.java)
        assertTrue(VramFormatters.isBuiltInCpu(cpuVram))
        assertEquals(0L, cpuVram.totalGpuEstimatedBytes)
        assertEquals(2, cpuVram.cpuPixelBufferCount)
        assertTrue(VramFormatters.formatSummaryText(cpuVram).contains("Built-In CPU (tiny-skia)"))
        assertEquals("2 active RGBA8/BGRA8 buffers (wgpu=off)", VramFormatters.formatCpuBufferDetail(cpuVram))
    }
}
