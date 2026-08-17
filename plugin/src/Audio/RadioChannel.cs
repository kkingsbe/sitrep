using System;
using System.Collections.Generic;
using Sitrep.Config;

namespace Sitrep.Audio
{
    public class RadioChannel
    {
        private readonly int _sampleRate;
        private readonly float _signalQuality;
        private readonly BiquadFilter _highpass;
        private readonly BiquadFilter _lowpass;
        private readonly BiquadFilter _peak;
        private readonly CvsdCodec _cvsd;
        private readonly Random _rng;
        private readonly uint _playerHash;
        private readonly float _filterOffset;
        private readonly float _noiseOffset;
        private readonly float _humOffset;
        private readonly float _driveOffset;

        private double _envelope;
        private double _attackCoeff;
        private double _releaseCoeff;
        private double _humPhase;

        public RadioChannel(int sampleRate, float signalQuality, string playerName, PlayerDspConfig playerDsp)
        {
            _sampleRate = sampleRate;
            _signalQuality = signalQuality;
            _playerHash = Djb2Hash(playerName ?? "");
            _rng = new Random((int)_playerHash);

            _filterOffset = Clamp01(playerDsp?.FilterOffset ?? SeedF32(_playerHash, 0.0f, 1.0f));
            _noiseOffset = Clamp01(playerDsp?.NoiseFloorOffset ?? SeedF32(_playerHash + 1, 0.0f, 1.0f));
            _humOffset = Clamp01(playerDsp?.HumOffset ?? SeedF32(_playerHash + 2, 0.0f, 1.0f));
            _driveOffset = Clamp01(playerDsp?.DriveOffset ?? SeedF32(_playerHash + 3, 0.0f, 1.0f));

            var hpFreq = (int)(300.0 * (0.9 + _filterOffset * 0.2));
            var lpFreq = (int)(3000.0 * (0.9 + _filterOffset * 0.2));
            var peakFreq = (int)(2300.0 * (0.9 + _filterOffset * 0.2));

            _highpass = BiquadFilter.Highpass(sampleRate, hpFreq, 0.707);
            _lowpass = BiquadFilter.Lowpass(sampleRate, lpFreq, 0.707);
            _peak = BiquadFilter.Peaking(sampleRate, peakFreq, 2.0, 5.0);
            _cvsd = new CvsdCodec(sampleRate, 16000);

            _envelope = 0.0;
            var attackTau = 0.001;
            var releaseTau = 0.050;
            _attackCoeff = Math.Exp(-1.0 / (sampleRate * attackTau));
            _releaseCoeff = Math.Exp(-1.0 / (sampleRate * releaseTau));
            _humPhase = 0.0;
        }

        public float[] ProcessBuffer(float[] samples)
        {
            var len = samples.Length;
            if (len == 0)
                return Array.Empty<float>();

            // Stage 1-4: HP → Compressor → Saturation → LP + Resonant Peak
            var processed = new float[len];
            for (int i = 0; i < len; i++)
            {
                var hp = _highpass.Process(samples[i]);
                var comp = Compress(hp);
                var sat = SoftClip((float)comp, _driveOffset);
                var lp = _lowpass.Process(sat);
                processed[i] = _peak.Process(lp);
            }

            // Stage 5a: Pre-generate noise floor (bandpass-filtered)
            var noiseBuf = GenerateNoiseFloor(len);
            var noiseLevel = NoiseLevel();

            // Stage 5b: Pre-generate hum
            var humBuf = GenerateHum(len);
            var humLevel = HumLevel();

            // Stage 5c: Pre-generate dropout mask (gated segments)
            var dropoutMask = GenerateDropoutMask(len);

            // Stage 5d: Pre-generate crackle positions
            var cracklePositions = GenerateCracklePositions(len);

            // Stage 5e: Apply noise, hum, flutter, dropout
            var flutterFreq = 2.0f + SeedF32(_playerHash, 0.0f, 1.0f) * 4.0f;
            var flutterDepth = (1.0f - _signalQuality) * 0.15f;

            for (int i = 0; i < len; i++)
            {
                var t = (float)i / _sampleRate;
                var flutter = 1.0f - flutterDepth * (float)Math.Abs(Math.Sin(2.0 * Math.PI * flutterFreq * t));
                var noise = noiseBuf[i] * noiseLevel * flutter;
                var hum = humBuf[i] * humLevel;

                processed[i] = processed[i] * dropoutMask[i] + noise + hum;
            }

            // Stage 5f: Apply crackle through bandpass filter
            if (cracklePositions.Count > 0)
            {
                var crackleBp = BiquadFilter.Bandpass(_sampleRate, 1000.0, 2.0);
                foreach (var pos in cracklePositions)
                {
                    if (pos < len)
                    {
                        var spike = (float)_rng.NextDouble() * 0.3f;
                        processed[pos] += crackleBp.Process(spike);
                    }
                }
            }

            // Stage 6: CVSD bitcrush
            for (int i = 0; i < len; i++)
                processed[i] = _cvsd.Process(processed[i]);

            return processed;
        }

        public float[] GenerateSquelch(long durationMs, bool includeClick, float volume = 1.0f)
        {
            var numSamples = (int)(_sampleRate * durationMs / 1000);
            if (numSamples == 0)
                return Array.Empty<float>();

            var result = new float[numSamples];

            if (includeClick)
            {
                var clickLen = (int)(_sampleRate * 0.003);
                var clickStart = 2;
                for (int i = 0; i < clickLen && clickStart + i < numSamples; i++)
                {
                    var idx = clickStart + i;
                    var fade = 1.0f - (float)i / clickLen;
                    result[idx] = 0.5f * fade;
                }
            }

            for (int i = 0; i < numSamples; i++)
                result[i] += (float)(_rng.NextDouble() * 2.0 - 1.0);

            var bp = BiquadFilter.Bandpass(_sampleRate, 1000.0, 2.0);
            for (int i = 0; i < numSamples; i++)
                result[i] = bp.Process(result[i]);

            var fadeLen = (int)(_sampleRate * 0.020);
            fadeLen = Math.Min(fadeLen, numSamples / 2);
            for (int i = 0; i < fadeLen; i++)
            {
                var t = (float)i / fadeLen;
                result[i] *= t * 0.25f;
                result[numSamples - 1 - i] *= t * 0.25f;
            }

            var sqVol = Clamp01(volume);
            if (sqVol < 1.0f)
            {
                for (int i = 0; i < numSamples; i++)
                    result[i] *= sqVol;
            }

            return result;
        }

        private double Compress(double input)
        {
            var absInput = Math.Abs(input);
            var coeff = absInput > _envelope ? _attackCoeff : _releaseCoeff;
            _envelope = _envelope * coeff + absInput * (1.0 - coeff);

            var threshold = 0.08;
            var ratio = 8.0;
            var makeup = 2.0;

            double gainLinear;
            if (_envelope > threshold)
            {
                var excessDb = 20.0 * Math.Log10(_envelope / threshold);
                var gainDb = -excessDb * (1.0 - 1.0 / ratio);
                gainLinear = Math.Pow(10.0, gainDb / 20.0);
            }
            else
            {
                gainLinear = 1.0;
            }

            return input * gainLinear * makeup;
        }

        private float[] GenerateNoiseFloor(int len)
        {
            var samples = new float[len];
            for (int i = 0; i < len; i++)
                samples[i] = (float)(_rng.NextDouble() * 2.0 - 1.0);

            var bp = BiquadFilter.Bandpass(_sampleRate, 1000.0, 2.0);
            for (int i = 0; i < len; i++)
                samples[i] = bp.Process(samples[i]);

            return samples;
        }

        private float NoiseLevel()
        {
            var noiseBase = 0.035f * (0.7f + _noiseOffset * 0.6f);
            return noiseBase * (1.0f + 2.0f * (1.0f - _signalQuality));
        }

        private float[] GenerateHum(int len)
        {
            var samples = new float[len];
            var fundamental = 400.0;
            for (int i = 0; i < len; i++)
            {
                var t = (double)i / _sampleRate;
                var pos = _humPhase + 2.0 * Math.PI * fundamental * t;
                samples[i] = (float)(Math.Sin(pos) + 0.5 * Math.Sin(2.0 * pos));
            }
            _humPhase = (_humPhase + 2.0 * Math.PI * fundamental * len / _sampleRate) % (2.0 * Math.PI);
            return samples;
        }

        private float HumLevel()
        {
            var humBase = 0.010f * (0.7f + _humOffset * 0.6f);
            return humBase * (1.0f + 0.5f * (1.0f - _signalQuality));
        }

        private float[] GenerateDropoutMask(int len)
        {
            var mask = new float[len];
            var sq = Math.Max(_signalQuality, 0.01f);
            var dropoutProb = 0.0005 * (1.0 - sq);

            for (int i = 0; i < len; i++)
                mask[i] = 1.0f;

            if (dropoutProb <= 0.0)
                return mask;

            int idx = 0;
            while (idx < len)
            {
                if (_rng.NextDouble() < dropoutProb)
                {
                    var dropoutLen = _rng.Next(10, 50);
                    var depth = (float)(0.2 + _rng.NextDouble() * 0.3);
                    var end = Math.Min(idx + dropoutLen, len);
                    for (int j = idx; j < end; j++)
                        mask[j] = depth;
                    idx = end;
                }
                else
                {
                    idx++;
                }
            }

            return mask;
        }

        private List<int> GenerateCracklePositions(int len)
        {
            var positions = new List<int>();
            var sq = Math.Max(_signalQuality, 0.01f);
            var crackleProb = 0.0002 * (1.0 - sq);

            if (crackleProb <= 0.0)
                return positions;

            for (int i = 0; i < len; i++)
            {
                if (_rng.NextDouble() < crackleProb)
                    positions.Add(i);
            }

            return positions;
        }

        private static float SoftClip(float input, float drive)
        {
            var d = 1.0f + drive * 0.5f;
            if (input > 0.0f)
                return 1.0f - (float)Math.Exp(-input * 2.0 * d);
            else
                return -1.0f + (float)Math.Exp(input * 2.0 * d);
        }

        private static float Clamp01(float v)
        {
            if (v < 0.0f) return 0.0f;
            if (v > 1.0f) return 1.0f;
            return v;
        }

        private static uint Djb2Hash(string s)
        {
            uint hash = 5381;
            foreach (char c in s)
                hash = (hash << 5) + hash + (uint)c;
            return hash;
        }

        private static float SeedF32(uint hash, float min, float max)
        {
            var bits = (hash ^ (hash >> 16)) * 0x45d9f3b;
            bits = bits ^ (bits >> 16);
            var normalized = (bits & 0xFFFF) / 65535.0f;
            return min + normalized * (max - min);
        }
    }
}
