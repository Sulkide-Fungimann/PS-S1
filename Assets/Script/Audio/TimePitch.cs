using System;

namespace UVG.Audio
{
    internal sealed class TimePitch
    {
        const int Probes = 28;
        readonly float[] _input;
        readonly bool _stream, _periodic;
        readonly int _frames, _radius, _baseHop, _mask, _delay;
        readonly float[] _probe = new float[Probes];
        readonly float[] _fade;
        int _channels, _age, _hop, _reference;
        long _written;
        double _a, _b, _stepA, _stepB;
        bool _first = true;

        internal TimePitch(int frequency, int maxChannels, float[] samples = null, bool loop = false, float span = float.PositiveInfinity)
        {
            _stream = samples == null;
            _periodic = loop;
            _channels = maxChannels;
            _baseHop = Math.Max(32, frequency * 14 / 1000);
            _radius = Math.Max(8, frequency * 6 / 1000);
            if (_stream && span < 0.35f)
            {
                int duration = (int)(frequency * span);
                _baseHop = Math.Min(_baseHop, Math.Max(12, duration / 24));
                _radius = Math.Min(_radius, Math.Max(4, duration / 55));
            }
            if (!_stream)
            {
                int frames = samples.Length / maxChannels;
                _baseHop = Math.Min(_baseHop, Math.Max(1, frames / 5));
                _radius = Math.Min(_radius, Math.Max(1, frames / 6));
            }
            _delay = 2 * _baseHop + _radius + 8;
            _fade = new float[_baseHop + 1];
            for (int i = 0; i <= _baseHop; i++) _fade[i] = (float)(0.5 - 0.5 * Math.Cos(Math.PI * i / _baseHop));
            if (_stream)
            {
                _frames = 1;
                while (_frames < 2 * _delay + _baseHop) _frames <<= 1;
                _mask = _frames - 1;
                _input = new float[_frames * maxChannels];
            }
            else
            {
                _frames = samples.Length / maxChannels;
                _input = samples;
            }
        }

        float Read(long index, int channel)
        {
            if (_stream) return _input[((int)index & _mask) * _channels + channel];
            if ((ulong)index >= (ulong)_frames)
            {
                if (!_periodic) return 0f;
                index %= _frames;
                if (index < 0) index += _frames;
            }
            return _input[(int)index * _channels + channel];
        }

        float Interpolate(double pos, int channel)
        {
            long i = (long)Math.Floor(pos);
            float a = Read(i, channel);
            return a + (Read(i + 1, channel) - a) * (float)(pos - i);
        }

        double Error(double candidate, double origin, double step, double limit, double weight)
        {
            double dist = candidate - origin;
            double error = dist * dist * weight;
            for (int i = 0; i < Probes && error < limit; i++)
            {
                float delta = Interpolate(candidate + i * step, _reference) - _probe[i];
                error += delta * delta;
            }
            return error;
        }

        double Align(double target, double stride, int hop)
        {
            if (Math.Abs(_a - target) < 0.00001 && Math.Abs(stride - _stepA) < 0.00001) return target;
            bool limited = !_periodic && !_stream;
            double last = limited ? Math.Max(0d, _frames - 1 - 2d * hop * stride) : double.PositiveInfinity;
            if (limited) target = Math.Max(0d, Math.Min(target, last));
            double step = (double)hop / Probes;
            float energy = 0f;
            for (int c = 0; c < _channels; c++)
            {
                float power = 0f;
                for (int k = 0; k < Probes; k += 4)
                {
                    float sample = Interpolate(_a + k * step * _stepA, c);
                    power += sample * sample;
                }
                if (power > energy) { _reference = c; energy = power; }
            }
            energy = 0f;
            for (int k = 0; k < Probes; k++)
            {
                float x = Interpolate(_a + k * step * _stepA, _reference);
                _probe[k] = x;
                energy += x * x;
            }
            if (energy < 1E-9f) return target;
            double weight = 0.025 * energy / (_radius * _radius);
            double best = target;
            double error = Error(best, target, step * stride, double.MaxValue, weight);
            int coarse = Math.Max(1, _radius / 54);
            for (int j = -_radius; j <= _radius; j += coarse)
            {
                if (limited && (target + j < 0d || target + j > last)) continue;
                double d = Error(target + j, target, step * stride, error, weight);
                if (d < error) { error = d; best = target + j; }
            }
            double centre = best;
            for (int j = 1 - coarse; j < coarse; j++)
            {
                if (j == 0 || Math.Abs(centre + j - target) > _radius) continue;
                if (limited && (centre + j < 0d || centre + j > last)) continue;
                double d = Error(centre + j, target, step * stride, error, weight);
                if (d < error) { error = d; best = centre + j; }
            }
            return best;
        }

        void Begin(double target, double stride)
        {
            int length = Math.Max(1, (int)(_baseHop / Math.Max(1d, stride)));
            _hop = _first ? length : Math.Min(length, Math.Max(1, (int)(_baseHop / Math.Max(1d, _stepB))));
            _age = 0;
            if (_first)
            {
                _first = false;
                _a = _b = target;
                _stepA = _stepB = stride;
                return;
            }
            _a = _b;
            _stepA = _stepB;
            _stepB = stride;
            _b = Align(target, stride, _hop);
        }

        void Write(float[] data, int index)
        {
            float t = _fade[_age * _baseHop / _hop];
            for (int c = 0; c < _channels; c++)
            {
                float x = Interpolate(_a, c);
                data[index + c] = x + t * (Interpolate(_b, c) - x);
            }
            _a += _stepA;
            _b += _stepB;
            _age++;
        }

        internal void Render(float[] output, float pitch, float speed)
        {
            for (int i = 0; i < output.Length; i += _channels)
            {
                if (_age == _hop) Begin((double)(i / _channels) * speed, pitch);
                Write(output, i);
            }
        }

        internal void Process(float[] data, int channels, float ratio)
        {
            if (channels <= 0 || channels > _input.Length / _frames) return;
            if (_channels != channels)
            {
                _channels = channels;
                _age = _hop = 0;
                _first = true;
                _reference = 0;
                if (_written > 0) Array.Clear(_input, 0, _input.Length);
                _written = 0;
            }
            for (int i = 0; i < data.Length; i += channels)
            {
                int offset = ((int)_written & _mask) * channels;
                for (int c = 0; c < channels; c++) _input[offset + c] = data[i + c];
                if (_age == _hop) Begin(_written - _delay, ratio);
                Write(data, i);
                _written++;
            }
        }
    }
}
