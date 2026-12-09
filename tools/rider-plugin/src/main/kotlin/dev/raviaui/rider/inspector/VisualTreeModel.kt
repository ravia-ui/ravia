package dev.raviaui.rider.inspector

import java.util.Locale
import kotlin.math.roundToInt

internal data class NodeIdentity(
    val componentId: Long,
    val stableKey: Long,
    val nodeIndex: Long
) {
    fun matches(node: UiTreeNode): Boolean =
        if (componentId != 0L && stableKey != 0L) {
            node.componentId == componentId && node.stableKey == stableKey
        } else {
            node.nodeIndex == nodeIndex
        }

    companion object {
        fun from(node: UiTreeNode): NodeIdentity = NodeIdentity(node.componentId, node.stableKey, node.nodeIndex)
    }
}

internal data class FilteredTreeNode(
    val node: UiTreeNode,
    val children: List<FilteredTreeNode>
)

internal enum class BoxEdge {
    MARGIN_TOP,
    MARGIN_RIGHT,
    MARGIN_BOTTOM,
    MARGIN_LEFT,
    BORDER_WIDTH,
    PADDING_TOP,
    PADDING_RIGHT,
    PADDING_BOTTOM,
    PADDING_LEFT
}

/**
 * Pure-Kotlin helpers for Live Visual Tree filtering, `(ComponentId, StableKey)` reconciliation,
 * per-edge [StyleOverridePatch] mutations, Tailwind export formatting, and 1-based -> 0-based source clamping.
 */
internal object VisualTreeModel {
    fun filterTree(roots: List<UiTreeNode>, query: String): List<FilteredTreeNode> {
        val needle = query.trim().lowercase(Locale.ROOT)
        return roots.mapNotNull { filterNode(it, needle) }
    }

    private fun filterNode(node: UiTreeNode, needle: String): FilteredTreeNode? {
        val matchedChildren = node.children.mapNotNull { filterNode(it, needle) }
        if (needle.isEmpty() || matchesQuery(node, needle) || matchedChildren.isNotEmpty()) {
            return FilteredTreeNode(node, matchedChildren)
        }
        return null
    }

    fun matchesQuery(node: UiTreeNode, normalizedNeedle: String): Boolean {
        if (normalizedNeedle.isEmpty()) return true
        return node.kind.lowercase(Locale.ROOT).contains(normalizedNeedle) ||
            (node.testId?.lowercase(Locale.ROOT)?.contains(normalizedNeedle) == true) ||
            (node.text?.lowercase(Locale.ROOT)?.contains(normalizedNeedle) == true) ||
            (node.ariaLabel?.lowercase(Locale.ROOT)?.contains(normalizedNeedle) == true) ||
            (node.role?.lowercase(Locale.ROOT)?.contains(normalizedNeedle) == true) ||
            node.nodeIndex.toString() == normalizedNeedle
    }

    fun findPathToIdentity(roots: List<FilteredTreeNode>, identity: NodeIdentity): List<FilteredTreeNode>? {
        for (root in roots) {
            if (identity.matches(root.node)) {
                return listOf(root)
            }
            val sub = findPathToIdentity(root.children, identity)
            if (sub != null) {
                return listOf(root) + sub
            }
        }
        return null
    }

    fun findNode(roots: List<UiTreeNode>, identity: NodeIdentity): UiTreeNode? {
        for (root in roots) {
            if (identity.matches(root)) return root
            val child = findNode(root.children, identity)
            if (child != null) return child
        }
        return null
    }

    fun formatPrimaryLabel(node: UiTreeNode): String {
        val tag = when (node.kind) {
            "Container" -> "Box"
            else -> node.kind
        }
        return "<$tag>"
    }

    fun formatSecondarySummary(node: UiTreeNode, hasOverride: Boolean): String {
        val parts = mutableListOf<String>()
        if (!node.testId.isNullOrBlank()) parts.add("#${node.testId}")
        if (!node.text.isNullOrBlank()) {
            val snippet = node.text.replace('\n', ' ').trim()
            val clipped = if (snippet.length > 28) snippet.take(28) + "…" else snippet
            parts.add("\"$clipped\"")
        }
        val w = node.bounds.width.roundToInt()
        val h = node.bounds.height.roundToInt()
        parts.add("${w}×${h}")
        if (!node.isVisible) parts.add("[hidden]")
        if (node.isOverlay) parts.add("[overlay]")
        if (hasOverride) parts.add("[override]")
        return parts.joinToString("  ")
    }

    fun withBoxEdge(base: StyleOverridePatch?, edge: BoxEdge, value: Float?): StyleOverridePatch {
        val cur = base ?: StyleOverridePatch()
        return when (edge) {
            BoxEdge.MARGIN_TOP -> cur.copy(marginTop = value)
            BoxEdge.MARGIN_RIGHT -> cur.copy(marginRight = value)
            BoxEdge.MARGIN_BOTTOM -> cur.copy(marginBottom = value)
            BoxEdge.MARGIN_LEFT -> cur.copy(marginLeft = value)
            BoxEdge.BORDER_WIDTH -> cur.copy(borderWidth = value)
            BoxEdge.PADDING_TOP -> cur.copy(paddingTop = value)
            BoxEdge.PADDING_RIGHT -> cur.copy(paddingRight = value)
            BoxEdge.PADDING_BOTTOM -> cur.copy(paddingBottom = value)
            BoxEdge.PADDING_LEFT -> cur.copy(paddingLeft = value)
        }
    }

    fun formatPatchAsTailwind(patch: StyleOverridePatch?): String {
        if (patch == null) return ""
        val tokens = mutableListOf<String>()
        if (!patch.tailwindClasses.isNullOrBlank()) {
            tokens.add(patch.tailwindClasses.trim())
        }
        patch.paddingAll?.let { tokens.add("p-[${fmt(it)}px]") }
        patch.paddingX?.let { tokens.add("px-[${fmt(it)}px]") }
        patch.paddingY?.let { tokens.add("py-[${fmt(it)}px]") }
        patch.paddingTop?.let { tokens.add("pt-[${fmt(it)}px]") }
        patch.paddingRight?.let { tokens.add("pr-[${fmt(it)}px]") }
        patch.paddingBottom?.let { tokens.add("pb-[${fmt(it)}px]") }
        patch.paddingLeft?.let { tokens.add("pl-[${fmt(it)}px]") }
        patch.marginAll?.let { tokens.add("m-[${fmt(it)}px]") }
        patch.marginX?.let { tokens.add("mx-[${fmt(it)}px]") }
        patch.marginY?.let { tokens.add("my-[${fmt(it)}px]") }
        patch.marginTop?.let { tokens.add("mt-[${fmt(it)}px]") }
        patch.marginRight?.let { tokens.add("mr-[${fmt(it)}px]") }
        patch.marginBottom?.let { tokens.add("mb-[${fmt(it)}px]") }
        patch.marginLeft?.let { tokens.add("ml-[${fmt(it)}px]") }
        patch.gap?.let { tokens.add("gap-[${fmt(it)}px]") }
        patch.width?.let { tokens.add("w-[${fmt(it)}px]") }
        patch.height?.let { tokens.add("h-[${fmt(it)}px]") }
        patch.borderRadius?.let { tokens.add("rounded-[${fmt(it)}px]") }
        patch.borderWidth?.let { tokens.add("border-[${fmt(it)}px]") }
        patch.opacity?.let { tokens.add("opacity-${(it.coerceIn(0f, 1f) * 100f).roundToInt()}") }
        patch.background?.takeIf { it.isNotBlank() }?.let { tokens.add(if (it.startsWith("#")) "bg-[$it]" else "bg-$it") }
        patch.textColor?.takeIf { it.isNotBlank() }?.let { tokens.add(if (it.startsWith("#")) "text-[$it]" else "text-$it") }
        patch.borderColor?.takeIf { it.isNotBlank() }?.let { tokens.add(if (it.startsWith("#")) "border-[$it]" else "border-$it") }
        if (patch.displayNone == true) tokens.add("hidden")
        return tokens.joinToString(" ")
    }

    /** Converts 1-based [RaviaSourceLocation] line/column into 0-based IntelliJ [OpenFileDescriptor] coordinates. */
    fun toZeroBasedEditorPosition(oneBasedLine: Int, oneBasedColumn: Int): Pair<Int, Int> =
        (oneBasedLine - 1).coerceAtLeast(0) to (oneBasedColumn - 1).coerceAtLeast(0)

    private fun fmt(v: Float): String {
        val rounded = v.roundToInt()
        return if (kotlin.math.abs(v - rounded) < 0.005f) rounded.toString() else String.format(Locale.US, "%.1f", v)
    }
}
