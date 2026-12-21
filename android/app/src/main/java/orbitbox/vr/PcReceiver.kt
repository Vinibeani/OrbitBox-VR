/* (C)2026 */
package orbitbox.vr

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.os.Build

/**
 * Lets OrbitBox VR on the PC read and change this app's settings over the cable: `adb shell am
 * broadcast -n orbitbox.vr/.PcReceiver --es cmd get|set|calibrate`. Only holders of DUMP, such as
 * the adb shell, may send it. The answer is the broadcast's result: every setting as
 * "key:value,key:value".
 */
class PcReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val prefs = Prefs.of(context)
        when (intent.getStringExtra("cmd")) {
            "set" -> write(prefs, parse(intent.getStringExtra("values").orEmpty()))
            "calibrate" -> {
                val pending = goAsync()
                GyroCalibration(context.applicationContext) { result ->
                        if (result is GyroCalibration.Result.Ok)
                            GyroCalibration.save(prefs, result.bias)
                        val name =
                            when (result) {
                                is GyroCalibration.Result.Ok -> "ok"
                                GyroCalibration.Result.Moved -> "moved"
                                GyroCalibration.Result.NotNeeded -> "unneeded"
                                GyroCalibration.Result.NoData -> "nodata"
                            }
                        pending.setResult(1, read(prefs) + ",calibration:$name", null)
                        pending.finish()
                    }
                    .start()
                return
            }
        }
        setResult(1, read(prefs), null)
    }

    private fun read(prefs: SharedPreferences): String {
        val lens = LensProfile.load(prefs)
        val values =
            linkedMapOf(
                "name" to Build.MODEL.replace(Regex("[^A-Za-z0-9-]+"), "_"),
                "lens" to flag(lens.enabled),
                "ipd" to lens.ipdMm,
                "screen" to lens.screenToLensMm,
                "fov" to lens.fovDeg,
                "k1" to lens.k1,
                "k2" to lens.k2,
                "centered" to flag(lens.centered),
                "gyro" to flag(GyroCalibration.load(prefs) != null))
        for (key in choices.keys) values[key] = Prefs.text(prefs, key)
        return values.map { "${it.key}:${it.value}" }.joinToString(",")
    }

    private fun write(prefs: SharedPreferences, values: Map<String, String>) {
        if ("reset" in values) Prefs.reset(prefs)
        val old = LensProfile.load(prefs)
        fun number(key: String, default: Float) = values[key]?.toFloat() ?: default
        val lens =
            LensProfile(
                values["lens"]?.equals("1") ?: old.enabled,
                number("ipd", old.ipdMm),
                number("screen", old.screenToLensMm),
                number("fov", old.fovDeg),
                number("k1", old.k1),
                number("k2", old.k2),
                values["centered"]?.equals("1") ?: old.centered)
        if (lens != old) lens.save(prefs)
        val edit = prefs.edit()
        values.filterKeys { it in choices }.forEach { edit.putString(it.key, it.value) }
        edit.apply()
    }

    companion object {
        private val choices =
            mapOf(
                Prefs.SMOOTH to setOf("0", "1", "2"),
                Prefs.DRIFT to setOf("0", "1", "2"),
                Prefs.POSTURE to setOf("seated", "standing"))
        private val numbers =
            mapOf(
                "ipd" to 50f..75f,
                "screen" to 25f..70f,
                "fov" to 30f..60f,
                "k1" to 0f..1f,
                "k2" to 0f..1f)
        private val flags = setOf("lens", "centered", "reset")

        private fun flag(on: Boolean) = if (on) "1" else "0"

        /** What is unknown or out of range is left out. */
        fun parse(text: String): Map<String, String> =
            text
                .split(",")
                .map { it.split(":") }
                .filter { it.size == 2 && isValid(it[0], it[1]) }
                .associate { it[0] to it[1] }

        private fun isValid(key: String, value: String): Boolean =
            when (key) {
                in choices -> value in choices.getValue(key)
                in numbers -> value.toFloatOrNull()?.let { it in numbers.getValue(key) } == true
                in flags -> value == "0" || value == "1"
                else -> false
            }
    }
}
