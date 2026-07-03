use rand::Rng;
use rodio::{Sink, Source};
use std::f32::consts::PI;
use std::time::Duration;

use crate::config::PlayerDspConfig;

// ═══════════════════════════════════════════════
// AudioPlayer
// ═══════════════════════════════════════════════

pub struct AudioPlayer {
    sink: Sink,
}

impl AudioPlayer {
    pub fn new(sink: Sink) -> Self {
        Self { sink }
    }

    pub fn play_samples(&self, samples: Vec<f32>, sample_rate: u32, volume: f32) {
        let samples: Vec<f32> = samples.into_iter().map(|s| s * volume).collect();
        let source = FloatWaveSource {
            samples,
            sample_rate,
            pos: 0,
        };
        self.sink.append(source);
    }

    pub fn play_with_radio(
        &self,
        tts_samples: Vec<f32>,
        sample_rate: u32,
        volume: f32,
        squelch_ms: u64,
        signal_quality: f32,
        player_name: &str,
        player_dsp: Option<&PlayerDspConfig>,
        dsp_depth: f32,
    ) {
        let seed = hash_player_name(player_name);
        let mut channel = RadioChannel::new(sample_rate, signal_quality, seed, player_dsp);

        let processed = channel.process_buffer(&tts_samples);

        // Wet/dry mix
        let depth = dsp_depth.clamp(0.0, 1.0);
        let mixed: Vec<f32> = tts_samples
            .iter()
            .zip(processed.iter())
            .map(|(dry, wet)| dry * (1.0 - depth) + wet * depth)
            .collect();

        let squelch_pre = channel.generate_squelch(squelch_ms, true);
        let squelch_post = channel.generate_squelch(squelch_ms, true);

        let scaled: Vec<f32> = mixed.into_iter().map(|s| s * volume).collect();

        let mut combined =
            Vec::with_capacity(squelch_pre.len() + scaled.len() + squelch_post.len());
        combined.extend(squelch_pre);
        combined.extend(scaled);
        combined.extend(squelch_post);

        let source = FloatWaveSource {
            samples: combined,
            sample_rate,
            pos: 0,
        };
        self.sink.append(source);
    }

    pub fn stop(&self) {
        self.sink.stop();
    }

    pub fn is_playing(&self) -> bool {
        !self.sink.empty()
    }

    pub fn queue_depth(&self) -> usize {
        self.sink.len()
    }
}

// ═══════════════════════════════════════════════
// Biquad Filter
// ═══════════════════════════════════════════════

struct Biquad {
    b0: f32,
    b1: f32,
    b2: f32,
    a1: f32,
    a2: f32,
    x1: f32,
    x2: f32,
    y1: f32,
    y2: f32,
}

impl Biquad {
    fn lowpass(sample_rate: f32, freq: f32, q: f32) -> Self {
        let w0 = 2.0 * PI * freq / sample_rate;
        let alpha = w0.sin() / (2.0 * q);
        let cos_w0 = w0.cos();
        let a0 = 1.0 + alpha;
        Self {
            b0: (1.0 - cos_w0) / 2.0 / a0,
            b1: (1.0 - cos_w0) / a0,
            b2: (1.0 - cos_w0) / 2.0 / a0,
            a1: (-2.0 * cos_w0) / a0,
            a2: (1.0 - alpha) / a0,
            x1: 0.0,
            x2: 0.0,
            y1: 0.0,
            y2: 0.0,
        }
    }

    fn highpass(sample_rate: f32, freq: f32, q: f32) -> Self {
        let w0 = 2.0 * PI * freq / sample_rate;
        let alpha = w0.sin() / (2.0 * q);
        let cos_w0 = w0.cos();
        let a0 = 1.0 + alpha;
        Self {
            b0: (1.0 + cos_w0) / 2.0 / a0,
            b1: -(1.0 + cos_w0) / a0,
            b2: (1.0 + cos_w0) / 2.0 / a0,
            a1: (-2.0 * cos_w0) / a0,
            a2: (1.0 - alpha) / a0,
            x1: 0.0,
            x2: 0.0,
            y1: 0.0,
            y2: 0.0,
        }
    }

    fn bandpass(sample_rate: f32, freq: f32, q: f32) -> Self {
        let w0 = 2.0 * PI * freq / sample_rate;
        let alpha = w0.sin() / (2.0 * q);
        let cos_w0 = w0.cos();
        let a0 = 1.0 + alpha;
        Self {
            b0: alpha / a0,
            b1: 0.0,
            b2: -alpha / a0,
            a1: (-2.0 * cos_w0) / a0,
            a2: (1.0 - alpha) / a0,
            x1: 0.0,
            x2: 0.0,
            y1: 0.0,
            y2: 0.0,
        }
    }

    fn peaking(sample_rate: f32, freq: f32, q: f32, gain_db: f32) -> Self {
        let w0 = 2.0 * PI * freq / sample_rate;
        let alpha = w0.sin() / (2.0 * q);
        let cos_w0 = w0.cos();
        let a = 10.0f32.powf(gain_db / 40.0);
        let a0 = 1.0 + alpha / a;
        Self {
            b0: (1.0 + alpha * a) / a0,
            b1: (-2.0 * cos_w0) / a0,
            b2: (1.0 - alpha * a) / a0,
            a1: (-2.0 * cos_w0) / a0,
            a2: (1.0 - alpha / a) / a0,
            x1: 0.0,
            x2: 0.0,
            y1: 0.0,
            y2: 0.0,
        }
    }

    fn process(&mut self, input: f32) -> f32 {
        let output = self.b0 * input + self.b1 * self.x1 + self.b2 * self.x2
            - self.a1 * self.y1
            - self.a2 * self.y2;
        self.x2 = self.x1;
        self.x1 = input;
        self.y2 = self.y1;
        self.y1 = output;
        output
    }
}

// ═══════════════════════════════════════════════
// Compressor / AGC
// ═══════════════════════════════════════════════

struct Compressor {
    envelope: f32,
    attack_coeff: f32,
    release_coeff: f32,
}

impl Compressor {
    fn new(sample_rate: f32) -> Self {
        let attack_tau = 0.001;
        let release_tau = 0.050;
        Self {
            envelope: 0.0,
            attack_coeff: (-1.0 / (sample_rate * attack_tau)).exp(),
            release_coeff: (-1.0 / (sample_rate * release_tau)).exp(),
        }
    }

    fn process(&mut self, input: f32) -> f32 {
        let abs_input = input.abs();
        let coeff = if abs_input > self.envelope {
            self.attack_coeff
        } else {
            self.release_coeff
        };
        self.envelope = self.envelope * coeff + abs_input * (1.0 - coeff);

        let threshold = 0.08;
        let ratio = 8.0;
        let makeup = 2.0;

        let gain_db = if self.envelope > threshold {
            let excess_db = 20.0 * (self.envelope / threshold).log10();
            -excess_db * (1.0 - 1.0 / ratio)
        } else {
            0.0
        };

        let gain_linear = 10.0f32.powf(gain_db / 20.0);
        input * gain_linear * makeup
    }
}

// ═══════════════════════════════════════════════
// CVSD Codec (Continuously Variable Slope Delta)
// ═══════════════════════════════════════════════

struct CvsdCodec {
    estimate: f32,
    step_size: f32,
    last_bits: [u8; 3],
    decim_phase: u32,
    decim_ratio: u32,
}

impl CvsdCodec {
    fn new(sample_rate: f32) -> Self {
        let bit_rate = 16000.0;
        Self {
            estimate: 0.0,
            step_size: 0.02,
            last_bits: [0; 3],
            decim_phase: 0,
            decim_ratio: (sample_rate / bit_rate).round() as u32,
        }
    }

    fn process(&mut self, input: f32) -> f32 {
        self.decim_phase += 1;
        if self.decim_phase < self.decim_ratio {
            return self.estimate;
        }
        self.decim_phase = 0;

        let bit = if input > self.estimate { 1u8 } else { 0u8 };

        self.last_bits[2] = self.last_bits[1];
        self.last_bits[1] = self.last_bits[0];
        self.last_bits[0] = bit;

        if self.last_bits[0] == self.last_bits[1] && self.last_bits[1] == self.last_bits[2] {
            self.step_size *= 1.5;
        } else {
            self.step_size *= 0.9;
        }
        self.step_size = self.step_size.clamp(0.001, 0.3);

        if bit == 1 {
            self.estimate += self.step_size;
        } else {
            self.estimate -= self.step_size;
        }
        self.estimate = self.estimate.clamp(-1.0, 1.0);

        self.estimate
    }
}

// ═══════════════════════════════════════════════
// RadioChannel — Full DSP Chain
// ═══════════════════════════════════════════════

pub struct RadioChannel {
    sample_rate: f32,
    highpass: Biquad,
    lowpass: Biquad,
    resonant_peak: Biquad,
    compressor: Compressor,
    cvsd_codec: CvsdCodec,
    noise_level: f32,
    hum_level: f32,
    hum_phase: f32,
    flutter_freq: f32,
    flutter_depth: f32,
    dropout_prob: f32,
    crackle_prob: f32,
    rng: rand::rngs::ThreadRng,
}

impl RadioChannel {
    pub fn new(
        sample_rate: u32,
        signal_quality: f32,
        player_seed: u64,
        player_dsp: Option<&PlayerDspConfig>,
    ) -> Self {
        let sr = sample_rate as f32;

        let (filter_offset, noise_off, hum_off, _drive_off) = match player_dsp {
            Some(dsp) => (
                dsp.filter_offset
                    .unwrap_or_else(|| seed_f32(player_seed, 0.0, 1.0)),
                dsp.noise_floor_offset
                    .unwrap_or_else(|| seed_f32(player_seed + 1, 0.0, 1.0)),
                dsp.hum_offset
                    .unwrap_or_else(|| seed_f32(player_seed + 2, 0.0, 1.0)),
                dsp.drive_offset
                    .unwrap_or_else(|| seed_f32(player_seed + 3, 0.0, 1.0)),
            ),
            None => (
                seed_f32(player_seed, 0.0, 1.0),
                seed_f32(player_seed + 1, 0.0, 1.0),
                seed_f32(player_seed + 2, 0.0, 1.0),
                seed_f32(player_seed + 3, 0.0, 1.0),
            ),
        };

        let hp_freq = 300.0 * (0.9 + filter_offset * 0.2);
        let lp_freq = 3000.0 * (0.9 + filter_offset * 0.2);
        let peak_freq = 2300.0 * (0.9 + filter_offset * 0.2);

        let noise_base = 0.035 * (0.7 + noise_off * 0.6);
        let hum_base = 0.010 * (0.7 + hum_off * 0.6);

        let sq = signal_quality.max(0.01);

        Self {
            sample_rate: sr,
            highpass: Biquad::highpass(sr, hp_freq, 0.707),
            lowpass: Biquad::lowpass(sr, lp_freq, 0.707),
            resonant_peak: Biquad::peaking(sr, peak_freq, 2.0, 5.0),
            compressor: Compressor::new(sr),
            cvsd_codec: CvsdCodec::new(sr),
            noise_level: noise_base * (1.0 + 2.0 * (1.0 - sq)),
            hum_level: hum_base * (1.0 + 0.5 * (1.0 - sq)),
            hum_phase: 0.0,
            flutter_freq: 2.0 + seed_f32(player_seed + 4, 0.0, 1.0) * 4.0,
            flutter_depth: 0.15 * (1.0 - sq),
            dropout_prob: 0.0005 * (1.0 - sq),
            crackle_prob: 0.0002 * (1.0 - sq),
            rng: rand::thread_rng(),
        }
    }

    pub fn process_buffer(&mut self, tts_samples: &[f32]) -> Vec<f32> {
        let len = tts_samples.len();
        if len == 0 {
            return Vec::new();
        }

        // Stage 1-4: HP → Compressor → Saturation → LP + Resonant Peak
        let mut processed: Vec<f32> = Vec::with_capacity(len);
        for &s in tts_samples {
            let hp = self.highpass.process(s);
            let comp = self.compressor.process(hp);
            let sat = soft_clip(comp);
            let lp = self.lowpass.process(sat);
            let peak = self.resonant_peak.process(lp);
            processed.push(peak);
        }

        // Stage 5: Mix in noise floor, hum, crackle, flutter, dropouts
        let noise_buf = self.generate_noise_floor(len);
        let hum_buf = self.generate_hum(len);

        let mut rng = rand::thread_rng();

        // Pre-generate dropout regions
        let mut dropout_mask = vec![1.0f32; len];
        let mut i = 0;
        while i < len {
            if rng.gen::<f32>() < self.dropout_prob && self.dropout_prob > 0.0 {
                let dropout_len = rng.gen_range(10..50) as usize;
                let depth = 0.2 + rng.gen::<f32>() * 0.3;
                let end = (i + dropout_len).min(len);
                for j in i..end {
                    dropout_mask[j] = depth;
                }
                i = end;
            } else {
                i += 1;
            }
        }

        // Pre-generate crackle positions
        let mut crackle_positions = Vec::new();
        if self.crackle_prob > 0.0 {
            for i in 0..len {
                if rng.gen::<f32>() < self.crackle_prob {
                    crackle_positions.push(i);
                }
            }
        }

        for i in 0..len {
            let t = i as f32 / self.sample_rate;
            let flutter = 1.0 - self.flutter_depth * (2.0 * PI * self.flutter_freq * t).sin().abs();
            let noise = noise_buf[i] * self.noise_level * flutter;
            let hum = hum_buf[i] * self.hum_level;

            processed[i] = processed[i] * dropout_mask[i] + noise + hum;
        }

        // Apply crackle (through bandpass filter for authentic timbre)
        if !crackle_positions.is_empty() {
            let mut crackle_bp = Biquad::bandpass(self.sample_rate, 1000.0, 2.0);
            for &pos in &crackle_positions {
                if pos < len {
                    let spike = rng.gen::<f32>() * 0.3;
                    let shaped = crackle_bp.process(spike);
                    processed[pos] += shaped;
                }
            }
        }

        // Stage 6: CVSD bitcrush
        for s in &mut processed {
            *s = self.cvsd_codec.process(*s);
        }

        processed
    }

    pub fn generate_squelch(&mut self, duration_ms: u64, include_click: bool) -> Vec<f32> {
        let num_samples = (self.sample_rate as f64 * duration_ms as f64 / 1000.0) as usize;
        if num_samples == 0 {
            return Vec::new();
        }

        let mut samples = vec![0.0f32; num_samples];

        // PTT click at start
        if include_click {
            let click_len = (self.sample_rate * 0.003) as usize;
            let click_start = 2;
            for i in 0..click_len.min(num_samples.saturating_sub(click_start)) {
                let idx = click_start + i;
                if idx < num_samples {
                    let fade = 1.0 - i as f32 / click_len as f32;
                    samples[idx] = 0.5 * fade;
                }
            }
        }

        // White noise
        for s in &mut samples {
            *s += self.rng.gen::<f32>() * 2.0 - 1.0;
        }

        // Bandpass filter
        let mut bp = Biquad::bandpass(self.sample_rate, 1000.0, 2.0);
        for s in &mut samples {
            *s = bp.process(*s);
        }

        // Fade envelope
        let fade_len = (self.sample_rate * 0.020) as usize;
        let fade_len = fade_len.min(num_samples / 2);
        for i in 0..fade_len {
            let t = i as f32 / fade_len as f32;
            samples[i] *= t * 0.25;
            samples[num_samples - 1 - i] *= t * 0.25;
        }

        samples
    }

    fn generate_noise_floor(&mut self, num_samples: usize) -> Vec<f32> {
        let mut samples = vec![0.0f32; num_samples];
        for s in &mut samples {
            *s = self.rng.gen::<f32>() * 2.0 - 1.0;
        }
        let mut bp = Biquad::bandpass(self.sample_rate, 1000.0, 2.0);
        for s in &mut samples {
            *s = bp.process(*s);
        }
        samples
    }

    fn generate_hum(&mut self, num_samples: usize) -> Vec<f32> {
        let mut samples = vec![0.0f32; num_samples];
        let fundamental = 400.0;
        for i in 0..num_samples {
            let t = i as f32 / self.sample_rate;
            let pos = self.hum_phase + 2.0 * PI * fundamental * t;
            samples[i] = pos.sin() + 0.5 * (2.0 * pos).sin();
        }
        self.hum_phase = (self.hum_phase
            + 2.0 * PI * fundamental * num_samples as f32 / self.sample_rate)
            % (2.0 * PI);
        samples
    }
}

// ═══════════════════════════════════════════════
// Helpers
// ═══════════════════════════════════════════════

fn soft_clip(sample: f32) -> f32 {
    if sample > 0.0 {
        1.0 - (-sample * 2.0).exp()
    } else {
        -1.0 + (sample * 2.0).exp()
    }
}

pub fn hash_player_name(name: &str) -> u64 {
    let mut hash: u64 = 5381;
    for b in name.bytes() {
        hash = hash.wrapping_mul(33).wrapping_add(b as u64);
    }
    hash
}

fn seed_f32(hash: u64, min: f32, max: f32) -> f32 {
    let bits = (hash ^ (hash >> 16)).wrapping_mul(0x45d9f3b);
    let bits = bits ^ (bits >> 16);
    let normalized = (bits & 0xFFFF) as f32 / 65535.0;
    min + normalized * (max - min)
}

// ═══════════════════════════════════════════════
// FloatWaveSource
// ═══════════════════════════════════════════════

struct FloatWaveSource {
    samples: Vec<f32>,
    sample_rate: u32,
    pos: usize,
}

impl Iterator for FloatWaveSource {
    type Item = f32;

    fn next(&mut self) -> Option<f32> {
        if self.pos < self.samples.len() {
            let s = self.samples[self.pos];
            self.pos += 1;
            Some(s)
        } else {
            None
        }
    }
}

impl Source for FloatWaveSource {
    fn current_frame_len(&self) -> Option<usize> {
        Some(self.samples.len().saturating_sub(self.pos))
    }

    fn channels(&self) -> u16 {
        1
    }

    fn sample_rate(&self) -> u32 {
        self.sample_rate
    }

    fn total_duration(&self) -> Option<Duration> {
        Some(Duration::from_secs_f64(
            self.samples.len() as f64 / self.sample_rate as f64,
        ))
    }
}
