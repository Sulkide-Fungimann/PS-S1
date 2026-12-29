using System;
using System.Collections.Generic;
using UnityEngine;

namespace UVG.Audio
{
    public abstract class AudioEmitter : MonoBehaviour
    {
        public AudioEvent StartEvent = new AudioEvent();
        public AudioEvent StopEvent = new AudioEvent();

        readonly Dictionary<SoundSettings, SoundState> _states = new Dictionary<SoundSettings, SoundState>();
        readonly List<ActionTrigger> _events = new List<ActionTrigger>();
        readonly List<ActionTrigger> _conditions = new List<ActionTrigger>();
        SoundManager _manager;

        protected virtual void OnEnable()
        {
            _manager = SoundManager.Instance;
            ConfigureSounds();
            Bind(StartEvent, Play, PlaybackDuration);
            Bind(StopEvent, Stop, PlaybackDuration);
        }

        protected virtual void OnDisable()
        {
            foreach (var trigger in _events) trigger.Dispose();
            foreach (var trigger in _conditions) trigger.Dispose();
            _events.Clear();
            _conditions.Clear();
            Stop();
            _states.Clear();
            _manager = null;
        }

        protected virtual void Update()
        {
            if (AudioListener.pause || _conditions.Count == 0) return;
            double now = AudioSettings.dspTime;
            for (int i = 0; i < _conditions.Count; i++) _conditions[i].Poll(now);
        }

        protected abstract void ConfigureSounds();
        protected abstract double PlaybackDuration();

        void Bind(AudioEvent trigger, Action action, Func<double> duration)
        {
            if (trigger == null || !trigger.Target || string.IsNullOrEmpty(trigger.Member)) return;
            var instance = new ActionTrigger(trigger, this, action, duration);
            (trigger.Mode == TriggerMode.Event ? _events : _conditions).Add(instance);
        }

        protected void Configure(SoundSettings settings)
        {
            if (settings == null) return;
            Func<double> duration = () => Duration(settings);
            if (settings.PresetActions != null)
                foreach (var item in settings.PresetActions)
                    if (item != null)
                        Bind(item.Trigger, () => Apply(settings, item.Preset), duration);
            if (settings.Actions != null)
                foreach (var item in settings.Actions)
                    if (item != null)
                        Bind(item.Trigger, () => Execute(settings, item.Operation, item.EffectType), duration);
        }

        SoundState State(SoundSettings settings)
        {
            if (!_states.TryGetValue(settings, out var state))
            {
                state = new SoundState(settings, this);
                _states.Add(settings, state);
            }
            return state;
        }

        protected double Duration(SoundSettings settings)
        {
            if (settings == null || !settings.Clip || settings.Clip.frequency <= 0) return 0d;
            double length = settings.Clip.samples / (double)settings.Clip.frequency;
            return length / State(settings).Read(AudioSettings.dspTime).Speed;
        }

        protected void Apply(SoundSettings settings, SoundPreset preset)
        {
            if (settings != null && preset) State(settings).Apply(preset);
        }

        protected void Execute(SoundSettings settings, SoundOperation operation, string effectType = null)
        {
            if (settings != null) State(settings).Execute(operation, effectType);
        }

        public abstract void Play();

        public virtual void Stop()
        {
            if (_manager) _manager.Stop(this);
        }

        internal Playback Emit(SoundSettings settings, int count, double at)
        {
            if (!isActiveAndEnabled || settings == null || !settings.Clip) return null;
            if (!_manager || !_manager.isActiveAndEnabled) _manager = SoundManager.Instance;
            if (!_manager)
            {
                Debug.LogWarning("UVG Audio · Ajouter un SoundManager actif dans la scène.", this);
                return null;
            }
            return _manager.Play(this, settings, State(settings), count, at);
        }
    }
}
