package dev.raviaui.rider.inspector

import com.intellij.ui.JBColor
import com.intellij.ui.JBSplitter
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBScrollPane
import com.intellij.ui.table.JBTable
import com.intellij.util.ui.JBUI
import java.awt.BorderLayout
import java.awt.Color
import java.awt.Dimension
import java.awt.FlowLayout
import java.awt.Graphics
import java.util.Locale
import javax.swing.JButton
import javax.swing.JPanel
import javax.swing.table.DefaultTableModel
import kotlin.math.max
import kotlin.math.min

internal data class PhasePercentages(
    val buildPct: Double,
    val layoutPct: Double,
    val gpuPct: Double,
    val isWithin120Hz: Boolean,
    val isWithin60Hz: Boolean
)

internal object ProfilerMath {
    fun computePhasePercentages(frame: DiagnosticsFrameTimingRecord): PhasePercentages {
        val build = max(0.0, frame.buildMs)
        val layout = max(0.0, frame.layoutMs)
        val gpu = max(0.0, frame.gpuMs)
        val denom = max(max(frame.totalMs, build + layout + gpu), 0.001)
        val bPct = min(100.0, (build / denom) * 100.0)
        val lPct = min(100.0, (layout / denom) * 100.0)
        val gPct = min(100.0, (gpu / denom) * 100.0)
        return PhasePercentages(
            buildPct = bPct,
            layoutPct = lPct,
            gpuPct = gPct,
            isWithin120Hz = frame.totalMs <= 8.33,
            isWithin60Hz = frame.totalMs <= 16.67
        )
    }

    fun formatFxSummary(frame: DiagnosticsFrameTimingRecord): String {
        if (frame.fxPassCount == 0 && frame.backdropBlurCount == 0 && frame.lightSceneCount == 0 && frame.computeDispatchCount == 0) {
            return "—"
        }
        val parts = mutableListOf<String>()
        if (frame.fxPassCount > 0) parts.add("fx:${frame.fxPassCount}")
        if (frame.backdropBlurCount > 0) parts.add("blr:${frame.backdropBlurCount}")
        if (frame.lightSceneCount > 0) parts.add("lgt:${frame.lightSceneCount}")
        if (frame.computeDispatchCount > 0) parts.add("cmp:${frame.computeDispatchCount}")
        return parts.joinToString(" ")
    }
}

/**
 * Custom Swing panel rendering a stacked Frame-Phase timeline (Build / Layout / GPU),
 * recent frame timings table, and child Memoization-Miss attribution table.
 */
internal class ProfilerPanel(
    private val onRefresh: () -> Unit,
    private val onReset: () -> Unit
) : JPanel(BorderLayout(0, 6)) {

    private val summaryLabel = JBLabel("Attach to a live Ravia app to inspect frame timings.")
    private val refreshBtn = JButton("Refresh")
    private val resetBtn = JButton("Reset")
    private val timelineCanvas = FramePhaseTimelineCanvas()

    private val frameModel = object : DefaultTableModel(
        arrayOf("Frame", "Step", "Build (ms)", "Layout (ms)", "GPU (ms)", "Total (ms)", "GC (B)", "Draws", "FX", "Memo H/M"),
        0
    ) {
        override fun isCellEditable(row: Int, column: Int): Boolean = false
    }

    private val memoModel = object : DefaultTableModel(
        arrayOf("Frame", "Component", "Reason", "Nodes"),
        0
    ) {
        override fun isCellEditable(row: Int, column: Int): Boolean = false
    }

    init {
        border = JBUI.Borders.empty(6)
        val topBar = JPanel(BorderLayout())
        val btnPanel = JPanel(FlowLayout(FlowLayout.RIGHT, 4, 0))
        refreshBtn.addActionListener { onRefresh() }
        resetBtn.addActionListener { onReset() }
        btnPanel.add(refreshBtn)
        btnPanel.add(resetBtn)
        topBar.add(summaryLabel, BorderLayout.CENTER)
        topBar.add(btnPanel, BorderLayout.EAST)

        val northWrap = JPanel(BorderLayout(0, 6))
        northWrap.add(topBar, BorderLayout.NORTH)
        northWrap.add(timelineCanvas, BorderLayout.CENTER)
        add(northWrap, BorderLayout.NORTH)

        val frameTable = JBTable(frameModel)
        val memoTable = JBTable(memoModel)
        val splitter = JBSplitter(true, 0.55f).apply {
            firstComponent = JBScrollPane(frameTable)
            secondComponent = JBScrollPane(memoTable)
        }
        add(splitter, BorderLayout.CENTER)
    }

    fun updateData(
        framesSnap: DiagnosticsProfilerFramesSnapshot?,
        memoSnap: DiagnosticsMemoMissSnapshot?
    ) {
        frameModel.rowCount = 0
        memoModel.rowCount = 0

        if (framesSnap == null) {
            summaryLabel.text = "Attach to a live Ravia app to inspect frame timings."
            timelineCanvas.setFrames(emptyList())
            return
        }

        summaryLabel.text = String.format(
            Locale.US,
            "FPS: %.1f · Frames: %d · Memo Hits: %d · Misses: %d",
            framesSnap.currentFps,
            framesSnap.frames.size,
            memoSnap?.totalMemoHitCount ?: 0L,
            memoSnap?.totalMemoMissCount ?: 0L
        )
        timelineCanvas.setFrames(framesSnap.frames.takeLast(60))

        for (f in framesSnap.frames.takeLast(30).reversed()) {
            frameModel.addRow(
                arrayOf(
                    "#${f.frameNumber}",
                    f.stepKind,
                    String.format(Locale.US, "%.2f", f.buildMs),
                    if (f.layoutIncludedInGpu) "in GPU" else String.format(Locale.US, "%.2f", f.layoutMs),
                    String.format(Locale.US, "%.2f", f.gpuMs),
                    String.format(Locale.US, "%.2f", f.totalMs),
                    f.allocBytes.toString(),
                    f.drawCalls.toString(),
                    ProfilerMath.formatFxSummary(f),
                    "${f.memoHits}/${f.memoMisses}"
                )
            )
        }

        val misses = memoSnap?.misses ?: emptyList()
        for (m in misses.takeLast(40).reversed()) {
            memoModel.addRow(
                arrayOf(
                    "#${m.frameNumber}",
                    "${m.componentTypeName} (#${m.componentId})",
                    m.reason,
                    m.nodeCount.toString()
                )
            )
        }
    }

    private class FramePhaseTimelineCanvas : JPanel() {
        private var frames: List<DiagnosticsFrameTimingRecord> = emptyList()

        init {
            preferredSize = Dimension(400, 96)
            minimumSize = Dimension(200, 84)
            background = JBColor(Color(245, 247, 250), Color(24, 28, 38))
            border = JBUI.Borders.customLine(JBColor.border(), 1)
        }

        fun setFrames(next: List<DiagnosticsFrameTimingRecord>) {
            frames = next
            repaint()
        }

        override fun paintComponent(g: Graphics) {
            super.paintComponent(g)
            if (frames.isEmpty()) return

            val w = width - 12
            val h = height - 12
            if (w <= 0 || h <= 0) return

            val maxMs = max(16.67, frames.maxOf { it.totalMs })
            val barSlot = max(4, w / max(1, frames.size))
            val barW = max(2, barSlot - 2)

            // 8.33 ms (120 Hz) and 16.67 ms (60 Hz) budget guide lines.
            g.color = JBColor(Color(16, 185, 129, 90), Color(52, 211, 153, 90))
            val y120 = 6 + h - ((8.33 / maxMs) * h).toInt()
            g.drawLine(6, y120, 6 + w, y120)

            val buildColor = Color(56, 189, 248)
            val layoutColor = Color(245, 158, 11)
            val gpuColor = Color(52, 211, 153)

            for ((idx, frame) in frames.withIndex()) {
                val x = 6 + idx * barSlot
                val totalH = max(2, ((frame.totalMs / maxMs) * h).toInt())
                val pcts = ProfilerMath.computePhasePercentages(frame)
                val bH = ((pcts.buildPct / 100.0) * totalH).toInt()
                val lH = ((pcts.layoutPct / 100.0) * totalH).toInt()
                val gH = max(0, totalH - bH - lH)

                var cursorY = 6 + h
                if (gH > 0) {
                    cursorY -= gH
                    g.color = gpuColor
                    g.fillRect(x, cursorY, barW, gH)
                }
                if (lH > 0) {
                    cursorY -= lH
                    g.color = layoutColor
                    g.fillRect(x, cursorY, barW, lH)
                }
                if (bH > 0) {
                    cursorY -= bH
                    g.color = buildColor
                    g.fillRect(x, cursorY, barW, bH)
                }
            }
        }
    }
}
