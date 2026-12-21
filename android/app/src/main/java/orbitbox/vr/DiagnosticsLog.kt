/* (C)2026 */
package orbitbox.vr

import android.app.ActivityManager
import android.content.Context
import android.content.Intent
import android.os.Build
import androidx.core.content.FileProvider
import java.io.File
import java.io.Writer
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** One CSV per VR session, kept on the phone. Used from the UI thread only. */
class DiagnosticsLog(context: Context) {
    private val writer: Writer

    init {
        val dir = directory(context).apply { mkdirs() }
        val old = dir.listFiles().orEmpty().sortedByDescending { it.lastModified() }
        old.drop(KEEP - 1).forEach { it.delete() }
        val name = SimpleDateFormat("yyyyMMdd-HHmmss", Locale.US).format(Date())
        writer = File(dir, "session-$name.csv").bufferedWriter()
        writer.write("epochMs,$HEADER\n")
    }

    fun add(line: String) {
        writer.write("${System.currentTimeMillis()},$line\n")
        writer.flush()
    }

    fun close() = writer.close()

    companion object {
        private const val KEEP = 10

        /** Columns of VrActivity.diagnosticsNative(). */
        const val HEADER =
            "sensorStatus,gyroSamples,still,biasReady,biasXdps,biasYdps,biasZdps,driftDegPerMin," +
                "rawYaw,correctedYaw,rawX,rawY,rawZ,rawW,corrX,corrY,corrZ,corrW,recenters," +
                "freshFrames,repeatedFrames,ageP50ms,ageP95ms,ageP99ms,displayHz"

        private fun directory(context: Context) = File(context.filesDir, "diagnostics")

        /** New frames of the last second and their typical delay in ms, from one CSV line. */
        @JvmStatic
        fun framesAndDelay(line: String): FloatArray {
            val v = HEADER.split(",").zip(line.split(",")).toMap()
            return floatArrayOf(
                v.getValue("freshFrames").toFloat(), v.getValue("ageP50ms").toFloat())
        }

        /** Short text for the overlay, from one CSV line. */
        @JvmStatic
        fun summary(line: String): String {
            val v = HEADER.split(",").zip(line.split(",")).toMap()
            return "yaw ${v["rawYaw"]} > ${v["correctedYaw"]}  " +
                "drift ${v["driftDegPerMin"]} °/min\n" +
                "fps ${v["freshFrames"]}+${v["repeatedFrames"]}  " +
                "ms ${v["ageP50ms"]}/${v["ageP95ms"]}/${v["ageP99ms"]}  ${v["displayHz"]} Hz\n" +
                "bias ${v["biasXdps"]} ${v["biasYdps"]} ${v["biasZdps"]} °/s  " +
                "sensor ${v["sensorStatus"]}"
        }

        /** Builds a zip with sessions, crash report and this app's own log, and opens "share". */
        fun share(context: Context) {
            val zip = File(context.cacheDir, "export/orbitbox-diagnostics.zip")
            zip.parentFile?.mkdirs()
            ZipOutputStream(zip.outputStream()).use { out ->
                fun entry(name: String, data: ByteArray) {
                    out.putNextEntry(ZipEntry(name))
                    out.write(data)
                    out.closeEntry()
                }
                val device =
                    "OrbitBox VR ${BuildConfig.VERSION_NAME}\n${Build.MANUFACTURER} ${Build.MODEL}\n" +
                        "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})\n" +
                        exitReasons(context)
                entry("device.txt", device.toByteArray())
                val crash = OrbitBoxApp.crashFile(context)
                (directory(context).listFiles().orEmpty().toList() + crash)
                    .filter { it.exists() }
                    .forEach { entry(it.name, it.readBytes()) }
                // Without READ_LOGS Android returns only the lines written by this app.
                val log = runCatching {
                    val command = ProcessBuilder("logcat", "-d", "-t", "5000")
                    command.redirectErrorStream(true).start().inputStream.use { it.readBytes() }
                }
                log.onSuccess { entry("logcat.txt", it) }
            }
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.provider", zip)
            val send =
                Intent(Intent.ACTION_SEND)
                    .setType("application/zip")
                    .putExtra(Intent.EXTRA_STREAM, uri)
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            context.startActivity(Intent.createChooser(send, context.getString(R.string.export)))
        }

        /** Native crashes do not reach the Java handler; Android 11+ remembers them. */
        private fun exitReasons(context: Context): String {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) return ""
            val manager = context.getSystemService(ActivityManager::class.java)
            return manager.getHistoricalProcessExitReasons(null, 0, 5).joinToString("\n") {
                "exit ${Date(it.timestamp)}: reason ${it.reason}, status ${it.status}, " +
                    "${it.description}"
            }
        }
    }
}
