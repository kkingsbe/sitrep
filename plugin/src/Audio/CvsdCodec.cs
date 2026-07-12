using System;

namespace Sitrep.Audio
{
    public class CvsdCodec
    {
        private double _estimate;
        private double _stepSize;
        private readonly int[] _lastBits;
        private int _decimPhase;
        private readonly int _decimRatio;

        public CvsdCodec(int sampleRate, int targetBitrate = 16000)
        {
            _estimate = 0.0;
            _stepSize = 0.02;
            _lastBits = new int[3];
            _decimPhase = 0;
            _decimRatio = (int)Math.Round((double)sampleRate / targetBitrate);
        }

        public float Process(float input)
        {
            _decimPhase++;
            if (_decimPhase < _decimRatio)
                return (float)_estimate;

            _decimPhase = 0;

            int bit = input > _estimate ? 1 : 0;

            _lastBits[2] = _lastBits[1];
            _lastBits[1] = _lastBits[0];
            _lastBits[0] = bit;

            if (_lastBits[0] == _lastBits[1] && _lastBits[1] == _lastBits[2])
                _stepSize *= 1.5;
            else
                _stepSize *= 0.9;

            _stepSize = Math.Max(0.001, Math.Min(_stepSize, 0.3));

            _estimate += bit == 1 ? _stepSize : -_stepSize;
            _estimate = Math.Max(-1.0, Math.Min(_estimate, 1.0));

            return (float)_estimate;
        }

        public void Reset()
        {
            _estimate = 0.0;
            _stepSize = 0.02;
            _lastBits[0] = 0;
            _lastBits[1] = 0;
            _lastBits[2] = 0;
            _decimPhase = 0;
        }
    }
}
