use kokoros::tts::koko::TTSKoko;
use serde::Serialize;
use std::sync::Arc;
use tokio::sync::Mutex;

#[derive(Debug, Clone, Serialize)]
pub struct VoiceInfo {
    pub id: String,
    pub name: String,
    pub gender: String,
}

pub fn get_all_voice_metadata() -> Vec<VoiceInfo> {
    voice_metadata()
}

fn voice_metadata() -> Vec<VoiceInfo> {
    vec![
        VoiceInfo {
            id: "af_heart".into(),
            name: "Heart".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_alloy".into(),
            name: "Alloy".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_aoede".into(),
            name: "Aoede".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_bella".into(),
            name: "Bella".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_jessica".into(),
            name: "Jessica".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_kore".into(),
            name: "Kore".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_nicole".into(),
            name: "Nicole".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_nova".into(),
            name: "Nova".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_river".into(),
            name: "River".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_sarah".into(),
            name: "Sarah".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "af_sky".into(),
            name: "Sky".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "am_adam".into(),
            name: "Adam".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_echo".into(),
            name: "Echo".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_eric".into(),
            name: "Eric".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_fenrir".into(),
            name: "Fenrir".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_liam".into(),
            name: "Liam".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_michael".into(),
            name: "Michael".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_onyx".into(),
            name: "Onyx".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_puck".into(),
            name: "Puck".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "am_santa".into(),
            name: "Santa".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "bf_emma".into(),
            name: "Emma".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "bf_isabella".into(),
            name: "Isabella".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "bf_alice".into(),
            name: "Alice".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "bf_lily".into(),
            name: "Lily".into(),
            gender: "F".into(),
        },
        VoiceInfo {
            id: "bm_george".into(),
            name: "George".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "bm_lewis".into(),
            name: "Lewis".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "bm_daniel".into(),
            name: "Daniel".into(),
            gender: "M".into(),
        },
        VoiceInfo {
            id: "bm_fable".into(),
            name: "Fable".into(),
            gender: "M".into(),
        },
    ]
}

pub struct TtsEngine {
    inner: Arc<Mutex<Option<TTSKoko>>>,
    model_path: String,
    voices_path: String,
}

impl TtsEngine {
    pub fn new(model_path: String, voices_path: String) -> Self {
        Self {
            inner: Arc::new(Mutex::new(None)),
            model_path,
            voices_path,
        }
    }

    pub async fn load(&self) -> Result<(), String> {
        let tts = TTSKoko::new(&self.model_path, &self.voices_path).await;
        let mut guard = self.inner.lock().await;
        *guard = Some(tts);
        Ok(())
    }

    pub async fn get_available_voices(&self) -> Vec<VoiceInfo> {
        let guard = self.inner.lock().await;
        let ids = match &*guard {
            Some(tts) => tts.get_available_voices(),
            None => vec![],
        };
        let all = voice_metadata();
        ids.into_iter()
            .filter_map(|id| all.iter().find(|v| v.id == id).cloned())
            .collect()
    }

    pub async fn synthesize(
        &self,
        text: &str,
        voice: &str,
        speed: f32,
    ) -> Result<Vec<f32>, String> {
        let guard = self.inner.lock().await;
        match &*guard {
            Some(tts) => tts
                .tts_raw_audio(text, "en-us", voice, speed, None, None, None, None)
                .map_err(|e| format!("TTS synthesis failed: {}", e)),
            None => Err("TTS engine not loaded".into()),
        }
    }

    pub async fn is_loaded(&self) -> bool {
        self.inner.lock().await.is_some()
    }
}
