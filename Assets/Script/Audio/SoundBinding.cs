using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Scripting;

namespace UVG.Audio
{
    [Serializable]
    public sealed class SoundBinding
    {
        public string Key;
        public Component Target;
        public string Member;
    }

    internal static class Members
    {
        internal const BindingFlags Public = BindingFlags.Instance | BindingFlags.Public;

        internal static bool Readable(MemberInfo m, out Type type)
        {
            type = null;
            if (m is FieldInfo f) type = f.FieldType;
            if (m is PropertyInfo p && p.GetGetMethod() != null && p.GetIndexParameters().Length == 0) type = p.PropertyType;
            return type != null;
        }

        internal static bool Number(MemberInfo m) => Readable(m, out Type type) && (type == typeof(float) || type == typeof(int));

        internal static object Read(MemberInfo m, Component target)
        {
            if (m is FieldInfo f) return f.GetValue(target);
            return ((PropertyInfo)m).GetValue(target);
        }

        internal static Type EventType(MemberInfo m)
        {
            Type handler;
            if (m is EventInfo e && e.GetAddMethod() != null && e.GetRemoveMethod() != null)
                handler = e.EventHandlerType;
            else if (Readable(m, out Type t) && typeof(UnityEventBase).IsAssignableFrom(t))
            {
                handler = null;
                for (Type parent = t; parent != null && parent != typeof(UnityEventBase); parent = parent.BaseType)
                {
                    if (parent.Assembly != typeof(UnityEventBase).Assembly) continue;
                    var method = parent.GetMethod("AddListener", Public | BindingFlags.DeclaredOnly);
                    var parameters = method?.GetParameters();
                    if (parameters == null || parameters.Length != 1) continue;
                    handler = parameters[0].ParameterType;
                    break;
                }
            }
            else return null;
            var invoke = handler?.GetMethod("Invoke");
            if (invoke == null || invoke.ReturnType != typeof(void)) return null;
            var args = invoke.GetParameters();
            if (args.Length > 4) return null;
            foreach (var arg in args)
                if (arg.ParameterType.IsByRef || arg.ParameterType.IsPointer) return null;
            return handler;
        }
    }

    internal sealed class ValueReader
    {
        readonly Component _target;
        readonly UnityEngine.Object _owner;
        readonly Func<double> _read;
        bool _failed;
        internal readonly bool Integer;

        ValueReader(Component target, UnityEngine.Object owner, MemberInfo member, Type type)
        {
            _target = target;
            _owner = owner;
            Integer = type == typeof(int);
            if (type == typeof(bool))
            {
                var get = Getter<bool>(target, member);
                _read = () => get() ? 1d : 0d;
            }
            else if (Integer)
            {
                var get = Getter<int>(target, member);
                _read = () => get();
            }
            else
            {
                var get = Getter<float>(target, member);
                _read = () => get();
            }
        }

        static Func<T> Getter<T>(Component target, MemberInfo member)
        {
            if (member is PropertyInfo property)
                return (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), target, property.GetGetMethod());
            var field = (FieldInfo)member;
#if ENABLE_IL2CPP
            return () => (T)field.GetValue(target);
#else
            var obj = System.Linq.Expressions.Expression.Constant(target);
            var value = System.Linq.Expressions.Expression.Field(obj, field);
            return System.Linq.Expressions.Expression.Lambda<Func<T>>(value).Compile();
#endif
        }

        internal static ValueReader Create(Component target, string member, bool boolean, UnityEngine.Object owner)
        {
            if (!target || string.IsNullOrEmpty(member)) return null;
            try
            {
                foreach (var m in target.GetType().GetMember(member, Members.Public))
                    if (Members.Readable(m, out var type) && (boolean ? type == typeof(bool) : Members.Number(m)))
                        return new ValueReader(target, owner, m, type);
                throw new MissingMemberException(target.GetType().Name, member);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UVG Audio · Liaison {target.name}.{member} · {ex.GetBaseException().Message}", owner);
                return null;
            }
        }

        internal bool TryRead(out double value)
        {
            value = 0d;
            if (!_target || _failed) return false;
            try
            {
                value = _read();
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            catch (Exception ex)
            {
                _failed = true;
                Debug.LogWarning($"UVG Audio · {_target.name} · {ex.GetBaseException().Message}", _owner);
                return false;
            }
        }
    }

    internal sealed class BindingSet
    {
        sealed class Sample
        {
            internal ValueReader Reader;
            internal bool Valid;
            internal double Value;
            internal int Frame = -1;
        }

        readonly Dictionary<string, Sample> _readers = new Dictionary<string, Sample>(StringComparer.Ordinal);
        readonly UnityEngine.Object _owner;

        internal BindingSet(List<SoundBinding> bindings, UnityEngine.Object owner)
        {
            _owner = owner;
            if (bindings == null) return;
            foreach (var entry in bindings)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;
                var reader = ValueReader.Create(entry.Target, entry.Member, false, owner);
                if (reader != null) _readers[entry.Key] = new Sample { Reader = reader };
            }
        }

        internal void BeginCall()
        {
            foreach (var sample in _readers.Values)
                if (sample != null) sample.Frame = -1;
        }

        internal float Get(string key, float fallback)
        {
            key = key ?? "";
            if (!_readers.TryGetValue(key, out var sample))
            {
                Debug.LogWarning($"UVG Audio · Liaison « {key} » absente. Valeur de secours utilisée.", _owner);
                _readers[key] = null;
                return fallback;
            }
            if (sample == null) return fallback;
            if (sample.Frame != Time.frameCount)
            {
                sample.Frame = Time.frameCount;
                sample.Valid = sample.Reader.TryRead(out sample.Value);
            }
            return sample.Valid ? (float)sample.Value : fallback;
        }
    }

    [Serializable]
    public sealed class AudioEvent
    {
        public Component Target;
        public string Member;

        public TriggerMode Mode;
        public bool Expected = true;
        public Comparison Operator = Comparison.Equal;
        public NumberSource ThresholdSource;
        public int IntegerThreshold;
        public float Threshold;
        public SoundBinding ThresholdBinding = new SoundBinding();
        public DelayMode DelayMode;
        [Min(0f)] public float Delay;
        [Min(0f)] public float MinimumDelay = 0.1f;
        [Min(0f)] public float MaximumDelay = 0.5f;

        [Preserve]
        sealed class Receiver
        {
            internal Action Action;
            [Preserve] public void Fire0() => Action?.Invoke();
            [Preserve] public void Fire1<T>(T a) => Action?.Invoke();
            [Preserve] public void Fire2<T, U>(T a, U b) => Action?.Invoke();
            [Preserve] public void Fire3<T, U, V>(T a, U b, V c) => Action?.Invoke();
            [Preserve] public void Fire4<T, U, V, W>(T a, U b, V c, W d) => Action?.Invoke();
        }

        internal Action Subscribe(Action callback, Component owner)
        {
            Component target = Target;
            if (!target || string.IsNullOrEmpty(Member)) return null;
            try
            {
                foreach (var m in target.GetType().GetMember(Member, Members.Public))
                {
                    Type handler = Members.EventType(m);
                    if (handler == null) continue;
                    ParameterInfo[] args = handler.GetMethod("Invoke").GetParameters();
                    var receiver = new Receiver { Action = callback };
                    var method = typeof(Receiver).GetMethod("Fire" + args.Length);
                    if (args.Length > 0) method = method.MakeGenericMethod(Array.ConvertAll(args, p => p.ParameterType));
                    Delegate listener = Delegate.CreateDelegate(handler, receiver, method);
                    if (m is EventInfo signal)
                    {
                        signal.AddEventHandler(target, listener);
                        return () =>
                        {
                            receiver.Action = null;
                            if (target) signal.RemoveEventHandler(target, listener);
                        };
                    }
                    var instance = Members.Read(m, target);
                    if (instance == null) throw new InvalidOperationException("UnityEvent non initialisé");
                    var type = instance.GetType();
                    object[] parameters = { listener };
                    var remove = type.GetMethod("RemoveListener", new[] { handler });
                    if (remove == null) throw new MissingMethodException(type.Name, "RemoveListener");
                    type.GetMethod("AddListener", new[] { handler }).Invoke(instance, parameters);
                    return () =>
                    {
                        receiver.Action = null;
                        remove.Invoke(instance, parameters);
                    };
                }
                throw new MissingMemberException(target.GetType().Name, Member);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UVG Audio · Impossible de relier {target.name}.{Member} · {ex.GetBaseException().Message}", owner);
                return null;
            }
        }
    }
}
