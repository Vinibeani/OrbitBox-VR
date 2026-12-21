/* (C)2026 */
package orbitbox.vr

import android.app.Application
import android.content.Context
import android.util.Log
import androidx.appcompat.app.AppCompatDelegate
import java.io.File

/** Keeps crash reports on the phone. Nothing is ever sent: the user exports them if they want. */
class OrbitBoxApp : Application() {
    override fun onCreate() {
        super.onCreate()
        applyTheme(this)
        val system = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            runCatching {
                crashFile(this)
                    .writeText(
                        "OrbitBox VR ${BuildConfig.VERSION_NAME}\nthread ${thread.name}\n" +
                            Log.getStackTraceString(error))
            }
            system?.uncaughtException(thread, error)
        }
    }

    companion object {
        fun applyTheme(context: Context) =
            AppCompatDelegate.setDefaultNightMode(
                when (Prefs.text(Prefs.of(context), Prefs.THEME)) {
                    "dark" -> AppCompatDelegate.MODE_NIGHT_YES
                    "light" -> AppCompatDelegate.MODE_NIGHT_NO
                    else -> AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM
                })

        fun crashFile(context: Context) = File(context.filesDir, "last-crash.txt")
    }
}
