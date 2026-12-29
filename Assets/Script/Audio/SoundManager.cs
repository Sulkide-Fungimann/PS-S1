using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace UVG.Audio
{
    internal sealed class Playback
    {
        internal double Start;
        internal double End;
        internal bool Complete;
    }

    [DefaultExecutionOrder(-500)]
    [DisallowMultipleComponent]
    [AddComponentMenu("UVG/Audio/Sound Manager")]
    public sealed class SoundManager : MonoBehaviour
    {
        [Range(0, 100)] public float MasterVolume = 100f;
        [Range(0, 100)] public float MusicVolume = 100f;
        [Range(0, 100)] public float SFXVolume = 100f;
        [Range(0, 100)] public float DialogueVolume = 100f;
        [Min(0)] public int MaxCacheMemory = 64;
        public AudioMixer Mixer;

        public static SoundManager Instance { get; private set; }
        public double UsedCacheMemory => _cache.Used / 1048576d;
        public int CachedAudioClips => _cache.Count;
        public int RejectedSounds => _cache.Rejected;
        public string LastCacheFailure => _cache.LastFailure;
        public int ActiveSources => _voices.Count;

        sealed class Voice
        {
            internal AudioSource Source;
            internal SoundVoiceFilter Filter;
            internal SoundVoiceFilter.Chain Chain;
            internal AudioEmitter Owner;
            internal Playback Playback;
            internal SoundState State;
            internal VariantCache.Entry Cached;
            internal SoundCategory Category;
            internal Parameters Values;
            internal Transform Follow;
            internal int Repetitions;
            internal long Loops;
            internal double Position, LastTime, Period;
            internal bool DynamicSpeed, Began;
            internal float RenderPitch, RenderSpeed, Span;
            internal float LastGain, LastVolume, LastPitch, LastPan, LastBlend;
        }

        sealed class Pending
        {
            internal AudioEmitter Owner;
            internal AudioClip Clip;
            internal SoundSettings Settings;
            internal SoundState State;
            internal int Count;
            internal double At;
            internal Playback Ticket;
        }

        readonly List<Pending> _pending = new List<Pending>();
        readonly VariantCache _cache = new VariantCache();
        readonly List<Voice> _voices = new List<Voice>();
        readonly Stack<Voice> _native = new Stack<Voice>();
        readonly Stack<Voice> _processed = new Stack<Voice>();
        readonly AudioMixerGroup[] _groups = new AudioMixerGroup[3];
        static readonly string[] Groups = { "Music", "SFX", "Dialogue" };
        static readonly string[] Controls = { "MusicVolume", "SFXVolume", "DialogueVolume", "MasterVolume" };
        readonly float[] _gains = { 1f, 1f, 1f, 1f };
        AudioMixer _boundMixer;
        bool _routed, _started;
        int _limit = -1;
        double _buffer;

        void OnEnable()
        {
            if (Instance && Instance != this)
            {
                Debug.LogWarning("UVG Audio · Un SoundManager est déjà actif.", this);
                enabled = false;
                return;
            }
            Instance = this;
            if (!Mixer) Mixer = Resources.Load<AudioMixer>("UVGSoundMixer");
            AudioSettings.GetDSPBufferSize(out int size, out int buffers);
            _buffer = Math.Max(0.005, size / (double)Math.Max(8000, AudioSettings.outputSampleRate));
            RefreshLimit();
            if (_started) UpdateMix(true);
        }

        void Start()
        {
            _started = true;
            UpdateMix(true);
        }

        void RefreshLimit()
        {
            if (_limit == MaxCacheMemory) return;
            _limit = MaxCacheMemory;
            _cache.SetLimit(_limit);
        }

        float Gain(int channel)
        {
            float value = channel == 0 ? MusicVolume : channel == 1 ? SFXVolume :
                channel == 2 ? DialogueVolume : MasterVolume;
            return Mathf.Clamp01(value * 0.01f);
        }

        void UpdateMix(bool force)
        {
            if (Mixer != _boundMixer || force)
            {
                _boundMixer = Mixer;
                _routed = Mixer != null;
                for (int i = 0; i < 3; i++)
                {
                    var found = Mixer ? Mixer.FindMatchingGroups("Master/" + Groups[i]) : null;
                    _groups[i] = found != null && found.Length > 0 ? found[0] : null;
                    _routed &= _groups[i] != null;
                }
                force = true;
            }
            bool wasRouted = _routed;
            for (int i = 0; i < 4; i++)
            {
                float gain = Gain(i);
                if (!force && _gains[i] == gain) continue;
                _gains[i] = gain;
                if (_routed && !Mixer.SetFloat(Controls[i], gain <= 0.0001f ? -80f : 20f * Mathf.Log10(gain)))
                    _routed = false;
            }
            if (force || _routed != wasRouted)
            {
                if (!_routed && Mixer) Debug.LogWarning("UVG Audio · Groupes ou paramètres du mixer introuvables. Volumes appliqués aux sources.", this);
                foreach (var voice in _voices) Route(voice);
            }
        }

        void Route(Voice v)
        {
            v.Source.outputAudioMixerGroup = _routed ? _groups[(int)v.Category] : null;
        }

        void Apply(Voice v)
        {
            AudioSource s = v.Source;
            int category = (int)v.Category;
            float gain = _started ? _gains[category] * _gains[3] : Gain(category) * Gain(3);
            float volume = v.Values.Volume * (_routed ? 1f : gain);
            float pitch = v.Values.Speed / v.RenderSpeed;
            float ratio = (v.Values.Pitch / v.RenderPitch) / pitch;
            if (v.LastVolume != volume) s.volume = v.LastVolume = volume;
            if (v.LastGain != gain) { s.mute = gain == 0f; v.LastGain = gain; }
            if (v.LastPan != v.Values.Pan) s.panStereo = v.LastPan = v.Values.Pan;
            if (v.LastBlend != v.Values.Blend) s.spatialBlend = v.LastBlend = v.Values.Blend;
            if (v.LastPitch != pitch) s.pitch = v.LastPitch = pitch;
            UpdateFilter(v, ratio);
            if (v.Follow) s.transform.position = v.Follow.position;
        }

        static void UpdateFilter(Voice v, float ratio)
        {
            var effects = v.Values.Effects;
            bool shift = !Mathf.Approximately(ratio, 1f);
            if (v.Chain == null && !shift && effects.Length == 0) return;
            if (v.Chain == null || v.Chain.Effects != effects || (shift && v.Chain.Shifter == null))
            {
                if (!v.Filter) v.Filter = v.Source.gameObject.AddComponent<SoundVoiceFilter>();
                v.Chain = new SoundVoiceFilter.Chain(effects, ratio, shift, v.Span, v.Chain);
                v.Filter.Set(v.Chain);
            }
            else v.Chain.Ratio = ratio;
        }

        Voice Rent(bool dsp)
        {
            var pool = dsp ? _processed : _native;
            while (pool.Count > 0)
            {
                var old = pool.Pop();
                if (old.Source) return old;
            }
            if (!dsp)
            {
                while (_processed.Count > 0)
                {
                    var old = _processed.Pop();
                    if (old.Source) return old;
                }
            }
            var go = new GameObject(dsp ? "UVG Audio DSP" : "UVG Audio");
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.dopplerLevel = 0f;
            return new Voice
            {
                Source = source,
                Filter = dsp ? go.AddComponent<SoundVoiceFilter>() : null
            };
        }

        internal Playback Play(AudioEmitter owner, SoundSettings sound, SoundState state, int repetitions, double scheduled)
        {
            if (!isActiveAndEnabled || sound == null || !sound.Clip) return null;
            var clip = sound.Clip;
            if (clip.loadState == AudioDataLoadState.Failed ||
                (clip.loadState == AudioDataLoadState.Unloaded && !clip.LoadAudioData()))
            {
                Debug.LogWarning($"UVG Audio · Impossible de charger {clip.name}.", owner);
                return null;
            }
            var ticket = new Playback { Start = double.PositiveInfinity, End = double.PositiveInfinity };
            if (clip.loadState != AudioDataLoadState.Loaded)
            {
                _pending.Add(new Pending { Owner = owner, Clip = clip, Settings = sound, State = state,
                    Count = repetitions, At = scheduled, Ticket = ticket });
                return ticket;
            }
            return PlayReady(owner, sound, state, repetitions, scheduled, ticket);
        }

        void ResolveLoads()
        {
            for (int i = 0; i < _pending.Count;)
            {
                Pending r = _pending[i];
                if (r.Owner && r.Clip && r.Clip.loadState == AudioDataLoadState.Loading) { i++; continue; }
                _pending.RemoveAt(i);
                if (!r.Owner || !r.Clip || r.Clip != r.Settings.Clip || r.Clip.loadState != AudioDataLoadState.Loaded)
                {
                    if (r.Owner) Debug.LogWarning("UVG Audio · Lecture annulée pendant le chargement.", r.Owner);
                    r.Ticket.Complete = true;
                    continue;
                }
                if (PlayReady(r.Owner, r.Settings, r.State, r.Count, r.At, r.Ticket) == null)
                    r.Ticket.Complete = true;
            }
        }

        Playback PlayReady(AudioEmitter owner, SoundSettings sound, SoundState state, int repetitions, double scheduled, Playback ticket)
        {
            var clip = sound.Clip;
            if (clip.samples <= 0 || clip.frequency <= 0)
            {
                Debug.LogWarning($"UVG Audio · Clip illisible · {clip.name}", owner);
                return null;
            }
            RefreshLimit();
            var p = state.Read(AudioSettings.dspTime, true);
            bool loop = repetitions != 1;
            bool live = p.LivePitch || p.LiveSpeed || (loop && (p.RepeatPitch || p.RepeatSpeed));
            bool transformed = !Mathf.Approximately(p.Pitch, p.Speed);
            VariantCache.Entry cached = null;
            Parameters render = p;
            if (!live && transformed && clip.loadType == AudioClipLoadType.DecompressOnLoad &&
                clip.length <= 2f && clip.length / p.Speed <= 4f)
            {
                if (render.Speed < 1f)
                {
                    render.Pitch /= render.Speed;
                    render.Speed = 1f;
                }
                if (!_cache.Acquire(clip, render, loop, owner, out cached)) return null;
            }
            Voice v = Rent((transformed && cached == null) || p.Effects.Length != 0);
            v.RenderPitch = cached == null ? 1f : render.Pitch;
            v.RenderSpeed = cached == null ? 1f : render.Speed;
            var source = v.Source;
            v.Owner = owner;
            v.State = state;
            v.Cached = cached;
            v.Values = p;
            v.Category = sound.Category;
            v.Repetitions = repetitions;
            v.DynamicSpeed = p.LiveSpeed || (loop && p.RepeatSpeed) || CanChangeSpeed(sound);
            v.Span = loop ? float.PositiveInfinity : clip.length / (v.DynamicSpeed ? Parameters.MaxRatio : p.Speed);
            v.Loops = 0;
            v.Position = 0;
            v.Began = false;
            v.LastGain = v.LastVolume = v.LastPitch = v.LastPan = v.LastBlend = float.NaN;
            var anchor = sound.SoundLocation ? sound.SoundLocation.transform : null;
            if (!anchor)
            {
                var camera = Camera.main;
                if (camera) anchor = camera.transform;
            }
            v.Follow = sound.Follow || !sound.SoundLocation ? anchor : null;
            source.transform.position = anchor ? anchor.position : transform.position;
            source.clip = cached == null ? clip : cached.Clip;
            source.loop = loop;
            source.priority = v.Category == SoundCategory.Music ? 32 : v.Category == SoundCategory.Dialogue ? 64 : 128;
            Route(v);
            Apply(v);
            source.gameObject.SetActive(true);
            v.Period = source.clip.samples / (double)source.clip.frequency;
            double now = AudioSettings.dspTime;
            double begin = Math.Max(now, scheduled);
            if (repetitions > 1 && !v.DynamicSpeed) begin = Math.Max(begin, now + _buffer);
            double end = repetitions == 0 || v.DynamicSpeed ? double.PositiveInfinity : begin + v.Period * repetitions / source.pitch;
            v.LastTime = begin;
            ticket.Start = begin;
            ticket.End = end;
            v.Playback = ticket;
            _voices.Add(v);
            if (begin > now) source.PlayScheduled(begin);
            else source.Play();
            if (repetitions > 1 && !v.DynamicSpeed) source.SetScheduledEndTime(end);
            return v.Playback;
        }

        static bool CanChangeSpeed(SoundSettings settings)
        {
            if (settings.PresetActions != null)
                foreach (var item in settings.PresetActions)
                    if (item != null && item.Preset && item.Preset.Length.Mode != ParameterMode.BaseValue) return true;
            if (settings.Actions != null)
                foreach (var item in settings.Actions)
                    if (item != null && item.Operation == SoundOperation.ResetLength) return true;
            return false;
        }

        bool Tick(Voice v, double now)
        {
            var s = v.Source;
            if (!s || !s.clip || !v.Owner) return false;
            if (now < v.Playback.Start)
            {
                v.Values = v.State.Read(now);
                Apply(v);
                return true;
            }
            if (AudioListener.pause && !s.ignoreListenerPause) return true;
            if (s.clip.loadState == AudioDataLoadState.Failed) return false;
            if (s.clip.loadState == AudioDataLoadState.Loading)
            {
                v.LastTime = now;
                return true;
            }
            bool playing = s.isPlaying;
            if (playing) v.Began = true;
            double elapsed = Math.Max(0, now - v.LastTime);
            v.LastTime = now;
            double duration = v.Period / s.pitch;
            v.Position += elapsed / duration;
            if ((v.DynamicSpeed || v.Repetitions != 1) && playing && s.clip.samples > 0)
            {
                double phase = s.timeSamples / (double)s.clip.samples;
                v.Position = Math.Max(v.Loops, Math.Round(v.Position - phase) + phase);
            }
            long cycles = (long)Math.Floor(v.Position + 1e-7);
            bool ended = !playing && (v.Began || now >= v.Playback.End + _buffer ||
                now >= v.Playback.Start + Math.Max(0.1, 3 * _buffer));
            if (v.Repetitions > 0)
            {
                if (ended) cycles = v.Repetitions;
                cycles = Math.Min(cycles, v.Repetitions);
            }
            if (cycles > v.Loops)
            {
                long repeats = v.Repetitions == 0 ? cycles : Math.Min(cycles, v.Repetitions - 1);
                if (playing && v.State.HasRepeatValues)
                {
                    while (v.Loops < repeats)
                    {
                        v.Loops++;
                        v.State.Repeat(now - (v.Position - v.Loops) * duration);
                    }
                }
                v.State.CompleteCycles(cycles - v.Loops);
                v.Loops = cycles;
            }
            if (ended) return false;
            if (v.Repetitions > 1)
            {
                if (v.DynamicSpeed && v.Loops >= v.Repetitions - 1) s.loop = false;
                if (v.DynamicSpeed ? v.Loops >= v.Repetitions : now >= v.Playback.End + _buffer) return false;
            }
            v.Values = v.State.Read(now);
            Apply(v);
            return true;
        }

        void Update()
        {
            RefreshLimit();
            _cache.FlushWarnings(this);
            UpdateMix(false);
            ResolveLoads();
            double now = AudioSettings.dspTime;
            for (int i = _voices.Count - 1; i >= 0; i--)
                if (!Tick(_voices[i], now)) Recycle(i);
        }

        void Recycle(int index)
        {
            Voice v = _voices[index];
            int last = _voices.Count - 1;
            _voices[index] = _voices[last];
            _voices.RemoveAt(last);
            v.Playback.Complete = true;
            v.Playback = null;
            if (v.Source)
            {
                v.Source.Stop();
                if (v.Filter) v.Filter.Set(null);
                v.Source.clip = null;
                v.Source.loop = false;
                v.Source.outputAudioMixerGroup = null;
                v.Source.gameObject.SetActive(false);
                (v.Filter ? _processed : _native).Push(v);
            }
            _cache.Release(v.Cached);
            v.State = null;
            v.Owner = null;
            v.Cached = null;
            v.Follow = null;
            v.Chain = null;
            v.Values = default;
        }

        internal void Stop(AudioEmitter owner)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Owner != owner) continue;
                _pending[i].Ticket.Complete = true;
                _pending.RemoveAt(i);
            }
            for (int i = _voices.Count - 1; i >= 0; i--)
                if (_voices[i].Owner == owner) Recycle(i);
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
            foreach (var r in _pending) r.Ticket.Complete = true;
            _pending.Clear();
            while (_voices.Count != 0) Recycle(_voices.Count - 1);
            _cache.Clear();
        }

        void OnDestroy()
        {
            foreach (var pool in new[] { _native, _processed })
                while (pool.Count != 0)
                {
                    var v = pool.Pop();
                    if (v.Source) Destroy(v.Source.gameObject);
                }
        }
    }
}
