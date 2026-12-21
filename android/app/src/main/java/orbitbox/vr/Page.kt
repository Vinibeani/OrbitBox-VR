/* (C)2026 */
package orbitbox.vr

import android.content.Context
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.slider.Slider
import com.google.android.material.switchmaterial.SwitchMaterial

/** Adds titles, rows and controls to a column, so that every screen looks the same. */
class Page(private val column: LinearLayout) {
    private val context: Context = column.context
    private val density = context.resources.displayMetrics.density

    private fun dp(value: Int) = (value * density).toInt()

    fun <T : View> add(view: T, top: Int = 0, height: Int = WRAP_CONTENT): T {
        val size = if (height > 0) dp(height) else height
        column.addView(
            view, LinearLayout.LayoutParams(MATCH_PARENT, size).apply { topMargin = dp(top) })
        return view
    }

    fun text(text: CharSequence, size: Float = 15f, color: Int = R.color.text) =
        TextView(context).apply {
            this.text = text
            textSize = size
            setTextColor(ContextCompat.getColor(context, color))
        }

    private fun heading(text: CharSequence, size: Float) =
        text(text, size).apply {
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            ViewCompat.setAccessibilityHeading(this, true)
        }

    fun title(text: CharSequence) = add(heading(text, 26f))

    fun section(text: Int) = add(heading(context.getString(text), 18f), top = 32)

    fun note(text: CharSequence, top: Int = 6) = add(text(text, 14f, R.color.muted), top)

    fun button(text: Int, primary: Boolean = false, click: (MaterialButton) -> Unit) =
        MaterialButton(context).apply {
            setText(text)
            isAllCaps = false
            letterSpacing = 0f
            textSize = 15f
            cornerRadius = dp(10)
            minHeight = dp(if (primary) 56 else 48)
            stateListAnimator = null
            if (!primary) {
                setBackgroundColor(ContextCompat.getColor(context, R.color.raised))
                setTextColor(ContextCompat.getColor(context, R.color.text))
            }
            setOnClickListener { click(this) }
        }

    private fun line() =
        add(
            View(context).apply {
                setBackgroundColor(ContextCompat.getColor(context, R.color.line))
            },
            top = 14,
            height = 1)

    /** Name, explanation and, at the end of the line, a small view. Returns the explanation. */
    fun row(name: CharSequence, help: CharSequence?, end: View? = null): TextView {
        val words = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
        words.addView(text(name))
        val explanation = text(help ?: "", 14f, R.color.muted)
        if (help == null) explanation.visibility = View.GONE
        words.addView(explanation)
        val row = LinearLayout(context).apply { gravity = Gravity.CENTER_VERTICAL }
        row.addView(
            words, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(16) })
        if (end != null) row.addView(end)
        add(row, top = 14)
        line()
        return explanation
    }

    fun switch(name: Int, help: Int?, on: Boolean, change: (Boolean) -> Unit): SwitchMaterial {
        val switch = SwitchMaterial(context)
        switch.isChecked = on
        switch.contentDescription = context.getString(name)
        switch.setOnCheckedChangeListener { _, checked -> change(checked) }
        row(context.getString(name), help?.let { context.getString(it) }, switch)
        return switch
    }

    /** Values are what is stored; labels what is read. */
    fun choice(
        name: Int,
        help: Int?,
        labels: List<Int>,
        values: List<String>,
        current: String,
        change: (String) -> Unit
    ) {
        add(text(context.getString(name)), top = 14)
        if (help != null) add(text(context.getString(help), 14f, R.color.muted))
        val group = MaterialButtonToggleGroup(context)
        val ids =
            labels.map { label ->
                val inflater = LayoutInflater.from(context)
                val button = inflater.inflate(R.layout.segment, group, false) as MaterialButton
                button.id = View.generateViewId()
                button.setText(label)
                group.addView(button)
                button.id
            }
        group.isSingleSelection = true
        group.isSelectionRequired = true
        group.check(ids[values.indexOf(current).coerceAtLeast(0)])
        group.addOnButtonCheckedListener { _, id, checked ->
            if (checked) change(values[ids.indexOf(id)])
        }
        add(group, top = 6)
        line()
    }

    /** The label shows the value; returns what brings the slider to a value set elsewhere. */
    fun slider(
        label: Int,
        range: ClosedFloatingPointRange<Float>,
        step: Float,
        change: (Float) -> Unit
    ): (Float, Boolean) -> Unit {
        val name = add(text(""), top = 12)
        val slider = Slider(context)
        slider.valueFrom = range.start
        slider.valueTo = range.endInclusive
        slider.contentDescription = context.getString(label, range.start)
        slider.addOnChangeListener { _, value, byHand ->
            val rounded = Math.round(value / step) * step
            name.text = context.getString(label, rounded)
            if (byHand) change(rounded)
        }
        add(slider)
        return { value, enabled ->
            slider.value = value.coerceIn(range)
            name.text = context.getString(label, value)
            slider.isEnabled = enabled
        }
    }

    /** A dot in the color of the state. */
    fun dot(color: Int) =
        View(context).apply {
            background =
                GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    setColor(ContextCompat.getColor(context, color))
                }
            layoutParams = LinearLayout.LayoutParams(dp(10), dp(10))
        }
}
