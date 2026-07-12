using System;

namespace Sitrep.Audio
{
    public enum BiquadType
    {
        Lowpass,
        Highpass,
        Bandpass,
        Peaking
    }

    public class BiquadFilter
    {
        private readonly BiquadType _type;
        private readonly double _sampleRate;
        private double _a0, _a1, _a2, _b1, _b2;
        private double _x1, _x2, _y1, _y2;

        private BiquadFilter(BiquadType type, double sampleRate)
        {
            _type = type;
            _sampleRate = sampleRate;
        }

        private void SetCoefficients(double a0, double a1, double a2, double b1, double b2)
        {
            _a0 = a0;
            _a1 = a1;
            _a2 = a2;
            _b1 = b1;
            _b2 = b2;
        }

        public static BiquadFilter Lowpass(double sampleRate, double freq, double q)
        {
            var f = 2.0 * Math.PI * freq / sampleRate;
            var alpha = Math.Sin(f) / (2.0 * q);
            var cosf = Math.Cos(f);
            var b0 = (1.0 - cosf) / 2.0;
            var b1 = 1.0 - cosf;
            var b2 = (1.0 - cosf) / 2.0;
            var a0 = 1.0 + alpha;
            var a1 = -2.0 * cosf;
            var a2 = 1.0 - alpha;

            var filter = new BiquadFilter(BiquadType.Lowpass, sampleRate);
            filter.SetCoefficients(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            return filter;
        }

        public static BiquadFilter Highpass(double sampleRate, double freq, double q)
        {
            var f = 2.0 * Math.PI * freq / sampleRate;
            var alpha = Math.Sin(f) / (2.0 * q);
            var cosf = Math.Cos(f);
            var b0 = (1.0 + cosf) / 2.0;
            var b1 = -(1.0 + cosf);
            var b2 = (1.0 + cosf) / 2.0;
            var a0 = 1.0 + alpha;
            var a1 = -2.0 * cosf;
            var a2 = 1.0 - alpha;

            var filter = new BiquadFilter(BiquadType.Highpass, sampleRate);
            filter.SetCoefficients(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            return filter;
        }

        public static BiquadFilter Bandpass(double sampleRate, double freq, double q)
        {
            var f = 2.0 * Math.PI * freq / sampleRate;
            var alpha = Math.Sin(f) / (2.0 * q);
            var cosf = Math.Cos(f);
            var b0 = alpha;
            var b1 = 0.0;
            var b2 = -alpha;
            var a0 = 1.0 + alpha;
            var a1 = -2.0 * cosf;
            var a2 = 1.0 - alpha;

            var filter = new BiquadFilter(BiquadType.Bandpass, sampleRate);
            filter.SetCoefficients(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            return filter;
        }

        public static BiquadFilter Peaking(double sampleRate, double freq, double q, double gainDb)
        {
            var f = 2.0 * Math.PI * freq / sampleRate;
            var alpha = Math.Sin(f) / (2.0 * q);
            var cosf = Math.Cos(f);
            var a = Math.Pow(10.0, gainDb / 40.0);
            var b0 = 1.0 + alpha * a;
            var b1 = -2.0 * cosf;
            var b2 = 1.0 - alpha * a;
            var a0 = 1.0 + alpha / a;
            var a1 = -2.0 * cosf;
            var a2 = 1.0 - alpha / a;

            var filter = new BiquadFilter(BiquadType.Peaking, sampleRate);
            filter.SetCoefficients(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            return filter;
        }

        public float Process(float input)
        {
            var output = _a0 * input + _a1 * _x1 + _a2 * _x2 - _b1 * _y1 - _b2 * _y2;
            _x2 = _x1;
            _x1 = input;
            _y2 = _y1;
            _y1 = output;
            return (float)output;
        }

        public void Reset()
        {
            _x1 = _x2 = _y1 = _y2 = 0.0;
        }
    }
}
