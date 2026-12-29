using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UVG.Audio
{
    internal sealed class VariantCache
    {
        internal readonly struct Key : IEquatable<Key>
        {
            readonly AudioClip _source;
            readonly float _pitch, _speed;
            readonly bool _loop;
            internal bool Valid => _source;

            internal Key(AudioClip clip, Parameters args, bool loop)
            {
                _source = clip;
                _pitch = args.Pitch;
                _speed = args.Speed;
                _loop = loop;
            }

            public bool Equals(Key other) => ReferenceEquals(_source, other._source) && _pitch == other._pitch &&
                _speed == other._speed && _loop == other._loop;
            public override bool Equals(object obj) => obj is Key other && Equals(other);
            public override int GetHashCode()
            {
                unchecked { return ((_source.GetHashCode() * 397 ^ _pitch.GetHashCode()) * 397 ^ _speed.GetHashCode()) * 2 + (_loop ? 1 : 0); }
            }
        }

        internal sealed class Entry
        {
            internal Key Key;
            internal AudioClip Clip;
            internal long Bytes;
            internal int Users;
            internal LinkedListNode<Entry> Node;
        }

        const long MiB = 1048576;
        readonly Dictionary<Key, Entry> _index = new Dictionary<Key, Entry>();
        readonly LinkedList<Entry> _order = new LinkedList<Entry>();
        internal long Used { get; private set; }
        internal int Count => _index.Count;
        internal int Rejected { get; private set; }
        internal long Limit { get; private set; }
        double _nextWarning;
        int _additional;
        string _lastFailure;
        internal string LastFailure => _lastFailure;

        void Touch(Entry e)
        {
            _order.Remove(e.Node);
            _order.AddLast(e.Node);
        }

        void Evict(Entry e)
        {
            _order.Remove(e.Node);
            _index.Remove(e.Key);
            Used -= e.Bytes;
            if (e.Clip) Object.Destroy(e.Clip);
        }

        bool MakeRoom(long bytes)
        {
            if (bytes > Limit) return false;
            var node = _order.First;
            while (Used + bytes > Limit && node != null)
            {
                Entry e = node.Value;
                node = node.Next;
                if (e.Users == 0) Evict(e);
            }
            return Used + bytes <= Limit;
        }

        internal void SetLimit(int mb)
        {
            Limit = (long)Math.Max(0, mb) * MiB;
            MakeRoom(0);
        }

        internal void FlushWarnings(Object owner)
        {
            if (_additional == 0 || Time.realtimeSinceStartupAsDouble < _nextWarning) return;
            Debug.LogWarning($"UVG Audio · {_additional} autre(s) lecture(s) refusée(s) par le cache. Dernier refus · {_lastFailure}", owner);
            _nextWarning = Time.realtimeSinceStartupAsDouble + 1;
            _additional = 0;
        }

        void Reject(AudioClip source, Component owner, long bytes)
        {
            Rejected++;
            _lastFailure = $"{source.name} sur {owner.name} · {Used / (double)MiB:0.###} / {Limit / MiB} Mio utilisés · {bytes:N0} octets supplémentaires nécessaires.";
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextWarning) { _additional++; return; }
            Debug.LogWarning($"UVG Audio · Lecture refusée, budget du cache insuffisant. {_lastFailure}", owner);
            _nextWarning = now + 1;
        }

        internal bool Acquire(AudioClip source, Parameters p, bool loop, Component owner, out Entry entry)
        {
            var key = new Key(source, p, loop);
            if (_index.TryGetValue(key, out entry))
            {
                entry.Users++;
                Touch(entry);
                return true;
            }
            int channels = source.channels;
            long frames = Math.Max(1L, (long)Math.Round(source.samples / (double)p.Speed));
            long bytes = frames * channels * sizeof(float);
            if (frames * channels > int.MaxValue || !MakeRoom(bytes))
            {
                Reject(source, owner, bytes);
                return false;
            }
            AudioClip rendered = null;
            try
            {
                float[] pcm = new float[checked(source.samples * channels)];
                if (!source.GetData(pcm, 0)) throw new InvalidOperationException("Échantillons indisponibles. Vérifier Decompress On Load.");
                float[] output = new float[frames * channels];
                new TimePitch(source.frequency, channels, pcm, loop).Render(output, p.Pitch, p.Speed);
                rendered = AudioClip.Create(source.name + " [UVG]", (int)frames, channels, source.frequency, false);
                if (!rendered || !rendered.SetData(output, 0)) throw new InvalidOperationException("Écriture PCM impossible.");
                entry = new Entry { Clip = rendered, Bytes = bytes, Key = key, Users = 1 };
                entry.Node = _order.AddLast(entry);
                _index.Add(key, entry);
                Used += bytes;
                return true;
            }
            catch (Exception ex)
            {
                if (rendered) Object.Destroy(rendered);
                Debug.LogWarning($"UVG Audio · {source.name} non joué · {ex.Message}", owner);
                return false;
            }
        }

        internal void Release(Entry entry)
        {
            if (entry == null) return;
            if (--entry.Users == 0)
            {
                if (!entry.Key.Valid) Evict(entry);
                else Touch(entry);
                if (Used > Limit) MakeRoom(0);
            }
        }

        internal void Clear()
        {
            while (_order.First != null) Evict(_order.First.Value);
        }
    }
}
