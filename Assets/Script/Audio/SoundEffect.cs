using System;
using UnityEngine;

namespace UVG.Audio
{
    [Serializable]
    public abstract class SoundEffect
    {
        public abstract Processor Prepare(int sampleRate);

        public abstract class Processor
        {
            public abstract void Process(float[] data, int channels);
        }
    }

    [Serializable]
    public sealed class Distortion : SoundEffect
    {
        [Range(0f, 100f)] public float Tone = 50f;
        [Range(0f, 100f)] public float Dist = 35f;
        [Range(0f, 100f)] public float Level = 100f;

        public override Processor Prepare(int sampleRate) => new Filter(this, sampleRate);

        sealed class Filter : Processor
        {
            readonly float[] _low = new float[8];
            readonly float _tone, _drive, _gain, _coefficient;

            public Filter(Distortion fx, int rate)
            {
                _tone = Mathf.Clamp(fx.Tone * 0.02f - 1f, -1f, 1f);
                _drive = Mathf.Clamp01(fx.Dist * 0.01f) * 32f;
                _gain = Mathf.Clamp01(fx.Level * 0.01f);
                _coefficient = 1f - (float)Math.Exp(-2d * Math.PI * 1300d / rate);
            }

            public override void Process(float[] data, int channels)
            {
                if (channels > _low.Length) return;
                for (int i = 0; i < data.Length; i++)
                {
                    int c = i % channels;
                    float x = data[i];
                    x = x * (1f + _drive) / (1f + _drive * Math.Abs(x));
                    _low[c] += (x - _low[c]) * _coefficient;
                    float shaped = x + _tone * (x - _low[c]);
                    data[i] = Math.Max(-1f, Math.Min(1f, shaped * _gain));
                }
            }
        }
    }
}
