/* (C)2023 */
package orbitbox.vr;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.hardware.display.DisplayManager;
import android.media.MediaCodecInfo;
import android.media.MediaCodecList;
import android.opengl.GLSurfaceView;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.util.Log;
import android.view.Display;
import android.view.Surface;
import android.view.View;
import android.view.WindowManager;
import android.widget.PopupMenu;
import android.widget.TextView;
import android.widget.Toast;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;
import java.util.TreeSet;
import javax.microedition.khronos.egl.EGLConfig;
import javax.microedition.khronos.opengles.GL10;
import kotlin.Unit;

/** VR screen: owns the native client, the GL surface and the recenter entry points. */
public class VrActivity extends AppCompatActivity {
    static {
        System.loadLibrary("orbitbox");
    }

    private static final String TAG = "OrbitBox";

    // Values of orbitbox::RecenterMode.
    private static final int RECENTER_YAW = 1;
    private static final int RECENTER_FULL = 2;

    private static final float STANDING_HEAD_HEIGHT = 1.5f;
    private static final int CONTROLS_MS = 3000;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private GLSurfaceView glView;
    private TextView diagnosticsView;
    private View controls;
    private SharedPreferences prefs;
    private DiagnosticsLog diagnosticsLog;
    private boolean nativeReady;

    // Sums of the running stream, for the summary on the home screen.
    private boolean streaming;
    private int streamSeconds;
    private float streamFrames;
    private float streamDelayMs;

    /** Settings changed by the PC over the cable or in the lens dialog take effect at once. */
    private final SharedPreferences.OnSharedPreferenceChangeListener settingsListener =
            (changed, key) -> {
                setLensNative(LensProfile.load(changed).deviceParams());
                applyTracking();
            };

    private final Runnable hideControls = () -> controls.setVisibility(View.GONE);

    /**
     * Sent by the PC over USB: {@code adb shell am broadcast -a orbitbox.vr.RECENTER}. The answer
     * travels back as the broadcast result. Only holders of DUMP, such as the adb shell, may send
     * it.
     */
    private final BroadcastReceiver recenterReceiver =
            new BroadcastReceiver() {
                @Override
                public void onReceive(Context context, Intent intent) {
                    boolean ok = recenterNative(intent.getIntExtra("mode", RECENTER_YAW));
                    if (isOrderedBroadcast())
                        setResult(ok ? 1 : 2, intent.getStringExtra("id"), null);
                    onRecentered(ok);
                }
            };

    private final DisplayManager.DisplayListener displayListener =
            new DisplayManager.DisplayListener() {
                @Override
                public void onDisplayChanged(int displayId) {
                    updateDisplay();
                }

                @Override
                public void onDisplayAdded(int displayId) {}

                @Override
                public void onDisplayRemoved(int displayId) {}
            };

    private final Runnable diagnosticsTick =
            new Runnable() {
                @Override
                public void run() {
                    String line = diagnosticsNative();
                    if (diagnosticsLog != null) {
                        diagnosticsLog.add(line);
                        diagnosticsView.setText(DiagnosticsLog.summary(line));
                    }
                    if (streaming) {
                        float[] framesAndDelay = DiagnosticsLog.framesAndDelay(line);
                        streamSeconds++;
                        streamFrames += framesAndDelay[0];
                        streamDelayMs += framesAndDelay[1];
                    }
                    handler.postDelayed(this, 1000);
                }
            };

    @Override
    public void onCreate(Bundle savedInstance) {
        super.onCreate(savedInstance);
        prefs = Prefs.of(this);

        WindowManager.LayoutParams layout = getWindow().getAttributes();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P)
            layout.layoutInDisplayCutoutMode =
                    WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        if (prefs.getBoolean(Prefs.BRIGHTNESS, true)) layout.screenBrightness = 1.f;
        getWindow().setAttributes(layout);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        Display.Mode mode = display().getMode();
        int width = Math.max(mode.getPhysicalWidth(), mode.getPhysicalHeight());
        int height = Math.min(mode.getPhysicalWidth(), mode.getPhysicalHeight());
        float scale = Prefs.viewScale(prefs);
        initializeNative(
                Math.round(width / 2 * scale),
                Math.round(height * scale),
                supportedRefreshRates(),
                hasHardwareAv1Decoder(),
                getResources().getStringArray(R.array.hud_texts));
        nativeReady = true;

        setContentView(R.layout.activity_vr);
        diagnosticsView = findViewById(R.id.diagnostics);
        controls = findViewById(R.id.controls);
        findViewById(R.id.vr_leave).setOnClickListener(v -> leave());
        findViewById(R.id.vr_recenter)
                .setOnClickListener(v -> onRecentered(recenterNative(RECENTER_YAW)));
        findViewById(R.id.vr_lenses).setOnClickListener(v -> editLenses());
        findViewById(R.id.vr_more).setOnClickListener(this::showMenu);
        glView = findViewById(R.id.surface_view);
        glView.setOnClickListener(v -> showControls());
        glView.setOnLongClickListener(
                v -> {
                    onRecentered(recenterNative(RECENTER_YAW));
                    return true;
                });
        glView.setEGLContextClientVersion(3);
        glView.setRenderer(new Renderer());
    }

    @Override
    protected void onResume() {
        super.onResume();
        updateDisplay();
        getSystemService(DisplayManager.class).registerDisplayListener(displayListener, handler);
        setLensNative(LensProfile.load(prefs).deviceParams());
        applyTracking();
        resumeNative(
                "cardboard".equals(Prefs.text(prefs, Prefs.TRACKER)), GyroCalibration.load(prefs));
        glView.onResume();
        ContextCompat.registerReceiver(
                this,
                recenterReceiver,
                new IntentFilter("orbitbox.vr.RECENTER"),
                "android.permission.DUMP",
                null,
                ContextCompat.RECEIVER_EXPORTED);
        prefs.registerOnSharedPreferenceChangeListener(settingsListener);
        if (prefs.getBoolean(Prefs.RECORD, false)) {
            diagnosticsLog = new DiagnosticsLog(this);
            diagnosticsView.setVisibility(View.VISIBLE);
        }
        handler.postDelayed(diagnosticsTick, 1000);
        showControls();
    }

    private void applyTracking() {
        setTrackingNative(
                Integer.parseInt(Prefs.text(prefs, Prefs.SMOOTH)),
                Integer.parseInt(Prefs.text(prefs, Prefs.DRIFT)),
                "standing".equals(Prefs.text(prefs, Prefs.POSTURE)) ? STANDING_HEAD_HEIGHT : 0.f);
    }

    private void showControls() {
        controls.setVisibility(View.VISIBLE);
        handler.removeCallbacks(hideControls);
        handler.postDelayed(hideControls, CONTROLS_MS);
    }

    @Override
    protected void onPause() {
        super.onPause();
        prefs.unregisterOnSharedPreferenceChangeListener(settingsListener);
        handler.removeCallbacks(diagnosticsTick);
        handler.removeCallbacks(hideControls);
        endSession();
        if (diagnosticsLog != null) {
            diagnosticsLog.close();
            diagnosticsLog = null;
        }
        unregisterReceiver(recenterReceiver);
        getSystemService(DisplayManager.class).unregisterDisplayListener(displayListener);
        float[] bias = getGyroBiasNative();
        if (bias != null) GyroCalibration.save(prefs, bias);
        glView.onPause(); // returns once the GL thread has stopped
        pauseNative();
        // onDestroy() may run after the next VrActivity has been created, and there is only one
        // native client per process.
        if (isFinishing()) destroy();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        destroy();
    }

    private void destroy() {
        if (nativeReady) destroyNative();
        nativeReady = false;
    }

    @Override
    public void onBackPressed() {
        leave();
    }

    private void leave() {
        startActivity(new Intent(this, HomeActivity.class));
        finish();
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus) setImmersiveSticky();
    }

    private class Renderer implements GLSurfaceView.Renderer {
        @Override
        public void onSurfaceCreated(GL10 gl10, EGLConfig eglConfig) {
            surfaceCreatedNative();
        }

        @Override
        public void onSurfaceChanged(GL10 gl10, int width, int height) {
            setScreenResolutionNative(width, height);
        }

        @Override
        public void onDrawFrame(GL10 gl10) {
            renderNative();
        }
    }

    private void showMenu(View anchor) {
        PopupMenu popup = new PopupMenu(this, anchor);
        popup.inflate(R.menu.vr_menu);
        popup.setOnMenuItemClickListener(
                item -> {
                    int id = item.getItemId();
                    if (id == R.id.menu_recenter_full) onRecentered(recenterNative(RECENTER_FULL));
                    if (id == R.id.menu_scan_qr) switchViewerNative();
                    return true;
                });
        popup.show();
    }

    private void editLenses() {
        LensEditor.show(
                this,
                LensProfile.load(prefs),
                profile -> {
                    profile.save(prefs); // settingsListener puts it on the screen
                    return Unit.INSTANCE;
                });
    }

    /** Called by the native code (GL thread) and by every local entry point. */
    private void onRecentered(boolean ok) {
        runOnUiThread(
                () -> {
                    int text = ok ? R.string.recentered : R.string.recenter_failed;
                    Toast.makeText(this, text, Toast.LENGTH_SHORT).show();
                    if (ok && prefs.getBoolean(Prefs.VIBRATE, true))
                        getSystemService(Vibrator.class)
                                .vibrate(
                                        VibrationEffect.createOneShot(
                                                40, VibrationEffect.DEFAULT_AMPLITUDE));
                });
    }

    /** Called by the native code (GL thread): asks for the display mode closest to the stream. */
    private void onStreamStarted(float refreshRate) {
        runOnUiThread(
                () -> {
                    streaming = true;
                    Prefs.connected(prefs, System.currentTimeMillis());
                    Display.Mode best = display().getMode();
                    for (Display.Mode mode : display().getSupportedModes())
                        if (sameSize(mode, best)
                                && Math.abs(mode.getRefreshRate() - refreshRate)
                                        < Math.abs(best.getRefreshRate() - refreshRate))
                            best = mode;
                    WindowManager.LayoutParams layout = getWindow().getAttributes();
                    layout.preferredDisplayModeId = best.getModeId();
                    getWindow().setAttributes(layout);
                    Log.i(TAG, "stream " + refreshRate + " Hz, display mode " + best);
                });
    }

    /** Called by the native code (GL thread). */
    private void onStreamStopped() {
        runOnUiThread(this::endSession);
    }

    private void endSession() {
        // Less than this says nothing about how well it went.
        if (streamSeconds >= 5)
            Prefs.saveSession(
                    prefs,
                    System.currentTimeMillis(),
                    streamSeconds,
                    Math.round(streamFrames / streamSeconds),
                    Math.round(streamDelayMs / streamSeconds));
        streaming = false;
        streamSeconds = 0;
        streamFrames = streamDelayMs = 0;
    }

    private void updateDisplay() {
        setDisplayNative(
                display().getRotation() == Surface.ROTATION_270, display().getRefreshRate());
    }

    private Display display() {
        return getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
    }

    private static boolean sameSize(Display.Mode a, Display.Mode b) {
        return a.getPhysicalWidth() == b.getPhysicalWidth()
                && a.getPhysicalHeight() == b.getPhysicalHeight();
    }

    private float[] supportedRefreshRates() {
        TreeSet<Integer> rates = new TreeSet<>();
        for (Display.Mode mode : display().getSupportedModes())
            if (sameSize(mode, display().getMode())) rates.add(Math.round(mode.getRefreshRate()));
        float[] result = new float[rates.size()];
        int i = 0;
        for (int rate : rates) result[i++] = rate;
        return result;
    }

    private static boolean hasHardwareAv1Decoder() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return false;
        for (MediaCodecInfo codec :
                new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos())
            if (!codec.isEncoder() && codec.isHardwareAccelerated())
                for (String type : codec.getSupportedTypes())
                    if (type.equalsIgnoreCase("video/av01")) return true;
        return false;
    }

    private void setImmersiveSticky() {
        getWindow()
                .getDecorView()
                .setSystemUiVisibility(
                        View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                                | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                                | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                                | View.SYSTEM_UI_FLAG_FULLSCREEN
                                | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }

    private native void initializeNative(
            int viewWidth, int viewHeight, float[] refreshRates, boolean av1, String[] hudTexts);

    private native void destroyNative();

    private native void resumeNative(boolean cardboardTracker, float[] gyroBias);

    private native void pauseNative();

    private native void setTrackingNative(int smoothing, int drift, float headHeight);

    private native void setLensNative(byte[] deviceParams);

    private native void setDisplayNative(boolean reverseLandscape, float refreshRate);

    private native void surfaceCreatedNative();

    private native void setScreenResolutionNative(int width, int height);

    private native void renderNative();

    private native void switchViewerNative();

    private native boolean recenterNative(int mode);

    private native float[] getGyroBiasNative();

    private native String diagnosticsNative();
}
