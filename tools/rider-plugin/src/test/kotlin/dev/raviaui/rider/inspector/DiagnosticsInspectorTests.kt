package dev.raviaui.rider.inspector

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class DiagnosticsInspectorTests {

    @Test
    fun parsesFrameUpdatedAndNodePickedPushNotifications() {
        val frameJson = """
            {"jsonrpc":"2.0","method":"diagnostics.frameUpdated","params":{"frameSequence":12,"totalPresentedFrames":42,"fullRenderCount":10,"cachedRedrawCount":32,"nodeCount":84,"drawCalls":3,"instanceCount":90,"lastFrameCpuMs":2.4,"lastFrameAllocatedBytes":0,"isDirty":false,"hasActiveAnimations":false,"treeVersion":5}}
        """.trimIndent()
        val msg = DiagnosticsWsClient.parseIncomingMessage(frameJson)
        assertNotNull(msg)
        assertNull(msg!!.id)
        assertEquals("diagnostics.frameUpdated", msg.method)
        val frame = DiagnosticsWsClient.gson.fromJson(msg.params, DiagnosticsFrameUpdatedEvent::class.java)
        assertEquals(12L, frame.frameSequence)
        assertEquals(42, frame.totalPresentedFrames)
        assertEquals(0L, frame.lastFrameAllocatedBytes)
        assertEquals(5L, frame.treeVersion)

        val pickJson = """
            {"jsonrpc":"2.0","method":"diagnostics.nodePicked","params":{"nodeIndex":9,"componentId":2,"stableKey":104,"locked":true,"x":120.5,"y":64.0,"source":{"filePath":"/repo/App.ravia","line":24,"column":5,"tagName":"Button","rawClass":"px-4 py-2"}}}
        """.trimIndent()
        val pickMsg = DiagnosticsWsClient.parseIncomingMessage(pickJson)!!
        val pick = DiagnosticsWsClient.gson.fromJson(pickMsg.params, DiagnosticsNodePickedEvent::class.java)
        assertTrue(pick.locked)
        assertEquals(2L, pick.componentId)
        assertEquals(104L, pick.stableKey)
        val pickSource = pick.source!!
        assertEquals(24, pickSource.line)
        assertEquals(23 to 4, VisualTreeModel.toZeroBasedEditorPosition(pickSource.line, pickSource.column))
        assertEquals(0 to 0, VisualTreeModel.toZeroBasedEditorPosition(0, -2))
    }

    @Test
    fun filtersVisualTreeAndReconcilesIdentityAcrossNodeIndexShifts() {
        val childBtn = UiTreeNode(
            nodeIndex = 5,
            componentId = 2,
            stableKey = 9001,
            kind = "Container",
            testId = "save-btn",
            text = "Save Changes",
            bounds = UiRect(10f, 20f, 120f, 40f)
        )
        val otherText = UiTreeNode(
            nodeIndex = 6,
            componentId = 2,
            stableKey = 9002,
            kind = "Text",
            text = "Footer Note",
            bounds = UiRect(10f, 80f, 180f, 20f)
        )
        val root = UiTreeNode(
            nodeIndex = 0,
            componentId = 1,
            stableKey = 1,
            kind = "Container",
            children = listOf(childBtn, otherText)
        )

        val filtered = VisualTreeModel.filterTree(listOf(root), "save-btn")
        assertEquals(1, filtered.size)
        assertEquals(1, filtered[0].children.size)
        assertEquals("save-btn", filtered[0].children[0].node.testId)

        // Simulate sibling insert shifting NodeIndex from 5 -> 9 while preserving (ComponentId=2, StableKey=9001).
        val shiftedBtn = childBtn.copy(nodeIndex = 9)
        val shiftedRoot = root.copy(children = listOf(otherText, shiftedBtn))
        val prevId = NodeIdentity.from(childBtn)
        val reconciled = VisualTreeModel.findNode(listOf(shiftedRoot), prevId)
        assertNotNull(reconciled)
        assertEquals(9L, reconciled!!.nodeIndex)
        assertEquals("save-btn", reconciled.testId)
    }

    @Test
    fun appliesPerEdgeBoxModelPatchesAndFormatsTailwind() {
        var patch = VisualTreeModel.withBoxEdge(null, BoxEdge.PADDING_LEFT, 24f)
        patch = VisualTreeModel.withBoxEdge(patch, BoxEdge.MARGIN_TOP, 12f)
        patch = VisualTreeModel.withBoxEdge(patch, BoxEdge.BORDER_WIDTH, 2f)
        patch = patch.copy(tailwindClasses = "rounded-xl bg-accent", displayNone = true)

        assertEquals(24f, patch.paddingLeft)
        assertNull(patch.paddingRight)
        assertEquals(12f, patch.marginTop)
        assertEquals(2f, patch.borderWidth)

        val tw = VisualTreeModel.formatPatchAsTailwind(patch)
        assertTrue(tw.contains("rounded-xl bg-accent"))
        assertTrue(tw.contains("pl-[24px]"))
        assertTrue(tw.contains("mt-[12px]"))
        assertTrue(tw.contains("border-[2px]"))
        assertTrue(tw.contains("hidden"))
    }

    @Test
    fun parsesAdbSimctlDevicectlAndRejectsOptionInjection() {
        val adbOut = """
            List of devices attached
            emulator-5554          device product:sdk_gphone64_arm64 model:Pixel_8 transport_id:1
            offline-1234           offline
        """.trimIndent()
        val androids = DeviceTunnelManager.parseAdbDevices(adbOut)
        assertEquals(1, androids.size)
        assertEquals("emulator-5554", androids[0].deviceId)
        assertEquals(listOf("adb", "-s", "emulator-5554", "forward", "tcp:0", "tcp:5921"), DeviceTunnelManager.buildAdbForwardArgs("emulator-5554", 5921))

        val simJson = """
            {"devices":{"com.apple.CoreSimulator.SimRuntime.iOS-18-2":[{"udid":"SIM-1","name":"iPhone 16 Pro","state":"Booted"},{"udid":"SIM-2","name":"iPhone SE","state":"Shutdown"}]}}
        """.trimIndent()
        val sims = DeviceTunnelManager.parseSimctlBootedDevices(simJson)
        assertEquals(1, sims.size)
        assertEquals("SIM-1", sims[0].deviceId)

        val devicectlJson = """
            {"result":{"devices":[
              {"properties":{"udid":"IOS-NEW","name":"Studio iPhone","marketingName":"iPhone 16","platform":"iOS"}},
              {"hardwareProperties":{"udid":"IOS-OLD","marketingName":"iPad Air","platform":"iOS"},"deviceProperties":{"name":"Old iPad"}},
              {"properties":{"udid":"WATCH-1","name":"Watch","platform":"watchOS"}}
            ]}}
        """.trimIndent()
        val physicals = DeviceTunnelManager.parseDevicectlJson(devicectlJson)
        assertEquals(2, physicals.size)
        assertEquals("IOS-NEW", physicals[0].deviceId)
        assertEquals("IOS-OLD", physicals[1].deviceId)

        assertEquals(listOf("iproxy", "5930:5921", "-u", "IOS-NEW"), DeviceTunnelManager.buildIproxyArgs(5930, 5921, "IOS-NEW"))

        for (bad in listOf("--help", "-s", "abc;rm -rf /", "has space", "")) {
            try {
                DeviceTunnelManager.validateSafeIdentifier(bad, "id")
                fail("Expected IllegalArgumentException for '$bad'")
            } catch (_: IllegalArgumentException) {
                // expected
            }
        }
        assertFalse(DeviceTunnelManager.parseIdeviceIdOutput("UDID-1\n\nUDID-2\n").isEmpty())
    }
}
