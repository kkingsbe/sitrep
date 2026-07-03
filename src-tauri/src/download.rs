use std::path::Path;
use std::sync::Arc;
use std::sync::Mutex;

pub type ProgressCallback = Arc<Mutex<Option<Box<dyn Fn(u64, u64) + Send>>>>;

pub async fn download_file(
    url: &str,
    dest: &Path,
    on_progress: ProgressCallback,
) -> Result<(), String> {
    if let Some(parent) = dest.parent() {
        std::fs::create_dir_all(parent)
            .map_err(|e| format!("Failed to create directory: {}", e))?;
    }

    let response = reqwest::get(url)
        .await
        .map_err(|e| format!("Download request failed: {}", e))?;

    let total = response.content_length().unwrap_or(0);
    let mut downloaded: u64 = 0;

    let mut file = tokio::fs::File::create(dest)
        .await
        .map_err(|e| format!("Failed to create file: {}", e))?;

    let mut stream = response.bytes_stream();

    use futures_util::StreamExt;
    while let Some(chunk) = stream.next().await {
        let chunk = chunk.map_err(|e| format!("Download stream error: {}", e))?;
        downloaded += chunk.len() as u64;

        use tokio::io::AsyncWriteExt;
        file.write_all(&chunk)
            .await
            .map_err(|e| format!("File write error: {}", e))?;

        let cb = on_progress.lock().unwrap();
        if let Some(ref f) = *cb {
            f(downloaded, total);
        }
    }

    Ok(())
}

pub fn file_size(path: &Path) -> u64 {
    std::fs::metadata(path).map(|m| m.len()).unwrap_or(0)
}

pub const MODEL_URL: &str = "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/kokoro-v1.0.onnx";
pub const VOICES_URL: &str = "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/voices-v1.0.bin";
pub const PLUGIN_URL: &str = "https://pub-2ae322d834bf41d2a2206155245a687f.r2.dev/Sitrep.dll";
