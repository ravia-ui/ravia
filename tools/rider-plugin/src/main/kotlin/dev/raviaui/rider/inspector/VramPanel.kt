package dev.raviaui.rider.inspector

import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBScrollPane
import com.intellij.util.ui.JBUI
import java.awt.BorderLayout
import java.awt.FlowLayout
import java.awt.GridLayout
import java.util.Locale
import javax.swing.BoxLayout
import javax.swing.JButton
import javax.swing.JPanel
import javax.swing.JProgressBar
import kotlin.math.max
import kotlin.math.min

internal object VramFormatters {
    fun formatBytes(bytes: Long): String {
        if (bytes <= 0L) return "0 B"
        return when {
            bytes < 1024L -> "$bytes B"
            bytes < 1024L * 1024L -> String.format(Locale.US, "%.1f KiB", bytes / 1024.0)
            bytes < 1024L * 1024L * 1024L -> String.format(Locale.US, "%.2f MiB", bytes / (1024.0 * 1024.0))
            else -> String.format(Locale.US, "%.2f GiB", bytes / (1024.0 * 1024.0 * 1024.0))
        }
    }

    fun utilizationPercent(usedBytes: Long, budgetBytes: Long, fallbackTotalBytes: Long): Int {
        if (usedBytes <= 0L) return 0
        val denom = if (budgetBytes > 0L) budgetBytes else max(fallbackTotalBytes, 1L)
        return min(100, max(0, ((usedBytes.toDouble() / denom.toDouble()) * 100.0).toInt()))
    }

    fun formatViewportDetail(vram: DiagnosticsVramBreakdown): String {
        val parts = mutableListOf("${vram.activeViewportCount} active")
        if (vram.viewportPipelineCount > 0 || vram.viewportBufferCount > 0) {
            parts.add("${vram.viewportPipelineCount} pipelines · ${vram.viewportBufferCount} bufs")
        }
        if (vram.computeShadersSupported) {
            parts.add("WGSL compute")
        }
        return parts.joinToString(" · ")
    }

    fun hasFxTelemetry(vram: DiagnosticsVramBreakdown): Boolean =
        vram.fxStagingBytes > 0L ||
            vram.fxDescriptorCount > 0 ||
            vram.backdropBlurPassCount > 0 ||
            vram.lightSceneCount > 0 ||
            vram.computeDispatchCount > 0

    fun formatFxDetail(vram: DiagnosticsVramBreakdown): String {
        val parts = mutableListOf(
            "${vram.fxDescriptorCount} fx",
            "${vram.backdropBlurPassCount} blur",
            "${vram.lightSceneCount} light"
        )
        if (vram.innerShadowCount > 0) {
            parts.add("${vram.innerShadowCount} inner-shadow")
        }
        if (vram.computeDispatchCount > 0) {
            parts.add("${vram.computeDispatchCount} compute")
        }
        return parts.joinToString(" · ")
    }

    fun isBuiltInCpu(vram: DiagnosticsVramBreakdown): Boolean =
        vram.activeBackend == "BuiltInCpu"

    fun formatSummaryText(vram: DiagnosticsVramBreakdown): String =
        if (isBuiltInCpu(vram)) {
            "Renderer: Built-In CPU (tiny-skia) · CPU Buffers: ${formatBytes(vram.cpuPixelBufferBytes)} " +
                "(${vram.cpuPixelBufferCount}) · Process RAM: ${formatBytes(vram.processFootprintBytes)}"
        } else {
            "GPU VRAM (est.): ${formatBytes(vram.totalGpuEstimatedBytes)} · " +
                "Process RAM: ${formatBytes(vram.processFootprintBytes)}"
        }

    fun formatCpuBufferDetail(vram: DiagnosticsVramBreakdown): String {
        val plural = if (vram.cpuPixelBufferCount == 1) "" else "s"
        return "${vram.cpuPixelBufferCount} active RGBA8/BGRA8 buffer$plural (wgpu=off)"
    }
}

/**
 * Displays live GPU VRAM subsystem breakdown bars and process physical RAM footprint.
 */
internal class VramPanel(
    private val onRefresh: () -> Unit
) : JPanel(BorderLayout(0, 6)) {

    private val summaryLabel = JBLabel("Attach to a live Ravia app to inspect VRAM.")
    private val refreshBtn = JButton("Refresh")
    private val rowsPanel = JPanel()

    init {
        border = JBUI.Borders.empty(6)
        val topBar = JPanel(BorderLayout())
        val actions = JPanel(FlowLayout(FlowLayout.RIGHT, 4, 0))
        refreshBtn.addActionListener { onRefresh() }
        actions.add(refreshBtn)
        topBar.add(summaryLabel, BorderLayout.CENTER)
        topBar.add(actions, BorderLayout.EAST)
        add(topBar, BorderLayout.NORTH)

        rowsPanel.layout = BoxLayout(rowsPanel, BoxLayout.Y_AXIS)
        add(JBScrollPane(rowsPanel), BorderLayout.CENTER)
    }

    fun updateVram(vram: DiagnosticsVramBreakdown?) {
        rowsPanel.removeAll()
        if (vram == null) {
            summaryLabel.text = "Attach to a live Ravia app to inspect VRAM."
            rowsPanel.revalidate()
            rowsPanel.repaint()
            return
        }

        summaryLabel.text = VramFormatters.formatSummaryText(vram)

        if (VramFormatters.isBuiltInCpu(vram)) {
            val totalCpu = max(
                vram.cpuPixelBufferBytes + vram.imageCacheResidentBytes + vram.glyphAtlasUsedBytes + vram.canvasStagingBytes,
                1L
            )
            addBucketRow(
                "CPU Pixel Buffers",
                vram.cpuPixelBufferBytes,
                0L,
                totalCpu,
                VramFormatters.formatCpuBufferDetail(vram)
            )
            addBucketRow(
                "CPU Image Cache",
                vram.imageCacheResidentBytes,
                vram.imageCacheBudgetBytes,
                totalCpu,
                "${vram.imageAtlasCount} atlas · ${vram.imageStandaloneCount} standalone"
            )
            addBucketRow("Glyph Atlas (CPU)", vram.glyphAtlasUsedBytes, 0L, totalCpu, VramFormatters.formatBytes(vram.glyphAtlasUsedBytes))
            addBucketRow(
                "Vector <Canvas> Staging",
                vram.canvasStagingBytes,
                0L,
                totalCpu,
                "${vram.canvasCommandCount} cmds · ${vram.canvasPointCount} pts"
            )
            rowsPanel.revalidate()
            rowsPanel.repaint()
            return
        }

        val totalGpu = max(vram.totalGpuEstimatedBytes, 1L)
        addBucketRow("Glyph Atlas", vram.glyphAtlasUsedBytes, 0L, totalGpu, VramFormatters.formatBytes(vram.glyphAtlasUsedBytes))
        addBucketRow(
            "Image Cache",
            vram.imageCacheResidentBytes,
            vram.imageCacheBudgetBytes,
            totalGpu,
            "${vram.imageAtlasCount} atlas · ${vram.imageStandaloneCount} standalone"
        )
        addBucketRow(
            "Offscreen <GpuViewport>",
            vram.viewportResidentBytes,
            vram.viewportBudgetBytes,
            totalGpu,
            VramFormatters.formatViewportDetail(vram)
        )
        addBucketRow(
            "<Video> Textures",
            vram.videoResidentBytes,
            vram.videoBudgetBytes,
            totalGpu,
            "${vram.activeVideoCount} active"
        )
        addBucketRow(
            "Vector <Canvas> Staging",
            vram.canvasStagingBytes,
            0L,
            totalGpu,
            "${vram.canvasCommandCount} cmds · ${vram.canvasPointCount} pts"
        )
        if (VramFormatters.hasFxTelemetry(vram)) {
            addBucketRow(
                "Visual FX & Lighting",
                vram.fxStagingBytes,
                0L,
                totalGpu,
                VramFormatters.formatFxDetail(vram)
            )
        }
        addBucketRow("Swapchain (est.)", vram.swapchainEstimatedBytes, 0L, totalGpu, "Double-buffered RGBA8")

        rowsPanel.revalidate()
        rowsPanel.repaint()
    }

    private fun addBucketRow(
        title: String,
        usedBytes: Long,
        budgetBytes: Long,
        totalGpuBytes: Long,
        detail: String
    ) {
        val pct = VramFormatters.utilizationPercent(usedBytes, budgetBytes, totalGpuBytes)
        val card = JPanel(GridLayout(3, 1, 2, 2))
        card.border = JBUI.Borders.empty(6, 4)

        val valueText = if (budgetBytes > 0L) {
            "${VramFormatters.formatBytes(usedBytes)} / ${VramFormatters.formatBytes(budgetBytes)} ($pct%)"
        } else {
            VramFormatters.formatBytes(usedBytes)
        }
        card.add(JBLabel("$title — $valueText"))

        val bar = JProgressBar(0, 100).apply {
            value = pct
            isStringPainted = true
            string = "$pct%"
        }
        card.add(bar)
        card.add(JBLabel(detail))
        rowsPanel.add(card)
    }
}
