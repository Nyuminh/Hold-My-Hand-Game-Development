using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Sự kiện nghiệp vụ gửi lên trang Client Logs của Moderator (qua ClientLogUploader → POST /api/game/logs).
    /// Chỉ 3 nhóm được gửi:
    ///   A. Session    – tạo / vào / rời phòng, đổi vai, bắt đầu / hoàn thành màn, thoát giữa chừng, rớt kết nối, phiên bị đóng.
    ///   B. Error      – Error / Exception (ClientLogUploader tự bắt từ Console, đã lọc nhiễu).
    ///   C. Moderation – spam request / spam chat, AFK quá lâu, qua màn nhanh bất thường, kẹt checkpoint quá lâu.
    /// Log thường và Warning của Console KHÔNG còn được gửi lên.
    ///
    /// Message có dạng "key=value | key=value" để Web Portal tách cột (giống [MOD_SUPPORT_REPORT]).
    /// </summary>
    public static class ClientEventLog
    {
        public const string CategorySession = "Session";
        public const string CategoryError = "Error";
        public const string CategoryModeration = "Moderation";

        // ── Ngưỡng tín hiệu Moderation ──────────────────────────────────────────
        private const float ChatSpamWindowSec = 10f;
        private const int ChatSpamMaxMessages = 6;
        private const float RequestSpamWindowSec = 10f;
        private const int RequestSpamMaxRequests = 40;
        private const float SpamReportCooldownSec = 60f;
        private const float AfkThresholdSec = 300f;          // 5 phút không thao tác khi đang ở trong phòng / trận
        private const float StuckCheckpointSec = 900f;       // 15 phút không lên checkpoint mới
        private const float MinPlausibleChapterSec = 90f;    // Chơi từ đầu màn mà xong < 90 giây → nghi vấn

        private static readonly Queue<float> s_ChatTimes = new Queue<float>();
        private static readonly Queue<float> s_RequestTimes = new Queue<float>();
        private static float s_LastChatSpamReport = -999f;
        private static float s_LastRequestSpamReport = -999f;

        private static int s_LevelStartLevel;
        private static int s_LevelStartCheckpoint;
        private static float s_LevelStartTime = -1f;
        private static int s_LastCheckpointLevel;
        private static int s_LastCheckpoint;
        private static float s_LastCheckpointTime = -1f;
        private static bool s_StuckReported;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_ChatTimes.Clear();
            s_RequestTimes.Clear();
            s_LastChatSpamReport = -999f;
            s_LastRequestSpamReport = -999f;
            s_LevelStartLevel = 0;
            s_LevelStartCheckpoint = 0;
            s_LevelStartTime = -1f;
            s_LastCheckpointLevel = 0;
            s_LastCheckpoint = 0;
            s_LastCheckpointTime = -1f;
            s_StuckReported = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("ClientEventSignalMonitor");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<SignalMonitor>();
        }

        // ── API ghi sự kiện ─────────────────────────────────────────────────────

        /// <summary>Nhóm A: sự kiện phòng / trận (tự gắn lobbyCode, role, scene).</summary>
        public static void Session(string eventName, params string[] details) =>
            Report(CategorySession, "Log", eventName, details);

        /// <summary>Nhóm B: sự cố nghiêm trọng do code chủ động báo (lỗi Console được uploader tự bắt).</summary>
        public static void Error(string eventName, params string[] details) =>
            Report(CategoryError, "Error", eventName, details);

        /// <summary>Nhóm C: tín hiệu hành vi bất thường / nghi vấn gian lận.</summary>
        public static void Moderation(string eventName, params string[] details) =>
            Report(CategoryModeration, "Warning", eventName, details);

        private static void Report(string category, string level, string eventName, string[] details)
        {
            var sb = new StringBuilder();
            Append(sb, "user", ApiClient.Username);
            Append(sb, "lobby", LobbySessionContext.CurrentLobbyCode);
            if (!string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode))
            {
                Append(sb, "role", Lobby3DManager.AmIDad ? "Dad" : "Child");
                Append(sb, "host", LobbySessionContext.IsHost ? "true" : "false");
            }
            Append(sb, "session", MatchTracker.CurrentSessionId);
            if (details != null)
            {
                for (int i = 0; i + 1 < details.Length; i += 2)
                    Append(sb, details[i], details[i + 1]);
            }

            string message = $"[{eventName}] {sb}";
            ClientLogUploader.EnqueueEvent(category, eventName, level, message);
            // Chỉ in ra Console để debug; mức Log không bị uploader gửi trùng.
            Debug.Log($"[ClientEvent:{category}] {message}");
        }

        private static void Append(StringBuilder sb, string key, string value)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value)) return;
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append(key).Append('=').Append(value.Replace("|", "/").Replace("\r", " ").Replace("\n", " "));
        }

        // ── Đầu vào cho tín hiệu Moderation ─────────────────────────────────────

        /// <summary>Gọi mỗi lần người chơi gửi tin nhắn chat trong phòng.</summary>
        public static void NoteChatSent()
        {
            float now = Time.unscaledTime;
            if (!CountInWindow(s_ChatTimes, now, ChatSpamWindowSec, ChatSpamMaxMessages)) return;
            if (now - s_LastChatSpamReport < SpamReportCooldownSec) return;
            s_LastChatSpamReport = now;
            Moderation("ChatSpam", "messages", s_ChatTimes.Count.ToString(), "windowSec", ChatSpamWindowSec.ToString("0"));
        }

        /// <summary>Gọi mỗi lần ApiClient gửi request (main thread).</summary>
        public static void NoteApiRequest(string method, string url)
        {
            float now = Time.unscaledTime;
            if (!CountInWindow(s_RequestTimes, now, RequestSpamWindowSec, RequestSpamMaxRequests)) return;
            if (now - s_LastRequestSpamReport < SpamReportCooldownSec) return;
            s_LastRequestSpamReport = now;
            Moderation("RequestSpam", "requests", s_RequestTimes.Count.ToString(), "windowSec", RequestSpamWindowSec.ToString("0"),
                "last", $"{method} {StripQuery(url)}");
        }

        /// <summary>Gọi khi một màn bắt đầu (checkpoint xuất phát; 0 = chơi từ đầu màn).</summary>
        public static void NoteLevelStart(int level, int checkpoint)
        {
            float now = Time.unscaledTime;
            s_LevelStartLevel = level;
            s_LevelStartCheckpoint = checkpoint;
            s_LevelStartTime = now;
            s_LastCheckpointLevel = level;
            s_LastCheckpoint = checkpoint;
            s_LastCheckpointTime = now;
            s_StuckReported = false;
        }

        /// <summary>Gọi khi tiến trình lưu checkpoint.</summary>
        public static void NoteCheckpoint(int level, int checkpoint)
        {
            if (level == s_LastCheckpointLevel && checkpoint == s_LastCheckpoint) return;
            s_LastCheckpointLevel = level;
            s_LastCheckpoint = checkpoint;
            s_LastCheckpointTime = Time.unscaledTime;
            s_StuckReported = false;
        }

        /// <summary>Gọi khi một màn được hoàn thành: ghi ChapterCompleted và kiểm tra qua màn quá nhanh.</summary>
        public static void NoteChapterCompleted(int level)
        {
            bool tracked = s_LevelStartTime >= 0f && s_LevelStartLevel == level;
            float duration = tracked ? Time.unscaledTime - s_LevelStartTime : -1f;
            Session("ChapterCompleted", "level", level.ToString(),
                "durationSec", tracked ? duration.ToString("0") : null,
                "fromCheckpoint", tracked ? s_LevelStartCheckpoint.ToString() : null);

            if (tracked && s_LevelStartCheckpoint == 0 && !LobbySessionContext.IsRejoiningMatch && duration < MinPlausibleChapterSec)
            {
                Moderation("SuspiciousFastClear", "level", level.ToString(), "durationSec", duration.ToString("0"),
                    "minExpectedSec", MinPlausibleChapterSec.ToString("0"));
            }
            s_LevelStartTime = -1f;
            s_LastCheckpointTime = -1f;
        }

        private static bool CountInWindow(Queue<float> times, float now, float window, int max)
        {
            times.Enqueue(now);
            while (times.Count > 0 && now - times.Peek() > window) times.Dequeue();
            return times.Count > max;
        }

        private static string StripQuery(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            int q = url.IndexOf('?');
            return q >= 0 ? url.Substring(0, q) : url;
        }

        /// <summary>Theo dõi AFK và kẹt checkpoint mỗi giây.</summary>
        private sealed class SignalMonitor : MonoBehaviour
        {
            private IDisposable m_AnyButton;
            private float m_LastInputTime;
            private bool m_AfkReported;
            private float m_NextCheck;

            private void Awake()
            {
                m_LastInputTime = Time.unscaledTime;
                m_AnyButton = InputSystem.onAnyButtonPress.Call(_ => MarkInput());
                SceneManager.activeSceneChanged += OnSceneChanged;
            }

            private void OnDestroy()
            {
                m_AnyButton?.Dispose();
                m_AnyButton = null;
                SceneManager.activeSceneChanged -= OnSceneChanged;
            }

            private void OnSceneChanged(Scene _, Scene next)
            {
                MarkInput();
                // Rời gameplay: ngừng theo dõi kẹt checkpoint.
                if (CampaignProgress.Level(next.name) < 1) s_LastCheckpointTime = -1f;
            }

            private void MarkInput()
            {
                m_LastInputTime = Time.unscaledTime;
                m_AfkReported = false;
            }

            private void Update()
            {
                var mouse = Mouse.current;
                if (mouse != null && mouse.delta.ReadValue().sqrMagnitude > 1f) MarkInput();
                var pad = Gamepad.current;
                if (pad != null && (pad.leftStick.ReadValue().sqrMagnitude > 0.04f || pad.rightStick.ReadValue().sqrMagnitude > 0.04f)) MarkInput();

                float now = Time.unscaledTime;
                if (now < m_NextCheck) return;
                m_NextCheck = now + 1f;

                bool inRoom = !string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode);
                if (!inRoom)
                {
                    m_LastInputTime = now;
                    m_AfkReported = false;
                }
                else if (!m_AfkReported && now - m_LastInputTime > AfkThresholdSec)
                {
                    m_AfkReported = true;
                    Moderation("AfkInRoom", "idleSec", (now - m_LastInputTime).ToString("0"),
                        "scene", SceneManager.GetActiveScene().name);
                }

                if (!s_StuckReported && s_LastCheckpointTime >= 0f && now - s_LastCheckpointTime > StuckCheckpointSec &&
                    CampaignProgress.Level(SceneManager.GetActiveScene().name) >= 1)
                {
                    s_StuckReported = true;
                    Moderation("StuckAtCheckpoint", "level", s_LastCheckpointLevel.ToString(),
                        "checkpoint", s_LastCheckpoint.ToString(), "stuckSec", (now - s_LastCheckpointTime).ToString("0"));
                }
            }
        }
    }
}
