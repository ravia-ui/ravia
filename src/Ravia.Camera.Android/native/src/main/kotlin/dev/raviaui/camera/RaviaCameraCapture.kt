package dev.raviaui.camera

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.ImageFormat
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CaptureFailure
import android.hardware.camera2.CaptureRequest
import android.media.ImageReader
import android.media.MediaCodec
import android.media.MediaRecorder
import android.os.Build
import android.os.SystemClock
import android.util.Size
import android.view.Surface
import android.view.WindowManager
import java.io.File
import java.io.FileOutputStream

/**
 * Camera2 still capture (`ImageReader(JPEG)` written to file in Kotlin) and video recording (a **new**
 * `MediaRecorder` per recording over a persistent input surface that is part of the session from the start, D17).
 *
 * Result rows use the C# `CameraCaptureMessages` format: `status \t path \t width \t height \t millis \t reason \t
 * dropped [\t error]`; status codes follow `CameraCaptureStatus`, reasons `CameraRecordingStopReason`.
 */
object RaviaCameraCapture {
    private const val STATUS_OK = 0
    private const val STATUS_UNSUPPORTED = 1
    private const val STATUS_NOT_RUNNING = 2
    private const val STATUS_BUSY = 3
    private const val STATUS_PERMISSION = 4
    private const val STATUS_FAILED = 6
    private const val STATUS_CANCELLED = 7

    private const val REASON_REQUESTED = 1
    private const val REASON_MAX_DURATION = 2
    private const val REASON_MAX_SIZE = 3
    private const val REASON_INTERRUPTED = 4
    private const val REASON_ERROR = 5

    private const val MAX_STILL_PIXELS = 12_000_000L

    /**
     * Captures one JPEG still to [path]. [quality] is 1–100; [flash] is `CameraFlashMode` (0 off, 1 on, 2 auto).
     * Returns `false` when the session has no still output, is not configured, or a still is already in flight.
     */
    @JvmStatic
    fun capturePhoto(sessionId: Long, path: String, quality: Int, flash: Int): Boolean {
        val state = RaviaCameraFacade.sessions[sessionId] ?: return false
        val reader = state.stillReader ?: return false
        val session = state.captureSession ?: return false
        val camera = state.device ?: return false
        if (state.closed || state.photoInFlight) return false
        val orientation = mediaOrientation(state)
        return try {
            state.photoInFlight = true
            state.photoPath = path
            state.photoOrientation = orientation
            val req = camera.createCaptureRequest(CameraDevice.TEMPLATE_STILL_CAPTURE).apply {
                addTarget(state.previewSurface)
                addTarget(reader.surface)
                if (state.recorder != null) state.recorderSurface?.let { addTarget(it) }
                set(CaptureRequest.JPEG_QUALITY, quality.coerceIn(1, 100).toByte())
                set(CaptureRequest.JPEG_ORIENTATION, orientation)
                set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
                set(
                    CaptureRequest.CONTROL_AE_MODE,
                    when (flash) {
                        1 -> CaptureRequest.CONTROL_AE_MODE_ON_ALWAYS_FLASH
                        2 -> CaptureRequest.CONTROL_AE_MODE_ON_AUTO_FLASH
                        else -> CaptureRequest.CONTROL_AE_MODE_ON
                    },
                )
            }.build()
            session.capture(
                req,
                object : CameraCaptureSession.CaptureCallback() {
                    override fun onCaptureFailed(
                        session: CameraCaptureSession,
                        request: CaptureRequest,
                        failure: CaptureFailure,
                    ) {
                        finishPhoto(state, row(STATUS_FAILED, "", 0, 0, 0, 0, 0, "Capture failed (${failure.reason})"))
                    }

                    // The session was closed (lens switch, teardown) before the still completed.
                    override fun onCaptureSequenceAborted(session: CameraCaptureSession, sequenceId: Int) {
                        abortPhoto(state, "Capture aborted")
                    }
                },
                state.handler,
            )
            true
        } catch (_: Throwable) {
            state.photoInFlight = false
            false
        }
    }

    /**
     * Starts a recording to [path] with a new `MediaRecorder`. Returns 0 on success, otherwise a
     * `CameraCaptureStatus` code. The result arrives as `MSG_RECORDING_RESULT`.
     */
    @JvmStatic
    fun startRecording(
        sessionId: Long,
        path: String,
        includeAudio: Boolean,
        maxDurationMs: Int,
        maxBytes: Long,
        quality: Int,
    ): Int {
        val state = RaviaCameraFacade.sessions[sessionId] ?: return STATUS_NOT_RUNNING
        val surface = state.recorderSurface ?: return STATUS_UNSUPPORTED
        val size = state.recordSize ?: return STATUS_UNSUPPORTED
        if (state.closed || state.captureSession == null) return STATUS_NOT_RUNNING
        if (state.recorder != null) return STATUS_BUSY
        if (includeAudio &&
            state.context.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED
        ) {
            return STATUS_PERMISSION
        }

        val recorder = newRecorder(state.context)
        return try {
            File(path).parentFile?.mkdirs()
            if (includeAudio) recorder.setAudioSource(MediaRecorder.AudioSource.CAMCORDER)
            recorder.setVideoSource(MediaRecorder.VideoSource.SURFACE)
            recorder.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            recorder.setOutputFile(path)
            recorder.setVideoEncodingBitRate(
                when (quality) {
                    0 -> 2_000_000
                    1 -> 6_000_000
                    else -> 12_000_000
                },
            )
            recorder.setVideoFrameRate(30)
            recorder.setVideoSize(size.width, size.height)
            recorder.setVideoEncoder(MediaRecorder.VideoEncoder.H264)
            if (includeAudio) {
                recorder.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
                recorder.setAudioEncodingBitRate(128_000)
                recorder.setAudioSamplingRate(44_100)
            }
            recorder.setInputSurface(surface)
            recorder.setOrientationHint(mediaOrientation(state))
            if (maxDurationMs > 0) recorder.setMaxDuration(maxDurationMs)
            if (maxBytes > 0) recorder.setMaxFileSize(maxBytes)
            recorder.setOnInfoListener { _, what, _ ->
                when (what) {
                    MediaRecorder.MEDIA_RECORDER_INFO_MAX_DURATION_REACHED ->
                        state.handler.post { finishRecording(state, REASON_MAX_DURATION) }
                    MediaRecorder.MEDIA_RECORDER_INFO_MAX_FILESIZE_REACHED ->
                        state.handler.post { finishRecording(state, REASON_MAX_SIZE) }
                }
            }
            recorder.setOnErrorListener { _, _, _ -> state.handler.post { finishRecording(state, REASON_ERROR) } }
            recorder.prepare()
            state.recorder = recorder
            state.recordingPath = path
            RaviaCameraFacade.applyRepeating(state)
            recorder.start()
            state.recordingStartNs = SystemClock.elapsedRealtimeNanos()
            STATUS_OK
        } catch (_: Throwable) {
            state.recorder = null
            state.recordingPath = null
            try {
                RaviaCameraFacade.applyRepeating(state)
            } catch (_: Throwable) {
            }
            try {
                recorder.release()
            } catch (_: Throwable) {
            }
            STATUS_FAILED
        }
    }

    /** Stops the active recording asynchronously; returns `false` when nothing is recording. */
    @JvmStatic
    fun stopRecording(sessionId: Long): Boolean {
        val state = RaviaCameraFacade.sessions[sessionId] ?: return false
        if (state.recorder == null) return false
        state.handler.post { finishRecording(state, REASON_REQUESTED) }
        return true
    }

    internal fun abortRecording(state: RaviaCameraFacade.Camera2SessionState) {
        if (state.recorder != null) finishRecording(state, REASON_INTERRUPTED)
    }

    private fun finishRecording(state: RaviaCameraFacade.Camera2SessionState, reason: Int) {
        val recorder = state.recorder ?: return
        val path = state.recordingPath ?: ""
        state.recorder = null
        state.recordingPath = null
        val durationMs = (SystemClock.elapsedRealtimeNanos() - state.recordingStartNs) / 1_000_000L
        var status = if (reason == REASON_ERROR) STATUS_FAILED else STATUS_OK
        var error: String? = if (reason == REASON_ERROR) "MediaRecorder error" else null
        try {
            recorder.stop()
        } catch (_: RuntimeException) {
            // Stopped before any valid frame was encoded (or already auto-stopped at a limit).
            if (reason != REASON_MAX_DURATION && reason != REASON_MAX_SIZE) {
                status = STATUS_FAILED
                error = "No valid video data was recorded"
            }
        }
        try {
            recorder.release()
        } catch (_: Throwable) {
        }
        if (!state.closed) {
            try {
                RaviaCameraFacade.applyRepeating(state)
            } catch (_: Throwable) {
            }
        }
        if (status != STATUS_OK) File(path).delete()
        RaviaCameraFacade.notifyRow(
            state,
            RaviaCameraFacade.MSG_RECORDING_RESULT,
            row(status, if (status == STATUS_OK) path else "", 0, 0, durationMs, reason, 0, error),
        )
    }

    /**
     * Completes an in-flight still as `Cancelled` (lens switch, session teardown, aborted sequence) so the C# request
     * never stays pending and later captures are not rejected as busy.
     */
    internal fun abortPhoto(state: RaviaCameraFacade.Camera2SessionState, reason: String) {
        if (state.photoInFlight) finishPhoto(state, row(STATUS_CANCELLED, "", 0, 0, 0, 0, 0, reason))
    }

    private fun finishPhoto(state: RaviaCameraFacade.Camera2SessionState, row: String) {
        // Exactly one result per still: a late image/failure after an abort is dropped.
        if (!state.photoInFlight) return
        state.photoInFlight = false
        state.photoPath = null
        RaviaCameraFacade.notifyRow(state, RaviaCameraFacade.MSG_PHOTO_RESULT, row)
    }

    internal fun createStillReader(
        state: RaviaCameraFacade.Camera2SessionState,
        chars: CameraCharacteristics,
    ): ImageReader? {
        // Photo|Video uses the guaranteed PRIV + PRIV + JPEG@RECORD combination.
        val size = state.recordSize ?: chooseStillSize(chars) ?: return null
        val reader = ImageReader.newInstance(size.width, size.height, ImageFormat.JPEG, 2)
        reader.setOnImageAvailableListener({ r ->
            val image = try {
                r.acquireNextImage()
            } catch (_: Throwable) {
                null
            } ?: return@setOnImageAvailableListener
            val path = state.photoPath
            try {
                if (path == null) return@setOnImageAvailableListener
                val buffer = image.planes[0].buffer
                val bytes = ByteArray(buffer.remaining())
                buffer.get(bytes)
                File(path).parentFile?.mkdirs()
                FileOutputStream(path).use { it.write(bytes) }
                finishPhoto(state, row(STATUS_OK, path, image.width, image.height, 0, state.photoOrientation, 0, null))
            } catch (t: Throwable) {
                finishPhoto(state, row(STATUS_FAILED, "", 0, 0, 0, 0, 0, t.message ?: "Write failed"))
            } finally {
                image.close()
            }
        }, state.handler)
        return reader
    }

    private fun chooseStillSize(chars: CameraCharacteristics): Size? {
        val map = chars.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP) ?: return null
        val sizes = map.getOutputSizes(ImageFormat.JPEG) ?: return null
        return sizes.filter { it.width.toLong() * it.height <= MAX_STILL_PIXELS }
            .maxByOrNull { it.width.toLong() * it.height }
            ?: sizes.minByOrNull { it.width.toLong() * it.height }
    }

    internal fun chooseRecordSize(chars: CameraCharacteristics, targetWidth: Int, targetHeight: Int): Size {
        val map = chars.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)
        val sizes = map?.getOutputSizes(MediaRecorder::class.java)
        if (sizes.isNullOrEmpty()) return Size(targetWidth, targetHeight)
        val longSide = maxOf(targetWidth, targetHeight)
        val shortSide = minOf(targetWidth, targetHeight)
        return sizes.filter { maxOf(it.width, it.height) <= longSide && minOf(it.width, it.height) <= shortSide }
            .maxByOrNull { it.width.toLong() * it.height }
            ?: sizes.minByOrNull { it.width.toLong() * it.height }!!
    }

    /**
     * Creates the persistent recorder input surface and initializes its buffer size by preparing (then releasing) a
     * throw-away `MediaRecorder`, so Camera2 can include it in the session before the first recording.
     */
    internal fun createRecorderSurface(context: Context, size: Size): Surface? {
        val surface = MediaCodec.createPersistentInputSurface()
        val probe = newRecorder(context)
        val tmp = File(context.cacheDir, "ravia-camera-surface-init.mp4")
        return try {
            probe.setVideoSource(MediaRecorder.VideoSource.SURFACE)
            probe.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            probe.setOutputFile(tmp.absolutePath)
            probe.setVideoEncodingBitRate(2_000_000)
            probe.setVideoFrameRate(30)
            probe.setVideoSize(size.width, size.height)
            probe.setVideoEncoder(MediaRecorder.VideoEncoder.H264)
            probe.setInputSurface(surface)
            probe.prepare()
            surface
        } catch (_: Throwable) {
            surface.release()
            null
        } finally {
            try {
                probe.release()
            } catch (_: Throwable) {
            }
            tmp.delete()
        }
    }

    @Suppress("DEPRECATION")
    private fun newRecorder(context: Context): MediaRecorder =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) MediaRecorder(context) else MediaRecorder()

    /** `sensorOrientation ± displayRotation` (front cameras compensate mirroring). */
    private fun mediaOrientation(state: RaviaCameraFacade.Camera2SessionState): Int {
        val rotation = displayRotationDegrees(state.context)
        val signed = if (state.facing == 1) -rotation else rotation
        return (state.sensorOrientation + signed + 360) % 360
    }

    @Suppress("DEPRECATION")
    private fun displayRotationDegrees(context: Context): Int {
        val wm = context.getSystemService(Context.WINDOW_SERVICE) as? WindowManager ?: return 0
        return when (wm.defaultDisplay?.rotation) {
            Surface.ROTATION_90 -> 90
            Surface.ROTATION_180 -> 180
            Surface.ROTATION_270 -> 270
            else -> 0
        }
    }

    private fun row(
        status: Int,
        path: String,
        width: Int,
        height: Int,
        millis: Long,
        reason: Int,
        dropped: Int,
        error: String?,
    ): String {
        val base = "$status\t${sanitize(path)}\t$width\t$height\t$millis\t$reason\t$dropped"
        return if (error.isNullOrEmpty()) base else base + "\t" + sanitize(error)
    }

    internal fun sanitize(value: String): String = value.replace('\t', ' ').replace('\n', ' ')
}
