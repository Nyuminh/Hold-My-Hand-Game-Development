using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Gom theo lô và đẩy lên POST /api/game/logs để Moderator/Admin xem trên Web Portal
    /// (/api/mod/logs và /api/mod/sessions/:sessionId/logs). Chỉ gửi 3 nhóm (trường category):
    ///   Session    – sự kiện phòng / trận do ClientEventLog.Session ghi.
    ///   Error      – Error / Exception / Assert của Console (bỏ nhiễu đã biết, gộp lỗi lặp lại 30 giây).
    ///   Moderation – tín hiệu hành vi do ClientEventLog.Moderation ghi.
    /// Debug.Log và Debug.LogWarning thông thường KHÔNG được gửi.
    ///
    /// Thiết kế an toàn:
    /// - Không gọi Debug.LogError khi upload lỗi để tránh vòng lặp vô hạn hoặc Error Pause.
    /// - Gắn tự động sessionId từ MatchTracker.CurrentSessionId khi đang trong trận.
    /// - Gom theo lô tối đa 50 dòng cùng sessionId (backend nhận tối đa 100 dòng/request).
    /// - Giới hạn bộ đệm 400 dòng để không tốn RAM khi offline.
    /// </summary>
    public sealed class ClientLogUploader : MonoBehaviour
    {
        private const float FlushIntervalSec = 5f;
        private const float ErrorFlushDelaySec = 1f;
        private const float FailureBackoffSec = 15f;
        private const int MaxBatchSize = 50;
        private const int ImmediateFlushThreshold = 25;
        private const int MaxBufferedEntries = 400;
        private const int MaxMessageLength = 4000;
        private const int MaxStackLength = 8000;
        private const int MaxShortFieldLength = 64;
        private const double DuplicateErrorWindowSec = 30;
        private const int MaxDedupeKeys = 200;

        /// <summary>Lỗi vô hại / nhiễu từ SDK bên thứ ba: không gửi cho Moderator.</summary>
        private static readonly string[] s_NoisePatterns =
        {
            "[ClientLogUploader]", "/game/logs", "LogEOSRTC", "TickTracker", "LobbyMusicPlayer",
        };

        private const string BrowserUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        [Serializable]
        private class LogEntryDto
        {
            public string category;
            public string @event;
            public string level;
            public string message;
            public string stackTrace;
            public string scene;
            public string timestamp;
        }

        [Serializable]
        private class UploadPayloadDto
        {
            public string sessionId;
            public string platform;
            public string appVersion;
            public LogEntryDto[] entries;
        }

        private struct QueuedLog
        {
            public string SessionId;
            public LogEntryDto Entry;
        }

        private static readonly object s_Lock = new object();
        private static readonly Queue<QueuedLog> s_Queue = new Queue<QueuedLog>();
        private static ClientLogUploader s_Instance;
        private static volatile string s_CurrentScene = string.Empty;
        private static string s_Platform = string.Empty;
        private static string s_AppVersion = string.Empty;
        private static bool s_Subscribed;
        private static bool s_UrgentFlush;
        private static readonly Dictionary<string, DateTime> s_RecentErrors = new Dictionary<string, DateTime>();

        private bool m_IsUploading;
        private float m_NextAllowedUploadTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (s_Subscribed)
            {
                Application.logMessageReceivedThreaded -= OnLogReceived;
                s_Subscribed = false;
            }
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;

            lock (s_Lock)
            {
                s_Queue.Clear();
                s_RecentErrors.Clear();
            }

            s_Instance = null;
            s_CurrentScene = string.Empty;
            s_UrgentFlush = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_Instance != null) return;

            s_Platform = TrimShort(Application.platform.ToString());
            s_AppVersion = TrimShort(Application.version);
            s_CurrentScene = TrimShort(SceneManager.GetActiveScene().name);

            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;

            if (!s_Subscribed)
            {
                Application.logMessageReceivedThreaded += OnLogReceived;
                s_Subscribed = true;
            }

            var go = new GameObject("ClientLogUploader");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<ClientLogUploader>();
        }

        private static void OnActiveSceneChanged(Scene _, Scene next)
        {
            s_CurrentScene = TrimShort(next.name);
        }

        private static void OnLogReceived(string condition, string stackTrace, LogType type)
        {
            // Nhóm B: chỉ Error / Exception / Assert. Log & Warning thường không gửi.
            if (type == LogType.Log || type == LogType.Warning) return;
            if (string.IsNullOrEmpty(condition)) return;
            for (int i = 0; i < s_NoisePatterns.Length; i++)
                if (condition.Contains(s_NoisePatterns[i])) return;
            if (IsDuplicateError(condition)) return;

            bool includeStack = !string.IsNullOrEmpty(stackTrace);
            Enqueue(new LogEntryDto
            {
                category = ClientEventLog.CategoryError,
                @event = ErrorEventName(condition, type),
                level = MapLevel(type),
                message = Truncate(condition, MaxMessageLength),
                stackTrace = includeStack ? Truncate(stackTrace, MaxStackLength) : string.Empty,
                scene = s_CurrentScene,
                timestamp = DateTime.UtcNow.ToString("O"),
            }, urgent: true);
        }

        /// <summary>Sự kiện nghiệp vụ từ ClientEventLog (Session / Error / Moderation).</summary>
        internal static void EnqueueEvent(string category, string eventName, string level, string message)
        {
            Enqueue(new LogEntryDto
            {
                category = category,
                @event = TrimShort(eventName),
                level = level,
                message = Truncate(message, MaxMessageLength),
                stackTrace = string.Empty,
                scene = s_CurrentScene,
                timestamp = DateTime.UtcNow.ToString("O"),
            }, urgent: category != ClientEventLog.CategorySession);
        }

        private static void Enqueue(LogEntryDto entry, bool urgent)
        {
            string activeSessionId = MatchTracker.CurrentSessionId;

            lock (s_Lock)
            {
                while (s_Queue.Count >= MaxBufferedEntries)
                    s_Queue.Dequeue();

                s_Queue.Enqueue(new QueuedLog
                {
                    SessionId = activeSessionId,
                    Entry = entry,
                });

                if (urgent || s_Queue.Count >= ImmediateFlushThreshold)
                    s_UrgentFlush = true;
            }
        }

        /// <summary>Cùng một lỗi (vd. lỗi trong Update) chỉ gửi 1 lần mỗi 30 giây.</summary>
        private static bool IsDuplicateError(string condition)
        {
            string key = condition.Length > 200 ? condition.Substring(0, 200) : condition;
            DateTime now = DateTime.UtcNow;
            lock (s_Lock)
            {
                if (s_RecentErrors.TryGetValue(key, out DateTime last) && (now - last).TotalSeconds < DuplicateErrorWindowSec)
                    return true;
                if (s_RecentErrors.Count >= MaxDedupeKeys) s_RecentErrors.Clear();
                s_RecentErrors[key] = now;
                return false;
            }
        }

        private static string ErrorEventName(string condition, LogType type)
        {
            if (condition.StartsWith("[MOD_SUPPORT_REPORT]", StringComparison.Ordinal)) return "ModSupportReport";
            if (condition.Contains("API Error [")) return "ApiError";
            if (type == LogType.Exception) return "Exception";
            if (type == LogType.Assert) return "AssertFailed";
            return "Error";
        }

        private IEnumerator Start()
        {
            float elapsed = 0f;
            float urgentElapsed = 0f;

            while (true)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;

                if (s_UrgentFlush)
                    urgentElapsed += dt;
                else
                    urgentElapsed = 0f;

                bool shouldFlush = elapsed >= FlushIntervalSec || (s_UrgentFlush && urgentElapsed >= ErrorFlushDelaySec);
                if (!shouldFlush || m_IsUploading || Time.unscaledTime < m_NextAllowedUploadTime)
                    continue;

                if (!ApiClient.IsLoggedIn || QueueCount() == 0)
                {
                    elapsed = 0f;
                    s_UrgentFlush = false;
                    urgentElapsed = 0f;
                    continue;
                }

                elapsed = 0f;
                s_UrgentFlush = false;
                urgentElapsed = 0f;
                yield return StartCoroutine(FlushAllPending());
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && ApiClient.IsLoggedIn && !m_IsUploading && QueueCount() > 0)
            {
                StartCoroutine(FlushSingleBatch(allowSessionFallback: true));
            }
        }

        private void OnApplicationQuit()
        {
            if (s_Subscribed)
            {
                Application.logMessageReceivedThreaded -= OnLogReceived;
                s_Subscribed = false;
            }
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;

            if (!ApiClient.IsLoggedIn) return;

            // Fire-and-forget một lô cuối cùng khi thoát game.
            var batch = DequeueBatch(out string sessionId);
            if (batch == null || batch.Length == 0) return;

            try
            {
                var req = BuildRequest(sessionId, batch);
                req.SendWebRequest();
            }
            catch
            {
                // Best effort khi thoát game.
            }
        }

        private void OnDestroy()
        {
            if (s_Instance == this)
                s_Instance = null;
        }

        private IEnumerator FlushAllPending()
        {
            m_IsUploading = true;
            try
            {
                // Tối đa 4 lô liên tiếp mỗi chu kỳ để không chiếm băng thông.
                for (int i = 0; i < 4; i++)
                {
                    if (!ApiClient.IsLoggedIn || QueueCount() == 0) break;
                    bool ok = false;
                    yield return StartCoroutine(FlushSingleBatch(allowSessionFallback: true, result => ok = result));
                    if (!ok) break;
                }
            }
            finally
            {
                m_IsUploading = false;
            }
        }

        private IEnumerator FlushSingleBatch(bool allowSessionFallback, Action<bool> onComplete = null)
        {
            var batch = DequeueBatch(out string sessionId);
            if (batch == null || batch.Length == 0)
            {
                onComplete?.Invoke(true);
                yield break;
            }

            long status = 0;
            bool success = false;

            using (var req = BuildRequest(sessionId, batch))
            {
                yield return req.SendWebRequest();
                status = req.responseCode;
                success = req.result == UnityWebRequest.Result.Success;
            }

            // Nếu sessionId vừa hết hiệu lực hoặc player không còn thuộc session (403/404),
            // thử gửi lại 1 lần không gắn sessionId để không mất log.
            if (!success && allowSessionFallback && !string.IsNullOrEmpty(sessionId) && (status == 403 || status == 404))
            {
                using (var retryReq = BuildRequest(null, batch))
                {
                    yield return retryReq.SendWebRequest();
                    status = retryReq.responseCode;
                    success = retryReq.result == UnityWebRequest.Result.Success;
                }
            }

            if (!success)
            {
                // Lỗi mạng / 401 / 5xx: chờ backoff rồi mới thử gửi tiếp, không spam console.
                m_NextAllowedUploadTime = Time.unscaledTime + FailureBackoffSec;
                // Giữ lại log nếu lỗi tạm thời (mất mạng, 5xx, 401) và bộ đệm còn chỗ.
                if (status == 0 || status == 401 || status >= 500)
                {
                    RequeueFrontBestEffort(sessionId, batch);
                }
            }

            onComplete?.Invoke(success);
        }

        private static UnityWebRequest BuildRequest(string sessionId, LogEntryDto[] entries)
        {
            var payload = new UploadPayloadDto
            {
                sessionId = sessionId ?? string.Empty,
                platform = s_Platform,
                appVersion = s_AppVersion,
                entries = entries,
            };

            string json = JsonUtility.ToJson(payload);
            var req = new UnityWebRequest(ApiClient.CurrentBaseUrl + "/game/logs", "POST");
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.timeout = 10;
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("User-Agent", BrowserUserAgent);

            string token = ApiClient.AccessToken;
            if (!string.IsNullOrEmpty(token))
                req.SetRequestHeader("Authorization", "Bearer " + token);

            return req;
        }

        private static int QueueCount()
        {
            lock (s_Lock) return s_Queue.Count;
        }

        /// <summary>Lấy tối đa MaxBatchSize dòng liên tiếp có cùng sessionId.</summary>
        private static LogEntryDto[] DequeueBatch(out string batchSessionId)
        {
            lock (s_Lock)
            {
                if (s_Queue.Count == 0)
                {
                    batchSessionId = null;
                    return null;
                }

                var list = new List<LogEntryDto>(Mathf.Min(MaxBatchSize, s_Queue.Count));
                batchSessionId = s_Queue.Peek().SessionId;

                while (s_Queue.Count > 0 && list.Count < MaxBatchSize)
                {
                    if (!string.Equals(s_Queue.Peek().SessionId, batchSessionId, StringComparison.Ordinal))
                        break;
                    list.Add(s_Queue.Dequeue().Entry);
                }

                return list.ToArray();
            }
        }

        private static void RequeueFrontBestEffort(string sessionId, LogEntryDto[] batch)
        {
            lock (s_Lock)
            {
                if (s_Queue.Count + batch.Length > MaxBufferedEntries) return;
                var existing = s_Queue.ToArray();
                s_Queue.Clear();
                for (int i = 0; i < batch.Length; i++)
                    s_Queue.Enqueue(new QueuedLog { SessionId = sessionId, Entry = batch[i] });
                for (int i = 0; i < existing.Length; i++)
                    s_Queue.Enqueue(existing[i]);
            }
        }

        private static string MapLevel(LogType type)
        {
            switch (type)
            {
                case LogType.Warning: return "Warning";
                case LogType.Error: return "Error";
                case LogType.Exception: return "Exception";
                case LogType.Assert: return "Assert";
                default: return "Log";
            }
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max) return value;
            return value.Substring(0, max);
        }

        private static string TrimShort(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length > MaxShortFieldLength ? value.Substring(0, MaxShortFieldLength) : value;
        }
    }
}
