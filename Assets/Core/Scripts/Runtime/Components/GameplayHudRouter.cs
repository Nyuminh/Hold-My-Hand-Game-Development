using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    public enum HudNoticeKind
    {
        Info,
        Action,
        Warning
    }

    /// <summary>
    /// Central HUD state aggregator shared across all gameplay scenes (PlayScene1, PlayScene2, PlayScene3, PlayScene4).
    /// Collects ongoing quest status, interaction prompts, and notices for the Top-Right Quest Card,
    /// and critical red alerts for the Top-Center Red Alert Banner rendered by CoreHUD.
    /// </summary>
    public static class GameplayHudRouter
    {
        private const float ContinuousEntryTtl = 0.28f;

        public struct QuestSnapshot
        {
            public bool hasQuest;
            public string stageTag;
            public string title;
            public string detail;
            public string subNote;
            public string footerStatus;
        }

        public struct NoticeSnapshot
        {
            public bool hasPrompt;
            public string promptText;
            public HudNoticeKind promptKind;

            public bool hasNotice;
            public string noticeText;
            public HudNoticeKind noticeKind;
        }

        private class ContinuousQuestEntry
        {
            public object source;
            public int priority;
            public string stageTag;
            public string title;
            public string detail;
            public string subNote;
            public float lastUpdatedAt;
        }

        private class ContinuousTextEntry
        {
            public object source;
            public int priority;
            public string text;
            public HudNoticeKind kind;
            public float lastUpdatedAt;
        }

        private static readonly List<ContinuousQuestEntry> s_Quests = new List<ContinuousQuestEntry>(12);
        private static readonly List<ContinuousTextEntry> s_Prompts = new List<ContinuousTextEntry>(12);
        private static readonly List<ContinuousTextEntry> s_RedAlerts = new List<ContinuousTextEntry>(8);
        private static readonly List<ContinuousTextEntry> s_Footers = new List<ContinuousTextEntry>(4);
        private static readonly List<ContinuousTextEntry> s_Objectives = new List<ContinuousTextEntry>(8);
        private static readonly List<WorldPromptEntry> s_WorldPrompts = new List<WorldPromptEntry>(8);

        /// <summary>A key hint drawn in the world, right where the player has to press it.</summary>
        public struct WorldPromptSnapshot
        {
            public Vector3 worldPosition;
            public string key;
            public string action;
            public bool hold;
            /// <summary>False while the player is close enough to see the prompt but not yet to use it.</summary>
            public bool ready;
            public int priority;
            /// <summary>Optional role the prompt is meant for ("Ba" / "Con"), drawn before the sentence.</summary>
            public string role;
        }

        private class WorldPromptEntry
        {
            public object source;
            public WorldPromptSnapshot data;
            public float lastUpdatedAt;
        }

        /// <summary>Extra distance past the interact radius at which a world prompt starts showing (dimmed).</summary>
        public const float WorldPromptPreviewDistance = 4f;

        private static string s_TimedNoticeText;
        private static HudNoticeKind s_TimedNoticeKind;
        private static float s_TimedNoticeUntil;

        private static string s_TimedRedAlertText;
        private static float s_TimedRedAlertUntil;

        private static bool s_SceneHooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitOnLoad()
        {
            ClearAll();
            if (!s_SceneHooked)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                s_SceneHooked = true;
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ClearAll();
            }
        }

        public static void ClearAll()
        {
            s_Quests.Clear();
            s_Prompts.Clear();
            s_RedAlerts.Clear();
            s_Footers.Clear();
            s_Objectives.Clear();
            s_WorldPrompts.Clear();
            s_TimedNoticeText = null;
            s_TimedNoticeUntil = 0f;
            s_TimedRedAlertText = null;
            s_TimedRedAlertUntil = 0f;
        }

        /// <summary>
        /// True when the local player's CoreHUD is active in a non-menu, non-tutorial gameplay scene
        /// and should display the Top-Right Quest & Notice card instead of scattered OnGUI boxes.
        /// </summary>
        public static bool IsUnifiedHudActive
        {
            get
            {
                var hud = CoreHUD.LocalInstance;
                return hud != null && hud.IsUnifiedQuestCardEnabled;
            }
        }

        /// <summary>
        /// True when the local player's CoreHUD is active in any gameplay scene (including Tutorial)
        /// and should render critical red alerts in the unified Top-Center banner.
        /// </summary>
        public static bool IsAlertBannerActive
        {
            get
            {
                var hud = CoreHUD.LocalInstance;
                return hud != null && hud.IsAlertBannerEnabled;
            }
        }

        public static void SetContinuousQuest(object source, int priority, string stageTag, string title, string detail, string subNote = null)
        {
            if (source == null || string.IsNullOrEmpty(title) && string.IsNullOrEmpty(detail)) return;
            float now = Time.unscaledTime;

            for (int i = 0; i < s_Quests.Count; i++)
            {
                if (ReferenceEquals(s_Quests[i].source, source))
                {
                    s_Quests[i].priority = priority;
                    s_Quests[i].stageTag = stageTag ?? string.Empty;
                    s_Quests[i].title = title ?? string.Empty;
                    s_Quests[i].detail = detail ?? string.Empty;
                    s_Quests[i].subNote = subNote ?? string.Empty;
                    s_Quests[i].lastUpdatedAt = now;
                    return;
                }
            }

            s_Quests.Add(new ContinuousQuestEntry
            {
                source = source,
                priority = priority,
                stageTag = stageTag ?? string.Empty,
                title = title ?? string.Empty,
                detail = detail ?? string.Empty,
                subNote = subNote ?? string.Empty,
                lastUpdatedAt = now
            });
        }

        public static void SetGlobalFooterStatus(object source, int priority, string text)
        {
            if (source == null || string.IsNullOrEmpty(text)) return;
            UpsertTextEntry(s_Footers, source, priority, text, HudNoticeKind.Info);
        }

        public static void SetContextPrompt(object source, int priority, string prompt, HudNoticeKind kind = HudNoticeKind.Action)
        {
            if (source == null || string.IsNullOrEmpty(prompt)) return;
            UpsertTextEntry(s_Prompts, source, priority, prompt, kind);
        }

        public static void PushNotice(string message, float duration = 3.5f, HudNoticeKind kind = HudNoticeKind.Info)
        {
            if (string.IsNullOrEmpty(message)) return;
            s_TimedNoticeText = message;
            s_TimedNoticeKind = kind;
            s_TimedNoticeUntil = Time.unscaledTime + Mathf.Max(0.5f, duration);
        }

        public static void SetContinuousRedAlert(object source, int priority, string message)
        {
            if (source == null || string.IsNullOrEmpty(message)) return;
            UpsertTextEntry(s_RedAlerts, source, priority, message, HudNoticeKind.Warning);
        }

        public static void PushRedAlert(string message, float duration = 3.5f)
        {
            if (string.IsNullOrEmpty(message)) return;
            s_TimedRedAlertText = message;
            s_TimedRedAlertUntil = Time.unscaledTime + Mathf.Max(0.5f, duration);
        }

        public static void ClearSource(object source)
        {
            if (source == null) return;
            RemoveSource(s_Quests, source);
            RemoveSource(s_Prompts, source);
            RemoveSource(s_RedAlerts, source);
            RemoveSource(s_Footers, source);
            RemoveSource(s_Objectives, source);
            for (int i = s_WorldPrompts.Count - 1; i >= 0; i--)
                if (ReferenceEquals(s_WorldPrompts[i].source, source)) s_WorldPrompts.RemoveAt(i);
        }

        /// <summary>
        /// Short, imperative "what to do now" line shown in the banner at the top of the screen
        /// (e.g. "Chạy trốn khỏi quái đá theo đường mòn"). Call every frame while it applies;
        /// the highest priority wins, so a local obstacle can override the level-wide goal.
        /// </summary>
        public static void SetObjective(object source, int priority, string text)
        {
            if (source == null || string.IsNullOrEmpty(text)) return;
            UpsertTextEntry(s_Objectives, source, priority, text, HudNoticeKind.Info);
        }

        public static string GetObjective()
        {
            string text = GetBestText(s_Objectives, Time.unscaledTime, out _);
            return string.IsNullOrEmpty(text) ? null : GameLocalization.Tr(text);
        }

        /// <summary>
        /// Shows "Bấm [key] để [action]" floating at <paramref name="worldPosition"/>. Call every frame while
        /// it applies. <paramref name="ready"/> = false draws it dimmed (seen from a distance, not usable yet).
        /// </summary>
        public static void SetWorldPrompt(object source, Vector3 worldPosition, string key, string action,
            bool hold = false, bool ready = true, int priority = 20, string role = null)
        {
            if (source == null || string.IsNullOrEmpty(key) || string.IsNullOrEmpty(action)) return;
            var data = new WorldPromptSnapshot
            {
                worldPosition = worldPosition, key = key, action = action, hold = hold, ready = ready, priority = priority, role = role
            };
            float now = Time.unscaledTime;
            for (int i = 0; i < s_WorldPrompts.Count; i++)
            {
                if (!ReferenceEquals(s_WorldPrompts[i].source, source)) continue;
                s_WorldPrompts[i].data = data;
                s_WorldPrompts[i].lastUpdatedAt = now;
                return;
            }
            s_WorldPrompts.Add(new WorldPromptEntry { source = source, data = data, lastUpdatedAt = now });
        }

        /// <summary>
        /// World prompt shown once <paramref name="player"/> is within <paramref name="radius"/> +
        /// <see cref="WorldPromptPreviewDistance"/> of <paramref name="anchor"/>; full brightness inside
        /// <paramref name="radius"/>. Returns true when the prompt is shown.
        /// </summary>
        public static bool WorldPromptNear(object source, Transform anchor, Transform player, float radius,
            string key, string action, bool hold = false, float height = 1.8f, int priority = 20)
        {
            if (anchor == null || player == null) return false;
            return WorldPromptNear(source, anchor.position, player, radius, key, action, hold, height, priority);
        }

        public static bool WorldPromptNear(object source, Vector3 anchor, Transform player, float radius,
            string key, string action, bool hold = false, float height = 1.8f, int priority = 20)
        {
            if (player == null) return false;
            float distance = Vector3.Distance(anchor, player.position);
            if (distance > radius + WorldPromptPreviewDistance) return false;
            SetWorldPrompt(source, anchor + Vector3.up * height, key, action, hold, distance <= radius, priority);
            return true;
        }

        /// <summary>World prompt that follows the player (abilities that have no fixed spot, e.g. holding hands).</summary>
        public static void PlayerWorldPrompt(object source, Transform player, string key, string action,
            bool hold = false, int priority = 10)
        {
            if (player == null) return;
            SetWorldPrompt(source, player.position + Vector3.up * 2.4f, key, action, hold, true, priority);
        }

        /// <summary>
        /// Turns an existing free-form hint such as "👶 [E] Nhổ chốt gỗ" or "🧔 [Giữ SPACE / E] Quay tời (40%)"
        /// into a world prompt above <paramref name="player"/>. Hints without a key ("Cầu đang hạ...") are ignored.
        /// </summary>
        public static bool WorldPromptFromText(object source, Transform player, string text, int priority = 15)
        {
            if (player == null || !TryParseKeyHint(text, out string key, out string action, out bool hold, out string role)) return false;
            SetWorldPrompt(source, player.position + Vector3.up * 2.4f, key, action, hold, true, priority, role);
            return true;
        }

        private static readonly System.Text.RegularExpressions.Regex s_RichText =
            new System.Text.RegularExpressions.Regex("<[^>]+>");
        private static readonly System.Text.RegularExpressions.Regex s_Bracket =
            new System.Text.RegularExpressions.Regex(@"\[([^\]]+)\]");
        private static readonly HashSet<string> s_KeyNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
            { "E", "F", "G", "H", "R", "Q", "C", "B", "K", "SPACE", "SHIFT", "CTRL", "ENTER", "A/D", "A", "D", "1", "2", "3", "4", "▲ ▼" };

        public static bool TryParseKeyHint(string text, out string key, out string action, out bool hold, out string role)
        {
            key = action = role = null;
            hold = false;
            if (string.IsNullOrEmpty(text)) return false;
            string clean = s_RichText.Replace(text, string.Empty);

            if (clean.Contains("👶") || clean.Contains("[Con]") || clean.Contains("👦")) role = "Con";
            else if (clean.Contains("🧔") || clean.Contains("👨") || clean.Contains("[Ba]") || clean.Contains("[Cha]")) role = "Ba";

            foreach (System.Text.RegularExpressions.Match match in s_Bracket.Matches(clean))
            {
                string token = match.Groups[1].Value.Trim();
                string keys = token;
                if (keys.StartsWith("Giữ ", System.StringComparison.OrdinalIgnoreCase) ||
                    keys.StartsWith("GIỮ ", System.StringComparison.Ordinal))
                {
                    hold = true;
                    keys = keys.Substring(4).Trim();
                }
                bool allKeys = keys.Length > 0;
                foreach (var part in keys.Split('/'))
                    allKeys &= s_KeyNames.Contains(part.Trim()) || s_KeyNames.Contains(keys.Trim());
                if (!allKeys) { hold = false; continue; }

                // Action = what follows the key, up to the next separate instruction.
                string rest = clean.Substring(match.Index + match.Length);
                int cut = rest.IndexOfAny(new[] { '|', '—', '(', '[', '\n' });
                if (cut >= 0) rest = rest.Substring(0, cut);
                rest = rest.Trim().Trim('!', '.', ':', '-', ' ');
                if (rest.StartsWith("để ", System.StringComparison.OrdinalIgnoreCase)) rest = rest.Substring(3);
                if (rest.Length < 3) return false;
                // Shouting ALL-CAPS hints read badly as a sentence: lower-case them.
                bool hasLower = false;
                foreach (char c in rest) if (char.IsLower(c)) { hasLower = true; break; }
                action = hasLower ? char.ToLowerInvariant(rest[0]) + rest.Substring(1) : rest.ToLowerInvariant();
                action = StripSymbols(action);
                if (action.Length < 3) return false;
                key = FormatKey(keys);
                return true;
            }
            return false;
        }

        /// <summary>IMGUI cannot draw emoji; drop them (and pictographs like ⚙ ✨) from parsed hint text.</summary>
        private static string StripSymbols(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (char.IsSurrogate(c) || (c >= '\u2600' && c <= '\u27BF') || c == '\uFE0F') continue;
                sb.Append(c);
            }
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim();
        }

        private static string FormatKey(string keys)
        {
            var parts = keys.Split('/');
            for (int i = 0; i < parts.Length; i++)
            {
                string k = parts[i].Trim();
                parts[i] = k.Length > 1 && k.ToUpperInvariant() == k && char.IsLetter(k[0])
                    ? char.ToUpperInvariant(k[0]) + k.Substring(1).ToLowerInvariant() : k.ToUpperInvariant();
            }
            return string.Join(" / ", parts);
        }

        public static void GetWorldPrompts(List<WorldPromptSnapshot> results)
        {
            results.Clear();
            float now = Time.unscaledTime;
            for (int i = s_WorldPrompts.Count - 1; i >= 0; i--)
            {
                var entry = s_WorldPrompts[i];
                if (!IsAlive(entry.source) || now - entry.lastUpdatedAt > ContinuousEntryTtl)
                {
                    s_WorldPrompts.RemoveAt(i);
                    continue;
                }
                results.Add(entry.data);
            }
            results.Sort((a, b) => b.priority.CompareTo(a.priority));
        }

        public static QuestSnapshot GetBestQuest()
        {
            float now = Time.unscaledTime;
            ContinuousQuestEntry best = null;

            for (int i = s_Quests.Count - 1; i >= 0; i--)
            {
                var entry = s_Quests[i];
                if (!IsAlive(entry.source) || now - entry.lastUpdatedAt > ContinuousEntryTtl)
                {
                    s_Quests.RemoveAt(i);
                    continue;
                }

                if (best == null || entry.priority > best.priority)
                {
                    best = entry;
                }
            }

            string footer = GetBestText(s_Footers, now, out _);

            if (best == null)
            {
                return new QuestSnapshot
                {
                    hasQuest = !string.IsNullOrEmpty(footer),
                    stageTag = string.Empty,
                    title = string.Empty,
                    detail = string.Empty,
                    subNote = string.Empty,
                    footerStatus = GameLocalization.Tr(footer)
                };
            }

            return new QuestSnapshot
            {
                hasQuest = true,
                stageTag = GameLocalization.Tr(best.stageTag),
                title = GameLocalization.Tr(best.title),
                detail = GameLocalization.Tr(best.detail),
                subNote = GameLocalization.Tr(best.subNote),
                footerStatus = GameLocalization.Tr(footer)
            };
        }

        public static NoticeSnapshot GetNoticeSnapshot()
        {
            float now = Time.unscaledTime;
            string prompt = GetBestText(s_Prompts, now, out HudNoticeKind promptKind);

            bool hasTimed = !string.IsNullOrEmpty(s_TimedNoticeText) && now < s_TimedNoticeUntil;
            if (!hasTimed) s_TimedNoticeText = null;

            return new NoticeSnapshot
            {
                hasPrompt = !string.IsNullOrEmpty(prompt),
                promptText = GameLocalization.Tr(prompt),
                promptKind = promptKind,
                hasNotice = hasTimed,
                noticeText = hasTimed ? GameLocalization.Tr(s_TimedNoticeText) : null,
                noticeKind = s_TimedNoticeKind
            };
        }

        public static string GetRedAlert()
        {
            float now = Time.unscaledTime;
            string continuous = GetBestText(s_RedAlerts, now, out _);
            if (!string.IsNullOrEmpty(continuous))
            {
                return GameLocalization.Tr(continuous);
            }

            if (!string.IsNullOrEmpty(s_TimedRedAlertText) && now < s_TimedRedAlertUntil)
            {
                return GameLocalization.Tr(s_TimedRedAlertText);
            }

            s_TimedRedAlertText = null;
            return null;
        }

        private static void UpsertTextEntry(List<ContinuousTextEntry> list, object source, int priority, string text, HudNoticeKind kind)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i].source, source))
                {
                    list[i].priority = priority;
                    list[i].text = text;
                    list[i].kind = kind;
                    list[i].lastUpdatedAt = now;
                    return;
                }
            }

            list.Add(new ContinuousTextEntry
            {
                source = source,
                priority = priority,
                text = text,
                kind = kind,
                lastUpdatedAt = now
            });
        }

        private static string GetBestText(List<ContinuousTextEntry> list, float now, out HudNoticeKind kind)
        {
            ContinuousTextEntry best = null;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var entry = list[i];
                if (!IsAlive(entry.source) || now - entry.lastUpdatedAt > ContinuousEntryTtl)
                {
                    list.RemoveAt(i);
                    continue;
                }

                if (best == null || entry.priority > best.priority)
                {
                    best = entry;
                }
            }

            if (best != null)
            {
                kind = best.kind;
                return best.text;
            }

            kind = HudNoticeKind.Info;
            return null;
        }

        private static void RemoveSource(List<ContinuousQuestEntry> list, object source)
        {
            for (int i = list.Count - 1; i >= 0; i--)
                if (ReferenceEquals(list[i].source, source)) list.RemoveAt(i);
        }

        private static void RemoveSource(List<ContinuousTextEntry> list, object source)
        {
            for (int i = list.Count - 1; i >= 0; i--)
                if (ReferenceEquals(list[i].source, source)) list.RemoveAt(i);
        }

        private static bool IsAlive(object source)
        {
            if (source == null) return false;
            if (source is UnityEngine.Object unityObj)
            {
                return unityObj != null;
            }
            return true;
        }
    }
}
