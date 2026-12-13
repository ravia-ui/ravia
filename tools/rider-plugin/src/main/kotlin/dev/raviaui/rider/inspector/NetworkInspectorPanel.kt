package dev.raviaui.rider.inspector

import com.intellij.ui.JBSplitter
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBScrollPane
import com.intellij.ui.table.JBTable
import com.intellij.util.ui.JBUI
import java.awt.BorderLayout
import java.awt.FlowLayout
import java.util.Locale
import javax.swing.JButton
import javax.swing.JPanel
import javax.swing.JTextArea
import javax.swing.ListSelectionModel
import javax.swing.table.DefaultTableModel

internal object NetworkFormatters {
    fun formatStatusLabel(statusCode: Int, error: String?): String = when {
        !error.isNullOrBlank() || statusCode == 0 -> "ERR"
        else -> statusCode.toString()
    }

    fun resolvePreservedSelectionIndex(records: List<DiagnosticsHttpRecord>, previousSequence: Long?): Int {
        if (records.isEmpty()) return -1
        if (previousSequence != null) {
            val idx = records.indexOfFirst { it.sequence == previousSequence }
            if (idx >= 0) return idx
        }
        return 0
    }

    fun formatDetailText(rec: DiagnosticsHttpRecord): String {
        val sb = StringBuilder()
        sb.append(rec.method).append(' ').append(rec.url).append('\n')
        sb.append("Status: ").append(formatStatusLabel(rec.statusCode, rec.error))
            .append(" · Duration: ").append(String.format(Locale.US, "%.1f ms", rec.durationMs))
            .append(" · Req: ").append(VramFormatters.formatBytes(rec.requestBytes))
            .append(" · Resp: ").append(VramFormatters.formatBytes(rec.responseBytes))
            .append('\n')
        if (!rec.error.isNullOrBlank()) {
            sb.append("Error: ").append(rec.error).append('\n')
        }

        sb.append("\n--- Request Headers ---\n")
        if (rec.requestHeaders.isEmpty()) {
            sb.append("(none)\n")
        } else {
            for (h in rec.requestHeaders) {
                sb.append(h.name).append(": ").append(h.value).append('\n')
            }
        }

        sb.append("\n--- Response Headers ---\n")
        if (rec.responseHeaders.isEmpty()) {
            sb.append("(none)\n")
        } else {
            for (h in rec.responseHeaders) {
                sb.append(h.name).append(": ").append(h.value).append('\n')
            }
        }

        if (!rec.requestBodyPreview.isNullOrEmpty()) {
            sb.append("\n--- Request Body Preview ---\n")
            sb.append(rec.requestBodyPreview).append('\n')
        }

        if (!rec.responseBodyPreview.isNullOrEmpty()) {
            sb.append("\n--- Response Body Preview")
            if (rec.bodyTruncated) sb.append(" (truncated)")
            sb.append(" ---\n")
            sb.append(rec.responseBodyPreview).append('\n')
        }

        return sb.toString()
    }
}

/**
 * Displays redacted HTTP traffic captured by `RaviaDiagnosticsHttpHandler` with a split detail viewer.
 */
internal class NetworkInspectorPanel(
    private val onRefresh: () -> Unit,
    private val onClear: () -> Unit
) : JPanel(BorderLayout(0, 6)) {

    private val summaryLabel = JBLabel("Attach to a live Ravia app to inspect HTTP traffic.")
    private val refreshBtn = JButton("Refresh")
    private val clearBtn = JButton("Clear")
    private var displayedRecords: List<DiagnosticsHttpRecord> = emptyList()
    private var selectedSequence: Long? = null
    private var displayedDetailSequence: Long? = null
    private var suppressSelectionListener = false

    private val tableModel = object : DefaultTableModel(
        arrayOf("Method", "Status", "Duration (ms)", "Size", "URL"),
        0
    ) {
        override fun isCellEditable(row: Int, column: Int): Boolean = false
    }

    private val table = JBTable(tableModel)
    private val detailArea = JTextArea().apply {
        isEditable = false
        lineWrap = true
        wrapStyleWord = true
    }

    init {
        border = JBUI.Borders.empty(6)
        val topBar = JPanel(BorderLayout())
        val actions = JPanel(FlowLayout(FlowLayout.RIGHT, 4, 0))
        refreshBtn.addActionListener { onRefresh() }
        clearBtn.addActionListener { onClear() }
        actions.add(refreshBtn)
        actions.add(clearBtn)
        topBar.add(summaryLabel, BorderLayout.CENTER)
        topBar.add(actions, BorderLayout.EAST)
        add(topBar, BorderLayout.NORTH)

        table.selectionModel.selectionMode = ListSelectionModel.SINGLE_SELECTION
        table.selectionModel.addListSelectionListener { e ->
            if (!e.valueIsAdjusting && !suppressSelectionListener) {
                val idx = table.selectedRow
                if (idx in displayedRecords.indices) {
                    val rec = displayedRecords[idx]
                    selectedSequence = rec.sequence
                    if (displayedDetailSequence != rec.sequence) {
                        displayedDetailSequence = rec.sequence
                        detailArea.text = NetworkFormatters.formatDetailText(rec)
                        detailArea.caretPosition = 0
                    }
                }
            }
        }

        val splitter = JBSplitter(true, 0.55f).apply {
            firstComponent = JBScrollPane(table)
            secondComponent = JBScrollPane(detailArea)
        }
        add(splitter, BorderLayout.CENTER)
    }

    fun updateNetwork(snapshot: DiagnosticsNetworkSnapshot?) {
        suppressSelectionListener = true
        try {
            tableModel.rowCount = 0
            if (snapshot == null) {
                displayedRecords = emptyList()
                selectedSequence = null
                displayedDetailSequence = null
                summaryLabel.text = "Attach to a live Ravia app to inspect HTTP traffic."
                detailArea.text = ""
                return
            }

            displayedRecords = snapshot.requests.reversed()
            summaryLabel.text = "Captured: ${snapshot.totalCapturedCount} · Buffered: ${displayedRecords.size}"
            for (rec in displayedRecords) {
                tableModel.addRow(
                    arrayOf(
                        rec.method,
                        NetworkFormatters.formatStatusLabel(rec.statusCode, rec.error),
                        String.format(Locale.US, "%.1f", rec.durationMs),
                        VramFormatters.formatBytes(rec.responseBytes),
                        rec.url
                    )
                )
            }

            val targetIdx = NetworkFormatters.resolvePreservedSelectionIndex(displayedRecords, selectedSequence)
            if (targetIdx >= 0) {
                table.setRowSelectionInterval(targetIdx, targetIdx)
                val targetRec = displayedRecords[targetIdx]
                selectedSequence = targetRec.sequence
                if (displayedDetailSequence != targetRec.sequence) {
                    displayedDetailSequence = targetRec.sequence
                    detailArea.text = NetworkFormatters.formatDetailText(targetRec)
                    detailArea.caretPosition = 0
                }
            } else {
                selectedSequence = null
                displayedDetailSequence = null
                detailArea.text = "No HTTP requests captured."
            }
        } finally {
            suppressSelectionListener = false
        }
    }
}
