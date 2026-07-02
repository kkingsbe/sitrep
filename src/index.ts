import net from "net";
import { KokoroTTS } from "kokoro-js";
import Speaker from "speaker";

const PIPE_PATH = "\\\\.\\pipe\\ChatTtsBridge";

const queue: { player: string; message: string }[] = [];
let playing = false;
let kokoro: KokoroTTS;

const speaker = new Speaker({ channels: 1, bitDepth: 16, sampleRate: 24000 });

async function loadModel() {
  kokoro = await KokoroTTS.from_pretrained("onnx-community/Kokoro-82M-v1.0-ONNX", {
    dtype: "q8",
    device: "cpu",
  });
}

function play(text: string): Promise<void> {
  return kokoro.generate(text, { voice: "af_heart" }).then((raw) => {
    const int16 = new Int16Array(raw.audio.length);
    for (let i = 0; i < raw.audio.length; i++) {
      const s = Math.max(-1, Math.min(1, raw.audio[i]));
      int16[i] = s < 0 ? s * 0x8000 : s * 0x7fff;
    }
    const buf = Buffer.from(int16.buffer);
    const durationMs = (raw.audio.length / 24000) * 1000;
    speaker.write(buf);
    return new Promise<void>((resolve) => setTimeout(resolve, durationMs));
  });
}

function processNext() {
  if (queue.length === 0) {
    playing = false;
    return;
  }
  playing = true;
  const item = queue.shift()!;
  const label = item.player ? `${item.player}: ${item.message}` : item.message;
  console.log(`\n[Chat] ${label}`);
  play(item.message).catch((err) => console.error("TTS error:", err)).then(processNext);
}

function enqueue(player: string, message: string) {
  queue.push({ player, message });
  if (!playing) processNext();
}

async function main() {
  console.log("Nuclear Option Chat TTS Bridge Companion");
  console.log("========================================");
  await loadModel();

  function connect() {
    console.log(`Connecting to ${PIPE_PATH}...`);
    const client = net.createConnection(PIPE_PATH);
    const buf: string[] = [];

    client.on("connect", () => {
      console.log("Connected to Nuclear Option. Waiting for chat...");
    });

    client.on("data", (data: Buffer) => {
      buf.push(data.toString("utf-8"));
      const all = buf.join("");
      const parts = all.split("\n");
      buf.length = 0;
      buf.push(parts.pop()!);
      for (const line of parts) {
        if (!line) continue;
        try {
          const msg = JSON.parse(line);
          const player = (msg.p as string) || "";
          const message = (msg.m as string) || "";
          if (message) enqueue(player, message);
        } catch {}
      }
    });

    client.on("error", (err: Error) => {
      console.error(`Pipe error: ${err.message}`);
      setTimeout(connect, 3000);
    });

    client.on("close", () => {
      console.log("Disconnected. Retrying in 3s...");
      setTimeout(connect, 3000);
    });
  }

  connect();
}

main();
