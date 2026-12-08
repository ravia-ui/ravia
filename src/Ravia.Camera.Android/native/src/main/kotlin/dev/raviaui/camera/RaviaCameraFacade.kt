package dev.raviaui.camera

import android.annotation.SuppressLint
import android.content.Context
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.os.Handler
import android.os.HandlerThread
import android.os.Message
import android.view.Surface
import java.io.Closeable
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong

/**
 * Bare-Activity Android SDK `Camera2` `@JvmStatic` facade callable from `Ravia.Camera.Android`
 * via `JNIEnv` with zero `CameraX` and zero `AndroidX` `LifecycleOwner` dependencies.
 */
object RaviaCameraFacade {
    const val MSG_CONFIGURED = 1
    const val MSG_DISCONNECTED = 2
    const val MSG_ERROR = 3
    const val MSG_BARCODE = 4

    private val nextId = AtomicLong(1L)
    private val sessions = ConcurrentHashMap<Long, Camera2SessionState>()

    internal interface BarcodeAnalyzerHandle : Closeable {
        val surface: Surface
    }

    private class Camera2SessionState(
        val id: Long,
        val cameraManager: CameraManager,
        val cameraId: String,
        val sensorOrientation: Int,
        val thread: HandlerThread,
        val handler: Handler,
        val previewSurface: Surface,
        val stateCallback: Handler.Callback?,
        val barcodeAnalyzer: BarcodeAnalyzerHandle?,
    ) {
        @Volatile
        var device: CameraDevice? = null

        @Volatile
        var captureSession: CameraCaptureSession? = null

        @Volatile
        var closed: Boolean = false
    }

    @JvmStatic
    @SuppressLint("MissingPermission")
    fun startSession(
        context: Context,
        previewSurface: Surface,
        facing: Int,
        barcodeFormats: Int,
        targetWidth: Int,
        targetHeight: Int,
    ): Long = startSession(
        context,
        previewSurface,
        facing,
        barcodeFormats,
        targetWidth,
        targetHeight,
        null,
    )

    @JvmStatic
    @SuppressLint("MissingPermission")
    fun startSession(
        context: Context,
        previewSurface: Surface,
        facing: Int,
        barcodeFormats: Int,
        targetWidth: Int,
        targetHeight: Int,
        stateCallback: Handler.Callback?,
    ): Long {
        val manager = context.getSystemService(Context.CAMERA_SERVICE) as? CameraManager ?: return 0L
        val desiredLens = when (facing) {
            1 -> CameraCharacteristics.LENS_FACING_FRONT
            2 -> CameraCharacteristics.LENS_FACING_EXTERNAL
            else -> CameraCharacteristics.LENS_FACING_BACK
        }
        val cameraId = selectCameraId(manager, desiredLens) ?: return 0L
        val chars = manager.getCameraCharacteristics(cameraId)
        val sensorOrientation = chars.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 0

        val id = nextId.getAndIncrement()
        val thread = HandlerThread("ravia-camera2-$id").apply { start() }
        val handler = Handler(thread.looper)
        val barcodeAnalyzer = if (barcodeFormats != 0 && stateCallback != null) {
            tryCreateBarcodeAnalyzer(
                id,
                barcodeFormats,
                if (targetWidth > 0) targetWidth else 1280,
                if (targetHeight > 0) targetHeight else 720,
                sensorOrientation,
                handler,
                stateCallback,
            )
        } else {
            null
        }

        val state = Camera2SessionState(
            id = id,
            cameraManager = manager,
            cameraId = cameraId,
            sensorOrientation = sensorOrientation,
            thread = thread,
            handler = handler,
            previewSurface = previewSurface,
            stateCallback = stateCallback,
            barcodeAnalyzer = barcodeAnalyzer,
        )
        sessions[id] = state

        try {
            manager.openCamera(
                cameraId,
                object : CameraDevice.StateCallback() {
                    override fun onOpened(camera: CameraDevice) {
                        if (state.closed) {
                            camera.close()
                            return
                        }
                        state.device = camera
                        createPreviewSession(state, camera)
                    }

                    override fun onDisconnected(camera: CameraDevice) {
                        camera.close()
                        state.device = null
                        failSession(state, MSG_DISCONNECTED, 0)
                    }

                    override fun onError(camera: CameraDevice, error: Int) {
                        camera.close()
                        state.device = null
                        failSession(state, MSG_ERROR, error)
                    }
                },
                handler,
            )
            return id
        } catch (_: Throwable) {
            sessions.remove(id)
            closeQuietly(barcodeAnalyzer)
            thread.quitSafely()
            return 0L
        }
    }

    @JvmStatic
    fun stopSession(sessionId: Long) {
        val state = sessions.remove(sessionId) ?: return
        teardownState(state)
    }

    @JvmStatic
    fun setTorch(sessionId: Long, enabled: Boolean): Boolean {
        val state = sessions[sessionId] ?: return false
        return try {
            val session = state.captureSession
            val camera = state.device
            if (session != null && camera != null && !state.closed) {
                val req = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                    addTarget(state.previewSurface)
                    state.barcodeAnalyzer?.let { addTarget(it.surface) }
                    set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
                    set(
                        CaptureRequest.FLASH_MODE,
                        if (enabled) CaptureRequest.FLASH_MODE_TORCH else CaptureRequest.FLASH_MODE_OFF,
                    )
                }.build()
                session.setRepeatingRequest(req, null, state.handler)
                true
            } else {
                state.cameraManager.setTorchMode(state.cameraId, enabled)
                true
            }
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun getSensorOrientation(sessionId: Long): Int = sessions[sessionId]?.sensorOrientation ?: 0

    private fun selectCameraId(manager: CameraManager, desiredLens: Int): String? {
        var fallback: String? = null
        for (id in manager.cameraIdList) {
            if (fallback == null) fallback = id
            val lens = manager.getCameraCharacteristics(id).get(CameraCharacteristics.LENS_FACING)
            if (lens == desiredLens) return id
        }
        return fallback
    }

    @Suppress("DEPRECATION")
    private fun createPreviewSession(state: Camera2SessionState, camera: CameraDevice) {
        val targets = buildList {
            add(state.previewSurface)
            state.barcodeAnalyzer?.let { add(it.surface) }
        }
        try {
            camera.createCaptureSession(
                targets,
                object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(session: CameraCaptureSession) {
                        if (state.closed) {
                            session.close()
                            return
                        }
                        state.captureSession = session
                        try {
                            val req = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                                addTarget(state.previewSurface)
                                state.barcodeAnalyzer?.let { addTarget(it.surface) }
                                set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
                            }.build()
                            session.setRepeatingRequest(req, null, state.handler)
                            notifyState(state, MSG_CONFIGURED, state.sensorOrientation)
                        } catch (_: Throwable) {
                            session.close()
                            failSession(state, MSG_ERROR, -1)
                        }
                    }

                    override fun onConfigureFailed(session: CameraCaptureSession) {
                        session.close()
                        failSession(state, MSG_ERROR, -2)
                    }
                },
                state.handler,
            )
        } catch (_: Throwable) {
            failSession(state, MSG_ERROR, -3)
        }
    }

    private fun failSession(state: Camera2SessionState, msgWhat: Int, arg1: Int) {
        val wasOpen = !state.closed
        sessions.remove(state.id, state)
        teardownState(state)
        if (wasOpen) {
            notifyState(state, msgWhat, arg1)
        }
    }

    private fun teardownState(state: Camera2SessionState) {
        state.closed = true
        try {
            state.captureSession?.close()
        } catch (_: Throwable) {
        }
        state.captureSession = null
        try {
            state.device?.close()
        } catch (_: Throwable) {
        }
        state.device = null
        closeQuietly(state.barcodeAnalyzer)
        state.thread.quitSafely()
    }

    private fun notifyState(state: Camera2SessionState, what: Int, arg1: Int) {
        val cb = state.stateCallback ?: return
        try {
            val msg = Message.obtain(null, what, arg1, 0, java.lang.Long.valueOf(state.id))
            cb.handleMessage(msg)
            msg.recycle()
        } catch (_: Throwable) {
        }
    }

    private fun tryCreateBarcodeAnalyzer(
        sessionId: Long,
        barcodeFormats: Int,
        width: Int,
        height: Int,
        sensorOrientation: Int,
        handler: Handler,
        stateCallback: Handler.Callback,
    ): BarcodeAnalyzerHandle? = try {
        RaviaMlKitBarcodeHelper.tryCreate(
            sessionId = sessionId,
            barcodeFormats = barcodeFormats,
            width = width,
            height = height,
            sensorOrientation = sensorOrientation,
            handler = handler,
            stateCallback = stateCallback,
        )
    } catch (_: LinkageError) {
        // Optional MLKit barcode-scanning Maven library is not bundled in this app.
        null
    } catch (_: Throwable) {
        null
    }

    private fun closeQuietly(closeable: Closeable?) {
        if (closeable == null) return
        try {
            closeable.close()
        } catch (_: Throwable) {
        }
    }
}
