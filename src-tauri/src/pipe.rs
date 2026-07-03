use serde::Deserialize;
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

type WinHandle = *mut std::ffi::c_void;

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

        let handle = match unsafe { connect_pipe_sync() } {
            Ok(h) => h,
            Err(_) => {
                eprintln!("[pipe] connect failed, will retry");
                let _ = status_tx.send(false);
                continue;
            }
        };

        eprintln!("[pipe] status send: true (connected)");
        let _ = status_tx.send(true);

        let mut buf = vec![0u8; 4096];
        let mut partial = String::new();

        loop {
            if cancel.load(Ordering::Relaxed) {
                unsafe {
                    close_handle(handle);
                }
                let _ = status_tx.send(false);
                return;
            }

            let mut bytes_read: u32 = 0;
            let ok =
                unsafe { read_file(handle, buf.as_mut_ptr(), buf.len() as u32, &mut bytes_read) };

            if ok == 0 {
                let err = unsafe { GetLastError() };
                eprintln!("[pipe] ReadFile failed: err={} bytes={}", err, bytes_read);
                unsafe {
                    close_handle(handle);
                }
                eprintln!("[pipe] status send: false (read failed)");
                let _ = status_tx.send(false);
                break;
            }

            if bytes_read == 0 {
                eprintln!("[pipe] ReadFile returned 0 bytes (pipe closed by server)");
                unsafe {
                    close_handle(handle);
                }
                eprintln!("[pipe] status send: false (server closed)");
                let _ = status_tx.send(false);
                break;
            }

            let chunk = &buf[..bytes_read as usize];
            eprintln!(
                "[pipe] ReadFile: {} bytes: {:?}",
                bytes_read,
                String::from_utf8_lossy(chunk)
            );

            partial.push_str(&String::from_utf8_lossy(chunk));

            loop {
                match partial.find('\n') {
                    Some(idx) => {
                        let line = partial[..idx].trim().to_string();
                        partial = partial[idx + 1..].to_string();
                        if !line.is_empty() {
                            eprintln!("[pipe] parsed line: {}", line);
                            match serde_json::from_str::<PipeMessage>(&line) {
                                Ok(msg) => {
                                    eprintln!(
                                        "[pipe] sending msg: t={} p={} m={} r={}",
                                        msg.msg_type, msg.player, msg.message, msg.run_tts
                                    );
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
    }
}

unsafe fn connect_pipe_sync() -> Result<WinHandle, ()> {
    let pipe_name: Vec<u16> = "\\\\.\\pipe\\Sitrep\0".encode_utf16().collect();

    loop {
        let handle = create_file_w(
            pipe_name.as_ptr(),
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            std::ptr::null_mut(),
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            std::ptr::null_mut(),
        );

        if handle != INVALID_HANDLE_VALUE && !handle.is_null() {
            eprintln!("[pipe] Connected");
            return Ok(handle);
        }

        let err = GetLastError();
        if err == ERROR_PIPE_BUSY {
            eprintln!("[pipe] pipe busy, waiting for available instance...");
            WaitNamedPipeW(pipe_name.as_ptr(), 5000);
            continue;
        }

        eprintln!("[pipe] CreateFileW failed: err={}", err);
        return Err(());
    }
}

const INVALID_HANDLE_VALUE: *mut std::ffi::c_void = -1isize as *mut std::ffi::c_void;
const GENERIC_READ: u32 = 0x80000000;
const FILE_SHARE_READ: u32 = 0x00000001;
const FILE_SHARE_WRITE: u32 = 0x00000002;
const OPEN_EXISTING: u32 = 3;
const FILE_ATTRIBUTE_NORMAL: u32 = 0x80;
const ERROR_PIPE_BUSY: u32 = 231;

extern "system" {
    fn CreateFileW(
        lpFileName: *const u16,
        dwDesiredAccess: u32,
        dwShareMode: u32,
        lpSecurityAttributes: *mut std::ffi::c_void,
        dwCreationDisposition: u32,
        dwFlagsAndAttributes: u32,
        hTemplateFile: *mut std::ffi::c_void,
    ) -> WinHandle;

    fn ReadFile(
        hFile: WinHandle,
        lpBuffer: *mut u8,
        nNumberOfBytesToRead: u32,
        lpNumberOfBytesRead: *mut u32,
        lpOverlapped: *mut std::ffi::c_void,
    ) -> i32;

    fn CloseHandle(hObject: WinHandle) -> i32;

    fn GetLastError() -> u32;

    fn WaitNamedPipeW(lpNamedPipeName: *const u16, nTimeOut: u32) -> i32;
}

unsafe fn create_file_w(
    name: *const u16,
    access: u32,
    share: u32,
    security: *mut std::ffi::c_void,
    creation: u32,
    flags: u32,
    template_file: *mut std::ffi::c_void,
) -> WinHandle {
    CreateFileW(
        name,
        access,
        share,
        security,
        creation,
        flags,
        template_file,
    )
}

unsafe fn read_file(handle: WinHandle, buf: *mut u8, size: u32, bytes_read: *mut u32) -> i32 {
    ReadFile(handle, buf, size, bytes_read, std::ptr::null_mut())
}

unsafe fn close_handle(handle: WinHandle) {
    CloseHandle(handle);
}
