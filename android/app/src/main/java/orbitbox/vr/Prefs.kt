/* (C)2026 */
package orbitbox.vr

import android.content.Context
import android.content.SharedPreferences

/** Everything the app remembers. Lenses are in LensProfile and the sensor in GyroCalibration. */
object Prefs {
    const val SMOOTH = "smooth" // "0", "1", "2": HeadOrientationFilter::setLevels
    const val DRIFT = "drift"
    const val POSTURE = "posture" // "seated", "standing"
    const val TRACKER = "tracker" // "orbitbox", "cardboard"
    const val QUALITY = "quality" // "0", "1", "2"
    const val BRIGHTNESS = "max_brightness"
    const val VIBRATE = "vibrate"
    const val RECORD = "diagnostics"
    const val THEME = "theme" // "system", "dark", "light"
    const val CRASH_SEEN = "crash_seen"
    private const val PC_NOW = "pc_now"
    private const val PC_HISTORY = "pc_history"
    private const val SESSION = "last_session"

    private val defaults =
        mapOf(
            SMOOTH to "0",
            DRIFT to "1",
            POSTURE to "seated",
            TRACKER to "orbitbox",
            QUALITY to "1",
            THEME to "system")

    @JvmStatic
    fun of(context: Context): SharedPreferences =
        context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    @JvmStatic
    fun text(prefs: SharedPreferences, key: String): String =
        prefs.getString(key, null) ?: defaults[key].orEmpty()

    /** Size of the image asked from the PC, relative to the screen. */
    @JvmStatic
    fun viewScale(prefs: SharedPreferences): Float =
        when (text(prefs, QUALITY)) {
            "0" -> 0.75f
            "2" -> 1.25f
            else -> 1f
        }

    /** Back to the original, without forgetting computers or the sensor's calibration. */
    fun reset(prefs: SharedPreferences) {
        val edit = prefs.edit()
        (defaults.keys + listOf(BRIGHTNESS, VIBRATE, RECORD)).forEach { edit.remove(it) }
        edit.apply()
        LensProfile().save(prefs)
    }

    /** A computer that has sent its image to this phone. */
    data class Pc(val name: String, val cable: Boolean, val time: Long) {
        override fun toString() = "$name|${if (cable) "usb" else "wifi"}|$time"

        companion object {
            fun parse(text: String): Pc? {
                val part = text.split("|")
                if (part.size != 3 || !isName(part[0])) return null
                return Pc(part[0], part[1] == "usb", part[2].toLongOrNull() ?: return null)
            }
        }
    }

    /** Names come from the network or from adb: only what Windows uses in one. */
    fun isName(text: String) = Regex("[A-Za-z0-9_-]{1,63}").matches(text)

    /** The computer about to be used, known before the image comes. */
    fun setPc(prefs: SharedPreferences, name: String, cable: Boolean) {
        if (isName(name)) prefs.edit().putString(PC_NOW, Pc(name, cable, 0).toString()).apply()
    }

    fun history(prefs: SharedPreferences): List<Pc> =
        prefs.getString(PC_HISTORY, "").orEmpty().lines().mapNotNull { Pc.parse(it) }

    fun remember(history: List<Pc>, pc: Pc): List<Pc> =
        (listOf(pc) + history.filter { it.name != pc.name }).take(8)

    fun forgetPcs(prefs: SharedPreferences) =
        prefs.edit().remove(PC_HISTORY).remove(PC_NOW).remove(SESSION).apply()

    /** The image has started to arrive. */
    @JvmStatic
    fun connected(prefs: SharedPreferences, now: Long) {
        val pc = Pc.parse(prefs.getString(PC_NOW, "").orEmpty()) ?: return
        val list = remember(history(prefs), pc.copy(time = now))
        prefs.edit().putString(PC_HISTORY, list.joinToString("\n")).apply()
    }

    class Session(val end: Long, val seconds: Int, val fps: Int, val delayMs: Int)

    @JvmStatic
    fun saveSession(prefs: SharedPreferences, end: Long, seconds: Int, fps: Int, delayMs: Int) =
        prefs.edit().putString(SESSION, "$end,$seconds,$fps,$delayMs").apply()

    fun lastSession(prefs: SharedPreferences): Session? {
        val part =
            prefs.getString(SESSION, "").orEmpty().split(",").mapNotNull { it.toLongOrNull() }
        if (part.size != 4) return null
        return Session(part[0], part[1].toInt(), part[2].toInt(), part[3].toInt())
    }
}
