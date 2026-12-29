using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace UVG.Audio
{
    public enum TriggerMode { Event, IfBool, WhileBool, IfNumber, WhileNumber }
    public enum DelayMode { Fixed, ClipDuration, Random }
    public enum SoundOperation { ResetVolume, ResetPitch, ResetStereoPan, ResetSpatialBlend, ResetLength, RemoveEffect }

    [Serializable]
    public sealed class PresetAction
    {
        public SoundPreset Preset;
        public AudioEvent Trigger = new AudioEvent();
    }

    [Serializable]
    public sealed class SoundAction
    {
        public SoundOperation Operation;
        public string EffectType = typeof(Distortion).FullName;
        public AudioEvent Trigger = new AudioEvent();
    }

    internal static class Comparisons
    {
        internal static bool Test(double a, Comparison op, double b)
        {
            switch (op)
            {
                case Comparison.Less: return a < b;
                case Comparison.LessOrEqual: return a <= b;
                case Comparison.Greater: return a > b;
                case Comparison.GreaterOrEqual: return a >= b;
                case Comparison.Equal: return a == b;
                default: return false;
            }
        }
    }

    internal sealed class ActionTrigger : IDisposable
    {
        readonly AudioEvent _config;
        readonly AudioEmitter _owner;
        readonly Action _action;
        readonly Func<double> _duration;
        readonly ValueReader _left, _right;
        readonly bool _boolean, _repeat;
        Action _unsubscribe;
        double _next;
        bool _inside, _disposed;

        internal ActionTrigger(AudioEvent config, AudioEmitter owner, Action action, Func<double> duration)
        {
            _config = config;
            _owner = owner;
            _action = action;
            _duration = duration;
            if (config.Mode == TriggerMode.Event)
            {
                _unsubscribe = config.Subscribe(OnEvent, owner);
                return;
            }
            _boolean = config.Mode == TriggerMode.IfBool || config.Mode == TriggerMode.WhileBool;
            _repeat = config.Mode == TriggerMode.WhileBool || config.Mode == TriggerMode.WhileNumber;
            _left = ValueReader.Create(config.Target, config.Member, _boolean, owner);
            if (!_boolean && config.ThresholdSource == NumberSource.Binding && config.ThresholdBinding != null)
                _right = ValueReader.Create(config.ThresholdBinding.Target, config.ThresholdBinding.Member, false, owner);
        }

        bool Matches()
        {
            if (_left == null || !_left.TryRead(out double value)) return false;
            if (_boolean) return (value != 0d) == _config.Expected;
            double threshold = _left.Integer ? (double)_config.IntegerThreshold : _config.Threshold;
            if (_config.ThresholdSource == NumberSource.Binding &&
                (_right == null || !_right.TryRead(out threshold))) return false;
            return Comparisons.Test(value, _config.Operator, threshold);
        }

        internal void Poll(double now)
        {
            if (_disposed || !_owner || !_owner.isActiveAndEnabled) return;
            if (!Matches())
            {
                _inside = false;
                _next = 0d;
                return;
            }
            if (_inside && (!_repeat || now < _next)) return;
            _inside = true;
            Fire(now, _repeat);
        }

        void OnEvent()
        {
            if (_disposed || !_owner || !_owner.isActiveAndEnabled) return;
            double now = AudioSettings.dspTime;
            if (now >= _next) Fire(now, true);
        }

        void Fire(double now, bool timed)
        {
            _action();
            if (!timed || _disposed) return;
            double delay;
            switch (_config.DelayMode)
            {
                case DelayMode.ClipDuration:
                    delay = _duration();
                    break;
                case DelayMode.Random:
                    float a = Mathf.Max(0f, _config.MinimumDelay);
                    float b = Mathf.Max(0f, _config.MaximumDelay);
                    delay = Random.Range(Mathf.Min(a, b), Mathf.Max(a, b));
                    break;
                default:
                    delay = _config.Delay;
                    break;
            }
            _next = now + Math.Max(0d, delay);
        }

        public void Dispose()
        {
            _disposed = true;
            _unsubscribe?.Invoke();
            _unsubscribe = null;
        }
    }
}
