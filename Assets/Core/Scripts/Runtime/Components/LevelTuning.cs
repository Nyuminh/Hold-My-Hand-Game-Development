using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Level params a moderator tunes on the backend (chapter.params + quest.params, see
    /// Docs/API_CONTRACT.md "Tham số màn chơi"). The host encodes them from the campaign catalog and
    /// replicates the string through the level's checkpoint manager, so Dad and Child always share one
    /// set of values. Components read a key with their Inspector value as the fallback and re-apply on
    /// <see cref="Changed"/>; with no data (offline, editor validation) they keep the Inspector values.
    /// </summary>
    public static class LevelTuning
    {
        private static readonly Dictionary<string, float> values = new Dictionary<string, float>();
        public static event Action Changed;

        public static float Get(string key, float fallback) => values.TryGetValue(key, out var value) ? value : fallback;
        public static bool Has(string key) => values.ContainsKey(key);

        /// <summary>Subscribes and applies once immediately. Call from OnEnable; pair with Unbind in OnDisable.</summary>
        public static void Bind(Action apply) { Changed += apply; apply(); }
        public static void Unbind(Action apply) => Changed -= apply;

        public static string Encode(IEnumerable<KeyValuePair<string, float>> pairs)
        {
            var text = new StringBuilder();
            foreach (var pair in pairs)
            {
                if (string.IsNullOrEmpty(pair.Key) || float.IsNaN(pair.Value) || float.IsInfinity(pair.Value)) continue;
                if (text.Length > 0) text.Append(';');
                text.Append(pair.Key).Append('=').Append(pair.Value.ToString("R", CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        /// <summary>Replaces the active set (empty string clears it) and notifies listeners.</summary>
        public static void Apply(string encoded)
        {
            var next = new Dictionary<string, float>();
            if (!string.IsNullOrEmpty(encoded))
            {
                foreach (var item in encoded.Split(';'))
                {
                    int split = item.IndexOf('=');
                    if (split <= 0) continue;
                    if (float.TryParse(item.Substring(split + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                        next[item.Substring(0, split)] = value;
                }
            }
            if (SameAs(next)) return; // nothing new: keep listeners' current (possibly overridden) values
            values.Clear();
            foreach (var pair in next) values[pair.Key] = pair.Value;
            Changed?.Invoke();
        }

        private static bool SameAs(Dictionary<string, float> next)
        {
            if (next.Count != values.Count) return false;
            foreach (var pair in next)
                if (!values.TryGetValue(pair.Key, out var current) || current != pair.Value) return false;
            return true;
        }

        public static void Clear() { if (values.Count > 0) Apply(string.Empty); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession() { values.Clear(); Changed = null; }
    }
}
