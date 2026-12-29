using UnityEngine;

namespace UVG.Audio
{
    [AddComponentMenu("UVG/Audio/Audio Player")]
    public sealed class AudioPlayer : AudioEmitter
    {
        public SoundSettings Sound = new SoundSettings();
        public bool Loop;
        Playback _loop;

        protected override void ConfigureSounds() => Configure(Sound);
        protected override double PlaybackDuration() => Duration(Sound);

        public override void Play()
        {
            if (_loop != null && !_loop.Complete) return;
            var playback = Emit(Sound, Loop ? 0 : 1, AudioSettings.dspTime);
            if (Loop) _loop = playback;
        }

        public override void Stop()
        {
            base.Stop();
            _loop = null;
        }

        public void ApplyPreset(SoundPreset preset) => Apply(Sound, preset);
        public void ResetVolume() => Execute(Sound, SoundOperation.ResetVolume);
        public void ResetPitch() => Execute(Sound, SoundOperation.ResetPitch);
        public void ResetStereoPan() => Execute(Sound, SoundOperation.ResetStereoPan);
        public void ResetSpatialBlend() => Execute(Sound, SoundOperation.ResetSpatialBlend);
        public void ResetLength() => Execute(Sound, SoundOperation.ResetLength);
        public void RemoveEffect(string effectType) => Execute(Sound, SoundOperation.RemoveEffect, effectType);
    }
}
