using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.UIElements;

namespace Blocks.Gameplay.Core
{
    public enum GameLanguage
    {
        Vietnamese = 0,
        English = 1
    }

    /// <summary>
    /// Central runtime localization service (Vietnamese / English).
    /// Persists the player's language choice in PlayerPrefs and translates UI strings on demand
    /// as well as automatically across TMP_Text, UnityEngine.UI.Text, and UI Toolkit TextElements.
    /// </summary>
    public static partial class GameLocalization
    {
        private const string PrefKey = "HMH.Language";
        private static bool s_Initialized;
        private static GameLanguage s_Current = GameLanguage.Vietnamese;
        private static readonly Dictionary<string, string> s_Cache = new Dictionary<string, string>(512, StringComparer.Ordinal);

        public static event Action<GameLanguage> OnLanguageChanged;

        public static GameLanguage Current
        {
            get
            {
                EnsureInitialized();
                return s_Current;
            }
        }

        public static bool IsEnglish => Current == GameLanguage.English;

        private static void EnsureInitialized()
        {
            if (s_Initialized) return;
            s_Initialized = true;
            string saved = PlayerPrefs.GetString(PrefKey, "vi");
            s_Current = string.Equals(saved, "en", StringComparison.OrdinalIgnoreCase)
                ? GameLanguage.English
                : GameLanguage.Vietnamese;
        }

        public static void SetLanguage(GameLanguage language)
        {
            EnsureInitialized();
            if (s_Current == language) return;
            s_Current = language;
            PlayerPrefs.SetString(PrefKey, language == GameLanguage.English ? "en" : "vi");
            PlayerPrefs.Save();
            s_Cache.Clear();
            OnLanguageChanged?.Invoke(language);
            GameLocalizationApplier.RefreshAllNow();
        }

        /// <summary>
        /// Translates a Vietnamese UI string to English when English is active.
        /// Returns the original string unchanged when Vietnamese is active.
        /// </summary>
        public static string Tr(string text)
        {
            if (string.IsNullOrEmpty(text) || !IsEnglish) return text;
            if (s_Cache.TryGetValue(text, out string cached)) return cached;

            string translated = TranslateToEnglish(text);
            if (s_Cache.Count > 2048) s_Cache.Clear();
            s_Cache[text] = translated;
            return translated;
        }

        private static string TranslateToEnglish(string text)
        {
            if (ExactTable.TryGetValue(text, out string exact)) return exact;

            string trimmed = text.Trim();
            if (trimmed.Length != text.Length && ExactTable.TryGetValue(trimmed, out string trimmedExact))
            {
                int lead = text.IndexOf(trimmed, StringComparison.Ordinal);
                return text.Substring(0, lead) + trimmedExact + text.Substring(lead + trimmed.Length);
            }

            // Try dynamic pattern rules on the whole string first
            string patternResult = ApplyPatterns(text);
            if (!ReferenceEquals(patternResult, text)) return patternResult;

            // If multi-line, try translating each line independently
            if (text.IndexOf('\n') >= 0)
            {
                string[] lines = text.Split('\n');
                bool anyChanged = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    string tLine = TranslateSingleLine(line);
                    if (!string.Equals(tLine, line, StringComparison.Ordinal))
                    {
                        lines[i] = tLine;
                        anyChanged = true;
                    }
                }
                if (anyChanged) return string.Join("\n", lines);
            }

            return text;
        }

        private static string TranslateSingleLine(string line)
        {
            if (ExactTable.TryGetValue(line, out string exact)) return exact;
            string trimmed = line.Trim();
            if (trimmed.Length != line.Length && ExactTable.TryGetValue(trimmed, out string trimmedExact))
            {
                int lead = line.IndexOf(trimmed, StringComparison.Ordinal);
                return line.Substring(0, lead) + trimmedExact + line.Substring(lead + trimmed.Length);
            }
            return ApplyPatterns(line);
        }

        private static string ApplyPatterns(string text)
        {
            string current = text;
            for (int i = 0; i < PatternRules.Length; i++)
            {
                var rule = PatternRules[i];
                if (rule.Regex.IsMatch(current))
                {
                    current = rule.Regex.Replace(current, rule.Evaluator);
                }
            }
            return string.Equals(current, text, StringComparison.Ordinal) ? text : current;
        }

        private readonly struct PatternRule
        {
            public readonly Regex Regex;
            public readonly MatchEvaluator Evaluator;

            public PatternRule(string pattern, MatchEvaluator evaluator)
            {
                Regex = new Regex(pattern, RegexOptions.Compiled);
                Evaluator = evaluator;
            }
        }
    }

    /// <summary>
    /// Automatically applies GameLocalization to all uGUI (TMP_Text, UI.Text) and UI Toolkit (TextElement)
    /// components across every loaded scene, while preserving original Vietnamese text so switching back works cleanly.
    /// </summary>
    public sealed class GameLocalizationApplier : MonoBehaviour
    {
        private sealed class TrackedEntry
        {
            public string Original;
            public string Applied;
        }

        private static GameLocalizationApplier s_Instance;

        private readonly ConditionalWeakTable<TMP_Text, TrackedEntry> m_TmpTracked = new ConditionalWeakTable<TMP_Text, TrackedEntry>();
        private readonly ConditionalWeakTable<Text, TrackedEntry> m_LegacyTracked = new ConditionalWeakTable<Text, TrackedEntry>();
        private readonly ConditionalWeakTable<TextElement, TrackedEntry> m_UiToolkitTracked = new ConditionalWeakTable<TextElement, TrackedEntry>();
        private readonly HashSet<TMP_Text> m_IgnoredTmp = new HashSet<TMP_Text>();

        private TMP_Text[] m_CachedTmp = Array.Empty<TMP_Text>();
        private Text[] m_CachedLegacy = Array.Empty<Text>();
        private UIDocument[] m_CachedDocs = Array.Empty<UIDocument>();

        private float m_NextDiscoveryAt;
        private float m_NextSweepAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_Instance != null) return;
            var go = new GameObject("GameLocalizationApplier");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<GameLocalizationApplier>();
        }

        public static void RefreshAllNow()
        {
            if (s_Instance == null) return;
            s_Instance.DiscoverAndSweep(includeInactive: true);
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            DiscoverAndSweep(includeInactive: true);
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                m_IgnoredTmp.Clear();
            }
            DiscoverAndSweep(includeInactive: true);
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (now >= m_NextDiscoveryAt)
            {
                m_NextDiscoveryAt = now + 0.45f;
                m_NextSweepAt = now + 0.10f;
                DiscoverAndSweep(includeInactive: true);
            }
            else if (now >= m_NextSweepAt)
            {
                m_NextSweepAt = now + 0.10f;
                SweepCached();
            }
        }

        private void DiscoverAndSweep(bool includeInactive)
        {
            var mode = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
            m_CachedTmp = FindObjectsByType<TMP_Text>(mode, FindObjectsSortMode.None);
            m_CachedLegacy = FindObjectsByType<Text>(mode, FindObjectsSortMode.None);
            m_CachedDocs = FindObjectsByType<UIDocument>(mode, FindObjectsSortMode.None);

            // Never translate user-typed text inside TMP_InputField
            m_IgnoredTmp.Clear();
            var inputs = FindObjectsByType<TMP_InputField>(mode, FindObjectsSortMode.None);
            for (int i = 0; i < inputs.Length; i++)
            {
                if (inputs[i] != null && inputs[i].textComponent != null)
                    m_IgnoredTmp.Add(inputs[i].textComponent);
            }

            SweepCached();
        }

        private void SweepCached()
        {
            bool isEnglish = GameLocalization.IsEnglish;

            for (int i = 0; i < m_CachedTmp.Length; i++)
            {
                var tmp = m_CachedTmp[i];
                if (tmp == null || m_IgnoredTmp.Contains(tmp)) continue;

                string cur = tmp.text ?? string.Empty;
                if (!m_TmpTracked.TryGetValue(tmp, out var entry))
                {
                    entry = new TrackedEntry { Original = cur, Applied = cur };
                    m_TmpTracked.Add(tmp, entry);
                }
                else if (!string.Equals(cur, entry.Applied, StringComparison.Ordinal))
                {
                    entry.Original = cur;
                }

                string desired = isEnglish ? GameLocalization.Tr(entry.Original) : entry.Original;
                if (!string.Equals(cur, desired, StringComparison.Ordinal))
                {
                    tmp.text = desired;
                }
                entry.Applied = desired;
            }

            for (int i = 0; i < m_CachedLegacy.Length; i++)
            {
                var txt = m_CachedLegacy[i];
                if (txt == null) continue;

                string cur = txt.text ?? string.Empty;
                if (!m_LegacyTracked.TryGetValue(txt, out var entry))
                {
                    entry = new TrackedEntry { Original = cur, Applied = cur };
                    m_LegacyTracked.Add(txt, entry);
                }
                else if (!string.Equals(cur, entry.Applied, StringComparison.Ordinal))
                {
                    entry.Original = cur;
                }

                string desired = isEnglish ? GameLocalization.Tr(entry.Original) : entry.Original;
                if (!string.Equals(cur, desired, StringComparison.Ordinal))
                {
                    txt.text = desired;
                }
                entry.Applied = desired;
            }

            for (int i = 0; i < m_CachedDocs.Length; i++)
            {
                var doc = m_CachedDocs[i];
                if (doc == null || doc.rootVisualElement == null) continue;
                SweepVisualElement(doc.rootVisualElement, isEnglish);
            }
        }

        private void SweepVisualElement(VisualElement root, bool isEnglish)
        {
            // Skip TextField / BaseField input text children so typed input is never altered
            if (root is TextInputBaseField<string>) return;

            if (root is TextElement textEl)
            {
                string cur = textEl.text ?? string.Empty;
                if (!m_UiToolkitTracked.TryGetValue(textEl, out var entry))
                {
                    entry = new TrackedEntry { Original = cur, Applied = cur };
                    m_UiToolkitTracked.Add(textEl, entry);
                }
                else if (!string.Equals(cur, entry.Applied, StringComparison.Ordinal))
                {
                    entry.Original = cur;
                }

                string desired = isEnglish ? GameLocalization.Tr(entry.Original) : entry.Original;
                if (!string.Equals(cur, desired, StringComparison.Ordinal))
                {
                    textEl.text = desired;
                }
                entry.Applied = desired;
            }

            int childCount = root.childCount;
            for (int i = 0; i < childCount; i++)
            {
                SweepVisualElement(root[i], isEnglish);
            }
        }
    }
}
