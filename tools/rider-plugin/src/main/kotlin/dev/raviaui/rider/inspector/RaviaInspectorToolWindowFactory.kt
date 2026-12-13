package dev.raviaui.rider.inspector

import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.fileEditor.OpenFileDescriptor
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.ComboBox
import com.intellij.openapi.ui.Messages
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.wm.ToolWindow
import com.intellij.openapi.wm.ToolWindowFactory
import com.intellij.ui.ColoredTreeCellRenderer
import com.intellij.ui.JBColor
import com.intellij.ui.JBSplitter
import com.intellij.ui.SimpleTextAttributes
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBScrollPane
import com.intellij.ui.components.JBTabbedPane
import com.intellij.ui.components.JBTextField
import com.intellij.ui.content.ContentFactory
import com.intellij.ui.treeStructure.Tree
import com.intellij.util.ui.JBUI
import java.awt.BorderLayout
import java.awt.FlowLayout
import java.awt.event.MouseAdapter
import java.awt.event.MouseEvent
import java.net.URI
import java.nio.file.Path
import java.util.Locale
import java.util.concurrent.CompletableFuture
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import javax.swing.DefaultComboBoxModel
import javax.swing.JButton
import javax.swing.JPanel
import javax.swing.JToggleButton
import javax.swing.JTree
import javax.swing.Timer
import javax.swing.event.DocumentEvent
import javax.swing.event.DocumentListener
import javax.swing.tree.DefaultMutableTreeNode
import javax.swing.tree.DefaultTreeModel
import javax.swing.tree.TreePath

/**
 * Registers the native Kotlin/Swing **Ravia Inspector** tool window in JetBrains Rider
 * (Live Visual Tree, Tap-to-Pick sync, Chrome Box-Model, Live StyleOverride Explorer, and `.ravia:line` jump).
 */
internal class RaviaInspectorToolWindowFactory : ToolWindowFactory, DumbAware {
    override fun createToolWindowContent(project: Project, toolWindow: ToolWindow) {
        val panel = RaviaInspectorPanel(project)
        val content = ContentFactory.getInstance().createContent(panel, "", false)
        Disposer.register(content, panel)
        toolWindow.contentManager.addContent(content)
    }
}

internal class RaviaInspectorPanel(
    private val project: Project
) : JPanel(BorderLayout()), Disposable, DiagnosticsPushListener {

    private val tunnelManager = DeviceTunnelManager()
    private val disposed = AtomicBoolean(false)
    private val connectGeneration = AtomicLong(0L)

    private var activeTunnel: ActiveTunnel? = null
    private var activeClient: DiagnosticsWsClient? = null
    private var currentTree: UiTreeSnapshot? = null
    private var selectedIdentity: NodeIdentity? = null
    private var activeOverrideKeys: MutableSet<Pair<Long, Long>> = mutableSetOf()
    private var lastTreeVersion: Long = -1L
    private var currentThemeDark: Boolean = true
    private var suppressTreeSelection = false

    private val targetComboModel = DefaultComboBoxModel<InspectorTarget>()
    private val targetCombo = ComboBox(targetComboModel)
    private val refreshTargetsBtn = JButton("Refresh")
    private val connectBtn = JButton("Attach")
    private val customUrlBtn = JButton("URL…")

    private val pickToggle = JToggleButton("Pick")
    private val boxModelToggle = JToggleButton("Box", true)
    private val safeAreasToggle = JToggleButton("Safe")
    private val memoFlashToggle = JToggleButton("Memo")
    private val hudToggle = JToggleButton("HUD", true)
    private val themeBtn = JButton("Theme")
    private val hudStatusLabel = JBLabel("Disconnected")

    private val searchField = JBTextField()
    private val rootTreeNode = DefaultMutableTreeNode("Visual Tree")
    private val swingTreeModel = DefaultTreeModel(rootTreeNode)
    private val visualTree = Tree(swingTreeModel)

    private val propertyPanel = PropertyExplorerPanel(
        onNavigateSource = { navigateToSource(it) },
        onApplyPatch = { applyStyleOverride(it) },
        onResetNode = { clearSelectedStyleOverride() },
        onResetAll = { clearAllStyleOverrides() }
    )

    private val profilerPanel = ProfilerPanel(
        onRefresh = { refreshActiveTabAsync() },
        onReset = { resetProfilerAsync() }
    )
    private val vramPanel = VramPanel(onRefresh = { refreshActiveTabAsync() })
    private val networkPanel = NetworkInspectorPanel(
        onRefresh = { refreshActiveTabAsync() },
        onClear = { clearNetworkAsync() }
    )
    private val tabbedPane = JBTabbedPane()

    private val animatedTreeRefreshTimer = Timer(300) {
        if (!disposed.get()) {
            refreshTreeAsync()
        }
    }.apply { isRepeats = false }

    private val activeTabRefreshTimer = Timer(300) {
        if (!disposed.get() && tabbedPane.selectedIndex > 0) {
            refreshActiveTabAsync()
        }
    }.apply { isRepeats = false }

    init {
        add(buildToolbar(), BorderLayout.NORTH)
        tabbedPane.addTab("Inspector", buildSplitPane())
        tabbedPane.addTab("Profiler", profilerPanel)
        tabbedPane.addTab("VRAM", vramPanel)
        tabbedPane.addTab("Network", networkPanel)
        tabbedPane.addChangeListener {
            if (!disposed.get() && tabbedPane.selectedIndex > 0) {
                refreshActiveTabAsync()
            }
        }
        add(tabbedPane, BorderLayout.CENTER)
        updateConnectedUiState(false)
        refreshTargetsAsync()
    }

    private fun buildToolbar(): JPanel {
        val wrapper = JPanel(BorderLayout())
        wrapper.border = JBUI.Borders.empty(4, 6)

        val row1 = JPanel(FlowLayout(FlowLayout.LEFT, 4, 2))
        row1.add(targetCombo)
        row1.add(refreshTargetsBtn)
        row1.add(connectBtn)
        row1.add(customUrlBtn)

        val row2 = JPanel(FlowLayout(FlowLayout.LEFT, 4, 2))
        row2.add(pickToggle)
        row2.add(boxModelToggle)
        row2.add(safeAreasToggle)
        row2.add(memoFlashToggle)
        row2.add(hudToggle)
        row2.add(themeBtn)
        hudStatusLabel.border = JBUI.Borders.emptyLeft(8)
        hudStatusLabel.foreground = JBColor.GRAY
        row2.add(hudStatusLabel)

        wrapper.add(row1, BorderLayout.NORTH)
        wrapper.add(row2, BorderLayout.SOUTH)

        refreshTargetsBtn.addActionListener { refreshTargetsAsync() }
        connectBtn.addActionListener {
            if (activeClient != null) disconnect() else connectSelectedTarget()
        }
        customUrlBtn.addActionListener { promptCustomUrlAndConnect() }

        val overlaySync: () -> Unit = { syncOverlayToApp() }
        pickToggle.addActionListener { overlaySync() }
        boxModelToggle.addActionListener { overlaySync() }
        safeAreasToggle.addActionListener { overlaySync() }
        memoFlashToggle.addActionListener { overlaySync() }
        hudToggle.addActionListener { overlaySync() }
        themeBtn.addActionListener { toggleTheme() }

        return wrapper
    }

    private fun buildSplitPane(): JBSplitter {
        val leftPane = JPanel(BorderLayout(0, 4))
        leftPane.border = JBUI.Borders.empty(4)
        searchField.emptyText.text = "Filter by tag, #TestId, text, or role…"
        searchField.document.addDocumentListener(object : DocumentListener {
            override fun insertUpdate(e: DocumentEvent) = rebuildSwingTree()
            override fun removeUpdate(e: DocumentEvent) = rebuildSwingTree()
            override fun changedUpdate(e: DocumentEvent) = rebuildSwingTree()
        })
        leftPane.add(searchField, BorderLayout.NORTH)

        visualTree.isRootVisible = false
        visualTree.showsRootHandles = true
        visualTree.cellRenderer = object : ColoredTreeCellRenderer() {
            override fun customizeCellRenderer(
                tree: JTree,
                value: Any?,
                selected: Boolean,
                expanded: Boolean,
                leaf: Boolean,
                row: Int,
                hasFocus: Boolean
            ) {
                val node = (value as? DefaultMutableTreeNode)?.userObject as? UiTreeNode ?: return
                val hasOverride = node.componentId != 0L && node.stableKey != 0L &&
                    activeOverrideKeys.contains(node.componentId to node.stableKey)
                append(VisualTreeModel.formatPrimaryLabel(node), SimpleTextAttributes.REGULAR_BOLD_ATTRIBUTES)
                val summary = VisualTreeModel.formatSecondarySummary(node, hasOverride)
                if (summary.isNotEmpty()) {
                    append("  $summary", SimpleTextAttributes.GRAYED_ATTRIBUTES)
                }
            }
        }

        visualTree.addTreeSelectionListener {
            if (suppressTreeSelection) return@addTreeSelectionListener
            val node = (visualTree.lastSelectedPathComponent as? DefaultMutableTreeNode)?.userObject as? UiTreeNode
                ?: return@addTreeSelectionListener
            selectAndInspectNode(NodeIdentity.from(node), syncOverlay = true)
        }

        visualTree.addMouseListener(object : MouseAdapter() {
            override fun mouseClicked(e: MouseEvent) {
                if (e.clickCount == 2) {
                    val node = (visualTree.lastSelectedPathComponent as? DefaultMutableTreeNode)?.userObject as? UiTreeNode
                        ?: return
                    inspectAndJumpToSource(node)
                }
            }
        })

        leftPane.add(JBScrollPane(visualTree), BorderLayout.CENTER)

        return JBSplitter(false, 0.44f).apply {
            firstComponent = leftPane
            secondComponent = propertyPanel
        }
    }

    private fun refreshTargetsAsync() {
        refreshTargetsBtn.isEnabled = false
        CompletableFuture.supplyAsync { tunnelManager.discoverTargets(System.getenv("RAVIA_DIAGNOSTICS_TOKEN")) }
            .whenComplete { targets, _ ->
                invokeOnEdt {
                    refreshTargetsBtn.isEnabled = true
                    if (targets != null) {
                        targetComboModel.removeAllElements()
                        for (t in targets) targetComboModel.addElement(t)
                    }
                }
            }
    }

    private fun promptCustomUrlAndConnect() {
        val raw = Messages.showInputDialog(
            project,
            "Diagnostics WebSocket URL (e.g. ws://127.0.0.1:5921/):",
            "Attach to Ravia Diagnostics",
            null,
            "ws://127.0.0.1:5921/",
            null
        )?.trim() ?: return
        if (raw.isEmpty()) return
        val parsed = try { URI(raw) } catch (_: Throwable) { null }
        if (parsed == null || (parsed.scheme != "ws" && parsed.scheme != "wss") || parsed.host.isNullOrBlank()) {
            hudStatusLabel.text = "Invalid WebSocket URL (expected ws:// or wss://)."
            return
        }
        val target = InspectorTarget(TargetKind.LOCAL_ENDPOINT, raw, endpointUri = raw)
        connectToTarget(target)
    }

    private fun isSafeForAutoAuthToken(uri: URI): Boolean {
        if (uri.scheme.equals("wss", ignoreCase = true)) return true
        val host = uri.host?.lowercase(Locale.ROOT) ?: return false
        return host == "127.0.0.1" || host == "localhost" || host == "::1" || host == "[::1]"
    }

    private fun connectSelectedTarget() {
        val target = targetCombo.selectedItem as? InspectorTarget
            ?: InspectorTarget(TargetKind.LOCAL_ENDPOINT, "Local (127.0.0.1:5921)", endpointUri = "ws://127.0.0.1:5921/")
        connectToTarget(target)
    }

    private fun connectToTarget(target: InspectorTarget) {
        val gen = connectGeneration.incrementAndGet()
        disconnectInternal(bumpGeneration = false)
        hudStatusLabel.text = "Connecting to ${target.label}…"
        connectBtn.isEnabled = false
        val envToken = System.getenv("RAVIA_DIAGNOSTICS_TOKEN")

        CompletableFuture.supplyAsync {
            val tunnel = tunnelManager.prepareTunnel(target)
            var client: DiagnosticsWsClient? = null
            try {
                val effectiveToken = if (isSafeForAutoAuthToken(tunnel.endpoint)) envToken else null
                val genListener = object : DiagnosticsPushListener {
                    override fun onFrameUpdated(event: DiagnosticsFrameUpdatedEvent) {
                        invokeOnEdt {
                            if (connectGeneration.get() == gen) {
                                handleFrameUpdatedOnEdt(event)
                            }
                        }
                    }

                    override fun onNodePicked(event: DiagnosticsNodePickedEvent) {
                        invokeOnEdt {
                            if (connectGeneration.get() == gen) {
                                handleNodePickedOnEdt(event)
                            }
                        }
                    }

                    override fun onStyleOverrideChanged(event: DiagnosticsStyleOverrideChangedEvent) {
                        invokeOnEdt {
                            if (connectGeneration.get() == gen) {
                                handleStyleOverrideChangedOnEdt(event)
                            }
                        }
                    }

                    override fun onDisconnected(reason: String) {
                        invokeOnEdt {
                            if (connectGeneration.get() == gen) {
                                handleDisconnectedOnEdt(reason)
                            }
                        }
                    }
                }
                client = DiagnosticsWsClient.connect(tunnel.endpoint, effectiveToken, 4000L, genListener).get()
                val info = client.getServerInfo().get()
                client.subscribe(DiagnosticsSubscribeOptions(frameThrottleMs = 100, includeHoverPick = false)).get()
                val overrides = client.listActiveOverrides().get()
                val tree = client.getTree().get()
                Triple(tunnel, client, Triple(info, overrides, tree))
            } catch (t: Throwable) {
                try { client?.close() } catch (_: Throwable) {}
                try { tunnel.close() } catch (_: Throwable) {}
                throw t
            }
        }.whenComplete { result, err ->
            if (disposed.get() || connectGeneration.get() != gen) {
                if (result != null) {
                    CompletableFuture.runAsync {
                        try { result.second.close() } catch (_: Throwable) {}
                        try { result.first.close() } catch (_: Throwable) {}
                    }
                }
                return@whenComplete
            }

            invokeOnEdt {
                if (disposed.get() || connectGeneration.get() != gen) {
                    if (result != null) {
                        CompletableFuture.runAsync {
                            try { result.second.close() } catch (_: Throwable) {}
                            try { result.first.close() } catch (_: Throwable) {}
                        }
                    }
                    return@invokeOnEdt
                }

                connectBtn.isEnabled = true
                if (err != null || result == null) {
                    val cause = err?.cause ?: err
                    hudStatusLabel.text = "Attach failed: ${cause?.message ?: "unavailable"}"
                    updateConnectedUiState(false)
                    return@invokeOnEdt
                }

                val (tunnel, client, payload) = result
                val (info, overrides, tree) = payload
                activeTunnel = tunnel
                activeClient = client
                activeOverrideKeys = overrides.map { it.componentId to it.stableKey }.toMutableSet()
                currentTree = tree
                lastTreeVersion = -1L
                updateConnectedUiState(true)
                hudStatusLabel.text = "${info.applicationTitle} · ${info.logicalWidth.toInt()}×${info.logicalHeight.toInt()} @${info.dpiScale}x"
                rebuildSwingTree()
                syncOverlayToApp()
                if (tabbedPane.selectedIndex > 0) {
                    refreshActiveTabAsync()
                }
            }
        }
    }

    private fun disconnect() = disconnectInternal(bumpGeneration = true)

    private fun disconnectInternal(bumpGeneration: Boolean) {
        if (bumpGeneration) {
            connectGeneration.incrementAndGet()
        }
        animatedTreeRefreshTimer.stop()
        activeTabRefreshTimer.stop()
        val client = activeClient
        val tunnel = activeTunnel
        activeClient = null
        activeTunnel = null
        currentTree = null
        selectedIdentity = null
        activeOverrideKeys.clear()
        CompletableFuture.runAsync {
            try { client?.close() } catch (_: Throwable) {}
            try { tunnel?.close() } catch (_: Throwable) {}
        }
        updateConnectedUiState(false)
        hudStatusLabel.text = "Disconnected"
        rootTreeNode.removeAllChildren()
        swingTreeModel.reload()
        propertyPanel.updateInspection(null)
        profilerPanel.updateData(null, null)
        vramPanel.updateVram(null)
        networkPanel.updateNetwork(null)
    }

    private fun updateConnectedUiState(connected: Boolean) {
        connectBtn.text = if (connected) "Detach" else "Attach"
        pickToggle.isEnabled = connected
        boxModelToggle.isEnabled = connected
        safeAreasToggle.isEnabled = connected
        memoFlashToggle.isEnabled = connected
        hudToggle.isEnabled = connected
        themeBtn.isEnabled = connected
        if (!connected) {
            pickToggle.isSelected = false
        }
    }

    private fun syncOverlayToApp() {
        val client = activeClient ?: return
        val sel = selectedIdentity
        val target = sel?.let { UiTarget.forElement(it.nodeIndex, it.componentId, it.stableKey) }
        val opts = DiagnosticsOverlayOptions(
            showBoxModel = boxModelToggle.isSelected,
            showHud = hudToggle.isSelected,
            showSafeAreas = safeAreasToggle.isSelected,
            showMemoizationFlash = memoFlashToggle.isSelected,
            pickMode = pickToggle.isSelected,
            inspectedTarget = target
        )
        client.setOverlay(opts)
    }

    private fun toggleTheme() {
        val client = activeClient ?: return
        currentThemeDark = !currentThemeDark
        client.setTheme(if (currentThemeDark) "Dark" else "Light")
    }

    private fun refreshTreeAsync(selectAfter: NodeIdentity? = null) {
        val client = activeClient ?: return
        client.getTree().whenComplete { tree, err ->
            if (err != null || tree == null) return@whenComplete
            invokeOnEdt {
                currentTree = tree
                if (selectAfter != null) {
                    selectedIdentity = selectAfter
                }
                rebuildSwingTree()
                selectedIdentity?.let { selectAndInspectNode(it, syncOverlay = false) }
            }
        }
    }

    private fun rebuildSwingTree() {
        val tree = currentTree ?: return
        val filtered = VisualTreeModel.filterTree(tree.roots, searchField.text)
        suppressTreeSelection = true
        try {
            rootTreeNode.removeAllChildren()
            for (r in filtered) {
                rootTreeNode.add(toSwingNode(r))
            }
            swingTreeModel.reload()
            for (row in 0 until visualTree.rowCount.coerceAtMost(40)) {
                visualTree.expandRow(row)
            }
            selectedIdentity?.let { id -> selectIdentityInSwingTree(id) }
        } finally {
            suppressTreeSelection = false
        }
    }

    private fun toSwingNode(filtered: FilteredTreeNode): DefaultMutableTreeNode {
        val swingNode = DefaultMutableTreeNode(filtered.node)
        for (c in filtered.children) {
            swingNode.add(toSwingNode(c))
        }
        return swingNode
    }

    private fun selectIdentityInSwingTree(identity: NodeIdentity) {
        val path = findSwingPath(rootTreeNode, identity) ?: return
        visualTree.expandPath(path.parentPath)
        visualTree.selectionPath = path
        visualTree.scrollPathToVisible(path)
    }

    private fun findSwingPath(parent: DefaultMutableTreeNode, identity: NodeIdentity): TreePath? {
        for (i in 0 until parent.childCount) {
            val child = parent.getChildAt(i) as DefaultMutableTreeNode
            val node = child.userObject as? UiTreeNode
            if (node != null && identity.matches(node)) {
                return TreePath(child.path)
            }
            val found = findSwingPath(child, identity)
            if (found != null) return found
        }
        return null
    }

    private fun selectAndInspectNode(identity: NodeIdentity, syncOverlay: Boolean) {
        selectedIdentity = identity
        val client = activeClient ?: return
        val target = UiTarget.forElement(identity.nodeIndex, identity.componentId, identity.stableKey)
        if (syncOverlay) {
            syncOverlayToApp()
        }
        client.inspectElement(target).whenComplete { info, _ ->
            invokeOnEdt {
                propertyPanel.updateInspection(info)
            }
        }
    }

    private fun inspectAndJumpToSource(node: UiTreeNode) {
        val client = activeClient ?: return
        val target = UiTarget.forElement(node.nodeIndex, node.componentId, node.stableKey)
        client.inspectElement(target).whenComplete { info, _ ->
            val src = info?.source ?: info?.callSiteSource ?: return@whenComplete
            invokeOnEdt { navigateToSource(src) }
        }
    }

    private fun navigateToSource(source: DiagnosticsSourceInfo) {
        if (source.filePath.isBlank() || project.isDisposed) return
        val vf = try {
            LocalFileSystem.getInstance().findFileByNioFile(Path.of(source.filePath))
        } catch (_: Throwable) {
            null
        } ?: return
        val (line0, col0) = VisualTreeModel.toZeroBasedEditorPosition(source.line, source.column)
        OpenFileDescriptor(project, vf, line0, col0).navigate(true)
    }

    private fun applyStyleOverride(patch: StyleOverridePatch) {
        val client = activeClient ?: return
        val sel = selectedIdentity ?: return
        val target = UiTarget.forElement(sel.nodeIndex, sel.componentId, sel.stableKey)
        client.setStyleOverride(target, patch).whenComplete { _, err ->
            invokeOnEdt {
                if (err != null) {
                    propertyPanel.showError(err.cause?.message ?: err.message)
                } else {
                    propertyPanel.showError(null)
                    selectAndInspectNode(sel, syncOverlay = false)
                }
            }
        }
    }

    private fun clearSelectedStyleOverride() {
        val client = activeClient ?: return
        val sel = selectedIdentity ?: return
        val target = UiTarget.forElement(sel.nodeIndex, sel.componentId, sel.stableKey)
        client.clearStyleOverride(target).whenComplete { _, _ ->
            invokeOnEdt { selectAndInspectNode(sel, syncOverlay = false) }
        }
    }

    private fun clearAllStyleOverrides() {
        val client = activeClient ?: return
        client.clearAllStyleOverrides().whenComplete { _, _ ->
            invokeOnEdt {
                activeOverrideKeys.clear()
                visualTree.repaint()
                selectedIdentity?.let { selectAndInspectNode(it, syncOverlay = false) }
            }
        }
    }

    private fun refreshActiveTabAsync() {
        val client = activeClient ?: return
        when (tabbedPane.selectedIndex) {
            1 -> {
                val framesFut = client.getProfilerFrames(120, 0L)
                val missesFut = client.getMemoMisses(100, 0L)
                CompletableFuture.allOf(framesFut, missesFut).whenComplete { _, err ->
                    if (err != null) return@whenComplete
                    val frames = framesFut.getNow(null)
                    val misses = missesFut.getNow(null)
                    invokeOnEdt {
                        if (activeClient !== client) return@invokeOnEdt
                        profilerPanel.updateData(frames, misses)
                    }
                }
            }
            2 -> {
                client.getVramBreakdown().whenComplete { vram, err ->
                    if (err != null || vram == null) return@whenComplete
                    invokeOnEdt {
                        if (activeClient !== client) return@invokeOnEdt
                        vramPanel.updateVram(vram)
                    }
                }
            }
            3 -> {
                client.getNetworkRequests(100, 0L).whenComplete { net, err ->
                    if (err != null || net == null) return@whenComplete
                    invokeOnEdt {
                        if (activeClient !== client) return@invokeOnEdt
                        networkPanel.updateNetwork(net)
                    }
                }
            }
        }
    }

    private fun resetProfilerAsync() {
        val client = activeClient ?: return
        client.resetProfiler().whenComplete { _, err ->
            if (err == null) {
                invokeOnEdt {
                    if (activeClient === client) {
                        refreshActiveTabAsync()
                    }
                }
            }
        }
    }

    private fun clearNetworkAsync() {
        val client = activeClient ?: return
        client.clearNetworkRequests().whenComplete { _, err ->
            if (err == null) {
                invokeOnEdt {
                    if (activeClient === client) {
                        refreshActiveTabAsync()
                    }
                }
            }
        }
    }

    // --- DiagnosticsPushListener (invoked off-EDT) ---

    override fun onFrameUpdated(event: DiagnosticsFrameUpdatedEvent) {
        invokeOnEdt { handleFrameUpdatedOnEdt(event) }
    }

    private fun handleFrameUpdatedOnEdt(event: DiagnosticsFrameUpdatedEvent) {
        hudStatusLabel.text = String.format(
            Locale.US,
            "F:%d · %.1fms · N:%d · GC:%dB",
            event.totalPresentedFrames,
            event.lastFrameCpuMs,
            event.nodeCount,
            event.lastFrameAllocatedBytes
        )
        if (tabbedPane.selectedIndex > 0 && !activeTabRefreshTimer.isRunning) {
            activeTabRefreshTimer.restart()
        }
        if (event.treeVersion != lastTreeVersion) {
            lastTreeVersion = event.treeVersion
            if (event.hasActiveAnimations) {
                animatedTreeRefreshTimer.restart()
            } else {
                animatedTreeRefreshTimer.stop()
                refreshTreeAsync()
            }
        }
    }

    override fun onNodePicked(event: DiagnosticsNodePickedEvent) {
        invokeOnEdt { handleNodePickedOnEdt(event) }
    }

    private fun handleNodePickedOnEdt(event: DiagnosticsNodePickedEvent) {
        if (event.locked) {
            pickToggle.isSelected = false
            val id = NodeIdentity(event.componentId, event.stableKey, event.nodeIndex)
            selectedIdentity = id
            val tree = currentTree
            if (tree != null && VisualTreeModel.findNode(tree.roots, id) != null) {
                suppressTreeSelection = true
                try {
                    selectIdentityInSwingTree(id)
                } finally {
                    suppressTreeSelection = false
                }
                selectAndInspectNode(id, syncOverlay = false)
            } else {
                refreshTreeAsync(selectAfter = id)
            }
        }
    }

    override fun onStyleOverrideChanged(event: DiagnosticsStyleOverrideChangedEvent) {
        invokeOnEdt { handleStyleOverrideChangedOnEdt(event) }
    }

    private fun handleStyleOverrideChangedOnEdt(event: DiagnosticsStyleOverrideChangedEvent) {
        if (event.clearedAll) {
            activeOverrideKeys.clear()
        } else if (event.hasOverride) {
            activeOverrideKeys.add(event.componentId to event.stableKey)
        } else {
            activeOverrideKeys.remove(event.componentId to event.stableKey)
        }
        visualTree.repaint()
        val sel = selectedIdentity
        if (sel != null && (event.clearedAll || (sel.componentId == event.componentId && sel.stableKey == event.stableKey))) {
            selectAndInspectNode(sel, syncOverlay = false)
        }
    }

    override fun onDisconnected(reason: String) {
        invokeOnEdt { handleDisconnectedOnEdt(reason) }
    }

    private fun handleDisconnectedOnEdt(reason: String) {
        if (activeClient != null) {
            disconnect()
            hudStatusLabel.text = "Disconnected: $reason"
        }
    }

    private fun invokeOnEdt(block: () -> Unit) {
        if (disposed.get() || project.isDisposed) return
        ApplicationManager.getApplication().invokeLater {
            if (!disposed.get() && !project.isDisposed) {
                block()
            }
        }
    }

    override fun dispose() {
        if (disposed.compareAndSet(false, true)) {
            connectGeneration.incrementAndGet()
            animatedTreeRefreshTimer.stop()
            activeTabRefreshTimer.stop()
            val client = activeClient
            val tunnel = activeTunnel
            activeClient = null
            activeTunnel = null
            // Close socket and adb/iproxy tunnels off-EDT so project close never stalls the UI thread.
            CompletableFuture.runAsync {
                try { client?.close() } catch (_: Throwable) {}
                try { tunnel?.close() } catch (_: Throwable) {}
            }
        }
    }
}
