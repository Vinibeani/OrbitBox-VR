/* (C)2026 */
package orbitbox.vr

import java.nio.ByteBuffer
import java.nio.ByteOrder
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class OrbitBoxUnitTest {
    /** Minimal protobuf reader: field number to raw payload. */
    private fun fields(data: ByteArray): Map<Int, ByteArray> {
        val buffer = ByteBuffer.wrap(data)
        val out = mutableMapOf<Int, ByteArray>()
        while (buffer.hasRemaining()) {
            val tag = buffer.get().toInt()
            val size =
                when (tag and 7) {
                    0 -> 1
                    2 -> buffer.get().toInt()
                    5 -> 4
                    else -> error("wire type ${tag and 7}")
                }
            out[tag shr 3] = ByteArray(size).also { buffer.get(it) }
        }
        return out
    }

    private fun floats(data: ByteArray): FloatArray {
        val b = ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN).asFloatBuffer()
        return FloatArray(b.remaining()) { b.get() }
    }

    @Test
    fun lensProfileIsAValidDeviceParamsMessage() {
        val f = fields(LensProfile(ipdMm = 64f, k1 = 0.3f, k2 = 0.1f, centered = true).encode())
        assertEquals(setOf(1, 2, 3, 4, 5, 6, 7, 11), f.keys)
        assertEquals(0.042f, floats(f[3]!!)[0], 1e-6f)
        assertEquals(0.064f, floats(f[4]!!)[0], 1e-6f)
        assertArrayEquals(floatArrayOf(40f, 40f, 40f, 40f), floats(f[5]!!), 0f)
        assertArrayEquals(floatArrayOf(0.3f, 0.1f), floats(f[7]!!), 0f)
        assertEquals(1, f[11]!![0].toInt())
        assertNull("the QR profile is used unless enabled", LensProfile().deviceParams())
    }

    @Test
    fun calibrationMapsAxesAndRejectsMovement() {
        val still = List(100) { floatArrayOf(0.01f, -0.02f, 0.03f) }
        val bias = (GyroCalibration.evaluate(still) as GyroCalibration.Result.Ok).bias
        assertArrayEquals(floatArrayOf(0.02f, 0.01f, 0.03f), bias, 1e-6f)

        val shaken = List(100) { floatArrayOf(if (it % 2 == 0) 0.1f else -0.1f, 0f, 0f) }
        assertEquals(GyroCalibration.Result.Moved, GyroCalibration.evaluate(shaken))
        val turning = List(100) { floatArrayOf(0f, 0.5f, 0f) }
        assertEquals(GyroCalibration.Result.Moved, GyroCalibration.evaluate(turning))
        assertEquals(GyroCalibration.Result.NoData, GyroCalibration.evaluate(still.take(5)))
    }

    @Test
    fun diagnosticsSummaryUsesTheRightColumns() {
        val line = (1..DiagnosticsLog.HEADER.split(",").size).joinToString(",")
        val text = DiagnosticsLog.summary(line)
        assertTrue(text, text.startsWith("yaw 9 > 10  drift 8 "))
        assertTrue(text, text.contains("ms 22/23/24  25 Hz"))
    }

    @Test
    fun averagesUseTheRightColumns() {
        val line = (1..DiagnosticsLog.HEADER.split(",").size).joinToString(",")
        assertArrayEquals(floatArrayOf(20f, 22f), DiagnosticsLog.framesAndDelay(line), 0f)
    }

    @Test
    fun settingsFromThePcAreChecked() {
        assertEquals(
            mapOf("smooth" to "2", "ipd" to "64.5", "lens" to "1"),
            PcReceiver.parse("smooth:2,ipd:64.5,lens:1,ipd2:1,fov:500,k1:NaN,drift:9,posture:,x"))
        assertEquals(emptyMap<String, String>(), PcReceiver.parse(""))
    }

    @Test
    fun onlyOurBeaconNamesAPc() {
        assertEquals("SALA-PC", PcFinder.parse("OrbitBoxVR 1 SALA-PC"))
        assertNull(PcFinder.parse("SALA-PC"))
        assertNull(PcFinder.parse("OrbitBoxVR 1 "))
        assertNull(PcFinder.parse("OrbitBoxVR 1 a|usb|1"))
    }

    @Test
    fun historyKeepsTheLatestOfEachPc() {
        val old = (1..8).map { Prefs.Pc("PC$it", false, it.toLong()) }
        val list = Prefs.remember(old, Prefs.Pc("PC3", true, 99))
        assertEquals(8, list.size)
        assertEquals(Prefs.Pc("PC3", true, 99), list[0])
        assertEquals(1, list.count { it.name == "PC3" })
        assertEquals(8, Prefs.remember(list, Prefs.Pc("NOVO", true, 100)).size)
        assertEquals(list[0], Prefs.Pc.parse(list[0].toString()))
        assertNull(Prefs.Pc.parse("PC3|usb"))
    }
}
