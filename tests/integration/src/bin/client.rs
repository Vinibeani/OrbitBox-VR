//! Runs ALVR's real server core and real client core against each other on this computer, without
//! SteamVR, encoder or phone. See windows/Tests.cs.
//! This half behaves like the OrbitBox VR app: it streams poses, receives video packets and answers
//! recenter commands.

use std::{
    ffi::{c_char, c_void, CString},
    ptr,
    sync::atomic::{AtomicU32, AtomicU64, Ordering},
    thread,
    time::{Duration, Instant},
};

#[repr(C)]
struct DeviceMotion {
    device_id: u64,
    orientation: [f32; 4],
    position: [f32; 3],
    linear_velocity: [f32; 3],
    angular_velocity: [f32; 3],
}

extern "C" {
    fn alvr_initialize_logging();
    fn alvr_resume();
    fn alvr_path_string_to_id(path: *const c_char) -> u64;
    fn alvr_log(level: u8, message: *const c_char);
    fn alvr_send_playspace(width: f32, height: f32);
    fn alvr_send_tracking(
        timestamp_ns: u64,
        motions: *const DeviceMotion,
        count: u64,
        hands: *const c_void,
        eyes: *const c_void,
    );
    fn alvr_report_frame_decoded(target_timestamp_ns: u64);
    fn alvr_report_compositor_start(target_timestamp_ns: u64, views: *mut c_void);
    fn alvr_report_submit(target_timestamp_ns: u64, vsync_queue_ns: u64);
    fn alvr_set_decoder_input_callback(
        context: *mut c_void,
        callback: extern "C" fn(FrameData) -> bool,
    );
}

#[repr(C)]
struct FrameData {
    context: *mut c_void,
    timestamp_ns: u64,
    buffer: *const u8,
    size: u64,
}

static LAST_FRAME: AtomicU64 = AtomicU64::new(0);

extern "C" fn on_frame(frame: FrameData) -> bool {
    static FRAMES: AtomicU32 = AtomicU32::new(0);
    static BYTES: AtomicU64 = AtomicU64::new(0);
    let bytes = BYTES.fetch_add(frame.size, Ordering::Relaxed) + frame.size;
    let count = FRAMES.fetch_add(1, Ordering::Relaxed) + 1;
    if count % 100 == 0 {
        println!("FRAMES {count} {bytes} bytes");
    }
    LAST_FRAME.store(frame.timestamp_ns, Ordering::Relaxed);
    true
}

fn main() {
    use alvr_client_core::c_api::{alvr_initialize, alvr_poll_event, AlvrClientCapabilities, AlvrEvent};
    let rates = [60.0_f32, 90.0, 120.0];
    unsafe {
        alvr_initialize_logging();
        alvr_initialize(AlvrClientCapabilities {
            default_view_width: 1200,
            default_view_height: 1080,
            refresh_rates: rates.as_ptr(),
            refresh_rates_count: rates.len() as u64,
            foveated_encoding: true,
            encoder_high_profile: true,
            encoder_10_bits: true,
            encoder_av1: false,
            prefer_10bit: false,
            prefer_full_range: true,
            preferred_encoding_gamma: 1.0,
            prefer_hdr: false,
        });
        alvr_resume();
    }
    let head = unsafe { alvr_path_string_to_id(c"/user/head".as_ptr()) };
    let start = Instant::now();
    let mut streaming = false;
    let mut last_command = None;
    loop {
        let mut event = AlvrEvent::StreamingStopped;
        while alvr_poll_event(&mut event) {
            match event {
                AlvrEvent::StreamingStarted {
                    view_width,
                    view_height,
                    refresh_rate_hint,
                    enable_foveated_encoding,
                    ..
                } => {
                    println!("STREAM {view_width}x{view_height} {refresh_rate_hint} ffe={enable_foveated_encoding}");
                    streaming = true;
                    last_command = None;
                    unsafe {
                        alvr_set_decoder_input_callback(ptr::null_mut(), on_frame);
                        alvr_send_playspace(2.0, 2.0);
                    }
                }
                AlvrEvent::StreamingStopped => {
                    println!("STREAM_STOPPED");
                    streaming = false;
                }
                // Same rule as orbitbox::RecenterCommands: the first value is only a baseline.
                AlvrEvent::RealTimeConfig { recenter_command } => {
                    if last_command.is_some_and(|c| c != recenter_command) && recenter_command > 0 {
                        println!("RECENTER {recenter_command}");
                        let text = format!("OBX_RECENTER_ACK id={} ok=1", recenter_command / 4);
                        let text = CString::new(text).unwrap();
                        unsafe { alvr_log(2, text.as_ptr()) };
                    }
                    last_command = Some(recenter_command);
                }
                _ => (),
            }
        }
        if streaming {
            // The head turns slowly: the driver finds the pose of each frame by comparing poses.
            let half = 0.2 * (start.elapsed().as_secs_f32() * 0.5).sin();
            let motion = DeviceMotion {
                device_id: head,
                orientation: [0.0, half.sin(), 0.0, half.cos()],
                position: [0.0; 3],
                linear_velocity: [0.0; 3],
                angular_velocity: [0.0; 3],
            };
            let now = start.elapsed().as_nanos() as u64;
            unsafe { alvr_send_tracking(now, &motion, 1, ptr::null(), ptr::null()) };
            let shown = LAST_FRAME.swap(0, Ordering::Relaxed);
            if shown != 0 {
                let mut views = [0_u64; 32]; // room for two AlvrViewParams (2 x 44 bytes)
                unsafe {
                    alvr_report_frame_decoded(shown);
                    alvr_report_compositor_start(shown, views.as_mut_ptr().cast());
                    alvr_report_submit(shown, 0);
                }
            }
        }
        thread::sleep(Duration::from_millis(5));
    }
}
