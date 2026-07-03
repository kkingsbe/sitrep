use rodio::Sink;
use std::collections::VecDeque;
use std::path::PathBuf;
use std::sync::mpsc;
use std::sync::Arc;
use std::sync::RwLock;
use tauri::Emitter;
use tauri::Manager;
use tauri_plugin_updater::UpdaterExt;

mod audio;
mod config;
mod download;
mod pipe;
mod tts;

use audio::AudioPlayer;
use config::AppConfig;
use config::PlayerDspConfig;

struct AppState {
    config: RwLock<AppConfig>,
    tts: tts::TtsEngine,
    audio: Arc<std::sync::Mutex<AudioPlayer>>,
    pipe_client: pipe::PipeClient,
    pipe_running: RwLock<bool>,
    msg_tx: mpsc::Sender<pipe::PipeMessage>,
    status_tx: mpsc::Sender<bool>,
    tts_loaded: RwLock<bool>,
}

use tts::VoiceInfo;

#[tauri::command]
async fn get_available_voices(state: tauri::State<'_, AppState>) -> Result<Vec<VoiceInfo>, String> {
    Ok(state.tts.get_available_voices().await)
}

#[tauri::command]
async fn get_current_voice(state: tauri::State<'_, AppState>) -> Result<String, String> {
    let config = state.config.read().unwrap();
    Ok(config.selected_voice.clone())
}

#[tauri::command]
async fn set_voice(state: tauri::State<'_, AppState>, voice: String) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.selected_voice = voice;
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_speed(state: tauri::State<'_, AppState>) -> Result<f32, String> {
    let config = state.config.read().unwrap();
    Ok(config.speed)
}

#[tauri::command]
async fn set_speed(state: tauri::State<'_, AppState>, speed: f32) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.speed = speed.clamp(0.5, 2.0);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_volume(state: tauri::State<'_, AppState>) -> Result<f32, String> {
    let config = state.config.read().unwrap();
    Ok(config.volume)
}

#[tauri::command]
async fn set_volume(state: tauri::State<'_, AppState>, volume: f32) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.volume = volume.clamp(0.0, 10.0);
    config.save();
    Ok(())
}

#[tauri::command]
async fn start_pipe(state: tauri::State<'_, AppState>) -> Result<(), String> {
    let mut running = state.pipe_running.write().unwrap();
    if *running {
        return Ok(());
    }
    *running = true;
    state
        .pipe_client
        .start(state.msg_tx.clone(), state.status_tx.clone());
    Ok(())
}

#[tauri::command]
async fn stop_pipe(state: tauri::State<'_, AppState>) -> Result<(), String> {
    let mut running = state.pipe_running.write().unwrap();
    *running = false;
    state.pipe_client.stop();
    Ok(())
}

#[tauri::command]
async fn test_voice(
    app_handle: tauri::AppHandle,
    state: tauri::State<'_, AppState>,
    text: String,
) -> Result<(), String> {
    let voice = {
        let config = state.config.read().unwrap();
        config.selected_voice.clone()
    };
    let (speed, volume, radio_effect, signal_quality, dsp_depth) = {
        let config = state.config.read().unwrap();
        (
            config.speed,
            config.volume,
            config.radio_effect,
            config.signal_quality,
            config.dsp_depth,
        )
    };

    let samples = state.tts.synthesize(&text, &voice, speed).await?;
    let audio = state.audio.lock().unwrap();
    if radio_effect {
        audio.play_with_radio(
            samples,
            24000,
            volume,
            200,
            signal_quality,
            "",
            None,
            dsp_depth,
        );
    } else {
        audio.play_samples(samples, 24000, volume);
    }
    let _ = app_handle.emit("speaking", serde_json::json!({"text": text}));
    Ok(())
}

#[tauri::command]
async fn preview_voice(state: tauri::State<'_, AppState>, voice: String) -> Result<(), String> {
    const PREVIEW_TEXT: &str = "This is a radio check. All stations, sound off.";
    let (speed, volume, radio_effect, signal_quality, dsp_depth) = {
        let config = state.config.read().unwrap();
        (
            config.speed,
            config.volume,
            config.radio_effect,
            config.signal_quality,
            config.dsp_depth,
        )
    };

    let samples = state.tts.synthesize(PREVIEW_TEXT, &voice, speed).await?;
    let audio = state.audio.lock().unwrap();
    if radio_effect {
        audio.play_with_radio(
            samples,
            24000,
            volume,
            200,
            signal_quality,
            "",
            None,
            dsp_depth,
        );
    } else {
        audio.play_samples(samples, 24000, volume);
    }
    Ok(())
}

#[tauri::command]
async fn get_config(state: tauri::State<'_, AppState>) -> Result<AppConfig, String> {
    let config = state.config.read().unwrap();
    Ok(config.clone())
}

#[tauri::command]
async fn check_files(state: tauri::State<'_, AppState>) -> Result<serde_json::Value, String> {
    let config = state.config.read().unwrap();
    let model_exists = config.model_path.exists();
    let voices_exists = config.voices_path.exists();
    let model_size = download::file_size(&config.model_path);
    let voices_size = download::file_size(&config.voices_path);
    Ok(serde_json::json!({
        "model_exists": model_exists,
        "voices_exists": voices_exists,
        "model_size": model_size,
        "voices_size": voices_size,
        "model_path": config.model_path.to_string_lossy(),
        "voices_path": config.voices_path.to_string_lossy(),
    }))
}

#[tauri::command]
async fn trigger_download(
    app_handle: tauri::AppHandle,
    state: tauri::State<'_, AppState>,
) -> Result<(), String> {
    let (model_path, voices_path) = {
        let config = state.config.read().unwrap();
        (config.model_path.clone(), config.voices_path.clone())
    };

    let pb_model = download::ProgressCallback::default();
    let pb_voices = download::ProgressCallback::default();

    {
        let ah = app_handle.clone();
        let mut guard = pb_model.lock().unwrap();
        *guard = Some(Box::new(move |downloaded, total| {
            let _ = ah.emit(
                "download-progress",
                serde_json::json!({"file": "model", "downloaded": downloaded, "total": total}),
            );
        }));
    }

    {
        let ah = app_handle.clone();
        let mut guard = pb_voices.lock().unwrap();
        *guard = Some(Box::new(move |downloaded, total| {
            let _ = ah.emit(
                "download-progress",
                serde_json::json!({"file": "voices", "downloaded": downloaded, "total": total}),
            );
        }));
    }

    if !model_path.exists() {
        download::download_file(download::MODEL_URL, &model_path, pb_model).await?;
        let _ = app_handle.emit("download-complete", serde_json::json!({"file": "model"}));
    }

    if !voices_path.exists() {
        download::download_file(download::VOICES_URL, &voices_path, pb_voices).await?;
        let _ = app_handle.emit("download-complete", serde_json::json!({"file": "voices"}));
    }

    state.tts.load().await?;
    *state.tts_loaded.write().unwrap() = true;
    let _ = app_handle.emit("tts-loaded", serde_json::json!({}));

    Ok(())
}

#[tauri::command]
async fn get_radio_effect(state: tauri::State<'_, AppState>) -> Result<bool, String> {
    let config = state.config.read().unwrap();
    Ok(config.radio_effect)
}

#[tauri::command]
async fn set_radio_effect(state: tauri::State<'_, AppState>, enabled: bool) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.radio_effect = enabled;
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_ui_scale(state: tauri::State<'_, AppState>) -> Result<f32, String> {
    let config = state.config.read().unwrap();
    Ok(config.ui_scale)
}

#[tauri::command]
async fn set_ui_scale(state: tauri::State<'_, AppState>, scale: f32) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.ui_scale = scale.clamp(1.0, 3.0);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_queue_depth(state: tauri::State<'_, AppState>) -> Result<usize, String> {
    Ok(state.audio.lock().unwrap().queue_depth())
}

#[tauri::command]
fn close_app(app: tauri::AppHandle) -> Result<(), String> {
    app.exit(0);
    Ok(())
}

#[tauri::command]
async fn get_favorite_voices(state: tauri::State<'_, AppState>) -> Result<Vec<String>, String> {
    let config = state.config.read().unwrap();
    Ok(config.favorite_voices.clone())
}

#[tauri::command]
async fn toggle_favorite_voice(
    state: tauri::State<'_, AppState>,
    voice: String,
) -> Result<bool, String> {
    let mut config = state.config.write().unwrap();
    if let Some(pos) = config.favorite_voices.iter().position(|v| v == &voice) {
        config.favorite_voices.remove(pos);
        config.save();
        Ok(false)
    } else {
        config.favorite_voices.push(voice);
        config.save();
        Ok(true)
    }
}

#[tauri::command]
async fn get_blacklisted_players(state: tauri::State<'_, AppState>) -> Result<Vec<String>, String> {
    let config = state.config.read().unwrap();
    Ok(config.blacklisted_players.clone())
}

#[tauri::command]
async fn toggle_blacklist_player(
    state: tauri::State<'_, AppState>,
    player: String,
) -> Result<bool, String> {
    let mut config = state.config.write().unwrap();
    if let Some(pos) = config.blacklisted_players.iter().position(|p| p == &player) {
        config.blacklisted_players.remove(pos);
        config.save();
        Ok(false)
    } else {
        config.blacklisted_players.push(player);
        config.save();
        Ok(true)
    }
}

#[tauri::command]
async fn get_player_voice_overrides(
    state: tauri::State<'_, AppState>,
) -> Result<std::collections::HashMap<String, String>, String> {
    let config = state.config.read().unwrap();
    Ok(config.player_voice_overrides.clone())
}

#[tauri::command]
async fn set_player_voice_override(
    state: tauri::State<'_, AppState>,
    player: String,
    voice: String,
) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.player_voice_overrides.insert(player, voice);
    config.save();
    Ok(())
}

#[tauri::command]
async fn remove_player_voice_override(
    state: tauri::State<'_, AppState>,
    player: String,
) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.player_voice_overrides.remove(&player);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_signal_quality(state: tauri::State<'_, AppState>) -> Result<f32, String> {
    let config = state.config.read().unwrap();
    Ok(config.signal_quality)
}

#[tauri::command]
async fn set_signal_quality(state: tauri::State<'_, AppState>, quality: f32) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.signal_quality = quality.clamp(0.0, 1.0);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_dsp_depth(state: tauri::State<'_, AppState>) -> Result<f32, String> {
    let config = state.config.read().unwrap();
    Ok(config.dsp_depth)
}

#[tauri::command]
async fn set_dsp_depth(state: tauri::State<'_, AppState>, depth: f32) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.dsp_depth = depth.clamp(0.0, 1.0);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_player_dsp_overrides(
    state: tauri::State<'_, AppState>,
) -> Result<std::collections::HashMap<String, PlayerDspConfig>, String> {
    let config = state.config.read().unwrap();
    Ok(config.player_dsp_overrides.clone())
}

#[tauri::command]
async fn set_player_dsp_override(
    state: tauri::State<'_, AppState>,
    player: String,
    overrides: PlayerDspConfig,
) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.player_dsp_overrides.insert(player, overrides);
    config.save();
    Ok(())
}

#[tauri::command]
async fn remove_player_dsp_override(
    state: tauri::State<'_, AppState>,
    player: String,
) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.player_dsp_overrides.remove(&player);
    config.save();
    Ok(())
}

#[tauri::command]
async fn get_auto_assign(state: tauri::State<'_, AppState>) -> Result<bool, String> {
    let config = state.config.read().unwrap();
    Ok(config.auto_assign_voices)
}

#[tauri::command]
async fn set_auto_assign(state: tauri::State<'_, AppState>, enabled: bool) -> Result<(), String> {
    let mut config = state.config.write().unwrap();
    config.auto_assign_voices = enabled;
    config.save();
    Ok(())
}

fn resolve_player_voice(config: &AppConfig, player: &str, all_voices: &[tts::VoiceInfo]) -> String {
    if let Some(voice) = config.player_voice_overrides.get(player) {
        return voice.clone();
    }
    if config.auto_assign_voices {
        return pick_voice_for_player(player, all_voices, &config.selected_voice);
    }
    config.selected_voice.clone()
}

fn pick_voice_for_player(player_name: &str, all_voices: &[tts::VoiceInfo], exclude_voice: &str) -> String {
    let filtered: Vec<&tts::VoiceInfo> = all_voices.iter().filter(|v| v.id != exclude_voice).collect();
    if filtered.is_empty() {
        return all_voices[0].id.clone();
    }
    let hash = audio::hash_player_name(player_name);
    let idx = (hash as usize) % filtered.len();
    filtered[idx].id.clone()
}

#[tauri::command]
async fn get_game_path(state: tauri::State<'_, AppState>) -> Result<Option<String>, String> {
    let config = state.config.read().unwrap();
    Ok(config.game_path.as_ref().map(|p| p.to_string_lossy().to_string()))
}

#[tauri::command]
async fn set_game_path(state: tauri::State<'_, AppState>, path: String) -> Result<(), String> {
    let path = PathBuf::from(&path);

    let exe_names: &[&str] = if cfg!(target_os = "windows") {
        &["NuclearOption.exe"]
    } else {
        &["NuclearOption", "NuclearOption.exe", "NuclearOption.x86_64"]
    };

    let found = exe_names.iter().any(|name| path.join(name).exists());
    if !found {
        return Err("Game not found at this path — no NuclearOption executable".into());
    }
    let mut config = state.config.write().unwrap();
    config.game_path = Some(path);
    config.save();
    Ok(())
}

#[tauri::command]
async fn check_plugin_installed(state: tauri::State<'_, AppState>) -> Result<bool, String> {
    let config = state.config.read().unwrap();
    match &config.game_path {
        Some(path) => {
            let dll_path = path.join("BepInEx").join("plugins").join("Sitrep.dll");
            Ok(dll_path.exists())
        }
        None => Ok(false),
    }
}

#[tauri::command]
async fn install_plugin(
    app_handle: tauri::AppHandle,
    state: tauri::State<'_, AppState>,
) -> Result<(), String> {
    let game_path = {
        let config = state.config.read().unwrap();
        config.game_path.clone().ok_or_else(|| "Game path not configured".to_string())?
    };

    let plugins_dir = game_path.join("BepInEx").join("plugins");
    std::fs::create_dir_all(&plugins_dir)
        .map_err(|e| format!("Failed to create plugins directory: {}", e))?;

    let target_path = plugins_dir.join("Sitrep.dll");

    let pb = download::ProgressCallback::default();
    {
        let ah = app_handle.clone();
        let mut guard = pb.lock().unwrap();
        *guard = Some(Box::new(move |downloaded, total| {
            let _ = ah.emit(
                "download-progress",
                serde_json::json!({"file": "plugin", "downloaded": downloaded, "total": total}),
            );
        }));
    }

    download::download_file(download::PLUGIN_URL, &target_path, pb).await?;

    let _ = app_handle.emit("plugin-installed", serde_json::json!({}));

    Ok(())
}

#[tauri::command]
async fn detect_game_path() -> Result<Option<String>, String> {
    Ok(detect_steam_game_path())
}

fn detect_steam_game_path() -> Option<String> {
    #[cfg(target_os = "windows")]
    {
        detect_steam_game_path_windows()
    }
    #[cfg(target_os = "linux")]
    {
        detect_steam_game_path_linux()
    }
    #[cfg(not(any(target_os = "windows", target_os = "linux")))]
    {
        None
    }
}

#[cfg(target_os = "windows")]
fn detect_steam_game_path_windows() -> Option<String> {
    let steam_path = read_registry(
        r"SOFTWARE\Valve\Steam",
        "SteamPath",
    )?;

    let candidates = vec![
        PathBuf::from(&steam_path).join("steamapps").join("common").join("Nuclear Option"),
        PathBuf::from("C:\\Program Files (x86)\\Steam").join("steamapps").join("common").join("Nuclear Option"),
    ];

    for candidate in candidates {
        if candidate.join("NuclearOption.exe").exists() {
            return Some(candidate.to_string_lossy().to_string());
        }
    }

    None
}

#[cfg(target_os = "linux")]
fn detect_steam_game_path_linux() -> Option<String> {
    let steam_root = dirs::home_dir()?
        .join(".steam")
        .join("steam");

    let candidates = vec![
        steam_root.join("steamapps").join("common").join("Nuclear Option"),
    ];

    for candidate in candidates {
        if candidate.join("NuclearOption.exe").exists()
            || candidate.join("NuclearOption").exists()
            || candidate.join("NuclearOption.x86_64").exists()
        {
            return Some(candidate.to_string_lossy().to_string());
        }
    }

    None
}

#[cfg(target_os = "windows")]
fn read_registry(key: &str, value: &str) -> Option<String> {
    use std::os::windows::process::CommandExt;
    const CREATE_NO_WINDOW: u32 = 0x08000000;

    let output = std::process::Command::new("reg")
        .arg("query")
        .arg(format!("HKCU\\{}", key))
        .arg("/v")
        .arg(value)
        .creation_flags(CREATE_NO_WINDOW)
        .output()
        .ok()?;

    if !output.status.success() {
        return None;
    }

    let stdout = String::from_utf8_lossy(&output.stdout);
    for line in stdout.lines() {
        let trimmed = line.trim();
        if trimmed.starts_with(value) {
            for marker in &["REG_SZ", "REG_EXPAND_SZ", "REG_DWORD"] {
                if let Some(pos) = trimmed.find(marker) {
                    let data = trimmed[pos + marker.len()..].trim();
                    if !data.is_empty() {
                        return Some(data.to_string());
                    }
                }
            }
        }
    }

    None
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let config = AppConfig::load();
    let model_path = config.model_path.to_string_lossy().to_string();
    let voices_path = config.voices_path.to_string_lossy().to_string();

    let (stream, stream_handle) =
        rodio::OutputStream::try_default().expect("Failed to open audio output");
    let sink = Sink::try_new(&stream_handle).expect("Failed to create audio sink");
    Box::leak(Box::new(stream));

    let audio_player = Arc::new(std::sync::Mutex::new(AudioPlayer::new(sink)));
    let tts_engine = tts::TtsEngine::new(model_path, voices_path);

    let (msg_tx, msg_rx) = mpsc::channel::<pipe::PipeMessage>();
    let (status_tx, status_rx) = mpsc::channel::<bool>();
    let pipe_client = pipe::PipeClient::new();

    let tts_loaded = if config.model_path.exists() && config.voices_path.exists() {
        let rt = tokio::runtime::Runtime::new().unwrap();
        rt.block_on(tts_engine.load()).is_ok()
    } else {
        false
    };

    tauri::Builder::default()
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(tauri_plugin_shell::init())
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_process::init())
        .setup(move |app| {
            app.manage(AppState {
                config: RwLock::new(config),
                tts: tts_engine,
                audio: audio_player,
                pipe_client,
                pipe_running: RwLock::new(false),
                msg_tx,
                status_tx,
                tts_loaded: RwLock::new(tts_loaded),
            });

            // Spawn message processing AFTER state is registered
            let app_handle = app.handle().clone();
            std::thread::spawn(move || {
                process_background(app_handle, msg_rx, status_rx);
            });

            // Check for updates in background
            let handle = app.handle().clone();
            tauri::async_runtime::spawn(async move {
                if let Err(e) = check_for_update(handle).await {
                    eprintln!("[updater] error: {e}");
                }
            });

            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            get_available_voices,
            get_current_voice,
            set_voice,
            get_speed,
            set_speed,
            get_volume,
            set_volume,
            start_pipe,
            stop_pipe,
            test_voice,
            preview_voice,
            get_config,
            check_files,
            trigger_download,
            get_queue_depth,
            get_radio_effect,
            set_radio_effect,
            get_favorite_voices,
            toggle_favorite_voice,
            get_ui_scale,
            set_ui_scale,
            get_blacklisted_players,
            toggle_blacklist_player,
            get_player_voice_overrides,
            set_player_voice_override,
            remove_player_voice_override,
            get_signal_quality,
            set_signal_quality,
            get_dsp_depth,
            set_dsp_depth,
            get_player_dsp_overrides,
            set_player_dsp_override,
            remove_player_dsp_override,
            get_auto_assign,
            set_auto_assign,
            close_app,
            get_game_path,
            set_game_path,
            check_plugin_installed,
            install_plugin,
            detect_game_path,
        ])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}

async fn check_for_update(app: tauri::AppHandle) -> tauri_plugin_updater::Result<()> {
    if let Some(update) = app.updater()?.check().await? {
        println!("[updater] update found: v{}", update.version);
        update
            .download_and_install(
                |chunk, total| {
                    if let Some(total) = total {
                        let pct = (chunk as f64 / total as f64 * 100.0) as u32;
                        println!("[updater] downloading... {pct}%");
                    }
                },
                || println!("[updater] download complete, installing..."),
            )
            .await?;
        eprintln!("[updater] restarting to apply update");
        app.restart();
    } else {
        println!("[updater] no update available");
    }
    Ok(())
}

fn process_background(
    app_handle: tauri::AppHandle,
    msg_rx: mpsc::Receiver<pipe::PipeMessage>,
    status_rx: mpsc::Receiver<bool>,
) {
    let mut msg_queue: VecDeque<pipe::PipeMessage> = VecDeque::new();
    let mut synthesizing = false;

    loop {
        while let Ok(status) = status_rx.try_recv() {
            eprintln!("[bg] emitting pipe-status: connected={}", status);
            let _ = app_handle.emit("pipe-status", serde_json::json!({"connected": status}));
        }

        while let Ok(msg) = msg_rx.try_recv() {
            eprintln!(
                "[bg] chat-message: t={} p={} m={} r={}",
                msg.msg_type, msg.player, msg.message, msg.run_tts
            );
            let voice = {
                let state = app_handle.state::<AppState>();
                let config = state.config.read().unwrap();
                resolve_player_voice(&config, &msg.player, &tts::get_all_voice_metadata())
            };
            let _ = app_handle.emit(
                "chat-message",
                serde_json::json!({
                    "msg_type": msg.msg_type,
                    "player": msg.player,
                    "message": msg.message,
                    "voice": voice,
                }),
            );
            msg_queue.push_back(msg);
            let _ = app_handle.emit(
                "queue-update",
                serde_json::json!({"depth": msg_queue.len()}),
            );
        }

        if !synthesizing {
            if let Some(msg) = msg_queue.pop_front() {
                synthesizing = true;
                let _ = app_handle.emit(
                    "queue-update",
                    serde_json::json!({"depth": msg_queue.len()}),
                );

                if msg.player.is_empty() {
                    eprintln!("[bg] empty player, skipping tts");
                    synthesizing = false;
                    continue;
                }

                let state = app_handle.state::<AppState>();

                let is_blacklisted = {
                    let config = state.config.read().unwrap();
                    config.blacklisted_players.contains(&msg.player)
                };

                if is_blacklisted {
                    eprintln!("[bg] player blacklisted, skipping tts: {}", msg.player);
                    synthesizing = false;
                    continue;
                }

                if !*state.tts_loaded.read().unwrap() {
                    eprintln!("[bg] tts not loaded, skipping");
                    synthesizing = false;
                    continue;
                }

                let (voice, speed, volume, radio_effect, signal_quality, player_dsp, dsp_depth) = {
                    let config = state.config.read().unwrap();
                    let voice = resolve_player_voice(&config, &msg.player, &tts::get_all_voice_metadata());
                    let dsp = config.player_dsp_overrides.get(&msg.player).cloned();
                    (
                        voice,
                        config.speed,
                        config.volume,
                        config.radio_effect,
                        config.signal_quality,
                        dsp,
                        config.dsp_depth,
                    )
                };

                let text = msg.message.clone();

                eprintln!(
                    "[bg] synthesizing tts: voice={} speed={} text={}",
                    voice, speed, text
                );
                let rt = tokio::runtime::Runtime::new().unwrap();
                match rt.block_on(state.tts.synthesize(&text, &voice, speed)) {
                    Ok(samples) => {
                        eprintln!("[bg] tts ok: {} samples", samples.len());
                        let audio = state.audio.lock().unwrap();
                        if radio_effect {
                            audio.play_with_radio(
                                samples,
                                24000,
                                volume,
                                200,
                                signal_quality,
                                &msg.player,
                                player_dsp.as_ref(),
                                dsp_depth,
                            );
                        } else {
                            audio.play_samples(samples, 24000, volume);
                        }
                        drop(audio);
                        let _ = app_handle.emit("speaking", serde_json::json!({"text": text}));
                    }
                    Err(e) => {
                        eprintln!("[bg] tts error: {}", e);
                        let _ = app_handle.emit("error", serde_json::json!({"message": e}));
                    }
                }
                synthesizing = false;
            }
        }

        if msg_queue.is_empty() && !synthesizing {
            match msg_rx.recv_timeout(std::time::Duration::from_millis(200)) {
                Ok(msg) => {
                    eprintln!(
                        "[bg] chat-message: t={} p={} m={} r={}",
                        msg.msg_type, msg.player, msg.message, msg.run_tts
                    );
                    let voice = {
                        let state = app_handle.state::<AppState>();
                        let config = state.config.read().unwrap();
                        resolve_player_voice(&config, &msg.player, &tts::get_all_voice_metadata())
                    };
                    let _ = app_handle.emit(
                        "chat-message",
                        serde_json::json!({
                            "msg_type": msg.msg_type,
                            "player": msg.player,
                            "message": msg.message,
                            "voice": voice,
                        }),
                    );
                    msg_queue.push_back(msg);
                    let _ = app_handle.emit(
                        "queue-update",
                        serde_json::json!({"depth": msg_queue.len()}),
                    );
                }
                Err(mpsc::RecvTimeoutError::Timeout) => {}
                Err(mpsc::RecvTimeoutError::Disconnected) => {
                    eprintln!("[bg] msg_rx disconnected, shutting down");
                    break;
                }
            }
        } else {
            std::thread::sleep(std::time::Duration::from_millis(50));
        }
    }
}
