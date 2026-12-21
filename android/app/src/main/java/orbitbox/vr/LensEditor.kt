/* (C)2026 */
package orbitbox.vr

import android.app.Activity
import android.view.WindowManager
import android.widget.LinearLayout
import androidx.appcompat.app.AlertDialog

/** Lens sliders: in the settings, and over the running VR image, which changes as they move. */
object LensEditor {
    private class Measure(
        val label: Int,
        val range: ClosedFloatingPointRange<Float>,
        val step: Float,
        val get: (LensProfile) -> Float,
        val set: (LensProfile, Float) -> LensProfile,
    )

    private val measures =
        listOf(
            Measure(R.string.lens_ipd, 50f..75f, 1f, { it.ipdMm }, { p, v -> p.copy(ipdMm = v) }),
            Measure(
                R.string.lens_screen,
                25f..70f,
                1f,
                { it.screenToLensMm },
                { p, v -> p.copy(screenToLensMm = v) }),
            Measure(R.string.lens_fov, 30f..60f, 1f, { it.fovDeg }, { p, v -> p.copy(fovDeg = v) }),
            Measure(R.string.lens_k1, 0f..1f, 0.01f, { it.k1 }, { p, v -> p.copy(k1 = v) }),
            Measure(R.string.lens_k2, 0f..1f, 0.01f, { it.k2 }, { p, v -> p.copy(k2 = v) }))

    /** Adds the controls to the page; returns what puts the standard measurements back. */
    fun add(page: Page, initial: LensProfile, onChange: (LensProfile) -> Unit): () -> Unit {
        var profile = initial
        val refresh = mutableListOf<() -> Unit>()
        fun change(next: LensProfile) {
            if (next == profile) return
            profile = next
            refresh.forEach { it() }
            onChange(profile)
        }

        page.switch(R.string.lens_custom, R.string.lens_custom_help, profile.enabled) {
            change(profile.copy(enabled = it))
        }
        for (m in measures) {
            val show = page.slider(m.label, m.range, m.step) { change(m.set(profile, it)) }
            refresh += { show(m.get(profile), profile.enabled) }
        }
        val center =
            page.switch(R.string.lens_center, R.string.lens_center_help, profile.centered) {
                change(profile.copy(centered = it))
            }
        refresh += {
            center.isEnabled = profile.enabled
            center.isChecked = profile.centered
        }
        refresh.forEach { it() }
        return { change(LensProfile(enabled = profile.enabled)) }
    }

    @JvmStatic
    fun show(activity: Activity, initial: LensProfile, onChange: (LensProfile) -> Unit) {
        val view = activity.layoutInflater.inflate(R.layout.dialog_lens, null)
        val reset = add(Page(view.findViewById<LinearLayout>(R.id.lens_rows)), initial, onChange)
        val dialog =
            AlertDialog.Builder(activity)
                .setView(view)
                .setNeutralButton(R.string.reset, null)
                .setPositiveButton(R.string.close, null)
                .show()
        // Set after show() so that it does not close the dialog.
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener { reset() }
        dialog.window?.clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND)
    }
}
