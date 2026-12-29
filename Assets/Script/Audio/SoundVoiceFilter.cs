using System;
using System.Threading;
using UnityEngine;

namespace UVG.Audio
{
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    internal sealed class SoundVoiceFilter : MonoBehaviour
    {
        internal sealed class Chain
        {
            internal volatile float Ratio;
            internal readonly TimePitch Shifter;
            internal readonly SoundEffect[] Effects;
            readonly SoundEffect.Processor[] _processors;

            internal Chain(SoundEffect[] effects, float ratio, bool shift, float span, Chain previous)
            {
                int rate = Mathf.Max(8000, AudioSettings.outputSampleRate);
                Ratio = ratio;
                Shifter = previous?.Shifter;
                if (shift && Shifter == null) Shifter = new TimePitch(rate, 8, span: span);
                Effects = effects;
                _processors = new SoundEffect.Processor[effects.Length];
                for (int i = 0; i < effects.Length; i++)
                {
                    int old = previous == null ? -1 : Array.IndexOf(previous.Effects, effects[i]);
                    _processors[i] = old < 0 ? effects[i].Prepare(rate) : previous._processors[old];
                }
            }

            internal void Run(float[] data, int channels)
            {
                Shifter?.Process(data, channels, Ratio);
                for (int i = 0; i < _processors.Length; i++) _processors[i]?.Process(data, channels);
            }
        }

        Chain _chain;
        internal void Set(Chain chain) => Interlocked.Exchange(ref _chain, chain);

        void OnAudioFilterRead(float[] data, int channels)
        {
            Volatile.Read(ref _chain)?.Run(data, channels);
        }
    }
}
