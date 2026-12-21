/* (C)2026 */
package orbitbox.vr

import android.content.SharedPreferences
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** Viewer measurements set by the user. The defaults are Google's Cardboard V1. */
data class LensProfile(
    val enabled: Boolean = false,
    val ipdMm: Float = 60f,
    val screenToLensMm: Float = 42f,
    val fovDeg: Float = 40f,
    val k1: Float = 0.441f,
    val k2: Float = 0.156f,
    val centered: Boolean = false,
) {
    fun save(prefs: SharedPreferences) =
        prefs
            .edit()
            .putBoolean("lens_enabled", enabled)
            .putFloat("lens_ipd", ipdMm)
            .putFloat("lens_screen", screenToLensMm)
            .putFloat("lens_fov", fovDeg)
            .putFloat("lens_k1", k1)
            .putFloat("lens_k2", k2)
            .putBoolean("lens_centered", centered)
            .apply()

    /** Null when the viewer read by the QR scanner should be used. */
    fun deviceParams(): ByteArray? = if (enabled) encode() else null

    /** Cardboard's DeviceParams protobuf message (cardboard_device.proto), written by hand. */
    fun encode(): ByteArray {
        val out = ByteArrayOutputStream()
        fun floats(vararg v: Float): ByteArray {
            val buffer = ByteBuffer.allocate(4 * v.size).order(ByteOrder.LITTLE_ENDIAN)
            v.forEach { buffer.putFloat(it) }
            return buffer.array()
        }
        fun bytes(field: Int, data: ByteArray) {
            out.write(field shl 3 or 2)
            out.write(data.size) // always below 128 here, so one byte is enough
            out.write(data, 0, data.size)
        }
        fun float(field: Int, v: Float) {
            out.write(field shl 3 or 5)
            out.write(floats(v), 0, 4)
        }
        bytes(1, "OrbitBox VR".toByteArray())
        bytes(2, "Custom".toByteArray())
        float(3, screenToLensMm / 1000)
        float(4, ipdMm / 1000)
        bytes(5, floats(fovDeg, fovDeg, fovDeg, fovDeg))
        float(6, TRAY_TO_LENS_M)
        bytes(7, floats(k1, k2))
        out.write(11 shl 3)
        out.write(if (centered) 1 else 0) // CENTER, BOTTOM
        return out.toByteArray()
    }

    companion object {
        private const val TRAY_TO_LENS_M = 0.035f

        @JvmStatic
        fun load(prefs: SharedPreferences): LensProfile {
            val d = LensProfile()
            return LensProfile(
                prefs.getBoolean("lens_enabled", d.enabled),
                prefs.getFloat("lens_ipd", d.ipdMm),
                prefs.getFloat("lens_screen", d.screenToLensMm),
                prefs.getFloat("lens_fov", d.fovDeg),
                prefs.getFloat("lens_k1", d.k1),
                prefs.getFloat("lens_k2", d.k2),
                prefs.getBoolean("lens_centered", d.centered))
        }
    }
}
