//! Runs ALVR's real server core and real client core against each other on this computer, without
//! SteamVR, encoder or phone. See windows/Tests.cs.
//! This half uses `<root>/session.json` like the SteamVR driver does.

use alvr_common::glam::Vec2;
use alvr_server_core::{ServerCoreContext, ServerCoreEvent};
use std::{
    path::Path,
    thread,
    time::Duration,
};

fn main() {
    let root = std::env::args().nth(1).expect("usage: server <root with session.json>");
    let root = Path::new(&root);
    alvr_server_core::initialize_environment(alvr_filesystem::Layout::new(root));
    alvr_server_core::init_logging(Some(root.join("session_log.txt")), None);
    let settings = alvr_server_core::settings();
    println!(
        "SETTINGS {}",
        serde_json::to_string(&settings).unwrap_or_default()
    );
    let (context, events) = ServerCoreContext::new();
    context.start_connection();
    println!("SERVER_READY");

    let mut connected = false;
    let mut poses = 0;
    let mut pose_time = None;
    loop {
        while let Ok(event) = events.try_recv() {
            match event {
                ServerCoreEvent::ClientConnected => {
                    connected = true;
                    println!("CLIENT_CONNECTED");
                    context.set_video_config_nals(
                        vec![0, 0, 0, 1, 0x67],
                        alvr_session::CodecType::H264,
                    );
                }
                ServerCoreEvent::ClientDisconnected => {
                    connected = false;
                    pose_time = None;
                    println!("CLIENT_DISCONNECTED");
                }
                ServerCoreEvent::PlayspaceSync(Vec2 { x, y }) => println!("PLAYSPACE {x} {y}"),
                ServerCoreEvent::Tracking { sample_timestamp } => {
                    pose_time = Some(sample_timestamp);
                    poses += 1;
                    if poses == 100 {
                        println!("POSES 100");
                    }
                }
                ServerCoreEvent::ShutdownPending => {
                    println!("SHUTDOWN");
                    return;
                }
                _ => (),
            }
        }
        if let (true, Some(time)) = (connected, pose_time) {
            // 25 Mbit/s of meaningless "video" at 60 fps, each frame "rendered" for the last pose.
            context.report_present(time, Duration::ZERO);
            context.report_composed(time, Duration::ZERO);
            context.send_video_nal(time, vec![0x65; 52_000], true);
        }
        thread::sleep(Duration::from_micros(16_667));
    }
}
