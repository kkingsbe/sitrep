use serde::Deserialize;
use std::io::Read;
use std::net::TcpStream;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc};
use std::time::Duration;

#[derive(Debug, Clone, Deserialize)]
pub struct PipeMessage {
    #[serde(rename = "t")]
    pub msg_type: String,
    #[serde(rename = "p")]
    pub player: String,
    #[serde(rename = "m")]
    pub message: String,
    #[serde(rename = "r")]
    pub run_tts: bool,
    #[serde(rename = "d", default)]
    pub distance: Option<f32>,
}

pub struct PipeClient {
    cancel_flag: Arc<AtomicBool>,
}

impl PipeClient {
    pub fn new() -> Self {
        Self {
            cancel_flag: Arc::new(AtomicBool::new(false)),
        }
    }

    pub fn start(&self, msg_tx: mpsc::Sender<PipeMessage>, status_tx: mpsc::Sender<bool>) {
        self.cancel_flag.store(false, Ordering::Relaxed);
        let cancel = self.cancel_flag.clone();

        std::thread::spawn(move || {
            pipe_reader_loop(cancel, msg_tx, status_tx);
        });
    }

    pub fn stop(&self) {
        self.cancel_flag.store(true, Ordering::Relaxed);
    }
}

fn pipe_reader_loop(
    cancel: Arc<AtomicBool>,
    msg_tx: mpsc::Sender<PipeMessage>,
    status_tx: mpsc::Sender<bool>,
) {
    loop {
        if cancel.load(Ordering::Relaxed) {
            let _ = status_tx.send(false);
            return;
        }

        std::thread::sleep(Duration::from_secs(3));
        if cancel.load(Ordering::Relaxed) {
            let _ = status_tx.send(false);
            return;
        }

        let stream = match TcpStream::connect("127.0.0.1:49152") {
            Ok(s) => {
                let _ = s.set_read_timeout(Some(Duration::from_millis(500)));
                s
            }
            Err(_) => {
                eprintln!("[pipe] connect failed, will retry");
                let _ = status_tx.send(false);
                continue;
            }
        };

        eprintln!("[pipe] status send: true (connected)");
        let _ = status_tx.send(true);

        let mut buf = [0u8; 4096];
        let mut partial = String::new();

        loop {
            if cancel.load(Ordering::Relaxed) {
                let _ = status_tx.send(false);
                return;
            }

            match stream.try_clone().and_then(|mut s| s.read(&mut buf)) {
                Ok(0) => {
                    eprintln!("[pipe] connection closed by server");
                    let _ = status_tx.send(false);
                    break;
                }
                Ok(n) => {
                    let chunk = &buf[..n];
                    partial.push_str(&String::from_utf8_lossy(chunk));

                    loop {
                        match partial.find('\n') {
                            Some(idx) => {
                                let line = partial[..idx].trim().to_string();
                                partial = partial[idx + 1..].to_string();
                                if !line.is_empty() {
                                    match serde_json::from_str::<PipeMessage>(&line) {
                                        Ok(msg) => {
                                            let _ = msg_tx.send(msg);
                                        }
                                        Err(e) => {
                                            eprintln!("[pipe] json parse error: {} for line: {}", e, line);
                                        }
                                    }
                                }
                            }
                            None => break,
                        }
                    }
                }
                Err(e) if e.kind() == std::io::ErrorKind::WouldBlock
                    || e.kind() == std::io::ErrorKind::TimedOut =>
                {
                    continue;
                }
                Err(e) => {
                    eprintln!("[pipe] read error: {}", e);
                    let _ = status_tx.send(false);
                    break;
                }
            }
        }
    }
}
