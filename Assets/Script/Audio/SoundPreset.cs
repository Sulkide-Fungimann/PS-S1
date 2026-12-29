using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("UVG.Audio.Editor")]

namespace UVG.Audio
{
    public enum SoundCategory { Music, SFX, Dialogue }
    public enum ParameterMode { BaseValue, FixedValue, RandomValue, IncreaseValue, DecreaseValue, ByValue, AddPercent }
    public enum StartMode { Base, Fixed, Random }
    public enum StopMode { Calls, Timer, Loops, Comparison }
    public enum Comparison { Less, Equal, Greater, LessOrEqual, GreaterOrEqual }
    public enum NextSound { Instant, Timer, EndOfClip, LoopCount }
    public enum NumberSource { Constant, Binding }
    public enum ComparisonSource { CurrentValue, Binding, Constant }

    [Serializable]
    public sealed class SoundNumber
    {
        public NumberSource Source;
        public float Value;
        public string Key = "Stretch";

        public SoundNumber(float value = 0f, bool variable = false)
        {
            Value = value;
            Source = variable ? NumberSource.Binding : NumberSource.Constant;
        }

        internal float Get(BindingSet inputs) => Source == NumberSource.Constant ? Value : inputs.Get(Key, Value);
    }

    [Serializable]
    public sealed class SoundParameter
    {
        public ParameterMode Mode;
        public float Percent;
        public float Value;
        public float Minimum;
        public float Maximum;
        public StartMode StartValue;
        public bool RandomStep;
        [Min(0)] public float AdditionalValue = 0.1f;
        [Min(0)] public float AdditionalMin = 0.05f;
        [Min(0)] public float AdditionalMax = 0.15f;
        public StopMode StopCondition = StopMode.Calls;
        [Min(1)] public int Count = 5;
        [Min(0.001f)] public float Seconds = 1f;
        public ComparisonSource Left;
        public string LeftKey = "Stretch";
        public float LeftValue;
        public Comparison Operator;
        public SoundNumber Right = new SoundNumber(1f);
        public bool StayAtValue = true;
        public SoundNumber Min = new SoundNumber(0f);
        public SoundNumber Max = new SoundNumber(1f);
        public SoundNumber T = new SoundNumber(0f, true);
        public bool Dynamic = true;

        public SoundParameter(float value, float min, float max)
        {
            Value = value;
            Minimum = min;
            Maximum = max;
        }

        public bool IsDynamic => Mode == ParameterMode.ByValue && Dynamic;
        internal bool IsProgressive => Mode == ParameterMode.IncreaseValue || Mode == ParameterMode.DecreaseValue;

        internal void Keys(List<string> keys)
        {
            void Key(string key)
            {
                if (!string.IsNullOrWhiteSpace(key) && !keys.Contains(key)) keys.Add(key);
            }
            void Number(SoundNumber n)
            {
                if (n.Source == NumberSource.Binding) Key(n.Key);
            }
            if (Mode == ParameterMode.ByValue)
            {
                Number(Min);
                Number(Max);
                Number(T);
            }
            if (IsProgressive && StopCondition == StopMode.Comparison)
            {
                if (Left == ComparisonSource.Binding) Key(LeftKey);
                Number(Right);
            }
        }
    }

    [CreateAssetMenu(menuName = "UVG/Audio/Sound Preset", fileName = "SoundPreset")]
    public sealed class SoundPreset : ScriptableObject
    {
        public SoundParameter Volume = new SoundParameter(1f, 0f, 1f);
        public SoundParameter Pitch = new SoundParameter(1f, 0.8f, 1.2f);
        public SoundParameter StereoPan = new SoundParameter(0f, -1f, 1f);
        public SoundParameter SpatialBlend = new SoundParameter(0f, 0f, 1f);
        public SoundParameter Length = new SoundParameter(1f, 0.5f, 2f);
        [SerializeReference] public List<SoundEffect> SoundEffects = new List<SoundEffect>();

        internal void Keys(List<string> keys)
        {
            Volume.Keys(keys);
            Pitch.Keys(keys);
            StereoPan.Keys(keys);
            SpatialBlend.Keys(keys);
            Length.Keys(keys);
        }
    }

    [Serializable]
    public sealed class SoundSettings
    {
        public AudioClip Clip;
        public SoundCategory Category = SoundCategory.SFX;
        public GameObject SoundLocation;
        public bool Follow;
        public SoundPreset Preset;
        public List<SoundBinding> Bindings = new List<SoundBinding>();
        public List<PresetAction> PresetActions = new List<PresetAction>();
        public List<SoundAction> Actions = new List<SoundAction>();
    }

    [Serializable]
    public sealed class SoundStep
    {
        public SoundSettings Sound = new SoundSettings();
        public NextSound NextSound = NextSound.EndOfClip;
        [Min(0f)] public float Delay;
        [Min(1)] public int LoopCount = 1;
    }
}
