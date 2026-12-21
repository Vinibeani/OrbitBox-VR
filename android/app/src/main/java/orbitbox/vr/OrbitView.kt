/* (C)2026 */
package orbitbox.vr

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.drawable.Drawable
import android.view.View
import androidx.core.content.ContextCompat
import androidx.core.graphics.PathParser

/** PC and phone on one ring around the viewer, as on the PC: the arc between them is the link. */
class OrbitView(context: Context) : View(context) {
    private val dp = resources.displayMetrics.density
    private val line =
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE
            strokeCap = Paint.Cap.ROUND
        }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val visor =
        PathParser.createPathFromPathData(
            "M42,39H66A9,9 0 0 1 75,48V63A9,9 0 0 1 66,72H63C58.5,72 58,65.5 54,65.5C50,65.5 " +
                "49.5,72 45,72H42A9,9 0 0 1 33,63V48A9,9 0 0 1 42,39Z")
    private val pc = icon(R.drawable.ic_pc)
    private val phone = icon(R.drawable.ic_phone)

    /** A PC is within reach, by cable or on the network. */
    var linked = false
        set(value) {
            field = value
            invalidate()
        }

    private fun icon(id: Int): Drawable = ContextCompat.getDrawable(context, id)!!.mutate()

    private fun color(id: Int) = ContextCompat.getColor(context, id)

    override fun onDraw(canvas: Canvas) {
        val cx = width / 2f
        val cy = height / 2f
        val body = 27 * dp
        val rx = minOf(cx - body - 4 * dp, 210 * dp)
        val ry = cy - 6 * dp
        line.strokeWidth = 3 * dp
        line.color = color(if (linked) R.color.accent else R.color.line)
        canvas.drawOval(RectF(cx - rx, cy - ry, cx + rx, cy + ry), line)

        val scale = minOf(1.9f * dp, ry / 34)
        canvas.save()
        canvas.translate(cx - 54 * scale, cy - 55.5f * scale)
        canvas.scale(scale, scale)
        fill.color = color(if (linked) R.color.text else R.color.track)
        canvas.drawPath(visor, fill)
        canvas.restore()

        body(canvas, pc, cx - rx, cy, body, linked)
        body(canvas, phone, cx + rx, cy, body, true)
    }

    private fun body(canvas: Canvas, icon: Drawable, x: Float, y: Float, r: Float, on: Boolean) {
        fill.color = color(R.color.raised)
        canvas.drawCircle(x, y, r, fill)
        line.strokeWidth = 2 * dp
        line.color = color(if (on) R.color.accent else R.color.line)
        canvas.drawCircle(x, y, r, line)
        val half = 12 * dp
        icon.setTint(color(if (on) R.color.text else R.color.muted))
        icon.setBounds(
            (x - half).toInt(), (y - half).toInt(), (x + half).toInt(), (y + half).toInt())
        icon.draw(canvas)
    }
}
