package dev.raviaui.camera

import android.annotation.SuppressLint
import android.content.Context
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.media.ImageReader
import android.media.MediaRecorder
import android.os.Handler
import android.os.HandlerThread
import android.os.Message
import android.util.Size
import android.view.Surface
import java.io.Closeable
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong

/**
 * Bare-Activity Android SDK `Camera2` `@JvmStatic` facade callable from `Ravia.Camera.Android`
 * via `JNIEnv` with zero `CameraX` and zero `AndroidX` `LifecycleOwner` dependencies.
 *
 * Capture outputs follow the C# `CameraStreamPlan` (D17): every output is counted, including the preview surface;
 * Photo → `PRIV + JPEG`, Video → `PRIV + PRIV` (persistent recorder surface), Photo|Video → `PRIV + PRIV + JPEG@RECORD`,
 * and the barcode analyzer is dropped whenever any capture mode is enabled.
 */
object RaviaCameraFacade {
    const val MSG_CONFIGURED = 1
    const val MSG_DISCONNECTED = 2
    const val MSG_ERROR = 3
    const val MSG_BARCODE = 4
    const val MSG_PHOTO_RESULT = 5
    const val MSG_RECORDING_RESULT = 6

    const val MODE_PHOTO = 1
    const val MODE_VIDEO = 2

    private val nextId = AtomicLong(1L)
    internal val sessions = ConcurrentHashMap<Long, Camera2SessionState>()

    internal interface BarcodeAnalyzerHandle : Closeable {
        val surface: Surface
    }

    internal class Camera2SessionState(
        val id: Long,
        val context: Context,
        val cameraManager: CameraManager,
        @Volatile var cameraId: String,
        @Volatile var sensorOrientation: Int,
        val facing: Int,
        val captureModes: Int,
        val thread: HandlerThread,
        val handler: Handler,
        val previewSurface: Surface,
        val stateCallback: Handler.Callback?,
        val barcodeAnalyzer: BarcodeAnalyzerHandle?,
        val recordSize: Size?,
        val recorderSurface: Surface?,
    ) {
        @Volatile
        var device: CameraDevice? = null

        @Volatile
        var captureSession: CameraCaptureSession? = null

        @Volatile
        var closed: Boolean = false

        @Volatile
        var torch: Boolean = false

        @Volatile
        var stillReader: ImageReader? = null

        // Owned by RaviaCameraCapture (photo + recording state), touched on `handler` only.
        @Volatile
        var photoInFlight: Boolean = false
        var photoPath: String? = null
        var photoOrientation: Int = 0

        @Volatile
        var recorder: MediaRecorder? = null
        var recordingPath: String? = null
        var recordingStartNs: Long = 0L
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
    ): Long = startSessionEx(context, previewSurface, null, facing, barcodeFormats, targetWidth, targetHeight, 0, null)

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
    ): Long = startSessionEx(context, previewSurface, null, facing, barcodeFormats, targetWidth, targetHeight, 0, stateCallback)

    /**
     * Extended start (D15/D17/D18): optional logical [deviceId] (from `RaviaCameraDevices.listDevices`) and
     * `CameraCaptureModes` bits ([MODE_PHOTO], [MODE_VIDEO]).
     */
    @JvmStatic
    @SuppressLint("MissingPermission")
    fun startSessionEx(
        context: Context,
        previewSurface: Surface,
        deviceId: String?,
        facing: Int,
        barcodeFormats: Int,
        targetWidth: Int,
        targetHeight: Int,
        captureModes: Int,
        stateCallback: Handler.Callback?,
    ): Long {
        val manager = context.getSystemService(Context.CAMERA_SERVICE) as? CameraManager ?: return 0L
        val cameraId = resolveCameraId(manager, deviceId, facing) ?: return 0L
        val chars = manager.getCameraCharacteristics(cameraId)
        val sensorOrientation = chars.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 0
        val width = if (targetWidth > 0) targetWidth else 1280
        val height = if (targetHeight > 0) targetHeight else 720
        val wantsVideo = (captureModes and MODE_VIDEO) != 0
        val wantsPhoto = (captureModes and MODE_PHOTO) != 0

        val id = nextId.getAndIncrement()
        val thread = HandlerThread("ravia-camera2-$id").apply { start() }
        val handler = Handler(thread.looper)
        // The barcode analyzer is only kept for preview-only sessions (CameraStreamPlan.BarcodeKept).
        val barcodeAnalyzer = if (barcodeFormats != 0 && stateCallback != null && captureModes == 0) {
            tryCreateBarcodeAnalyzer(id, barcodeFormats, width, height, sensorOrientation, handler, stateCallback)
        } else {
            null
        }

        var recordSize: Size? = null
        var recorderSurface: Surface? = null
        if (wantsVideo) {
            recordSize = RaviaCameraCapture.chooseRecordSize(chars, width, height)
            recorderSurface = RaviaCameraCapture.createRecorderSurface(context, recordSize)
            if (recorderSurface == null) {
                closeQuietly(barcodeAnalyzer)
                thread.quitSafely()
                return 0L
            }
        }

        val state = Camera2SessionState(
            id = id,
            context = context.applicationContext ?: context,
            cameraManager = manager,
            cameraId = cameraId,
            sensorOrientation = sensorOrientation,
            facing = facing,
            captureModes = captureModes,
            thread = thread,
            handler = handler,
            previewSurface = previewSurface,
            stateCallback = stateCallback,
            barcodeAnalyzer = barcodeAnalyzer,
            recordSize = recordSize,
            recorderSurface = recorderSurface,
        )
        if (wantsPhoto) {
            state.stillReader = RaviaCameraCapture.createStillReader(state, chars)
        }
        sessions[id] = state

        if (!openCamera(state)) {
            sessions.remove(id)
            teardownState(state)
            return 0L
        }
        return id
    }

    @JvmStatic
    fun stopSession(sessionId: Long) {
        val state = sessions.remove(sessionId) ?: return
        teardownState(state)
    }

    @JvmStatic
    fun setTorch(sessionId: Long, enabled: Boolean): Boolean {
        val state = sessions[sessionId] ?: return false
        state.torch = enabled
        return try {
            if (state.captureSession != null && state.device != null && !state.closed) {
                applyRepeating(state)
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

    /**
     * Lens switch (D18): reopens [cameraId] on the session `HandlerThread` with the same output surfaces. Returns
     * `false` for unknown ids or while recording; later failures surface as `MSG_ERROR`.
     */
    @JvmStatic
    @SuppressLint("MissingPermission")
    fun switchCamera(sessionId: Long, cameraId: String): Boolean {
        val state = sessions[sessionId] ?: return false
        if (state.recorder != null || state.closed) return false
        if (!state.cameraManager.cameraIdList.contains(cameraId)) return false
        // The existing output surfaces must fit the new camera; otherwise report false so the caller recreates
        // the session (startSessionEx re-sizes the recorder surface for that camera).
        if (!supportsSurfaces(state, state.cameraManager.getCameraCharacteristics(cameraId))) return false
        state.handler.post {
            if (state.closed || state.recorder != null) return@post
            RaviaCameraCapture.abortPhoto(state, "Lens switched before the still completed")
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
            val chars = state.cameraManager.getCameraCharacteristics(cameraId)
            state.cameraId = cameraId
            state.sensorOrientation = chars.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 0
            if (state.stillReader != null) {
                closeQuietly(state.stillReader)
                state.stillReader = RaviaCameraCapture.createStillReader(state, chars)
            }
            if (!openCamera(state)) {
                failSession(state, MSG_ERROR, -4)
            }
        }
        return true
    }

    private fun supportsSurfaces(state: Camera2SessionState, chars: CameraCharacteristics): Boolean {
        val map = chars.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP) ?: return false
        val record = state.recordSize
        if (record != null && map.getOutputSizes(MediaRecorder::class.java)?.contains(record) != true) return false
        val surfaces = listOfNotNull(state.previewSurface, state.barcodeAnalyzer?.surface)
        return surfaces.all {
            try {
                map.isOutputSupportedFor(it)
            } catch (_: Throwable) {
                // Unknown surface kinds are left to session configuration (failures surface as MSG_ERROR).
                true
            }
        }
    }

    @SuppressLint("MissingPermission")
    private fun openCamera(state: Camera2SessionState): Boolean = try {
        state.cameraManager.openCamera(
            state.cameraId,
            object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    if (state.closed) {
                        camera.close()
                        return
                    }
                    state.device = camera
                    createCaptureSession(state, camera)
                }

                override fun onDisconnected(camera: CameraDevice) {
                    camera.close()
                    if (state.device === camera) {
                        state.device = null
                        failSession(state, MSG_DISCONNECTED, 0)
                    }
                }

                override fun onError(camera: CameraDevice, error: Int) {
                    camera.close()
                    if (state.device === camera || state.device == null) {
                        state.device = null
                        failSession(state, MSG_ERROR, error)
                    }
                }
            },
            state.handler,
        )
        true
    } catch (_: Throwable) {
        false
    }

    private fun resolveCameraId(manager: CameraManager, deviceId: String?, facing: Int): String? {
        if (deviceId != null && manager.cameraIdList.contains(deviceId)) return deviceId
        val desiredLens = when (facing) {
            1 -> CameraCharacteristics.LENS_FACING_FRONT
            2 -> CameraCharacteristics.LENS_FACING_EXTERNAL
            else -> CameraCharacteristics.LENS_FACING_BACK
        }
        return selectCameraId(manager, desiredLens)
    }

    private fun selectCameraId(manager: CameraManager, desiredLens: Int): String? {
        var fallback: String? = null
        for (id in manager.cameraIdList) {
            if (fallback == null) fallback = id
            val lens = manager.getCameraCharacteristics(id).get(CameraCharacteristics.LENS_FACING)
            if (lens == desiredLens) return id
        }
        return fallback
    }

    /** Builds and submits the repeating request: TEMPLATE_RECORD (+ recorder target) while recording. */
    internal fun applyRepeating(state: Camera2SessionState): Boolean {
        val session = state.captureSession ?: return false
        val camera = state.device ?: return false
        val recording = state.recorder != null
        val req = camera.createCaptureRequest(
            if (recording) CameraDevice.TEMPLATE_RECORD else CameraDevice.TEMPLATE_PREVIEW,
        ).apply {
            addTarget(state.previewSurface)
            state.barcodeAnalyzer?.let { addTarget(it.surface) }
            if (recording) state.recorderSurface?.let { addTarget(it) }
            set(
                CaptureRequest.CONTROL_AF_MODE,
                if (recording) {
                    CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO
                } else {
                    CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE
                },
            )
            set(
                CaptureRequest.FLASH_MODE,
                if (state.torch) CaptureRequest.FLASH_MODE_TORCH else CaptureRequest.FLASH_MODE_OFF,
            )
        }.build()
        session.setRepeatingRequest(req, null, state.handler)
        return true
    }

    @Suppress("DEPRECATION")
    private fun createCaptureSession(state: Camera2SessionState, camera: CameraDevice) {
        val targets = buildList {
            add(state.previewSurface)
            state.barcodeAnalyzer?.let { add(it.surface) }
            state.recorderSurface?.let { add(it) }
            state.stillReader?.let { add(it.surface) }
        }
        try {
            camera.createCaptureSession(
                targets,
                object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(session: CameraCaptureSession) {
                        if (state.closed || state.device !== camera) {
                            session.close()
                            return
                        }
                        state.captureSession = session
                        try {
                            applyRepeating(state)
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
        RaviaCameraCapture.abortRecording(state)
        RaviaCameraCapture.abortPhoto(state, "Session closed before the still completed")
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
        closeQuietly(state.stillReader)
        state.stillReader = null
        try {
            state.recorderSurface?.release()
        } catch (_: Throwable) {
        }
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

    /** Sends a capture result row (`CameraCaptureMessages` format) with `arg2` = low 32 bits of the session id. */
    internal fun notifyRow(state: Camera2SessionState, what: Int, row: String) {
        val cb = state.stateCallback ?: return
        try {
            val msg = Message.obtain(null, what, 0, state.id.toInt(), row)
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

    internal fun closeQuietly(closeable: AutoCloseable?) {
        if (closeable == null) return
        try {
            closeable.close()
        } catch (_: Throwable) {
        }
    }
}
