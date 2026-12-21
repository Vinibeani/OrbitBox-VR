/* (C)2023-2026 */
package orbitbox.vr

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.res.Configuration
import android.hardware.Sensor
import android.hardware.SensorManager
import android.media.MediaCodecList
import android.net.wifi.WifiManager
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.text.format.DateUtils
import android.view.Gravity
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import com.google.android.material.bottomnavigation.BottomNavigationView
import com.google.android.material.button.MaterialButton
import java.net.Inet4Address
import java.net.NetworkInterface

/** Home, settings and diagnostics. The PC starts it with the extra "vr" to go straight to VR. */
class HomeActivity : AppCompatActivity() {
    private val prefs by lazy { Prefs.of(this) }
    private val finder by lazy { PcFinder(this) { if (it != pcOnWifi) found(it) } }
    private lateinit var column: LinearLayout
    private lateinit var nav: BottomNavigationView

    private var usbData = false
    private var pcOnWifi: String? = null
    private var calibrationText: TextView? = null

    private val usbReceiver =
        object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                val data =
                    intent.getBooleanExtra("connected", false) &&
                        intent.getBooleanExtra("configured", false)
                if (data == usbData) return
                usbData = data
                if (nav.selectedItemId != R.id.nav_settings) open(nav.selectedItemId)
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (startedByPc(intent)) return
        setContentView(R.layout.activity_home)
        column = findViewById(R.id.page)
        nav = findViewById(R.id.nav)
        // Lines of text stay readable on tablets and in landscape.
        val widest = (640 * resources.displayMetrics.density).toInt()
        column.layoutParams.width = minOf(resources.displayMetrics.widthPixels, widest)
        nav.setOnItemSelectedListener {
            open(it.itemId)
            true
        }
        if (savedInstanceState == null) reportLastCrash()
    }

    /** With this screen already open, the PC's command arrives here instead of in onCreate(). */
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        startedByPc(intent)
    }

    private fun startedByPc(intent: Intent): Boolean {
        if (!intent.getBooleanExtra("vr", false)) return false
        intent.getStringExtra("pc")?.let { Prefs.setPc(prefs, it, true) }
        enterVr()
        return true
    }

    // The streamer looks at OrbitBox VR's first activity record to see if the app is running, so
    // this screen must not stay below the VR one.
    private fun enterVr() {
        startActivity(Intent(this, VrActivity::class.java))
        finish()
    }

    override fun onStart() {
        super.onStart()
        if (isFinishing) return
        // Sticky system broadcast, not in the public API: without it the status is "no data".
        ContextCompat.registerReceiver(
            this,
            usbReceiver,
            IntentFilter("android.hardware.usb.action.USB_STATE"),
            ContextCompat.RECEIVER_EXPORTED)
        finder.start()
        open(nav.selectedItemId) // also shows what was changed outside, such as USB debugging
    }

    override fun onStop() {
        super.onStop()
        runCatching { unregisterReceiver(usbReceiver) } // not registered on the way straight to VR
        finder.stop()
    }

    private fun found(name: String) {
        pcOnWifi = name
        if (nav.selectedItemId != R.id.nav_settings) open(nav.selectedItemId)
    }

    private fun open(id: Int) {
        column.removeAllViews()
        calibrationText = null
        val page = Page(column)
        when (id) {
            R.id.nav_settings -> settings(page)
            R.id.nav_diagnostics -> diagnostics(page)
            else -> home(page)
        }
        if (column.tag != id) findViewById<ScrollView>(R.id.scroll).scrollTo(0, 0)
        column.tag = id
    }

    private val debugging
        get() = Settings.Global.getInt(contentResolver, Settings.Global.ADB_ENABLED, 0) == 1

    private fun home(page: Page) {
        val cable = usbData && debugging
        val pc = if (cable) null else pcOnWifi
        val ready = cable || pc != null

        val brand = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
        val mark = ImageView(this).apply { setImageResource(R.drawable.ic_mark_wide) }
        val size = (44 * resources.displayMetrics.density).toInt()
        brand.addView(mark, LinearLayout.LayoutParams(size, size * 40 / 62))
        brand.addView(page.text("OrbitBox VR", 17f).apply { setPadding(size / 4, 0, 0, 0) })
        page.add(brand)

        val title =
            page.title(
                when {
                    cable -> getString(R.string.ready_cable)
                    pc != null -> getString(R.string.ready_wifi, pc)
                    else -> getString(R.string.searching_pc)
                })
        (title.layoutParams as LinearLayout.LayoutParams).topMargin = size / 2
        page.note(
            getString(
                when {
                    cable -> R.string.ready_cable_help
                    pc != null -> R.string.ready_wifi_help
                    usbData -> R.string.status_usb_no_debugging
                    else -> R.string.searching_pc_help
                }))
        val orbit = OrbitView(this).apply { linked = ready }
        val enter =
            page.button(R.string.enter_vr, primary = true) {
                if (pc != null) Prefs.setPc(prefs, pc, false)
                enterVr()
            }
        // Lying down there is no height for both: the button goes first.
        if (resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE) {
            page.add(enter, top = 20)
            page.add(orbit, top = 20, height = 130)
        } else {
            page.add(orbit, top = 20, height = 190)
            page.add(enter, top = 24)
        }
        if (usbData && !debugging)
            page.add(page.button(R.string.developer_options) { openDeveloperOptions() }, top = 8)

        page.section(R.string.connection)
        page.row(
            getString(R.string.cable),
            getString(
                when {
                    cable -> R.string.status_usb_ready
                    usbData -> R.string.status_usb_no_debugging
                    else -> R.string.status_usb_no_cable
                }),
            page.dot(if (cable) R.color.good else R.color.track))
        val address = wifiAddress()
        page.row(
            "Wi-Fi",
            if (address != null) getString(R.string.status_wifi, address)
            else getString(R.string.status_no_wifi),
            page.dot(if (pcOnWifi != null) R.color.good else R.color.track))

        val history = Prefs.history(prefs)
        if (history.isEmpty()) return
        page.section(R.string.computers)
        history.forEachIndexed { i, known ->
            val way = getString(if (known.cable) R.string.by_cable else R.string.by_wifi)
            val time =
                DateUtils.getRelativeDateTimeString(
                    this, known.time, DateUtils.MINUTE_IN_MILLIS, DateUtils.WEEK_IN_MILLIS, 0)
            val session = if (i == 0) Prefs.lastSession(prefs) else null
            val details =
                if (session == null) ""
                else
                    "\n" +
                        getString(
                            R.string.last_session,
                            DateUtils.formatElapsedTime(session.seconds.toLong()),
                            session.fps,
                            session.delayMs)
            page.row(known.name, "$way, $time$details")
        }
        val forget =
            page.button(R.string.forget_computers) {
                Prefs.forgetPcs(prefs)
                open(R.id.nav_home)
            }
        page.add(forget, top = 14)
    }

    private fun openDeveloperOptions() {
        runCatching { startActivity(Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS)) }
    }

    private fun wifiAddress(): String? {
        val interfaces =
            runCatching { NetworkInterface.getNetworkInterfaces().toList() }.getOrNull()
        return interfaces
            .orEmpty()
            .filter { it.name.startsWith("wlan") }
            .flatMap { it.inetAddresses.toList() }
            .firstOrNull { it is Inet4Address }
            ?.hostAddress
    }

    private fun settings(page: Page) {
        fun choice(name: Int, help: Int?, key: String, vararg options: Pair<String, Int>) =
            page.choice(
                name,
                help,
                options.map { it.second },
                options.map { it.first },
                Prefs.text(prefs, key)) {
                    prefs.edit().putString(key, it).apply()
                    if (key == Prefs.THEME) OrbitBoxApp.applyTheme(this)
                }
        fun switch(name: Int, help: Int?, key: String) =
            page.switch(name, help, prefs.getBoolean(key, true)) {
                prefs.edit().putBoolean(key, it).apply()
            }

        page.title(getString(R.string.settings))

        page.section(R.string.image)
        choice(
            R.string.quality,
            R.string.quality_help,
            Prefs.QUALITY,
            "0" to R.string.quality_light,
            "1" to R.string.quality_normal,
            "2" to R.string.quality_sharp)
        switch(R.string.brightness, null, Prefs.BRIGHTNESS)

        page.section(R.string.tracking)
        val calibrated = GyroCalibration.load(prefs) != null
        calibrationText =
            page.row(
                getString(R.string.sensor),
                getString(if (calibrated) R.string.calibrated else R.string.calibrate_help))
        page.add(page.button(R.string.calibrate) { calibrate(it) }, top = 14)
        choice(
            R.string.smoothing,
            R.string.smoothing_help,
            Prefs.SMOOTH,
            "0" to R.string.off,
            "1" to R.string.light,
            "2" to R.string.strong)
        choice(
            R.string.drift,
            R.string.drift_help,
            Prefs.DRIFT,
            "0" to R.string.off,
            "1" to R.string.normal,
            "2" to R.string.strong)
        choice(
            R.string.posture,
            R.string.posture_help,
            Prefs.POSTURE,
            "seated" to R.string.seated,
            "standing" to R.string.standing)
        choice(
            R.string.tracker,
            R.string.tracker_help,
            Prefs.TRACKER,
            "orbitbox" to R.string.tracker_own,
            "cardboard" to R.string.tracker_cardboard)
        switch(R.string.vibrate, null, Prefs.VIBRATE)

        page.section(R.string.lenses)
        page.note(getString(R.string.lenses_help))
        val reset = LensEditor.add(page, LensProfile.load(prefs)) { it.save(prefs) }
        page.add(page.button(R.string.reset_lenses) { reset() }, top = 14)

        page.section(R.string.app)
        choice(
            R.string.theme,
            null,
            Prefs.THEME,
            "system" to R.string.theme_system,
            "dark" to R.string.theme_dark,
            "light" to R.string.theme_light)
        page.add(page.button(R.string.reset_all) { askReset() }, top = 14)
    }

    private fun askReset() {
        AlertDialog.Builder(this)
            .setMessage(R.string.reset_all_question)
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.reset) { _, _ ->
                Prefs.reset(prefs)
                OrbitBoxApp.applyTheme(this)
                open(R.id.nav_settings)
            }
            .show()
    }

    private fun calibrate(button: MaterialButton) {
        button.isEnabled = false
        calibrationText?.setText(R.string.calibrate_hold)
        val calibration =
            GyroCalibration(this) { result ->
                button.isEnabled = true
                if (result is GyroCalibration.Result.Ok) GyroCalibration.save(prefs, result.bias)
                calibrationText?.setText(
                    when (result) {
                        is GyroCalibration.Result.Ok -> R.string.calibrated
                        GyroCalibration.Result.Moved -> R.string.calibrate_moved
                        GyroCalibration.Result.NoData -> R.string.calibrate_no_sensor
                        GyroCalibration.Result.NotNeeded -> R.string.calibrate_not_needed
                    })
            }
        calibration.start()
    }

    private fun diagnostics(page: Page) {
        fun check(name: Int, ok: Boolean, good: String, bad: Int) =
            page.row(
                getString(name),
                if (ok) good else getString(bad),
                page.dot(if (ok) R.color.good else R.color.bad))

        page.title(getString(R.string.diagnostics))
        page.note(getString(R.string.diagnostics_help))

        page.section(R.string.connection)
        check(
            R.string.cable,
            usbData,
            getString(R.string.check_cable_ok),
            R.string.status_usb_no_cable)
        check(
            R.string.check_debugging,
            debugging,
            getString(R.string.check_debugging_ok),
            R.string.check_debugging_off)
        val address = wifiAddress()
        check(
            R.string.check_wifi,
            address != null,
            listOfNotNull(address, wifiSpeed()).joinToString(", "),
            R.string.status_no_wifi)
        check(R.string.check_pc, pcOnWifi != null, pcOnWifi.orEmpty(), R.string.check_pc_missing)

        page.section(R.string.phone)
        val sensors = getSystemService(SensorManager::class.java)
        check(
            R.string.sensor,
            sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE) != null,
            getString(
                if (GyroCalibration.load(prefs) != null) R.string.calibrated
                else R.string.check_sensor_uncalibrated),
            R.string.calibrate_no_sensor)
        check(
            R.string.check_decoder,
            decodes("video/avc"),
            if (decodes("video/hevc")) "H.264, HEVC" else "H.264",
            R.string.check_decoder_missing)
        check(
            R.string.check_battery,
            !getSystemService(PowerManager::class.java).isPowerSaveMode,
            getString(R.string.check_battery_ok),
            R.string.check_battery_saver)

        page.section(R.string.records)
        page.switch(R.string.record, R.string.record_help, prefs.getBoolean(Prefs.RECORD, false)) {
            prefs.edit().putBoolean(Prefs.RECORD, it).apply()
        }
        page.add(page.button(R.string.export) { DiagnosticsLog.share(this) }, top = 14)

        page.section(R.string.about)
        page.row("OrbitBox VR ${BuildConfig.VERSION_NAME}", getString(R.string.credits))
    }

    private fun decodes(type: String) =
        MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.any { codec ->
            !codec.isEncoder && codec.supportedTypes.any { it.equals(type, true) }
        }

    @Suppress("DEPRECATION") // the replacement needs the location permission
    private fun wifiSpeed(): String? {
        val info = applicationContext.getSystemService(WifiManager::class.java).connectionInfo
        if (info == null || info.linkSpeed <= 0) return null
        val band = if (info.frequency >= 5925) "6" else if (info.frequency >= 4900) "5" else "2.4"
        return "$band GHz, ${info.linkSpeed} Mbit/s"
    }

    private fun reportLastCrash() {
        val crash = OrbitBoxApp.crashFile(this)
        if (!crash.exists() || prefs.getLong(Prefs.CRASH_SEEN, 0) == crash.lastModified()) return
        prefs.edit().putLong(Prefs.CRASH_SEEN, crash.lastModified()).apply()
        AlertDialog.Builder(this)
            .setMessage(R.string.crash_found)
            .setPositiveButton(android.R.string.ok, null)
            .show()
    }
}
