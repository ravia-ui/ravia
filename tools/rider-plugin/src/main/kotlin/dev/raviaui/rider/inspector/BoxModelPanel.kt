package dev.raviaui.rider.inspector

import com.intellij.ui.JBColor
import com.intellij.ui.components.JBTextField
import java.awt.BasicStroke
import java.awt.Color
import java.awt.Cursor
import java.awt.Dimension
import java.awt.Font
import java.awt.Graphics
import java.awt.Graphics2D
import java.awt.Rectangle
import java.awt.RenderingHints
import java.awt.event.FocusAdapter
import java.awt.event.FocusEvent
import java.awt.event.KeyAdapter
import java.awt.event.KeyEvent
import java.awt.event.MouseAdapter
import java.awt.event.MouseEvent
import java.util.Locale
import javax.swing.JPanel
import kotlin.math.abs
import kotlin.math.roundToInt

/**
 * Custom-painted Chrome DevTools–style Margin / Border / Padding / Content Box-Model diagram.
 * Clicking any Margin, Border, or Padding edge opens an inline numeric editor that dispatches a live
 * per-edge [StyleOverridePatch] tweak.
 */
internal class BoxModelPanel(
    private val onEdgeEdited: (BoxEdge, Float?) -> Unit
) : JPanel(null) {

    private var boxModel: DiagnosticsBoxModel? = null
    private var hoveredEdge: BoxEdge? = null
    private val hitTargets = LinkedHashMap<BoxEdge, Rectangle>()
    private var inlineEditor: JBTextField? = null
    private var editingEdge: BoxEdge? = null

    init {
        preferredSize = Dimension(300, 176)
        minimumSize = Dimension(240, 160)
        isOpaque = false

        addMouseMotionListener(object : MouseAdapter() {
            override fun mouseMoved(e: MouseEvent) {
                if (boxModel == null) return
                val found = hitTargets.entries.firstOrNull { it.value.contains(e.point) }?.key
                if (found != hoveredEdge) {
                    hoveredEdge = found
                    cursor = if (found != null) Cursor.getPredefinedCursor(Cursor.HAND_CURSOR) else Cursor.getDefaultCursor()
                    repaint()
                }
            }
        })

        addMouseListener(object : MouseAdapter() {
            override fun mouseExited(e: MouseEvent) {
                if (hoveredEdge != null) {
                    hoveredEdge = null
                    cursor = Cursor.getDefaultCursor()
                    repaint()
                }
            }

            override fun mouseClicked(e: MouseEvent) {
                if (boxModel == null) return
                val hit = hitTargets.entries.firstOrNull { it.value.contains(e.point) } ?: return
                openInlineEditor(hit.key, hit.value)
            }
        })
    }

    fun updateBoxModel(model: DiagnosticsBoxModel?, preserveInlineEditor: Boolean = false) {
        if (!preserveInlineEditor || model == null) {
            closeInlineEditor()
        }
        boxModel = model
        if (model == null && hoveredEdge != null) {
            hoveredEdge = null
            cursor = Cursor.getDefaultCursor()
        }
        repaint()
    }

    private fun openInlineEditor(edge: BoxEdge, rect: Rectangle) {
        closeInlineEditor()
        val currentVal = currentEdgeValue(edge)
        val field = JBTextField(formatEdge(currentVal))
        field.horizontalAlignment = JBTextField.CENTER
        field.font = font.deriveFont(Font.BOLD, 11f)
        val w = rect.width.coerceAtLeast(42)
        val h = rect.height.coerceAtLeast(20)
        field.setBounds(rect.x + (rect.width - w) / 2, rect.y + (rect.height - h) / 2, w, h)
        field.selectAll()

        var committed = false
        fun commit() {
            if (committed) return
            committed = true
            val text = field.text.trim()
            val parsed = if (text.isEmpty() || text == "-") null else text.toFloatOrNull()
            val targetEdge = editingEdge
            closeInlineEditor()
            if (targetEdge != null && (text.isEmpty() || text == "-" || (parsed != null && parsed.isFinite() && parsed >= 0f))) {
                onEdgeEdited(targetEdge, parsed)
            }
        }

        field.addKeyListener(object : KeyAdapter() {
            override fun keyPressed(e: KeyEvent) {
                when (e.keyCode) {
                    KeyEvent.VK_ENTER -> commit()
                    KeyEvent.VK_ESCAPE -> {
                        committed = true
                        closeInlineEditor()
                    }
                }
            }
        })
        field.addFocusListener(object : FocusAdapter() {
            override fun focusLost(e: FocusEvent) {
                commit()
            }
        })

        editingEdge = edge
        inlineEditor = field
        add(field)
        revalidate()
        repaint()
        field.requestFocusInWindow()
    }

    private fun closeInlineEditor() {
        val ed = inlineEditor ?: return
        inlineEditor = null
        editingEdge = null
        remove(ed)
        revalidate()
        repaint()
    }

    private fun currentEdgeValue(edge: BoxEdge): Float {
        val m = boxModel ?: return 0f
        return when (edge) {
            BoxEdge.MARGIN_TOP -> m.marginTop
            BoxEdge.MARGIN_RIGHT -> m.marginRight
            BoxEdge.MARGIN_BOTTOM -> m.marginBottom
            BoxEdge.MARGIN_LEFT -> m.marginLeft
            BoxEdge.BORDER_WIDTH -> m.borderWidth
            BoxEdge.PADDING_TOP -> m.paddingTop
            BoxEdge.PADDING_RIGHT -> m.paddingRight
            BoxEdge.PADDING_BOTTOM -> m.paddingBottom
            BoxEdge.PADDING_LEFT -> m.paddingLeft
        }
    }

    override fun paintComponent(g: Graphics) {
        super.paintComponent(g)
        val g2 = g.create() as Graphics2D
        try {
            g2.setRenderingHint(RenderingHints.KEY_ANTIALIASING, RenderingHints.VALUE_ANTIALIAS_ON)
            g2.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING, RenderingHints.VALUE_TEXT_ANTIALIAS_ON)
            hitTargets.clear()

            val pad = 6
            val outer = Rectangle(pad, pad, (width - pad * 2).coerceAtLeast(120), (height - pad * 2).coerceAtLeast(110))
            val borderRect = insetRect(outer, 24, 22)
            val paddingRect = insetRect(borderRect, 24, 20)
            val contentRect = insetRect(paddingRect, 28, 22)

            drawBand(g2, outer, MARGIN_FILL, MARGIN_STROKE, dashed = true)
            drawBand(g2, borderRect, BORDER_FILL, BORDER_STROKE, dashed = false)
            drawBand(g2, paddingRect, PADDING_FILL, PADDING_STROKE, dashed = true)
            drawBand(g2, contentRect, CONTENT_FILL, CONTENT_STROKE, dashed = false)

            g2.font = font.deriveFont(Font.PLAIN, 9.5f)
            g2.color = LABEL_COLOR
            g2.drawString("margin", outer.x + 6, outer.y + 12)
            g2.drawString("border", borderRect.x + 6, borderRect.y + 12)
            g2.drawString("padding", paddingRect.x + 6, paddingRect.y + 12)

            val m = boxModel
            g2.font = font.deriveFont(Font.BOLD, 11f)
            drawEdgeValue(g2, BoxEdge.MARGIN_TOP, outer.x + outer.width / 2, outer.y + 11, m?.marginTop)
            drawEdgeValue(g2, BoxEdge.MARGIN_BOTTOM, outer.x + outer.width / 2, outer.y + outer.height - 11, m?.marginBottom)
            drawEdgeValue(g2, BoxEdge.MARGIN_LEFT, outer.x + 12, outer.y + outer.height / 2, m?.marginLeft)
            drawEdgeValue(g2, BoxEdge.MARGIN_RIGHT, outer.x + outer.width - 12, outer.y + outer.height / 2, m?.marginRight)

            drawEdgeValue(g2, BoxEdge.BORDER_WIDTH, borderRect.x + borderRect.width / 2, borderRect.y + 10, m?.borderWidth)

            drawEdgeValue(g2, BoxEdge.PADDING_TOP, paddingRect.x + paddingRect.width / 2, paddingRect.y + 11, m?.paddingTop)
            drawEdgeValue(g2, BoxEdge.PADDING_BOTTOM, paddingRect.x + paddingRect.width / 2, paddingRect.y + paddingRect.height - 11, m?.paddingBottom)
            drawEdgeValue(g2, BoxEdge.PADDING_LEFT, paddingRect.x + 14, paddingRect.y + paddingRect.height / 2, m?.paddingLeft)
            drawEdgeValue(g2, BoxEdge.PADDING_RIGHT, paddingRect.x + paddingRect.width - 14, paddingRect.y + paddingRect.height / 2, m?.paddingRight)

            val contentText = if (m != null) {
                "${formatEdge(m.contentBounds.width)} × ${formatEdge(m.contentBounds.height)}"
            } else {
                "Select an element"
            }
            val fm = g2.fontMetrics
            g2.color = VALUE_COLOR
            val tx = contentRect.x + (contentRect.width - fm.stringWidth(contentText)) / 2
            val ty = contentRect.y + (contentRect.height + fm.ascent - fm.descent) / 2
            g2.drawString(contentText, tx, ty)
        } finally {
            g2.dispose()
        }
    }

    private fun drawBand(g2: Graphics2D, r: Rectangle, fill: Color, stroke: Color, dashed: Boolean) {
        g2.color = fill
        g2.fillRoundRect(r.x, r.y, r.width, r.height, 6, 6)
        g2.color = stroke
        g2.stroke = if (dashed) {
            BasicStroke(1f, BasicStroke.CAP_BUTT, BasicStroke.JOIN_MITER, 4f, floatArrayOf(3f, 2f), 0f)
        } else {
            BasicStroke(1f)
        }
        g2.drawRoundRect(r.x, r.y, r.width, r.height, 6, 6)
    }

    private fun drawEdgeValue(g2: Graphics2D, edge: BoxEdge, cx: Int, cy: Int, value: Float?) {
        val text = if (value == null) "–" else formatEdge(value)
        val fm = g2.fontMetrics
        val tw = fm.stringWidth(text).coerceAtLeast(18)
        val th = fm.height
        val hit = Rectangle(cx - tw / 2 - 4, cy - th / 2 - 1, tw + 8, th + 2)
        hitTargets[edge] = hit

        if (hoveredEdge == edge) {
            g2.color = HOVER_PILL
            g2.fillRoundRect(hit.x, hit.y, hit.width, hit.height, 4, 4)
        }
        g2.color = if (hoveredEdge == edge) HOVER_TEXT else VALUE_COLOR
        g2.drawString(text, cx - fm.stringWidth(text) / 2, cy + (fm.ascent - fm.descent) / 2)
    }

    private fun insetRect(r: Rectangle, dx: Int, dy: Int): Rectangle =
        Rectangle(r.x + dx, r.y + dy, (r.width - dx * 2).coerceAtLeast(44), (r.height - dy * 2).coerceAtLeast(24))

    companion object {
        private val MARGIN_FILL = JBColor(Color(246, 178, 107, 90), Color(246, 178, 107, 52))
        private val MARGIN_STROKE = JBColor(Color(217, 119, 6, 190), Color(246, 178, 107, 170))
        private val BORDER_FILL = JBColor(Color(253, 224, 71, 95), Color(234, 179, 8, 52))
        private val BORDER_STROKE = JBColor(Color(202, 138, 4, 200), Color(250, 204, 21, 170))
        private val PADDING_FILL = JBColor(Color(134, 239, 172, 105), Color(74, 222, 128, 50))
        private val PADDING_STROKE = JBColor(Color(22, 163, 74, 200), Color(74, 222, 128, 175))
        private val CONTENT_FILL = JBColor(Color(147, 197, 253, 115), Color(59, 130, 246, 65))
        private val CONTENT_STROKE = JBColor(Color(37, 99, 235, 220), Color(96, 165, 250, 210))
        private val LABEL_COLOR = JBColor(Color(55, 65, 81), Color(209, 213, 219))
        private val VALUE_COLOR = JBColor(Color(17, 24, 39), Color(243, 244, 246))
        private val HOVER_PILL = JBColor(Color(37, 99, 235, 220), Color(59, 130, 246, 220))
        private val HOVER_TEXT = Color.WHITE

        internal fun formatEdge(v: Float): String {
            if (!v.isFinite() || abs(v) < 0.005f) return "0"
            val rounded = v.roundToInt()
            return if (abs(v - rounded) < 0.005f) rounded.toString() else String.format(Locale.US, "%.1f", v)
        }
    }
}
