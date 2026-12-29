using System;
using System.Collections.Generic;
using UnityEngine;

namespace UVG.Audio
{
    [AddComponentMenu("UVG/Audio/Audio Player Sequencer")]
    public sealed class AudioPlayerSequencer : AudioEmitter
    {
        public List<SoundStep> AudioSequence = new List<SoundStep>();
        int _index = -1;
        double _next;
        Playback _wait;
        bool _waitEnd;
        double _offset;

        protected override void ConfigureSounds()
        {
            if (AudioSequence == null) return;
            foreach (var step in AudioSequence) Configure(step?.Sound);
        }

        protected override double PlaybackDuration()
        {
            if (AudioSequence == null) return 0d;
            double start = 0d, end = 0d;
            foreach (var step in AudioSequence)
            {
                if (step?.Sound == null || !step.Sound.Clip) continue;
                double length = Duration(step.Sound) * Count(step);
                end = Math.Max(end, start + length);
                if (step.NextSound == NextSound.Timer) start += Mathf.Max(0f, step.Delay);
                else if (step.NextSound != NextSound.Instant) start += length;
            }
            return end;
        }

        static int Count(SoundStep step) => step.NextSound == NextSound.LoopCount ? Mathf.Max(1, step.LoopCount) : 1;

        public override void Play()
        {
            if (!isActiveAndEnabled) return;
            Stop();
            _index = 0;
            _next = AudioSettings.dspTime;
            Advance(_next);
        }

        public override void Stop()
        {
            _index = -1;
            _wait = null;
            base.Stop();
        }

        protected override void Update()
        {
            base.Update();
            if (_index >= 0 && !AudioListener.pause) Advance(AudioSettings.dspTime);
        }

        void Advance(double now)
        {
            while (AudioSequence != null && _index >= 0 && _index < AudioSequence.Count)
            {
                var step = AudioSequence[_index];
                if (step?.Sound == null || !step.Sound.Clip) { _index++; continue; }
                if (_wait != null)
                {
                    _next = _waitEnd ? _wait.End : _wait.Start + _offset;
                    if (double.IsInfinity(_next) && _wait.Complete) _next = now;
                }
                var preset = step.Sound.Preset;
                double lookAhead = preset && NeedsActualTime(preset) ? 0d : 0.045;
                if (_next > now + lookAhead) return;
                _index++;
                _wait = Emit(step.Sound, Count(step), Math.Max(now, _next));
                _waitEnd = step.NextSound == NextSound.EndOfClip || step.NextSound == NextSound.LoopCount;
                _offset = step.NextSound == NextSound.Timer ? Mathf.Max(0f, step.Delay) : 0f;
            }
            _index = -1;
            _wait = null;
        }

        static bool NeedsActualTime(SoundPreset preset)
        {
            bool Dependent(SoundParameter p) => p.Mode == ParameterMode.ByValue || p.IsProgressive;
            return Dependent(preset.Volume) || Dependent(preset.Pitch) || Dependent(preset.Length) ||
                Dependent(preset.StereoPan) || Dependent(preset.SpatialBlend);
        }
    }
}
