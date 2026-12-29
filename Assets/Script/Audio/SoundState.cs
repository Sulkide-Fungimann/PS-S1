using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace UVG.Audio
{
    internal sealed class ParameterState
    {
        readonly float _basis, _min, _max;
        SoundParameter _driver;
        int _calls;
        long _firstLoop;
        double _started;
        float _offset;
        bool _finished;

        internal float Value { get; private set; }
        internal bool Dynamic => _driver != null && _driver.IsDynamic;
        internal bool OnRepeat => _driver != null && !_driver.IsDynamic;

        internal ParameterState(float basis, float min, float max)
        {
            Value = _basis = basis;
            _min = min;
            _max = max;
        }

        static float Range(float a, float b) => Random.Range(Mathf.Min(a, b), Mathf.Max(a, b));
        float Limit(float value) => Mathf.Clamp(value, _min, _max);

        internal void Reset()
        {
            _driver = null;
            _offset = 0f;
            Value = _basis;
        }

        float ByValue(BindingSet inputs)
        {
            float t = Mathf.InverseLerp(_driver.Min.Get(inputs), _driver.Max.Get(inputs), _driver.T.Get(inputs));
            return Limit(Mathf.Lerp(_driver.Minimum, _driver.Maximum, t) + _offset);
        }

        internal void Refresh(BindingSet inputs, float amount)
        {
            if (Dynamic) Value = Mathf.Lerp(Value, ByValue(inputs), amount);
        }

        bool Stop(BindingSet inputs, long loops, double now)
        {
            var p = _driver;
            switch (p.StopCondition)
            {
                case StopMode.Calls: return _calls >= Mathf.Max(1, p.Count);
                case StopMode.Loops: return loops - _firstLoop >= Mathf.Max(1, p.Count);
                case StopMode.Timer: return now - _started >= Mathf.Max(0.001f, p.Seconds);
                case StopMode.Comparison:
                    float a = p.Left == ComparisonSource.CurrentValue ? Value :
                        p.Left == ComparisonSource.Constant ? p.LeftValue : inputs.Get(p.LeftKey, p.LeftValue);
                    float b = p.Right.Get(inputs);
                    if (p.Operator == Comparison.Equal)
                        return Mathf.Abs(a - b) <= 0.0001f * Mathf.Max(1f, Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)));
                    return Comparisons.Test(a, p.Operator, b);
                default: return true;
            }
        }

        internal void Apply(SoundParameter p, BindingSet inputs, long loops, double now, bool initial)
        {
            if (p == null || p.Mode == ParameterMode.BaseValue) return;
            if (p.Mode == ParameterMode.AddPercent)
            {
                float next = Limit(Value + p.Percent * 0.01f);
                if (_driver != null && !_driver.IsProgressive) _offset += next - Value;
                Value = next;
                return;
            }
            if (p.Mode == ParameterMode.FixedValue)
            {
                Reset();
                Value = Limit(p.Value);
                return;
            }
            bool first = _driver != p;
            _driver = p;
            _offset = 0f;
            if (!p.IsProgressive)
            {
                Value = p.Mode == ParameterMode.ByValue ? ByValue(inputs) : Limit(Range(p.Minimum, p.Maximum));
                return;
            }
            if (first)
            {
                _started = now;
                _firstLoop = loops;
                _finished = false;
                _calls = 0;
                if (p.StartValue == StartMode.Fixed) Value = Limit(p.Value);
                else if (p.StartValue == StartMode.Random) Value = Limit(Range(p.Minimum, p.Maximum));
                if (initial || p.StartValue != StartMode.Base)
                {
                    _calls = 1;
                    _finished = Stop(inputs, loops, now);
                    return;
                }
            }
            Step(inputs, loops, now);
        }

        void Step(BindingSet inputs, long loops, double now)
        {
            var p = _driver;
            if (_finished || Stop(inputs, loops, now))
            {
                _finished = true;
                if (!p.StayAtValue) Value = _basis;
                return;
            }
            float step = Mathf.Max(0f, p.RandomStep ? Range(p.AdditionalMin, p.AdditionalMax) : p.AdditionalValue);
            Value = Limit(Value + (p.Mode == ParameterMode.IncreaseValue ? step : -step));
            _calls++;
            _finished = Stop(inputs, loops, now);
        }

        internal void Repeat(BindingSet inputs, long loops, double now)
        {
            if (!OnRepeat) return;
            if (_driver.IsProgressive) Step(inputs, loops, now);
            else if (_driver.Mode == ParameterMode.RandomValue)
                Value = Limit(Range(_driver.Minimum, _driver.Maximum) + _offset);
            else if (_driver.Mode == ParameterMode.ByValue) Value = ByValue(inputs);
        }
    }

    internal sealed class SoundState
    {
        readonly ParameterState _volume = new ParameterState(1f, 0f, 1f);
        readonly ParameterState _pitch = new ParameterState(1f, Parameters.MinRatio, Parameters.MaxRatio);
        readonly ParameterState _pan = new ParameterState(0f, -1f, 1f);
        readonly ParameterState _blend = new ParameterState(0f, 0f, 1f);
        readonly ParameterState _speed = new ParameterState(1f, Parameters.MinRatio, Parameters.MaxRatio);
        readonly BindingSet _inputs;
        SoundEffect[] _effects = Array.Empty<SoundEffect>();
        long _loops;
        double _lastRefresh;

        internal SoundState(SoundSettings settings, Component owner)
        {
            _inputs = new BindingSet(settings.Bindings, owner);
            if (settings.Preset) Apply(settings.Preset, true);
        }

        void Refresh(double now, bool immediate)
        {
            if (immediate) _inputs.BeginCall();
            else if (now <= _lastRefresh) return;
            if (!_volume.Dynamic && !_pitch.Dynamic && !_pan.Dynamic && !_blend.Dynamic && !_speed.Dynamic)
            {
                _lastRefresh = now;
                return;
            }
            float amount = immediate ? 1f : 1f - Mathf.Exp((float)(_lastRefresh - now) * 55f);
            _lastRefresh = now;
            _volume.Refresh(_inputs, amount);
            _pitch.Refresh(_inputs, amount);
            _pan.Refresh(_inputs, amount);
            _blend.Refresh(_inputs, amount);
            _speed.Refresh(_inputs, amount);
        }

        internal Parameters Read(double now, bool immediate = false)
        {
            Refresh(now, immediate);
            return new Parameters
            {
                Volume = _volume.Value, Pitch = _pitch.Value, Pan = _pan.Value,
                Blend = _blend.Value, Speed = _speed.Value, Effects = _effects,
                LiveSpeed = _speed.Dynamic, LivePitch = _pitch.Dynamic,
                RepeatSpeed = _speed.OnRepeat, RepeatPitch = _pitch.OnRepeat
            };
        }

        internal void Apply(SoundPreset preset, bool initial = false)
        {
            if (!preset) return;
            double now = AudioSettings.dspTime;
            Refresh(now, true);
            _volume.Apply(preset.Volume, _inputs, _loops, now, initial);
            _pitch.Apply(preset.Pitch, _inputs, _loops, now, initial);
            _pan.Apply(preset.StereoPan, _inputs, _loops, now, initial);
            _blend.Apply(preset.SpatialBlend, _inputs, _loops, now, initial);
            _speed.Apply(preset.Length, _inputs, _loops, now, initial);
            if (preset.SoundEffects == null) return;
            foreach (var effect in preset.SoundEffects)
            {
                if (effect == null || Array.IndexOf(_effects, effect) >= 0) continue;
                Array.Resize(ref _effects, _effects.Length + 1);
                _effects[_effects.Length - 1] = effect;
            }
        }

        internal void Execute(SoundOperation operation, string effectType = null)
        {
            switch (operation)
            {
                case SoundOperation.ResetVolume: _volume.Reset(); break;
                case SoundOperation.ResetPitch: _pitch.Reset(); break;
                case SoundOperation.ResetStereoPan: _pan.Reset(); break;
                case SoundOperation.ResetSpatialBlend: _blend.Reset(); break;
                case SoundOperation.ResetLength: _speed.Reset(); break;
                case SoundOperation.RemoveEffect: RemoveEffect(effectType); break;
            }
        }

        static bool Matches(SoundEffect effect, string name)
        {
            var type = effect.GetType();
            return type.FullName == name || type.Name == name;
        }

        void RemoveEffect(string name)
        {
            if (string.IsNullOrEmpty(name) || _effects.Length == 0) return;
            int keep = 0;
            foreach (var effect in _effects)
                if (!Matches(effect, name)) keep++;
            if (keep == _effects.Length) return;
            var remaining = keep == 0 ? Array.Empty<SoundEffect>() : new SoundEffect[keep];
            int index = 0;
            foreach (var effect in _effects)
                if (!Matches(effect, name)) remaining[index++] = effect;
            _effects = remaining;
        }

        internal bool HasRepeatValues => _volume.OnRepeat || _pitch.OnRepeat || _pan.OnRepeat || _blend.OnRepeat || _speed.OnRepeat;

        internal void CompleteCycles(long count)
        {
            _loops += count;
        }

        internal void Repeat(double time)
        {
            _loops++;
            _inputs.BeginCall();
            _volume.Repeat(_inputs, _loops, time);
            _pitch.Repeat(_inputs, _loops, time);
            _pan.Repeat(_inputs, _loops, time);
            _blend.Repeat(_inputs, _loops, time);
            _speed.Repeat(_inputs, _loops, time);
        }
    }

    internal struct Parameters
    {
        internal const float MinRatio = 0.25f, MaxRatio = 3f;
        internal SoundEffect[] Effects;
        internal float Volume, Pitch, Pan, Blend, Speed;
        internal bool LiveSpeed, LivePitch, RepeatSpeed, RepeatPitch;
    }
}
