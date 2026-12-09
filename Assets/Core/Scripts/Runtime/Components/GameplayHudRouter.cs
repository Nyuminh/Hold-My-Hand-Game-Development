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
