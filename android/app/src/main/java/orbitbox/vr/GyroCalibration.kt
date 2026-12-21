/* (C)2026 */
package orbitbox.vr

import android.content.Context
import android.content.SharedPreferences
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.Handler
import android.os.Looper
import kotlin.math.abs
import kotlin.math.sqrt

/** Averages the uncalibrated gyroscope for three seconds while the phone lies still. */
class GyroCalibration(context: Context, private val done: (Result) -> Unit) : SensorEventListener {
    sealed class Result {
        /** Bias in rad/s, in the head axes of HeadSensorSource::toHead. */
        class Ok(val bias: FloatArray) : Result()

        object Moved : Result()

        object NoData : Result()

        object NotNeeded : Result()
    }

    private val manager = context.getSystemService(SensorManager::class.java)
    private val samples = mutableListOf<FloatArray>()

    fun start() {
        val sensor = manager.getDefaultSensor(Sensor.TYPE_GYROSCOPE_UNCALIBRATED)
        if (sensor == null) {
            val calibrated = manager.getDefaultSensor(Sensor.TYPE_GYROSCOPE) != null
            done(if (calibrated) Result.NotNeeded else Result.NoData)
            return
        }
        manager.registerListener(this, sensor, SensorManager.SENSOR_DELAY_GAME)
        val finish = Runnable {
            manager.unregisterListener(this)
            done(evaluate(samples))
        }
        Handler(Looper.getMainLooper()).postDelayed(finish, 3000)
    }

    override fun onSensorChanged(event: SensorEvent) {
        samples += event.values.copyOf(3)
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit

    companion object {
        private const val MAX_DEVIATION = 0.02f // rad/s; a phone on a table stays well below
        private const val MAX_BIAS = 0.2f // rad/s; more than this is a steady turn, not a bias

        fun evaluate(samples: List<FloatArray>): Result {
            if (samples.size < 30) return Result.NoData
            val mean = FloatArray(3) { axis -> samples.map { it[axis] }.average().toFloat() }
            for (axis in 0..2) {
                val variance =
                    samples.map { (it[axis] - mean[axis]) * (it[axis] - mean[axis]) }.average()
                if (sqrt(variance) > MAX_DEVIATION || abs(mean[axis]) > MAX_BIAS)
                    return Result.Moved
            }
            return Result.Ok(floatArrayOf(-mean[1], mean[0], mean[2]))
        }

        @JvmStatic
        fun save(prefs: SharedPreferences, bias: FloatArray) =
            prefs.edit().putString("gyro_bias", bias.joinToString(",")).apply()

        @JvmStatic
        fun load(prefs: SharedPreferences): FloatArray? =
            prefs
                .getString("gyro_bias", null)
                ?.split(",")
                ?.mapNotNull { it.toFloatOrNull() }
                ?.takeIf { it.size == 3 }
                ?.toFloatArray()
    }
}
