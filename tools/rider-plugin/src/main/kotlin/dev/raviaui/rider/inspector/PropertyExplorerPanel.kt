package dev.raviaui.rider.inspector

import com.intellij.openapi.ide.CopyPasteManager
import com.intellij.ui.JBColor
import com.intellij.ui.components.JBCheckBox
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBScrollPane
import com.intellij.ui.components.JBTextField
import com.intellij.ui.table.JBTable
import com.intellij.util.ui.JBUI
import java.awt.BorderLayout
import java.awt.Color
import java.awt.Cursor
import java.awt.Dimension
import java.awt.FlowLayout
import java.awt.Font
import java.awt.GridBagConstraints
import java.awt.GridBagLayout
import java.awt.datatransfer.StringSelection
import java.awt.event.MouseAdapter
import java.awt.event.MouseEvent
import java.nio.file.Path
import java.util.Locale
import javax.swing.Box
import javax.swing.BoxLayout
import javax.swing.JButton
import javax.swing.JPanel
import javax.swing.table.DefaultTableModel
import kotlin.math.roundToInt

/**
 * Right-hand inspector pane showing `.ravia:line` source links, interactive Chrome [BoxModelPanel],
 * live Tailwind + structured [StyleOverridePatch] controls, computed Flexbox/Grid properties, and
 * reflection-free [DiagnosticsStateEntry] table.
 */
internal class PropertyExplorerPanel(
    private val onNavigateSource: (DiagnosticsSourceInfo) -> Unit,
    private val onApplyPatch: (StyleOverridePatch) -> Unit,
    private val onResetNode: () -> Unit,
    private val onResetAll: () -> Unit
) : JPanel(BorderLayout()) {

    private var currentInspection: DiagnosticsElementInspection? = null
    private var currentPatch: StyleOverridePatch = StyleOverridePatch()
    private var suppressFieldEvents = false

    private val sourceLinkLabel = JBLabel("No element selected")
    private val callSiteLinkLabel = JBLabel("")
    private val memoBadgeLabel = JBLabel("")
    private val copyTailwindBtn = JButton("Copy Tailwind")

    private val boxModelPanel = BoxModelPanel { edge, value ->
        val next = VisualTreeModel.withBoxEdge(currentPatch, edge, value)
        currentPatch = next
        onApplyPatch(next)
    }

    private val tailwindField = JBTextField()
    private val applyBtn = JButton("Apply")
    private val resetNodeBtn = JButton("Reset")
    private val resetAllBtn = JButton("Reset All")
    private val errorLabel = JBLabel("")

    private val gapField = JBTextField(5)
    private val widthField = JBTextField(5)
    private val heightField = JBTextField(5)
    private val radiusField = JBTextField(5)
    private val opacityField = JBTextField(5)
    private val bgField = JBTextField(8)
    private val textColorField = JBTextField(8)
    private val borderColorField = JBTextField(8)
    private val hiddenCheckBox = JBCheckBox("Hidden (DisplayNone)")

    private val computedSummaryLabel = JBLabel("<html><span style='color:gray'>Select a node to inspect computed layout.</span></html>")
    private val stateTableModel = object : DefaultTableModel(arrayOf("Name", "Kind", "Type", "Value"), 0) {
        override fun isCellEditable(row: Int, column: Int): Boolean = false
    }
    private val stateTable = JBTable(stateTableModel)

    init {
        border = JBUI.Borders.empty(6)
        val content = JPanel()
        content.layout = BoxLayout(content, BoxLayout.Y_AXIS)

        content.add(buildSourceSection())
        content.add(Box.createVerticalStrut(6))
        content.add(sectionHeader("Box Model (click any value to edit)"))
        boxModelPanel.alignmentX = LEFT_ALIGNMENT
        content.add(boxModelPanel)

        content.add(Box.createVerticalStrut(8))
        content.add(sectionHeader("Live StyleOverride"))
        content.add(buildStyleOverrideSection())

        content.add(Box.createVerticalStrut(8))
        content.add(sectionHeader("Computed Layout & Visual"))
        computedSummaryLabel.alignmentX = LEFT_ALIGNMENT
        computedSummaryLabel.border = JBUI.Borders.empty(4, 2)
        content.add(computedSummaryLabel)

        content.add(Box.createVerticalStrut(8))
        content.add(sectionHeader("Component State (InspectState)"))
        stateTable.setShowGrid(false)
        stateTable.rowHeight = 22
        val tableScroll = JBScrollPane(stateTable)
        tableScroll.alignmentX = LEFT_ALIGNMENT
        tableScroll.preferredSize = Dimension(320, 150)
        content.add(tableScroll)

        add(JBScrollPane(content), BorderLayout.CENTER)
        setControlsEnabled(false)
    }

    private fun buildSourceSection(): JPanel {
        val panel = JPanel()
        panel.layout = BoxLayout(panel, BoxLayout.Y_AXIS)
        panel.alignmentX = LEFT_ALIGNMENT

        val topRow = JPanel(BorderLayout(6, 0))
        topRow.alignmentX = LEFT_ALIGNMENT
        sourceLinkLabel.font = sourceLinkLabel.font.deriveFont(Font.BOLD, 12f)
        sourceLinkLabel.foreground = JBColor(Color(37, 99, 235), Color(96, 165, 250))
        sourceLinkLabel.cursor = Cursor.getPredefinedCursor(Cursor.HAND_CURSOR)
        sourceLinkLabel.addMouseListener(object : MouseAdapter() {
            override fun mouseClicked(e: MouseEvent) {
                val src = currentInspection?.source ?: currentInspection?.callSiteSource ?: return
                onNavigateSource(src)
            }
        })
        copyTailwindBtn.addActionListener {
            val classes = VisualTreeModel.formatPatchAsTailwind(currentPatch)
                .ifBlank { currentInspection?.source?.rawClass.orEmpty() }
            if (classes.isNotBlank()) {
                CopyPasteManager.getInstance().setContents(StringSelection(classes))
            }
        }
        topRow.add(sourceLinkLabel, BorderLayout.CENTER)
        topRow.add(copyTailwindBtn, BorderLayout.EAST)
        panel.add(topRow)

        val metaRow = JPanel(FlowLayout(FlowLayout.LEFT, 6, 2))
        metaRow.alignmentX = LEFT_ALIGNMENT
        callSiteLinkLabel.foreground = JBColor.GRAY
        callSiteLinkLabel.cursor = Cursor.getPredefinedCursor(Cursor.HAND_CURSOR)
        callSiteLinkLabel.addMouseListener(object : MouseAdapter() {
            override fun mouseClicked(e: MouseEvent) {
                currentInspection?.callSiteSource?.let(onNavigateSource)
            }
        })
        memoBadgeLabel.foreground = JBColor(Color(8, 145, 178), Color(34, 211, 238))
        metaRow.add(callSiteLinkLabel)
        metaRow.add(memoBadgeLabel)
        panel.add(metaRow)
        return panel
    }

    private fun buildStyleOverrideSection(): JPanel {
        val panel = JPanel()
        panel.layout = BoxLayout(panel, BoxLayout.Y_AXIS)
        panel.alignmentX = LEFT_ALIGNMENT

        val twRow = JPanel(BorderLayout(4, 0))
        twRow.alignmentX = LEFT_ALIGNMENT
        tailwindField.emptyText.text = "Tailwind classes (e.g. px-6 rounded-xl bg-accent opacity-90)"
        tailwindField.addActionListener { submitControlsAsPatch() }
        applyBtn.addActionListener { submitControlsAsPatch() }
        resetNodeBtn.addActionListener { onResetNode() }
        resetAllBtn.addActionListener { onResetAll() }

        val btns = JPanel(FlowLayout(FlowLayout.RIGHT, 4, 0))
        btns.add(applyBtn)
        btns.add(resetNodeBtn)
        btns.add(resetAllBtn)
        twRow.add(tailwindField, BorderLayout.CENTER)
        twRow.add(btns, BorderLayout.EAST)
        panel.add(twRow)

        errorLabel.foreground = JBColor.RED
        errorLabel.alignmentX = LEFT_ALIGNMENT
        errorLabel.isVisible = false
        panel.add(errorLabel)

        val grid = JPanel(GridBagLayout())
        grid.alignmentX = LEFT_ALIGNMENT
        grid.border = JBUI.Borders.emptyTop(6)
        val fields = listOf(
            "Gap" to gapField,
            "Width" to widthField,
            "Height" to heightField,
            "Radius" to radiusField,
            "Opacity" to opacityField,
            "Bg" to bgField,
            "Text" to textColorField,
            "Border" to borderColorField
        )
        for ((idx, pair) in fields.withIndex()) {
            val row = idx / 2
            val colBase = (idx % 2) * 2
            val lc = GridBagConstraints().apply {
                gridx = colBase
                gridy = row
                anchor = GridBagConstraints.WEST
                insets = JBUI.insets(2, 4)
            }
            val fc = GridBagConstraints().apply {
                gridx = colBase + 1
                gridy = row
                weightx = 1.0
                fill = GridBagConstraints.HORIZONTAL
                insets = JBUI.insets(2, 2, 2, 8)
            }
            pair.second.addActionListener { submitControlsAsPatch() }
            grid.add(JBLabel(pair.first), lc)
            grid.add(pair.second, fc)
        }
        panel.add(grid)

        hiddenCheckBox.alignmentX = LEFT_ALIGNMENT
        hiddenCheckBox.addActionListener {
            if (!suppressFieldEvents) {
                submitControlsAsPatch()
            }
        }
        panel.add(hiddenCheckBox)
        return panel
    }

    private fun sectionHeader(title: String): JBLabel =
        JBLabel(title).apply {
            font = font.deriveFont(Font.BOLD, 11f)
            foreground = JBColor.GRAY
            alignmentX = LEFT_ALIGNMENT
            border = JBUI.Borders.empty(2, 0, 2, 0)
        }

    fun showError(message: String?) {
        if (message.isNullOrBlank()) {
            errorLabel.text = ""
            errorLabel.isVisible = false
        } else {
            errorLabel.text = message
            errorLabel.isVisible = true
        }
    }

    fun updateInspection(inspection: DiagnosticsElementInspection?) {
        val prevEl = currentInspection?.element
        val nextEl = inspection?.element
        val sameIdentity = prevEl != null && nextEl != null && NodeIdentity.from(prevEl).matches(nextEl)
        currentInspection = inspection
        if (!sameIdentity) {
            showError(null)
        }
        if (inspection == null) {
            currentPatch = StyleOverridePatch()
            sourceLinkLabel.text = "No element selected"
            callSiteLinkLabel.text = ""
            memoBadgeLabel.text = ""
            boxModelPanel.updateBoxModel(null, preserveInlineEditor = false)
            computedSummaryLabel.text = "<html><span style='color:gray'>Select a node to inspect computed layout.</span></html>"
            stateTableModel.rowCount = 0
            setControlsEnabled(false)
            return
        }

        setControlsEnabled(true)
        val hasFocusedInput = listOf(
            tailwindField, gapField, widthField, heightField,
            radiusField, opacityField, bgField, textColorField, borderColorField
        ).any { it.isFocusOwner }
        if (!sameIdentity || !hasFocusedInput) {
            currentPatch = inspection.activeStyleOverridePatch ?: StyleOverridePatch()
            populatePatchFields(currentPatch)
        }

        val src = inspection.source
        if (src != null && src.filePath.isNotBlank()) {
            val fileName = try { Path.of(src.filePath).fileName.toString() } catch (_: Throwable) { src.filePath }
            sourceLinkLabel.text = "<${src.tagName}> · $fileName:${src.line}"
            sourceLinkLabel.toolTipText = "${src.filePath}:${src.line}:${src.column}"
        } else {
            sourceLinkLabel.text = "${VisualTreeModel.formatPrimaryLabel(inspection.element)} (node #${inspection.element.nodeIndex})"
            sourceLinkLabel.toolTipText = inspection.componentTypeName
        }

        val cs = inspection.callSiteSource
        if (cs != null && cs != src && cs.filePath.isNotBlank()) {
            val csFile = try { Path.of(cs.filePath).fileName.toString() } catch (_: Throwable) { cs.filePath }
            callSiteLinkLabel.text = "Call-site: $csFile:${cs.line}"
        } else {
            callSiteLinkLabel.text = inspection.componentTypeName?.substringAfterLast('.') ?: ""
        }

        val badges = mutableListOf<String>()
        if (inspection.isSubtreeMemoized) badges.add("[memoized]")
        if (inspection.hasStyleOverride) badges.add("[override]")
        memoBadgeLabel.text = badges.joinToString(" ")

        boxModelPanel.updateBoxModel(inspection.boxModel, preserveInlineEditor = sameIdentity)
        computedSummaryLabel.text = formatComputedHtml(inspection)

        stateTableModel.rowCount = 0
        for (entry in inspection.componentState) {
            stateTableModel.addRow(arrayOf(entry.name, entry.kind, entry.typeName, entry.displayValue ?: "null"))
        }
    }

    private fun populatePatchFields(p: StyleOverridePatch) {
        suppressFieldEvents = true
        try {
            tailwindField.text = p.tailwindClasses.orEmpty()
            gapField.text = p.gap?.let { BoxModelPanel.formatEdge(it) }.orEmpty()
            widthField.text = p.width?.let { BoxModelPanel.formatEdge(it) }.orEmpty()
            heightField.text = p.height?.let { BoxModelPanel.formatEdge(it) }.orEmpty()
            radiusField.text = p.borderRadius?.let { BoxModelPanel.formatEdge(it) }.orEmpty()
            opacityField.text = p.opacity?.let { String.format(Locale.US, "%.2f", it) }.orEmpty()
            bgField.text = p.background.orEmpty()
            textColorField.text = p.textColor.orEmpty()
            borderColorField.text = p.borderColor.orEmpty()
            hiddenCheckBox.isSelected = p.displayNone == true
        } finally {
            suppressFieldEvents = false
        }
    }

    private fun parseOptionalFiniteFloat(field: JBTextField, label: String): Result<Float?> {
        val raw = field.text.trim()
        if (raw.isEmpty()) return Result.success(null)
        val parsed = raw.toFloatOrNull()
        if (parsed == null || !parsed.isFinite()) {
            return Result.failure(IllegalArgumentException("Invalid finite number for $label: '$raw'"))
        }
        return Result.success(parsed)
    }

    private fun submitControlsAsPatch() {
        val gap = parseOptionalFiniteFloat(gapField, "Gap").getOrElse { showError(it.message); return }
        val width = parseOptionalFiniteFloat(widthField, "Width").getOrElse { showError(it.message); return }
        val height = parseOptionalFiniteFloat(heightField, "Height").getOrElse { showError(it.message); return }
        val radius = parseOptionalFiniteFloat(radiusField, "Radius").getOrElse { showError(it.message); return }
        val opacity = parseOptionalFiniteFloat(opacityField, "Opacity").getOrElse { showError(it.message); return }
        showError(null)

        val next = currentPatch.copy(
            tailwindClasses = tailwindField.text.trim().ifEmpty { null },
            gap = gap,
            width = width,
            height = height,
            borderRadius = radius,
            opacity = opacity,
            background = bgField.text.trim().ifEmpty { null },
            textColor = textColorField.text.trim().ifEmpty { null },
            borderColor = borderColorField.text.trim().ifEmpty { null },
            displayNone = if (hiddenCheckBox.isSelected) true else null
        )
        currentPatch = next
        onApplyPatch(next)
    }

    private fun setControlsEnabled(enabled: Boolean) {
        tailwindField.isEnabled = enabled
        applyBtn.isEnabled = enabled
        resetNodeBtn.isEnabled = enabled
        gapField.isEnabled = enabled
        widthField.isEnabled = enabled
        heightField.isEnabled = enabled
        radiusField.isEnabled = enabled
        opacityField.isEnabled = enabled
        bgField.isEnabled = enabled
        textColorField.isEnabled = enabled
        borderColorField.isEnabled = enabled
        hiddenCheckBox.isEnabled = enabled
        copyTailwindBtn.isEnabled = enabled
    }

    private fun formatComputedHtml(inspection: DiagnosticsElementInspection): String {
        val el = inspection.element
        val cs = inspection.computedStyle
        val layoutMode = if (cs?.isGrid == true) "Grid" else "Flex (${cs?.direction ?: "Row"})"
        val gapText = if (cs != null) "${BoxModelPanel.formatEdge(cs.gapRow)} / ${BoxModelPanel.formatEdge(cs.gapColumn)}" else "0"
        val boundsText = "${el.bounds.x.roundToInt()}, ${el.bounds.y.roundToInt()} · ${el.bounds.width.roundToInt()}×${el.bounds.height.roundToInt()}"
        return buildString {
            append("<html><table>")
            append("<tr><td><b>Bounds:</b></td><td>$boundsText</td></tr>")
            append("<tr><td><b>Layout:</b></td><td>$layoutMode · ${cs?.justifyContent ?: "-"} / ${cs?.alignItems ?: "-"}</td></tr>")
            append("<tr><td><b>Size:</b></td><td>W=${cs?.widthSpec ?: "auto"} · H=${cs?.heightSpec ?: "auto"} · Gap=$gapText</td></tr>")
            append("<tr><td><b>Flex:</b></td><td>grow=${cs?.flexGrow ?: 0f} · shrink=${cs?.flexShrink ?: 1f} · ${cs?.flexWrap ?: "NoWrap"}</td></tr>")
            append("<tr><td><b>Colors:</b></td><td>bg=${el.backgroundColorHex ?: "none"} · text=${el.textColorHex ?: "none"} · border=${cs?.borderColorHex ?: "none"}</td></tr>")
            append("<tr><td><b>Visual:</b></td><td>opacity=${String.format(Locale.US, "%.2f", el.effectiveOpacity)} · overflow=${el.overflow ?: "Visible"} · font=${el.fontSize.roundToInt()}px/${el.fontWeight}</td></tr>")
            append("</table></html>")
        }
    }
}
