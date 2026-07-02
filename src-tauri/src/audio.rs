use rand::Rng;
use rodio::{Sink, Source};
use std::f32::consts::PI;
use std::time::Duration;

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

    pub fn play_with_radio(&self, tts_samples: Vec<f32>, sample_rate: u32, volume: f32, squelch_ms: u64) {
        let squelch_pre = generate_squelch(squelch_ms, sample_rate);
        let squelch_post = generate_squelch(squelch_ms, sample_rate);
        let filtered: Vec<f32> = apply_radio_filter(&tts_samples, sample_rate)
            .into_iter()
            .map(|s| s * volume)
            .collect();

        let mut combined = Vec::with_capacity(squelch_pre.len() + filtered.len() + squelch_post.len());
        combined.extend(squelch_pre);
        combined.extend(filtered);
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

fn generate_squelch(duration_ms: u64, sample_rate: u32) -> Vec<f32> {
    let num_samples = (sample_rate as f64 * duration_ms as f64 / 1000.0) as usize;
    let mut samples = vec![0.0f32; num_samples];

    let mut rng = rand::thread_rng();
    for s in &mut samples {
        *s = rng.gen::<f32>() * 2.0 - 1.0;
    }

    let mut bandpass = Biquad::bandpass(sample_rate as f32, 1000.0, 2.0);
    for s in &mut samples {
        *s = bandpass.process(*s);
    }

    let fade_len = (sample_rate as f64 * 0.020) as usize;
    let fade_len = fade_len.min(num_samples / 2);
    for i in 0..fade_len {
        let t = i as f32 / fade_len as f32;
        samples[i] *= t * 0.25;
        samples[num_samples - 1 - i] *= t * 0.25;
    }

    samples
}

fn apply_radio_filter(samples: &[f32], sample_rate: u32) -> Vec<f32> {
    let mut result = Vec::with_capacity(samples.len());
    let mut lowpass = Biquad::lowpass(sample_rate as f32, 3000.0, 0.707);
    let mut highpass = Biquad::highpass(sample_rate as f32, 300.0, 0.707);

    for s in samples {
        let filtered = lowpass.process(highpass.process(*s));
        let saturated = if filtered > 0.0 {
            1.0 - (-filtered * 2.0).exp()
        } else {
            -1.0 + (filtered * 2.0).exp()
        };
        result.push(saturated);
    }

    result
}

#[allow(dead_code)]
struct Biquad {
    b0: f32, b1: f32, b2: f32,
    a1: f32, a2: f32,
    x1: f32, x2: f32,
    y1: f32, y2: f32,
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
            x1: 0.0, x2: 0.0, y1: 0.0, y2: 0.0,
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
            x1: 0.0, x2: 0.0, y1: 0.0, y2: 0.0,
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
            x1: 0.0, x2: 0.0, y1: 0.0, y2: 0.0,
        }
    }

    fn process(&mut self, input: f32) -> f32 {
        let output = self.b0 * input + self.b1 * self.x1 + self.b2 * self.x2
            - self.a1 * self.y1 - self.a2 * self.y2;
        self.x2 = self.x1;
        self.x1 = input;
        self.y2 = self.y1;
        self.y1 = output;
        output
    }
}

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
