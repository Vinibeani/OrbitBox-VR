#include "alvr_client_core.h"
#include "cardboard.h"
#include <EGL/egl.h>
#include <GLES3/gl3.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <jni.h>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "frame_stats.h"
#include "hud_text.h"
#include "head_tracking.h"
#include "nlohmann/json.hpp"
#include "utils.h"
#include "viewer_params.h"

using namespace orbitbox;
using nlohmann::json;

namespace {

const uint64_t HEAD_ID = alvr_path_string_to_id("/user/head");

// Cardboard cannot tell when a frame is scanned out. With GLSurfaceView's buffer queue it is about
// two refresh periods after rendering; used for reprojection and for the latency report.
const float DISPLAY_DELAY_FRAMES = 2.f;

struct NativeContext {
    JavaVM *javaVm = nullptr;
    jobject javaContext = nullptr;

    HeadTracking tracking;
    CardboardLensDistortion *lensDistortion = nullptr;
    CardboardDistortionRenderer *distortionRenderer = nullptr;

    // Written by the UI thread, read by the GL and input threads.
    std::atomic<bool> lensChanged{true};
    std::atomic<bool> playspacePending{false};
    std::atomic<float> headHeight{0.f};
    std::atomic<float> displayHz{60.f};
    std::mutex lensMutex;
    std::vector<uint8_t> lensParams;   // empty: profile saved by the QR scanner, else Cardboard V1

    std::atomic<bool> inputRunning{false};
    std::thread inputThread;

    // GL thread only.
    int screenWidth = 0, screenHeight = 0;
    bool glReady = false;        // alvr_resume_opengl() done for the current GL context
    bool streaming = false;      // between STREAMING_STARTED and STREAMING_STOPPED
    bool streamReady = false;    // stream renderer exists in the current GL context
    bool decoderCreated = false;
    bool hasFrame = false;
    uint64_t frameTimestampNs = 0;
    AlvrQuat frameOrientation = {};
    AlvrFov streamFov[2] = {};
    GLuint lobbyTextures[2] = {}, streamTextures[2] = {};
    float eyeOffsets[2] = {};    // x of each eye in the head frame
    AlvrFov fov[2] = {};
    json settings;
    std::vector<std::string> hudTexts;   // in the user's language, by HudState
    RecenterCommands recenterCommands;

    std::mutex statsMutex;
    FrameStats stats;
};

NativeContext CTX;

// The alvr_*_opengl functions switch to ALVR's own EGL context and leave none current.
struct EglStateGuard {
    EGLDisplay display = eglGetCurrentDisplay();
    EGLContext context = eglGetCurrentContext();
    EGLSurface draw = eglGetCurrentSurface(EGL_DRAW);
    EGLSurface read = eglGetCurrentSurface(EGL_READ);
    ~EglStateGuard() {
        if (context != EGL_NO_CONTEXT && eglGetCurrentContext() != context)
            eglMakeCurrent(display, draw, read, context);
    }
};

AlvrQuat toAlvr(const Quatd &q) {
    return {(float) q.x, (float) q.y, (float) q.z, (float) q.w};
}

int64_t displayDelayNs() { return (int64_t) (DISPLAY_DELAY_FRAMES * 1e9f / CTX.displayHz); }

void inputLoop() {
    info("input thread started");
    auto deadline = std::chrono::steady_clock::now();
    while (CTX.inputRunning) {
        int64_t now = bootTimeNs();
        Quatd orientation;
        Vec3d velocity;
        if (CTX.tracking.sample(now, orientation, velocity)) {
            // The pose is for "now": ALVR predicts it to the display time with the velocity.
            AlvrDeviceMotion motion = {};
            motion.device_id = HEAD_ID;
            motion.pose.orientation = toAlvr(orientation);
            motion.pose.position[1] = CTX.headHeight;
            motion.angular_velocity[0] = (float) velocity.x;
            motion.angular_velocity[1] = (float) velocity.y;
            motion.angular_velocity[2] = (float) velocity.z;
            alvr_send_tracking(now, &motion, 1, nullptr, nullptr);
        }
        deadline += std::chrono::nanoseconds((int64_t) (1e9f / CTX.displayHz / 3));
        std::this_thread::sleep_until(deadline);
    }
}

void startInput() {
    if (CTX.inputRunning.exchange(true)) return;
    CTX.inputThread = std::thread(inputLoop);
}

void stopInput() {
    CTX.inputRunning = false;
    if (CTX.inputThread.joinable()) CTX.inputThread.join();
}

bool recenter(RecenterMode mode) {
    bool ok = CTX.tracking.recenter(mode);
    // Makes the streamer put SteamVR's own seated/standing origin back to identity; otherwise an
    // earlier "reset seated position" in the game would keep adding its offset to ours.
    if (ok) CTX.playspacePending = true;
    info("recenter mode=%d ok=%d", (int) mode, ok);
    return ok;
}

void createTextures(GLuint textures[2], int width, int height) {
    GL(glGenTextures(2, textures));
    for (int i = 0; i < 2; i++) {
        GL(glBindTexture(GL_TEXTURE_2D, textures[i]));
        GL(glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE));
        GL(glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE));
        GL(glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR));
        GL(glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR));
        GL(glTexImage2D(GL_TEXTURE_2D,
                        0,
                        GL_RGBA8,
                        width,
                        height,
                        0,
                        GL_RGBA,
                        GL_UNSIGNED_BYTE,
                        nullptr));
    }
    glFinish();   // new objects must be complete before ALVR's shared context uses them
}

void deleteTextures(GLuint textures[2]) {
    GL(glDeleteTextures(2, textures));
    textures[0] = textures[1] = 0;
}

void sendViewParams() {
    AlvrViewParams views[2] = {};
    for (int eye = 0; eye < 2; eye++) {
        views[eye].pose.orientation.w = 1.f;
        views[eye].pose.position[0] = CTX.eyeOffsets[eye];
        views[eye].fov = CTX.fov[eye];
        CTX.streamFov[eye] = CTX.fov[eye];
    }
    alvr_send_view_params(views);
}

void updateLens() {
    std::vector<uint8_t> params;
    {
        std::lock_guard<std::mutex> lock(CTX.lensMutex);
        params = CTX.lensParams;
    }
    if (params.empty())
        orbitbox::withSavedViewer(
            [&](const uint8_t *bytes, int size) { params.assign(bytes, bytes + size); });

    if (CTX.lensDistortion) CardboardLensDistortion_destroy(CTX.lensDistortion);
    CTX.lensDistortion = CardboardLensDistortion_create(
        params.data(), (int) params.size(), CTX.screenWidth, CTX.screenHeight);

    for (int i = 0; i < 2; i++) {
        auto eye = (CardboardEye) i;
        CardboardMesh mesh;
        CardboardLensDistortion_getDistortionMesh(CTX.lensDistortion, eye, &mesh);
        CardboardDistortionRenderer_setMesh(CTX.distortionRenderer, &mesh, eye);

        float eyeFromHead[16] = {};
        CardboardLensDistortion_getEyeFromHeadMatrix(CTX.lensDistortion, eye, eyeFromHead);
        CTX.eyeOffsets[i] = -eyeFromHead[12];

        float f[4];   // left, right, bottom, top
        CardboardLensDistortion_getFieldOfView(CTX.lensDistortion, eye, f);
        CTX.fov[i] = {-f[0], f[1], f[3], -f[2]};
    }
    if (CTX.streaming) sendViewParams();
}

void updateHudMessage() {
    std::vector<char> message(alvr_hud_message(nullptr) + 1);
    alvr_hud_message(message.data());
    EglStateGuard guard;
    alvr_update_hud_message_opengl(CTX.hudTexts[hudState(message.data())].c_str());
}

// (Re)creates everything that lives in the GL context or depends on the screen size.
void setupGl() {
    if (CTX.lobbyTextures[0]) {   // same context, new size
        {
            EglStateGuard guard;
            alvr_pause_opengl();
        }
        deleteTextures(CTX.lobbyTextures);
    }
    CTX.streamReady = CTX.hasFrame = false;

    if (CTX.distortionRenderer) CardboardDistortionRenderer_destroy(CTX.distortionRenderer);
    const CardboardOpenGlEsDistortionRendererConfig config{kGlTexture2D};
    CTX.distortionRenderer = CardboardOpenGlEs2DistortionRenderer_create(&config);
    updateLens();

    createTextures(CTX.lobbyTextures, CTX.screenWidth / 2, CTX.screenHeight);
    const uint32_t *views[2] = {&CTX.lobbyTextures[0], &CTX.lobbyTextures[1]};
    {
        EglStateGuard guard;
        alvr_resume_opengl(CTX.screenWidth / 2, CTX.screenHeight, views, 1);
    }
    updateHudMessage();
    CTX.glReady = true;
}

void createStreamRenderer(uint32_t width, uint32_t height, bool foveated) {
    if (CTX.streamTextures[0]) deleteTextures(CTX.streamTextures);
    createTextures(CTX.streamTextures, (int) width, (int) height);
    const uint32_t *views[2] = {&CTX.streamTextures[0], &CTX.streamTextures[1]};

    AlvrStreamConfig config = {};
    config.view_resolution_width = width;
    config.view_resolution_height = height;
    config.swapchain_textures = views;
    config.swapchain_length = 1;
    config.upscale_factor = 1.f;
    const json &ffe = CTX.settings.at("video").at("foveated_encoding");
    if (foveated && ffe.contains("Enabled")) {
        const json &f = ffe["Enabled"];
        config.enable_foveation = true;
        config.foveation_center_size_x = f.at("center_size_x");
        config.foveation_center_size_y = f.at("center_size_y");
        config.foveation_center_shift_x = f.at("center_shift_x");
        config.foveation_center_shift_y = f.at("center_shift_y");
        config.foveation_edge_ratio_x = f.at("edge_ratio_x");
        config.foveation_edge_ratio_y = f.at("edge_ratio_y");
    }
    EglStateGuard guard;
    alvr_start_stream_opengl(config);
}

void onStreamingStarted(const StreamingStarted_Body &stream) {
    std::vector<char> text(alvr_get_settings_json(nullptr) + 1);
    alvr_get_settings_json(text.data());
    CTX.settings = json::parse(text.data());

    createStreamRenderer(stream.view_width, stream.view_height, stream.enable_foveated_encoding);
    info("stream %ux%u @ %.1f Hz, foveation %d",
         stream.view_width,
         stream.view_height,
         stream.refresh_rate_hint,
         stream.enable_foveated_encoding);

    CTX.streaming = CTX.streamReady = true;
    CTX.hasFrame = false;
    CTX.recenterCommands.reset();
    CTX.playspacePending = true;
    sendViewParams();
    startInput();
}

void createDecoder(AlvrCodec codec) {
    std::vector<uint8_t> csd(alvr_get_decoder_config(nullptr));
    alvr_get_decoder_config((char *) csd.data());

    const json &video = CTX.settings.at("video");
    const json &extra = video.at("mediacodec_extra_options");
    std::vector<std::string> keys;   // keeps the strings alive during the call
    std::vector<AlvrMediacodecOption> options;
    keys.reserve(extra.size());
    for (const json &option : extra) {
        // Every option the streamer sends by default is an Int32.
        if (option.at(1).at("ty") != "Int32") continue;
        keys.push_back(option.at(0));
        AlvrMediacodecOption o = {};
        o.key = keys.back().c_str();
        o.ty = ALVR_MEDIACODEC_PROP_TYPE_INT32;
        o.value.int32 = std::stoi(option.at(1).at("value").get<std::string>());
        options.push_back(o);
    }

    AlvrDecoderConfig config = {};
    config.codec = codec;
    config.force_software_decoder = video.at("force_software_decoder");
    config.max_buffering_frames = video.at("max_buffering_frames");
    config.buffering_history_weight = video.at("buffering_history_weight");
    config.options = options.data();
    config.options_count = options.size();
    config.config_buffer = csd.data();
    config.config_buffer_size = csd.size();
    alvr_create_decoder(config);
    CTX.decoderCreated = true;
    info("decoder created, codec %d", (int) codec);
}

void onStreamingStopped() {
    stopInput();
    CTX.streaming = CTX.streamReady = CTX.hasFrame = false;
    if (CTX.decoderCreated) alvr_destroy_decoder();
    CTX.decoderCreated = false;
    info("stream stopped");
}

void callJava(JNIEnv *env, jobject activity, const char *method, const char *sig, jvalue value) {
    jclass cls = env->GetObjectClass(activity);
    env->CallVoidMethodA(activity, env->GetMethodID(cls, method, sig), &value);
    env->DeleteLocalRef(cls);
}

void onRecenterCommand(JNIEnv *env, jobject activity, uint32_t value) {
    if (!CTX.recenterCommands.accept(value)) return;
    RecenterMode mode;
    bool ok = RecenterCommands::mode(value, mode) && recenter(mode);
    char ack[80];
    snprintf(ack,
             sizeof(ack),
             "OBX_RECENTER_ACK id=%u ok=%d",
             RecenterCommands::operationId(value),
             ok);
    alvr_log(ALVR_LOG_LEVEL_INFO, ack);
    jvalue arg;
    arg.z = ok;
    callJava(env, activity, "onRecentered", "(Z)V", arg);
}

void pollEvents(JNIEnv *env, jobject activity) {
    AlvrEvent event;
    while (alvr_poll_event(&event)) {
        switch (event.tag) {
        case ALVR_EVENT_HUD_MESSAGE_UPDATED:
            updateHudMessage();
            break;
        case ALVR_EVENT_STREAMING_STARTED: {
            onStreamingStarted(event.STREAMING_STARTED);
            jvalue arg;
            arg.f = event.STREAMING_STARTED.refresh_rate_hint;
            callJava(env, activity, "onStreamStarted", "(F)V", arg);
            break;
        }
        case ALVR_EVENT_STREAMING_STOPPED:
            onStreamingStopped();
            callJava(env, activity, "onStreamStopped", "()V", {});
            break;
        case ALVR_EVENT_DECODER_CONFIG:
            // Sent again with every keyframe request; only the first one counts.
            if (CTX.streaming && !CTX.decoderCreated) createDecoder(event.DECODER_CONFIG.codec);
            break;
        case ALVR_EVENT_REAL_TIME_CONFIG:
            onRecenterCommand(env, activity, event.REAL_TIME_CONFIG.recenter_command);
            break;
        default:
            break;
        }
    }
}

// Returns false while there is no video yet.
bool renderStream() {
    uint64_t timestampNs = 0;
    void *buffer = nullptr;
    bool fresh = CTX.decoderCreated && alvr_get_frame(&timestampNs, &buffer);
    if (fresh) {
        AlvrViewParams views[2] = {};
        alvr_report_compositor_start(timestampNs, views);
        CTX.frameOrientation = views[0].pose.orientation;
        CTX.frameTimestampNs = timestampNs;
        CTX.hasFrame = true;
    }
    if (!CTX.hasFrame) return false;

    // Without a new frame the last one is drawn again for the current head pose. Returning without
    // drawing would show whatever is in the other swap chain buffer (issues #240, #373, #423).
    Quatd now = CTX.tracking.forDisplay((int64_t) CTX.frameTimestampNs,
                                        bootTimeNs() + displayDelayNs());
    AlvrStreamViewParams views[2] = {};
    for (int eye = 0; eye < 2; eye++) {
        views[eye].reprojection_rotation = alvr_rotation_delta(CTX.frameOrientation, toAlvr(now));
        views[eye].fov = CTX.streamFov[eye];
    }
    {
        EglStateGuard guard;
        alvr_render_stream_opengl(buffer, views);   // a null buffer keeps the previous image
    }

    std::lock_guard<std::mutex> lock(CTX.statsMutex);
    if (fresh) {
        alvr_report_submit(timestampNs, (uint64_t) displayDelayNs());
        CTX.stats.onFresh((float) (bootTimeNs() + displayDelayNs() - (int64_t) timestampNs) / 1e6f);
    } else {
        CTX.stats.onRepeated();
    }
    return true;
}

void renderLobby() {
    int64_t now = bootTimeNs();
    Quatd head = CTX.tracking.forDisplay(now, now + displayDelayNs());
    AlvrLobbyViewParams views[2] = {};
    for (int eye = 0; eye < 2; eye++) {
        Vec3d offset = rotate(head, {CTX.eyeOffsets[eye], 0, 0});
        views[eye].pose.orientation = toAlvr(head);
        views[eye].pose.position[0] = (float) offset.x;
        views[eye].pose.position[1] = (float) offset.y + 1.5f;   // lobby floor is at y = 0
        views[eye].pose.position[2] = (float) offset.z;
        views[eye].fov = CTX.fov[eye];
    }
    EglStateGuard guard;
    alvr_render_lobby_opengl(views, true);
}

}   // namespace

#define JNI(ret, name)                                                                             \
    extern "C" JNIEXPORT ret JNICALL Java_orbitbox_vr_VrActivity_##name

extern "C" JNIEXPORT jint JNI_OnLoad(JavaVM *vm, void *) {
    CTX.javaVm = vm;
    alvr_initialize_logging();   // also what carries the recenter answer to the PC
    return JNI_VERSION_1_6;
}

JNI(void, initializeNative)
(JNIEnv *env,
 jobject activity,
 jint viewWidth,
 jint viewHeight,
 jfloatArray refreshRates,
 jboolean av1,
 jobjectArray hudTexts) {
    CTX.hudTexts.clear();
    for (jsize i = 0; i < env->GetArrayLength(hudTexts); i++) {
        auto text = (jstring) env->GetObjectArrayElement(hudTexts, i);
        const char *utf = env->GetStringUTFChars(text, nullptr);
        CTX.hudTexts.emplace_back(utf);
        env->ReleaseStringUTFChars(text, utf);
        env->DeleteLocalRef(text);
    }
    CTX.javaContext = env->NewGlobalRef(activity);
    alvr_initialize_android_context(CTX.javaVm, CTX.javaContext);

    std::vector<float> rates(env->GetArrayLength(refreshRates));
    env->GetFloatArrayRegion(refreshRates, 0, (jsize) rates.size(), rates.data());

    AlvrClientCapabilities caps = {};
    caps.default_view_width = (uint32_t) viewWidth;
    caps.default_view_height = (uint32_t) viewHeight;
    caps.refresh_rates = rates.data();
    caps.refresh_rates_count = rates.size();
    caps.foveated_encoding = true;
    caps.encoder_high_profile = true;
    caps.encoder_10_bits = true;
    caps.encoder_av1 = av1;
    caps.prefer_full_range = true;
    caps.preferred_encoding_gamma = 1.f;
    alvr_initialize(caps);

    Cardboard_initializeAndroid(CTX.javaVm, CTX.javaContext);
    CTX.tracking.create();
}

// The GL thread is paused for good when this is called.
JNI(void, destroyNative)(JNIEnv *env, jobject) {
    stopInput();
    alvr_destroy_decoder();
    alvr_destroy();
    CTX.tracking.destroy();
    if (CTX.lensDistortion) CardboardLensDistortion_destroy(CTX.lensDistortion);
    CTX.lensDistortion = nullptr;
    CTX.streaming = CTX.streamReady = CTX.decoderCreated = CTX.hasFrame = CTX.glReady = false;
    env->DeleteGlobalRef(CTX.javaContext);
    CTX.javaContext = nullptr;
}

JNI(void, resumeNative)
(JNIEnv *env, jobject, jboolean cardboardTracker, jfloatArray gyroBias) {
    CTX.lensChanged = true;   // the QR scanner may have saved another viewer
    if (gyroBias && env->GetArrayLength(gyroBias) == 3) {
        float b[3];
        env->GetFloatArrayRegion(gyroBias, 0, 3, b);
        CTX.tracking.setGyroBias({b[0], b[1], b[2]});
    }
    CTX.tracking.start(cardboardTracker);
    alvr_resume();
}

// Serialized Cardboard DeviceParams, or null for the viewer saved by the QR scanner.
JNI(void, setLensNative)(JNIEnv *env, jobject, jbyteArray lens) {
    std::lock_guard<std::mutex> lock(CTX.lensMutex);
    CTX.lensParams.assign(lens ? env->GetArrayLength(lens) : 0, 0);
    if (lens)
        env->GetByteArrayRegion(
            lens, 0, (jsize) CTX.lensParams.size(), (jbyte *) CTX.lensParams.data());
    CTX.lensChanged = true;
}

// Levels of HeadOrientationFilter::setLevels; any time, also while streaming.
JNI(void, setTrackingNative)(JNIEnv *, jobject, jint smoothing, jint drift, jfloat headHeight) {
    CTX.tracking.setFilterLevels(smoothing, drift);
    CTX.headHeight = headHeight;
}

JNI(void, pauseNative)(JNIEnv *, jobject) {
    stopInput();
    alvr_pause();
    CTX.tracking.stop();
}

JNI(void, setDisplayNative)(JNIEnv *, jobject, jboolean reverseLandscape, jfloat refreshRate) {
    CTX.tracking.setReverseLandscape(reverseLandscape);
    CTX.displayHz = std::clamp(refreshRate, 30.f, 240.f);
}

JNI(void, surfaceCreatedNative)(JNIEnv *, jobject) {
    // Names from a lost context are already gone; ALVR's renderers must not outlive it either.
    for (GLuint *t : {CTX.lobbyTextures, CTX.streamTextures}) t[0] = t[1] = 0;
    CTX.distortionRenderer = nullptr;   // its GL objects died with the old context
    CTX.glReady = CTX.streamReady = CTX.hasFrame = false;
    EglStateGuard guard;
    alvr_pause_opengl();
    alvr_initialize_opengl();
}

JNI(void, setScreenResolutionNative)(JNIEnv *, jobject, jint width, jint height) {
    if (width != CTX.screenWidth || height != CTX.screenHeight) CTX.glReady = false;
    CTX.screenWidth = width;
    CTX.screenHeight = height;
}

JNI(void, renderNative)(JNIEnv *env, jobject activity) {
    try {
        if (!CTX.glReady) {
            CTX.lensChanged = false;
            setupGl();
        } else if (CTX.lensChanged.exchange(false)) {
            updateLens();
        }
        pollEvents(env, activity);
        if (CTX.streaming && CTX.playspacePending.exchange(false)) alvr_send_playspace(2.f, 2.f);

        const GLuint *textures = CTX.streamTextures;
        if (!CTX.streaming || !CTX.streamReady || !renderStream()) {
            renderLobby();
            textures = CTX.lobbyTextures;
        }

        CardboardEyeTextureDescription eyes[2];
        for (int eye = 0; eye < 2; eye++) eyes[eye] = {textures[eye], 0.f, 1.f, 1.f, 0.f};
        CardboardDistortionRenderer_renderEyeToDisplay(CTX.distortionRenderer,
                                                       0,
                                                       0,
                                                       0,
                                                       CTX.screenWidth,
                                                       CTX.screenHeight,
                                                       &eyes[0],
                                                       &eyes[1]);
        logGlErrors("frame", 0);
    } catch (const std::exception &e) {
        error("%s", e.what());
    }
}

JNI(void, switchViewerNative)(JNIEnv *, jobject) {
    CardboardQrCode_scanQrCodeAndSaveDeviceParams();
}

JNI(jboolean, recenterNative)(JNIEnv *, jobject, jint mode) {
    return (mode == 1 || mode == 2) && recenter(static_cast<RecenterMode>(mode));
}

// {x, y, z} in rad/s, or null while unknown.
JNI(jfloatArray, getGyroBiasNative)(JNIEnv *env, jobject) {
    Vec3d b = CTX.tracking.gyroBias();
    if (b.x == 0 && b.y == 0 && b.z == 0) return nullptr;
    float f[3] = {(float) b.x, (float) b.y, (float) b.z};
    jfloatArray out = env->NewFloatArray(3);
    env->SetFloatArrayRegion(out, 0, 3, f);
    return out;
}

// One CSV line, columns in DiagnosticsLog.HEADER (Kotlin).
JNI(jstring, diagnosticsNative)(JNIEnv *env, jobject) {
    FrameStats::Summary s;
    {
        std::lock_guard<std::mutex> lock(CTX.statsMutex);
        s = CTX.stats.take();
    }
    HeadTracking::Diagnostics d = CTX.tracking.diagnostics();
    constexpr double kDeg = 57.29577951308232;
    char line[512];
    snprintf(line,
             sizeof(line),
             "%d,%u,%d,%d,%.4f,%.4f,%.4f,%.3f,%.2f,%.2f,"
             "%.5f,%.5f,%.5f,%.5f,%.5f,%.5f,%.5f,%.5f,%u,%d,%d,%.1f,%.1f,%.1f,%.1f",
             d.sensorStatus,
             d.gyroSamples,
             d.still,
             d.biasReady,
             d.biasDps.x,
             d.biasDps.y,
             d.biasDps.z,
             d.driftDegPerMin,
             headingOf(d.raw) * kDeg,
             headingOf(d.corrected) * kDeg,
             d.raw.x,
             d.raw.y,
             d.raw.z,
             d.raw.w,
             d.corrected.x,
             d.corrected.y,
             d.corrected.z,
             d.corrected.w,
             d.recenters,
             s.fresh,
             s.repeated,
             s.p50,
             s.p95,
             s.p99,
             (float) CTX.displayHz);
    return env->NewStringUTF(line);
}
