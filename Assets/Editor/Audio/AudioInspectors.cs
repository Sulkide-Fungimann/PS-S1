using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UVG.Audio.Editor
{
    internal static class Fields
    {
        internal static SerializedProperty Child(this SerializedProperty p, string name) => p.FindPropertyRelative(name);

        internal static void Field(this SerializedProperty p, string name, string title = null)
        {
            var part = p.Child(name);
            EditorGUILayout.PropertyField(part, new GUIContent(title ?? part.displayName), true);
        }

        internal static void Heading(string text)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(text, EditorStyles.boldLabel);
        }

        internal static bool BeginItem(SerializedProperty list, int index, string title, out bool changed)
        {
            changed = false;
            var p = list.GetArrayElementAtIndex(index);
            EditorGUILayout.BeginHorizontal();
            p.isExpanded = EditorGUILayout.Foldout(p.isExpanded, title, true);
            using (new EditorGUI.DisabledScope(index == 0))
                if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(25)))
                    changed = list.MoveArrayElement(index, index - 1);
            using (new EditorGUI.DisabledScope(index == list.arraySize - 1))
                if (GUILayout.Button("▼", EditorStyles.miniButtonMid, GUILayout.Width(25)))
                    changed = list.MoveArrayElement(index, index + 1);
            if (GUILayout.Button("−", EditorStyles.miniButtonRight, GUILayout.Width(25)))
            {
                list.DeleteArrayElementAtIndex(index);
                changed = true;
            }
            EditorGUILayout.EndHorizontal();
            return !changed && p.isExpanded;
        }

        internal enum Kind { Event, Boolean, Number }
        static readonly string[] TriggerLabels = { "Événement / méthode", "Si un booléen", "Tant qu’un booléen", "Si un nombre", "Tant qu’un nombre" };
        static readonly string[] Delays = { "Fixe", "Durée du son", "Aléatoire" };
        static readonly string[] Operators = { "<", "==", ">", "<=", ">=" };
        static readonly string[] Operations = { "Réinitialiser le volume", "Réinitialiser le pitch", "Réinitialiser le pan", "Réinitialiser le spatial blend", "Réinitialiser la vitesse", "Retirer un effet" };
        static readonly Dictionary<(Type, Kind), string[]> Choices = new Dictionary<(Type, Kind), string[]>();
        static readonly List<Type> EffectTypes = new List<Type>();
        static readonly string[] EffectNames;

        static Fields()
        {
            foreach (var t in TypeCache.GetTypesDerivedFrom<SoundEffect>())
                if (!t.IsAbstract && !t.ContainsGenericParameters) EffectTypes.Add(t);
            EffectTypes.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            EffectNames = EffectTypes.ConvertAll(t => t.Name).ToArray();
        }

        internal static int Choice(SerializedProperty part, string label, string[] options)
        {
            int current = part.enumValueIndex;
            int next = EditorGUILayout.Popup(label, current, options);
            if (next != current && next >= 0) part.enumValueIndex = next;
            return next;
        }

        internal static void ComparisonField(SerializedProperty p) => Choice(p.Child("Operator"), "Comparaison", Operators);

        static string[] Options(Component target, Kind kind)
        {
            var key = (target.GetType(), kind);
            if (Choices.TryGetValue(key, out var cached)) return cached;
            var names = new List<string> { "—" };
            foreach (MemberInfo item in target.GetType().GetMembers(Members.Public))
            {
                if (item.IsDefined(typeof(ObsoleteAttribute), true)) continue;
                bool allowed = kind == Kind.Event ? Members.EventType(item) != null :
                    kind == Kind.Number ? Members.Number(item) : Members.Readable(item, out var t) && t == typeof(bool);
                if (allowed && !names.Contains(item.Name)) names.Add(item.Name);
            }
            names.Sort(1, names.Count - 1, StringComparer.Ordinal);
            return Choices[key] = names.ToArray();
        }

        static Type Binding(SerializedProperty value, string label, Kind kind)
        {
            var target = value.Child("Target");
            var member = value.Child("Member");
            var current = target.objectReferenceValue as Component;
            GameObject go = current ? current.gameObject : null;
            var choice = (GameObject)EditorGUILayout.ObjectField(label, go, typeof(GameObject), true);
            if (choice != go)
            {
                current = choice ? choice.transform : null;
                if (choice)
                    foreach (var c in choice.GetComponents<Component>())
                        if (c && Options(c, kind).Length > 1) { current = c; break; }
                target.objectReferenceValue = current;
                member.stringValue = "";
            }
            if (!choice) return null;
            var labels = new List<string>();
            var available = new List<Component>();
            foreach (var component in choice.GetComponents<Component>())
            {
                if (!component || (component != current && Options(component, kind).Length <= 1)) continue;
                available.Add(component);
                labels.Add(component.GetType().Name + "  [" + available.Count + "]");
            }
            int oldIndex = available.IndexOf(current);
            int next = EditorGUILayout.Popup("Composant", oldIndex, labels.ToArray());
            if (next != oldIndex && next >= 0)
            {
                current = available[next];
                target.objectReferenceValue = current;
                member.stringValue = "";
            }
            if (!current) return null;
            var names = Options(current, kind);
            int initial = string.IsNullOrEmpty(member.stringValue) ? 0 : Array.IndexOf(names, member.stringValue);
            if (initial < 0) EditorGUILayout.HelpBox("Membre introuvable · " + member.stringValue, MessageType.Warning);
            string title = kind == Kind.Event ? "Événement" : kind == Kind.Boolean ? "Booléen" : "Int / Float";
            int selected = EditorGUILayout.Popup(title, initial, names);
            if (selected != initial && selected >= 0) member.stringValue = selected == 0 ? "" : names[selected];
            if (names.Length == 1) EditorGUILayout.HelpBox("Choisis un composant qui expose un membre compatible.", MessageType.Info);
            if (selected <= 0 || kind == Kind.Event) return null;
            foreach (var m in current.GetType().GetMember(names[selected], Members.Public))
                if (Members.Readable(m, out var t)) return t;
            return null;
        }

        static Kind SourceKind(TriggerMode mode)
        {
            if (mode == TriggerMode.Event) return Kind.Event;
            return mode == TriggerMode.IfBool || mode == TriggerMode.WhileBool ? Kind.Boolean : Kind.Number;
        }

        internal static void Trigger(SerializedProperty p)
        {
            Kind old = SourceKind((TriggerMode)p.Child("Mode").enumValueIndex);
            var mode = (TriggerMode)Choice(p.Child("Mode"), "Déclencheur", TriggerLabels);
            var kind = SourceKind(mode);
            if (kind != old) p.Child("Member").stringValue = "";
            var type = Binding(p, "Objet source", kind);
            if (kind == Kind.Boolean)
            {
                var expected = p.Child("Expected");
                int prev = expected.boolValue ? 0 : 1;
                int next = EditorGUILayout.Popup("Valeur attendue", prev, new[] { "true", "false" });
                if (next != prev) expected.boolValue = next == 0;
            }
            if (kind == Kind.Number)
            {
                ComparisonField(p);
                var source = (NumberSource)Choice(p.Child("ThresholdSource"), "Comparer à", new[] { "Valeur fixe", "Autre variable" });
                if (source == NumberSource.Binding) Binding(p.Child("ThresholdBinding"), "Objet de référence", Kind.Number);
                else if (type == typeof(int)) p.Field("IntegerThreshold", "Valeur entière");
                else if (type == typeof(float)) p.Field("Threshold", "Valeur décimale");
            }
            if (mode == TriggerMode.IfBool || mode == TriggerMode.IfNumber)
            {
                EditorGUILayout.HelpBox("Une fois à l’entrée dans la condition, y compris si elle est vraie au démarrage.", MessageType.None);
                return;
            }
            if (kind == Kind.Event && !p.Child("Target").objectReferenceValue)
            {
                EditorGUILayout.HelpBox("Choisis un événement C# ou UnityEvent, par exemple Button.onClick. Laisse vide pour un appel direct.", MessageType.None);
                return;
            }
            var delay = (DelayMode)Choice(p.Child("DelayMode"), "Intervalle", Delays);
            if (delay == DelayMode.Fixed) p.Field("Delay", "Délai (s)");
            if (delay == DelayMode.Random)
            {
                p.Field("MinimumDelay", "Minimum (s)");
                p.Field("MaximumDelay", "Maximum (s)");
            }
            EditorGUILayout.HelpBox(kind == Kind.Event
                ? "Premier appel immédiat. Les appels reçus pendant l’intervalle sont ignorés."
                : "Premier appel immédiat. Avec un délai nul, l’action se répète à chaque frame.", MessageType.None);
        }

        internal static string Summary(SerializedProperty trigger)
        {
            var obj = trigger.Child("Target").objectReferenceValue;
            string member = trigger.Child("Member").stringValue;
            if (!obj || string.IsNullOrEmpty(member)) return "—";
            var mode = (TriggerMode)trigger.Child("Mode").enumValueIndex;
            string name = obj.name + "." + member;
            if (mode == TriggerMode.Event) return name;
            string prefix = mode == TriggerMode.IfBool || mode == TriggerMode.IfNumber ? "Si " : "Tant que ";
            if (SourceKind(mode) == Kind.Boolean) return prefix + name + (trigger.Child("Expected").boolValue ? " = true" : " = false");
            return prefix + name;
        }

        static void ClearBinding(SerializedProperty p)
        {
            p.Child("Target").objectReferenceValue = null;
            p.Child("Member").stringValue = "";
        }

        static void ClearTrigger(SerializedProperty p)
        {
            ClearBinding(p);
            p.Child("Mode").enumValueIndex = 0;
            p.Child("Expected").boolValue = true;
            p.Child("Operator").enumValueIndex = (int)Comparison.Equal;
            p.Child("ThresholdSource").enumValueIndex = 0;
            p.Child("Threshold").floatValue = 0f;
            p.Child("IntegerThreshold").intValue = 0;
            ClearBinding(p.Child("ThresholdBinding"));
            p.Child("DelayMode").enumValueIndex = 0;
            p.Child("Delay").floatValue = 0f;
            p.Child("MinimumDelay").floatValue = 0.1f;
            p.Child("MaximumDelay").floatValue = 0.5f;
        }

        static void Operation(SerializedProperty item)
        {
            int op = Choice(item.Child("Operation"), "Action", Operations);
            if (op != (int)SoundOperation.RemoveEffect) return;
            var type = item.Child("EffectType");
            int current = EffectTypes.FindIndex(t => t.FullName == type.stringValue || t.Name == type.stringValue);
            int selected = EditorGUILayout.Popup("Effet à retirer", current, EffectNames);
            if (selected >= 0 && selected != current) type.stringValue = EffectTypes[selected].FullName;
            if (selected < 0) EditorGUILayout.HelpBox("Choisis un type d’effet.", MessageType.Warning);
        }

        static void ActionList(SerializedProperty list, bool presets)
        {
            Heading((presets ? "Presets" : "Réinitialisations et retraits") + "  ·  " + list.arraySize);
            for (int i = 0; i < list.arraySize; i++)
            {
                var item = list.GetArrayElementAtIndex(i);
                var trigger = item.Child("Trigger");
                var preset = presets ? item.Child("Preset").objectReferenceValue : null;
                string action = presets ? (preset ? preset.name : "Preset") : Operations[item.Child("Operation").enumValueIndex];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUI.indentLevel++;
                if (BeginItem(list, i, $"{i + 1:00}   {action}   ·   {Summary(trigger)}", out bool changed))
                {
                    if (presets) item.Field("Preset", "Preset à appliquer");
                    else Operation(item);
                    Trigger(trigger);
                }
                EditorGUI.indentLevel--;
                EditorGUILayout.EndVertical();
                if (changed) break;
            }
            if (!GUILayout.Button(presets ? "+   Appliquer un preset" : "+   Réinitialiser ou retirer un effet")) return;
            int index = list.arraySize++;
            var added = list.GetArrayElementAtIndex(index);
            if (presets) added.Child("Preset").objectReferenceValue = null;
            else
            {
                added.Child("Operation").enumValueIndex = 0;
                added.Child("EffectType").stringValue = typeof(Distortion).FullName;
            }
            ClearTrigger(added.Child("Trigger"));
            added.isExpanded = true;
        }

        internal static void Sound(SerializedProperty sound)
        {
            sound.Field("Clip", "Audio Clip");
            sound.Field("Category", "Catégorie");
            sound.Field("SoundLocation", "Origine du son");
            if (sound.Child("SoundLocation").objectReferenceValue) sound.Field("Follow", "Suivre l’objet");
            var preset = sound.Child("Preset").objectReferenceValue as SoundPreset;
            if (preset)
            {
                sound.Field("Preset", "Preset initial");
                EditorGUILayout.HelpBox("Ancien réglage appliqué une seule fois à l’initialisation. Retire-le pour partir des valeurs neutres.", MessageType.None);
            }
        }

        internal static void Actions(SerializedProperty sound)
        {
            var presets = sound.Child("PresetActions");
            ActionList(presets, true);
            ActionList(sound.Child("Actions"), false);
            var keys = new List<string>();
            var initial = sound.Child("Preset").objectReferenceValue as SoundPreset;
            if (initial) initial.Keys(keys);
            for (int i = 0; i < presets.arraySize; i++)
            {
                var preset = presets.GetArrayElementAtIndex(i).Child("Preset").objectReferenceValue as SoundPreset;
                if (preset) preset.Keys(keys);
            }
            if (keys.Count == 0) return;
            var inputs = sound.Child("Bindings");
            Heading("Liaisons des presets");
            foreach (string key in keys)
            {
                SerializedProperty binding = null;
                for (int i = 0; i < inputs.arraySize; i++)
                {
                    var item = inputs.GetArrayElementAtIndex(i);
                    if (item.Child("Key").stringValue == key) { binding = item; break; }
                }
                if (binding == null)
                {
                    int i = inputs.arraySize++;
                    binding = inputs.GetArrayElementAtIndex(i);
                    binding.Child("Key").stringValue = key;
                    ClearBinding(binding);
                }
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                if (Binding(binding, key, Kind.Number) == null)
                    EditorGUILayout.HelpBox("Liaison manquante. La valeur de secours du preset sera utilisée.", MessageType.Warning);
                EditorGUILayout.EndVertical();
            }
        }
    }

    [CustomEditor(typeof(SoundManager))]
    internal sealed class SoundManagerInspector : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            Fields.Heading("Audio Mixer");
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Mixer"));
            if (!serializedObject.FindProperty("Mixer").objectReferenceValue)
                EditorGUILayout.HelpBox("Le mixer UVG fourni sera chargé automatiquement.", MessageType.Info);
            foreach (var name in new[] { "MasterVolume", "MusicVolume", "SFXVolume", "DialogueVolume" })
                EditorGUILayout.PropertyField(serializedObject.FindProperty(name));
            Fields.Heading("Audio Cache");
            EditorGUILayout.PropertyField(serializedObject.FindProperty("MaxCacheMemory"), new GUIContent("Max Cache Memory (Mio)"));
            serializedObject.ApplyModifiedProperties();
            if (!Application.isPlaying) return;
            var manager = (SoundManager)target;
            double used = manager.UsedCacheMemory;
            float fraction = manager.MaxCacheMemory > 0 ? Mathf.Clamp01((float)used / manager.MaxCacheMemory) : 0f;
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false, 20f), fraction, $"{used:0.00} / {manager.MaxCacheMemory} Mio");
            EditorGUILayout.LabelField("Cached Audio Clips", manager.CachedAudioClips.ToString());
            EditorGUILayout.LabelField("Active Sources", manager.ActiveSources.ToString());
            EditorGUILayout.LabelField("Rejected Sounds", manager.RejectedSounds.ToString());
            if (manager.RejectedSounds > 0) EditorGUILayout.HelpBox("Dernier refus · " + manager.LastCacheFailure, MessageType.Warning);
        }
    }

    [CustomEditor(typeof(AudioEmitter), true)]
    internal sealed class AudioEmitterInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            bool sequence = target is AudioPlayerSequencer;
            if (!sequence)
            {
                Fields.Heading("Son");
                Fields.Sound(serializedObject.FindProperty("Sound"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("Loop"), new GUIContent("Lecture en boucle", "Le clip recommence automatiquement. Arrêter coupe la lecture et conserve les réglages."));
            }
            Fields.Heading(sequence ? "Lecture de la séquence" : "Lecture");
            Transport("StartEvent", "Jouer");
            Transport("StopEvent", "Arrêter");
            if (sequence) Sequence(serializedObject.FindProperty("AudioSequence"));
            else Fields.Actions(serializedObject.FindProperty("Sound"));
            serializedObject.ApplyModifiedProperties();
        }

        void Transport(string field, string label)
        {
            var trigger = serializedObject.FindProperty(field);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUI.indentLevel++;
            trigger.isExpanded = EditorGUILayout.Foldout(trigger.isExpanded, label + "   ·   " + Fields.Summary(trigger), true);
            if (trigger.isExpanded) Fields.Trigger(trigger);
            EditorGUI.indentLevel--;
            EditorGUILayout.EndVertical();
        }

        void Sequence(SerializedProperty list)
        {
            Fields.Heading("Séquence audio");
            for (int i = 0; i < list.arraySize; i++)
            {
                var step = list.GetArrayElementAtIndex(i);
                var sound = step.Child("Sound");
                var clip = sound.Child("Clip").objectReferenceValue;
                string name = clip ? clip.name : "Audio Clip";
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUI.indentLevel++;
                if (Fields.BeginItem(list, i, $"{i + 1:00}   {name}", out bool changed))
                {
                    Fields.Sound(sound);
                    Fields.Choice(step.Child("NextSound"), "Son suivant", new[] { "Immédiatement", "Après un délai", "À la fin du son", "Après plusieurs tours" });
                    var mode = (NextSound)step.Child("NextSound").enumValueIndex;
                    if (mode == NextSound.Timer) step.Field("Delay", "Délai (s)");
                    if (mode == NextSound.LoopCount) step.Field("LoopCount", "Lectures au total");
                    Fields.Actions(sound);
                }
                EditorGUI.indentLevel--;
                EditorGUILayout.EndVertical();
                if (changed) break;
            }
            if (GUILayout.Button("+   Ajouter un son"))
            {
                int index = list.arraySize++;
                var item = list.GetArrayElementAtIndex(index);
                var sound = item.Child("Sound");
                sound.Child("Clip").objectReferenceValue = null;
                sound.Child("Category").enumValueIndex = (int)SoundCategory.SFX;
                sound.Child("SoundLocation").objectReferenceValue = null;
                sound.Child("Follow").boolValue = false;
                sound.Child("Preset").objectReferenceValue = null;
                sound.Child("Bindings").ClearArray();
                sound.Child("PresetActions").ClearArray();
                sound.Child("Actions").ClearArray();
                item.Child("NextSound").enumValueIndex = (int)NextSound.EndOfClip;
                item.Child("Delay").floatValue = 0f;
                item.Child("LoopCount").intValue = 1;
                item.isExpanded = true;
            }
        }
    }

    [CustomEditor(typeof(SoundPreset))]
    internal sealed class SoundPresetInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            Parameter("Volume","Volume", 0f, 1f);
            Parameter("Pitch","Pitch", Parameters.MinRatio, Parameters.MaxRatio);
            Parameter("StereoPan","Stereo Pan", -1f, 1f);
            Parameter("SpatialBlend","Spatial Blend", 0f, 1f);
            Parameter("Length","Vitesse", Parameters.MinRatio, Parameters.MaxRatio);
            Effects(serializedObject.FindProperty("SoundEffects"));
            serializedObject.ApplyModifiedProperties();
        }

        static void Number(SerializedProperty p, string label)
        {
            Fields.Choice(p.Child("Source"), label, new[] { "Valeur fixe", "Liaison" });
            EditorGUI.indentLevel++;
            if (p.Child("Source").enumValueIndex == (int)NumberSource.Binding)
            {
                p.Field("Key", "Nom de la liaison");
                if (string.IsNullOrWhiteSpace(p.Child("Key").stringValue))
                    EditorGUILayout.HelpBox("Indique un nom de liaison.", MessageType.Warning);
                p.Field("Value", "Valeur de secours");
            }
            else p.Field("Value", "Valeur");
            EditorGUI.indentLevel--;
        }

        void Parameter(string field, string title, float lo, float hi)
        {
            var p = serializedObject.FindProperty(field);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            var mode = (ParameterMode)Fields.Choice(p.Child("Mode"), title, new[]
            {
                "Ne pas modifier", "Valeur fixe", "Valeur aléatoire", "Incrémenter", "Décrémenter", "Par liaison", "Ajouter (%)"
            });
            EditorGUI.indentLevel++;
            bool progressive = mode == ParameterMode.IncreaseValue || mode == ParameterMode.DecreaseValue;
            if (field == "Length" && mode != ParameterMode.BaseValue)
                EditorGUILayout.HelpBox("×2 divise la durée par deux et conserve la hauteur.", MessageType.None);
            if (mode == ParameterMode.AddPercent)
            {
                p.Field("Percent", "Variation (%)");
                EditorGUILayout.HelpBox("Variation signée ajoutée une fois. +25 ajoute 0,25 à la valeur actuelle.", MessageType.None);
            }
            if (progressive) Fields.Choice(p.Child("StartValue"), "Départ", new[] { "Valeur actuelle", "Valeur fixe", "Aléatoire" });
            var start = (StartMode)p.Child("StartValue").enumValueIndex;
            if (mode == ParameterMode.FixedValue || (progressive && start == StartMode.Fixed))
                EditorGUILayout.Slider(p.Child("Value"), lo, hi, "Valeur");
            if (mode == ParameterMode.RandomValue || (progressive && start == StartMode.Random) || mode == ParameterMode.ByValue)
            {
                EditorGUILayout.Slider(p.Child("Minimum"), lo, hi, mode == ParameterMode.ByValue ? "Sortie à Min" : "Minimum");
                EditorGUILayout.Slider(p.Child("Maximum"), lo, hi, mode == ParameterMode.ByValue ? "Sortie à Max" : "Maximum");
            }
            if (progressive)
            {
                EditorGUILayout.HelpBox("Évolue à chaque application et à chaque tour de boucle. Le départ fixe ou aléatoire définit la première valeur.", MessageType.None);
                p.Field("RandomStep", "Pas aléatoire");
                if (p.Child("RandomStep").boolValue)
                {
                    p.Field("AdditionalMin", "Pas minimum");
                    p.Field("AdditionalMax", "Pas maximum");
                }
                else p.Field("AdditionalValue", mode == ParameterMode.DecreaseValue ? "Décrément" : "Incrément");
                Fields.Choice(p.Child("StopCondition"), "Arrêt", new[] { "Nombre d’appels", "Durée", "Tours de boucle", "Comparaison" });
                var stop = (StopMode)p.Child("StopCondition").enumValueIndex;
                if (stop == StopMode.Timer) p.Field("Seconds", "Durée (s)");
                else if (stop == StopMode.Comparison)
                {
                    Fields.Choice(p.Child("Left"), "Comparer", new[] { "Valeur actuelle", "Liaison", "Valeur fixe" });
                    var left = (ComparisonSource)p.Child("Left").enumValueIndex;
                    if (left == ComparisonSource.Binding) p.Field("LeftKey", "Nom de la liaison");
                    if (left != ComparisonSource.CurrentValue) p.Field("LeftValue", left == ComparisonSource.Binding ? "Valeur de secours" : "Valeur");
                    Fields.ComparisonField(p);
                    Number(p.Child("Right"), "Avec");
                }
                else p.Field("Count", stop == StopMode.Calls ? "Nombre d’appels" : "Lectures terminées");
                p.Field("StayAtValue", "Garder la valeur finale");
            }
            if (mode == ParameterMode.ByValue)
            {
                Number(p.Child("Min"), "Min");
                Number(p.Child("Max"), "Max");
                Number(p.Child("T"), "T");
                p.Field("Dynamic", "Suivre en temps réel");
            }
            EditorGUI.indentLevel--;
            EditorGUILayout.EndVertical();
        }

        static void Effects(SerializedProperty list)
        {
            Fields.Heading("Effets");
            for (int i = 0; i < list.arraySize; i++)
            {
                var effect = list.GetArrayElementAtIndex(i);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUI.indentLevel++;
                if (Fields.BeginItem(list, i, "Distortion", out bool changed))
                {
                    effect.Field("Tone");
                    effect.Field("Dist");
                    effect.Field("Level");
                }
                EditorGUI.indentLevel--;
                EditorGUILayout.EndVertical();
                if (changed) break;
            }
            if (GUILayout.Button("+   Distortion"))
            {
                int index = list.arraySize++;
                var effect = list.GetArrayElementAtIndex(index);
                effect.managedReferenceValue = new Distortion();
                effect.isExpanded = true;
            }
        }
    }
}
