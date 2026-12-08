package dev.raviaui.camera

import android.graphics.ImageFormat
import android.media.ImageReader
import android.os.Handler
import android.os.Message
import android.view.Surface
import com.google.mlkit.vision.barcode.BarcodeScanner
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Isolated optional MLKit barcode analyzer helper. Loaded lazily by [RaviaCameraFacade] only when
 * `barcodeFormats != 0` so apps without `<RaviaCameraEnableMlKitBarcode>true</RaviaCameraEnableMlKitBarcode>`
 * never load MLKit classes at runtime.
 */
internal object RaviaMlKitBarcodeHelper {
    private const val RAVIA_QR = 1 shl 0
    private const val RAVIA_EAN13 = 1 shl 1
    private const val RAVIA_EAN8 = 1 shl 2
    private const val RAVIA_CODE128 = 1 shl 3
    private const val RAVIA_CODE39 = 1 shl 4
    private const val RAVIA_PDF417 = 1 shl 5
    private const val RAVIA_DATAMATRIX = 1 shl 6
    private const val RAVIA_AZTEC = 1 shl 7
    private const val RAVIA_UPCA = 1 shl 8
    private const val RAVIA_UPCE = 1 shl 9

    fun tryCreate(
        sessionId: Long,
        barcodeFormats: Int,
        width: Int,
        height: Int,
        sensorOrientation: Int,
        handler: Handler,
        stateCallback: Handler.Callback,
    ): RaviaCameraFacade.BarcodeAnalyzerHandle? {
        val mlkitFormats = mapRaviaToMlKitFormats(barcodeFormats)
        if (mlkitFormats.isEmpty()) {
            return null
        }

        val optionsBuilder = BarcodeScannerOptions.Builder()
        if (mlkitFormats.size == 1) {
            optionsBuilder.setBarcodeFormats(mlkitFormats[0])
        } else {
            optionsBuilder.setBarcodeFormats(mlkitFormats[0], *mlkitFormats.copyOfRange(1, mlkitFormats.size))
        }

        val scanner = BarcodeScanning.getClient(optionsBuilder.build())
        val analysisW = width.coerceIn(320, 1280)
        val analysisH = height.coerceIn(240, 720)
        val reader = ImageReader.newInstance(analysisW, analysisH, ImageFormat.YUV_420_888, 2)
        val busy = AtomicBoolean(false)
        val closed = AtomicBoolean(false)
        val sessionTag = sessionId.toInt()

        reader.setOnImageAvailableListener(
            { imageReader ->
                val image = try {
                    imageReader.acquireLatestImage()
                } catch (_: Throwable) {
                    null
                } ?: return@setOnImageAvailableListener

                if (closed.get() || !busy.compareAndSet(false, true)) {
                    image.close()
                    return@setOnImageAvailableListener
                }

                try {
                    val input = InputImage.fromMediaImage(image, sensorOrientation)
                    scanner.process(input)
                        .addOnSuccessListener { barcodes ->
                            if (closed.get()) return@addOnSuccessListener
                            for (barcode in barcodes) {
                                val raw = barcode.rawValue ?: continue
                                if (raw.isEmpty()) continue
                                val raviaMask = mapMlKitToRaviaFormat(barcode.format)
                                if (raviaMask == 0 || (barcodeFormats and raviaMask) == 0) continue
                                try {
                                    val msg = Message.obtain(
                                        null,
                                        RaviaCameraFacade.MSG_BARCODE,
                                        raviaMask,
                                        sessionTag,
                                        raw,
                                    )
                                    stateCallback.handleMessage(msg)
                                    msg.recycle()
                                } catch (_: Throwable) {
                                }
                            }
                        }
                        .addOnCompleteListener {
                            try {
                                image.close()
                            } catch (_: Throwable) {
                            }
                            busy.set(false)
                        }
                } catch (_: Throwable) {
                    try {
                        image.close()
                    } catch (_: Throwable) {
                    }
                    busy.set(false)
                }
            },
            handler,
        )

        return MlKitAnalyzerHandle(reader, scanner, closed)
    }

    private fun mapRaviaToMlKitFormats(mask: Int): IntArray {
        val list = ArrayList<Int>(10)
        if ((mask and RAVIA_QR) != 0) list.add(Barcode.FORMAT_QR_CODE)
        if ((mask and RAVIA_EAN13) != 0) list.add(Barcode.FORMAT_EAN_13)
        if ((mask and RAVIA_EAN8) != 0) list.add(Barcode.FORMAT_EAN_8)
        if ((mask and RAVIA_CODE128) != 0) list.add(Barcode.FORMAT_CODE_128)
        if ((mask and RAVIA_CODE39) != 0) list.add(Barcode.FORMAT_CODE_39)
        if ((mask and RAVIA_PDF417) != 0) list.add(Barcode.FORMAT_PDF417)
        if ((mask and RAVIA_DATAMATRIX) != 0) list.add(Barcode.FORMAT_DATA_MATRIX)
        if ((mask and RAVIA_AZTEC) != 0) list.add(Barcode.FORMAT_AZTEC)
        if ((mask and RAVIA_UPCA) != 0) list.add(Barcode.FORMAT_UPC_A)
        if ((mask and RAVIA_UPCE) != 0) list.add(Barcode.FORMAT_UPC_E)
        return list.toIntArray()
    }

    private fun mapMlKitToRaviaFormat(mlkitFormat: Int): Int = when (mlkitFormat) {
        Barcode.FORMAT_QR_CODE -> RAVIA_QR
        Barcode.FORMAT_EAN_13 -> RAVIA_EAN13
        Barcode.FORMAT_EAN_8 -> RAVIA_EAN8
        Barcode.FORMAT_CODE_128 -> RAVIA_CODE128
        Barcode.FORMAT_CODE_39 -> RAVIA_CODE39
        Barcode.FORMAT_PDF417 -> RAVIA_PDF417
        Barcode.FORMAT_DATA_MATRIX -> RAVIA_DATAMATRIX
        Barcode.FORMAT_AZTEC -> RAVIA_AZTEC
        Barcode.FORMAT_UPC_A -> RAVIA_UPCA
        Barcode.FORMAT_UPC_E -> RAVIA_UPCE
        else -> 0
    }

    private class MlKitAnalyzerHandle(
        private val reader: ImageReader,
        private val scanner: BarcodeScanner,
        private val closed: AtomicBoolean,
    ) : RaviaCameraFacade.BarcodeAnalyzerHandle {
        override val surface: Surface
            get() = reader.surface

        override fun close() {
            closed.set(true)
            try {
                reader.setOnImageAvailableListener(null, null)
            } catch (_: Throwable) {
            }
            try {
                reader.close()
            } catch (_: Throwable) {
            }
            try {
                scanner.close()
            } catch (_: Throwable) {
            }
        }
    }
}
