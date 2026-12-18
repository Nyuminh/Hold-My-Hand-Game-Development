using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Theo dõi chỉ số thành tựu của người chơi trên máy này rồi báo lên backend
    /// (POST /game/me/achievements/progress). Server quyết định mở khóa; client chỉ hiện thông báo.
    /// - Nắm tay: đọc CoopHoldHandAbility.IsHoldingHands của nhân vật local mỗi frame.
    /// - Tung bổng: CoopBoostThrowAbility gọi Add(BoostThrowCount, 1).
    /// - Hoàn thành màn: CampaignProgress gọi NotifyChapterCompleted(level).
    /// Tên stat phải khớp HoldMyHand.Backend/src/utils/achievementStats.js.
    /// </summary>
    public sealed class AchievementTracker : MonoBehaviour
    {
        public const string HandHoldCount = "hand_hold_count";
        public const string HandHoldSeconds = "hand_hold_seconds";
        public const string HandHoldLongestSeconds = "hand_hold_longest_seconds";
        public const string HandHoldCalmFear = "hand_hold_calm_fear";
        public const string LevelHoldPercent = "level_hold_percent";
        public const string BoostThrowCount = "boost_throw_count";

        private const string ProgressEndpoint = "/game/me/achievements/progress";
        private const float FlushInterval = 20f;
        private const float MinLevelSecondsForPercent = 30f;
        private const float ToastSeconds = 4f;

        [Serializable] private class Unlocked { public string name; }
        [Serializable] private class ProgressResponse { public Unlocked[] unlocked; }

        [Serializable]
        public class AchievementItem
        {
            public string id, code, name, description, stat, unlockedAt;
            public bool hidden, unlocked;
            public float target, progress;
        }

        [Serializable]
        public class MyAchievements { public int total; public int unlockedCount; public AchievementItem[] achievements; }

        private static readonly Dictionary<string, float> s_Pending = new Dictionary<string, float>();
        private static readonly HashSet<string> s_MaxStats = new HashSet<string> { HandHoldLongestSeconds, LevelHoldPercent };
        private static string s_PendingOwner;
        private static bool s_Flushing;
        private static AchievementTracker s_Instance;

        private readonly Queue<string> m_Toasts = new Queue<string>();
        private string m_CurrentToast;
        private float m_ToastTimer;
        private GUIStyle m_ToastStyle;

        private CoopHoldHandAbility m_Hand;
        private float m_FindTimer;
        private bool m_WasHolding;
        private bool m_WasFrightened;
        private float m_HoldStreak;
        private float m_SceneSeconds;
        private float m_SceneHoldSeconds;
        private float m_FlushTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_Pending.Clear();
            s_PendingOwner = null;
            s_Flushing = false;
            s_Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (s_Instance != null) return;
            var go = new GameObject("AchievementTracker");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<AchievementTracker>();
        }

        // ─── API tĩnh cho các component gameplay ─────────────────────

        /// <summary>Cộng dồn một stat kiểu 'add' (gửi phần tăng thêm).</summary>
        public static void Add(string stat, float amount)
        {
            if (amount <= 0f || !PrepareOwner()) return;
            s_Pending.TryGetValue(stat, out float current);
            s_Pending[stat] = current + amount;
        }

        /// <summary>Ghi nhận một stat kiểu 'max' (server giữ giá trị lớn nhất).</summary>
        public static void Max(string stat, float value)
        {
            if (value <= 0f || !PrepareOwner()) return;
            s_Pending[stat] = s_Pending.TryGetValue(stat, out float current) ? Mathf.Max(current, value) : value;
        }

        /// <summary>Gọi khi màn được đánh dấu hoàn thành (CampaignProgress).</summary>
        public static void NotifyChapterCompleted(int level)
        {
            if (level < 1 || level > 3) return;
            Max("chapter_" + level + "_completed", 1f);
            if (s_Instance != null)
            {
                s_Instance.ReportLevelHoldPercent();
                s_Instance.FlushNow();
            }
        }

        /// <summary>GET /game/me/achievements — danh sách thành tựu + tiến độ của tài khoản đang đăng nhập.</summary>
        public static async Task<MyAchievements> FetchMineAsync()
        {
            if (!ApiClient.IsLoggedIn) return null;
            return JsonUtility.FromJson<MyAchievements>(await ApiClient.GetAsync("/game/me/achievements"));
        }

        // Chỉ số chưa gửi thuộc về tài khoản đang đăng nhập; đổi tài khoản thì bỏ phần cũ.
        private static bool PrepareOwner()
        {
            if (!ApiClient.IsLoggedIn) return false;
            if (s_PendingOwner != ApiClient.UserId)
            {
                s_Pending.Clear();
                s_PendingOwner = ApiClient.UserId;
            }
            return true;
        }

        // ─── Vòng đời ────────────────────────────────────────────────

        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            EndHoldStreak();
            m_Hand = null;
            m_SceneSeconds = 0f;
            m_SceneHoldSeconds = 0f;
            FlushNow();
        }

        private void Update()
        {
            TrackHandHolding(Time.deltaTime);
            UpdateToast();

            m_FlushTimer += Time.unscaledDeltaTime;
            if (m_FlushTimer >= FlushInterval) FlushNow();
        }

        private void TrackHandHolding(float dt)
        {
            if (m_Hand == null)
            {
                m_FindTimer -= dt;
                if (m_FindTimer > 0f) return;
                m_FindTimer = 1f;
                m_Hand = FindLocalHand();
                m_WasHolding = false;
                if (m_Hand == null) return;
            }
            if (!m_Hand.isActiveAndEnabled) return;

            bool holding = m_Hand.IsHoldingHands;
            m_SceneSeconds += dt;

            if (holding && !m_WasHolding)
            {
                Add(HandHoldCount, 1f);
                if (m_WasFrightened) Add(HandHoldCalmFear, 1f);
                m_HoldStreak = 0f;
            }
            else if (!holding && m_WasHolding)
            {
                EndHoldStreak();
            }

            if (holding)
            {
                m_HoldStreak += dt;
                m_SceneHoldSeconds += dt;
                Add(HandHoldSeconds, dt);
            }

            m_WasHolding = holding;
            m_WasFrightened = IsChildFrightened();
        }

        private void EndHoldStreak()
        {
            if (m_HoldStreak > 0f) Max(HandHoldLongestSeconds, m_HoldStreak);
            m_HoldStreak = 0f;
            m_WasHolding = false;
        }

        private bool IsChildFrightened()
        {
            if (m_Hand.TryGetComponent<ChildFearHesitation>(out var own) && own.IsFrightened) return true;
            var partner = m_Hand.PartnerTransform;
            return partner != null && partner.TryGetComponent<ChildFearHesitation>(out var other) && other.IsFrightened;
        }

        private void ReportLevelHoldPercent()
        {
            if (m_SceneSeconds < MinLevelSecondsForPercent) return;
            Max(LevelHoldPercent, Mathf.Round(Mathf.Clamp01(m_SceneHoldSeconds / m_SceneSeconds) * 100f));
        }

        private static CoopHoldHandAbility FindLocalHand()
        {
            var nm = NetworkManager.Singleton;
            var playerObject = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
            if (playerObject != null) return playerObject.GetComponent<CoopHoldHandAbility>();
            foreach (var boost in FindObjectsByType<CoopBoostThrowAbility>())
                if (boost.IsLocalPlayerCharacter) return boost.GetComponent<CoopHoldHandAbility>();
            return null;
        }

        // ─── Gửi lên server ──────────────────────────────────────────

        private void FlushNow()
        {
            m_FlushTimer = 0f;
            if (m_HoldStreak > 0f) Max(HandHoldLongestSeconds, m_HoldStreak);
            if (s_Flushing || s_Pending.Count == 0) return;
            if (!ApiClient.IsLoggedIn || s_PendingOwner != ApiClient.UserId) { s_Pending.Clear(); return; }
            _ = SendAsync(new Dictionary<string, float>(s_Pending), s_PendingOwner);
            s_Pending.Clear();
        }

        private async Task SendAsync(Dictionary<string, float> batch, string owner)
        {
            s_Flushing = true;
            try
            {
                string json = await ApiClient.PostAsync(ProgressEndpoint, BuildBody(batch));
                var result = JsonUtility.FromJson<ProgressResponse>(json);
                if (result?.unlocked != null && owner == ApiClient.UserId)
                    foreach (var a in result.unlocked) m_Toasts.Enqueue("🏆 Mở khóa thành tựu: " + a.name);
            }
            catch (Exception ex)
            {
                // Gộp lại để lần sau gửi tiếp (chỉ khi vẫn cùng tài khoản).
                if (owner == ApiClient.UserId && owner == s_PendingOwner)
                    foreach (var kv in batch)
                    {
                        s_Pending.TryGetValue(kv.Key, out float current);
                        s_Pending[kv.Key] = s_MaxStats.Contains(kv.Key) ? Mathf.Max(current, kv.Value) : current + kv.Value;
                    }
                Debug.LogWarning("[Achievement] Chưa gửi được tiến độ thành tựu: " + ex.Message);
            }
            finally
            {
                s_Flushing = false;
            }
        }

        private static string BuildBody(Dictionary<string, float> batch)
        {
            var sb = new StringBuilder("{\"stats\":{");
            bool first = true;
            foreach (var kv in batch)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(kv.Key).Append("\":")
                  .Append(Math.Round(kv.Value, 2).ToString(CultureInfo.InvariantCulture));
            }
            return sb.Append("}}").ToString();
        }

        // ─── Thông báo mở khóa ───────────────────────────────────────

        private void UpdateToast()
        {
            if (m_CurrentToast != null)
            {
                m_ToastTimer -= Time.unscaledDeltaTime;
                if (m_ToastTimer <= 0f) m_CurrentToast = null;
            }
            if (m_CurrentToast == null && m_Toasts.Count > 0)
            {
                m_CurrentToast = m_Toasts.Dequeue();
                m_ToastTimer = ToastSeconds;
                UISoundManager.PlayClick();
            }
        }

        private Texture2D m_ToastBgTex;

        private void OnGUI()
        {
            if (m_CurrentToast == null) return;
            if (m_ToastBgTex == null)
            {
                m_ToastBgTex = new Texture2D(1, 1);
                m_ToastBgTex.SetPixel(0, 0, new Color(0.06f, 0.09f, 0.15f, 0.94f));
                m_ToastBgTex.Apply();
            }
            m_ToastStyle ??= new GUIStyle(GUI.skin.box)
            {
                fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true,
                normal = { background = m_ToastBgTex, textColor = new Color(1f, 0.86f, 0.36f) },
                padding = new RectOffset(14, 14, 8, 8)
            };
            float width = Mathf.Min(480f, Screen.width - 40f);
            // Đặt thấp hơn Objective Banner (y=16..88) để không bao giờ che nhiệm vụ
            var r = new Rect((Screen.width - width) * 0.5f, 108f, width, 46f);
            GUI.depth = -950;
            GUI.Box(r, GameLocalization.Tr(m_CurrentToast), m_ToastStyle);
            var old = GUI.color;
            GUI.color = new Color(0.95f, 0.78f, 0.25f, 0.92f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
