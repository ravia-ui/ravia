package dev.raviaui.camera

import android.content.Context
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraManager
import android.os.Build
import java.util.Locale
import kotlin.math.sqrt

/**
 * Logical camera enumeration (D18) over `CameraManager.cameraIdList`. Works before camera permission: only keys
 * outside `getKeysNeedingPermission()` are read. Physical sub-cameras of logical multi-cameras are not listed.
 *
 * Wire format (parsed by C# `CameraDeviceTable.Parse`), one row per device:
 * `id \t name \t facing \t lens \t focal35 \t torch \t virtual`. `lens` is 0 (classified from `focal35` in C#) or 5
 * (external).
 */
object RaviaCameraDevices {
    @JvmStatic
    fun listDevices(context: Context): String {
        val manager = context.getSystemService(Context.CAMERA_SERVICE) as? CameraManager ?: return ""
        val rows = ArrayList<String>()
        val ids = try {
            manager.cameraIdList
        } catch (_: Throwable) {
            return ""
        }
        for (id in ids) {
            try {
                rows.add(describe(id, manager.getCameraCharacteristics(id)))
            } catch (_: Throwable) {
                // Skip devices whose characteristics cannot be read.
            }
        }
        return rows.joinToString("\n")
    }

    private fun describe(id: String, chars: CameraCharacteristics): String {
        val restricted: Set<CameraCharacteristics.Key<*>> =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) chars.keysNeedingPermission.toSet() else emptySet()

        val facing = when (chars.get(CameraCharacteristics.LENS_FACING)) {
            CameraCharacteristics.LENS_FACING_FRONT -> 1
            CameraCharacteristics.LENS_FACING_EXTERNAL -> 2
            else -> 0
        }

        var focal35 = 0f
        if (CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS !in restricted &&
            CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE !in restricted
        ) {
            val focal = chars.get(CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS)?.firstOrNull() ?: 0f
            val sensor = chars.get(CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE)
            if (focal > 0f && sensor != null) {
                val diagonal = sqrt(sensor.width * sensor.width + sensor.height * sensor.height)
                if (diagonal > 0f) focal35 = focal * 43.27f / diagonal
            }
        }

        val torch = chars.get(CameraCharacteristics.FLASH_INFO_AVAILABLE) == true
        val capabilities = chars.get(CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES)
        val isVirtual = capabilities?.contains(
            CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES_LOGICAL_MULTI_CAMERA,
        ) == true

        val facingName = when (facing) {
            1 -> "Front"
            2 -> "External"
            else -> "Back"
        }
        return listOf(
            RaviaCameraCapture.sanitize(id),
            "$facingName camera $id",
            facing.toString(),
            if (facing == 2) "5" else "0",
            String.format(Locale.US, "%.2f", focal35),
            if (torch) "1" else "0",
            if (isVirtual) "1" else "0",
        ).joinToString("\t")
    }
}
