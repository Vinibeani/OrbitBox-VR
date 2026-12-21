/* (C)2026 */
package orbitbox.vr

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Handler
import android.os.Looper
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import kotlin.concurrent.thread

/**
 * Hears the PCs on this network that say they have OrbitBox VR open (Engine.Announce on the PC).
 * Only listens; the connection itself is made by ALVR, which asks the PC's user first.
 */
class PcFinder(context: Context, private val found: (String) -> Unit) {
    private val lock =
        context.applicationContext
            .getSystemService(WifiManager::class.java)
            .createMulticastLock("OrbitBoxVR")
    private val main = Handler(Looper.getMainLooper())
    private var socket: DatagramSocket? = null

    fun start() {
        val mine =
            try {
                DatagramSocket(null).apply {
                    reuseAddress = true
                    bind(InetSocketAddress(PORT))
                }
            } catch (_: IOException) {
                return // the port is taken; the app works without the name of the PC
            }
        socket = mine
        lock.acquire()
        thread(name = "pc-finder") {
            val packet = DatagramPacket(ByteArray(128), 128)
            try {
                while (true) {
                    packet.length = 128
                    mine.receive(packet)
                    val text = String(packet.data, 0, packet.length, Charsets.US_ASCII)
                    parse(text)?.let { name -> main.post { if (socket === mine) found(name) } }
                }
            } catch (_: IOException) {} // closed by stop()
        }
    }

    fun stop() {
        socket?.close() ?: return
        socket = null
        lock.release()
    }

    companion object {
        private const val PORT = 9950

        fun parse(text: String): String? =
            text.removePrefix("OrbitBoxVR 1 ").takeIf { it != text && Prefs.isName(it) }
    }
}
