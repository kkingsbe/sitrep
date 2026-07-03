use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::path::PathBuf;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppConfig {
    pub selected_voice: String,
    pub speed: f32,
    pub volume: f32,
    pub model_path: PathBuf,
    pub voices_path: PathBuf,
    #[serde(default)]
    pub favorite_voices: Vec<String>,
    #[serde(default = "default_true")]
    pub radio_effect: bool,
    #[serde(default = "default_ui_scale")]
    pub ui_scale: f32,
    #[serde(default)]
    pub blacklisted_players: Vec<String>,
    #[serde(default)]
    pub player_voice_overrides: HashMap<String, String>,
    #[serde(default = "default_signal_quality")]
    pub signal_quality: f32,
    #[serde(default)]
    pub player_dsp_overrides: HashMap<String, PlayerDspConfig>,
    #[serde(default = "default_dsp_depth")]
    pub dsp_depth: f32,
    #[serde(default)]
    pub game_path: Option<PathBuf>,
    #[serde(default)]
    pub auto_assign_voices: bool,
}

fn default_true() -> bool {
    true
}

fn default_ui_scale() -> f32 {
    1.0
}

fn default_signal_quality() -> f32 {
    0.7
}

fn default_dsp_depth() -> f32 {
    1.0
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct PlayerDspConfig {
    pub filter_offset: Option<f32>,
    pub noise_floor_offset: Option<f32>,
    pub hum_offset: Option<f32>,
    pub drive_offset: Option<f32>,
}

impl Default for AppConfig {
    fn default() -> Self {
        let data_dir = dirs_or_default();
        Self {
            selected_voice: "af_heart".into(),
            speed: 1.0,
            volume: 3.0,
            model_path: data_dir.join("kokoro-v1.0.onnx"),
            voices_path: data_dir.join("voices-v1.0.bin"),
            favorite_voices: vec![],
            radio_effect: true,
            ui_scale: 1.0,
            blacklisted_players: vec![],
            player_voice_overrides: HashMap::new(),
            signal_quality: 0.7,
            player_dsp_overrides: HashMap::new(),
            dsp_depth: 1.0,
            game_path: None,
            auto_assign_voices: false,
        }
    }
}

fn dirs_or_default() -> PathBuf {
    #[cfg(target_os = "linux")]
    {
        let base = dirs::config_dir()
            .unwrap_or_else(|| PathBuf::from("."))
            .join("sitrep");
        let _ = std::fs::create_dir_all(&base);
        base
    }
    #[cfg(not(target_os = "linux"))]
    {
        let base = std::env::var("APPDATA")
            .map(PathBuf::from)
            .unwrap_or_else(|_| PathBuf::from("."))
            .join("sitrep");
        let _ = std::fs::create_dir_all(&base);
        base
    }
}

impl AppConfig {
    pub fn load() -> Self {
        let path = Self::config_path();
        std::fs::read_to_string(&path)
            .ok()
            .and_then(|s| serde_json::from_str(&s).ok())
            .unwrap_or_default()
    }

    pub fn save(&self) {
        let path = Self::config_path();
        if let Some(parent) = path.parent() {
            let _ = std::fs::create_dir_all(parent);
        }
        if let Ok(json) = serde_json::to_string_pretty(self) {
            let _ = std::fs::write(&path, json);
        }
    }

    fn config_path() -> PathBuf {
        dirs_or_default().join("config.json")
    }
}
