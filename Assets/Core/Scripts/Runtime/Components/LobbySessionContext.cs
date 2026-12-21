using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Lưu trữ ngữ cảnh phòng chờ UGS Lobby giữa các scene (Lobby <-> Gameplay)
    /// - Giữ mã phòng và ID phòng để khi thoát game về Lobby, cả 2 người chơi vẫn ở trong phòng cũ.
    /// - Host duy trì Heartbeat định kỳ (15s) ngay cả khi đang trong trận để UGS không xóa phòng.
    /// </summary>
    public static class LobbySessionContext
    {
        public static string CurrentLobbyId { get; set; }
        public static string CurrentLobbyCode { get; set; }
        public static bool IsHost { get; set; }

        private static CancellationTokenSource s_HeartbeatCts;

        /// <summary>
        /// Project tắt Domain Reload (Enter Play Mode Options) nên static + Task nền sống qua lần bấm Stop:
        /// không dừng ở đây thì Editor cứ ping giữ phòng UGS mãi → "phòng ma" vẫn InGame dù trận đã hết.
        /// Application.quitting chạy cả khi thoát Play Mode lẫn khi tắt bản build.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlayModeStart()
        {
            StopHeartbeat();
            CurrentLobbyId = null;
            CurrentLobbyCode = null;
            IsHost = false;
            Application.quitting -= StopHeartbeat;
            Application.quitting += StopHeartbeat;
        }

        // UGS Lobby allows ~1 GetLobby per second per player. Poll, keep-alive, Swap and Play used to
        // call it independently and collided -> 429 request_rate_limited. All reads go through here.
        private const double MinGetLobbySpacingSec = 1.1;
        private static readonly SemaphoreSlim s_GetLobbyGate = new SemaphoreSlim(1, 1);
        private static DateTime s_LastGetLobbyUtc = DateTime.MinValue;

        /// <summary>UTC time of the last successful lobby read (any caller).</summary>
        public static DateTime LastLobbyReadUtc { get; private set; } = DateTime.MinValue;

        /// <summary>GetLobbyAsync serialized and spaced to respect the rate limit; retries 429 with backoff.</summary>
        public static async Task<Lobby> GetLobbyThrottledAsync(string lobbyId)
        {
            await s_GetLobbyGate.WaitAsync();
            try
            {
                for (int attempt = 0; ; attempt++)
                {
                    double wait = MinGetLobbySpacingSec - (DateTime.UtcNow - s_LastGetLobbyUtc).TotalSeconds;
                    if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
                    s_LastGetLobbyUtc = DateTime.UtcNow;
                    try
                    {
                        var lobby = await LobbyService.Instance.GetLobbyAsync(lobbyId);
                        LastLobbyReadUtc = DateTime.UtcNow;
                        return lobby;
                    }
                    catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.RateLimited && attempt < 2)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1.5 * (attempt + 1)));
                    }
                }
            }
            finally { s_GetLobbyGate.Release(); }
        }

        public static void SetCurrentLobby(string lobbyId, string lobbyCode, bool isHost)
        {
            CurrentLobbyId = lobbyId;
            CurrentLobbyCode = lobbyCode;
            IsHost = isHost;

            StopHeartbeat();

            if (!string.IsNullOrEmpty(lobbyId))
            {
                s_HeartbeatCts = new CancellationTokenSource();
                if (isHost)
                {
                    _ = HeartbeatRoutine(lobbyId, s_HeartbeatCts.Token);
                }
                else
                {
                    _ = ClientKeepAliveRoutine(lobbyId, s_HeartbeatCts.Token);
                }
            }
        }

        public static void StopHeartbeat()
        {
            if (s_HeartbeatCts != null)
            {
                try
                {
                    s_HeartbeatCts.Cancel();
                    s_HeartbeatCts.Dispose();
                }
                catch { }
                s_HeartbeatCts = null;
            }
        }

        private static async Task HeartbeatRoutine(string lobbyId, CancellationToken ct)
        {
            Debug.Log($"[LobbySessionContext] Bắt đầu Host Heartbeat cho Lobby: {lobbyId}");
            while (!ct.IsCancellationRequested && Application.isPlaying)
            {
                int nextDelayMs = 15000;
                try
                {
                    await LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
                }
                catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.RateLimited)
                {
                    // In game the Multiplayer session heartbeats its own lobby too and shares the limit.
                    // Retry soon instead of waiting 15 s: two missed pings could let UGS delete the room (30 s).
                    nextDelayMs = 4000;
                    Debug.Log("[LobbySessionContext] Heartbeat bị giới hạn tần suất, thử lại sau 4s.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[LobbySessionContext] Heartbeat ping warning: {ex.Message}");
                }

                try
                {
                    // UGS Lobby tự động xóa phòng nếu không nhận ping trong 30s.
                    // Theo chuẩn Unity, ping phải gửi mỗi 15s để giữ phòng luôn tồn tại.
                    await Task.Delay(nextDelayMs, ct);
                }
                catch
                {
                    break;
                }
            }
            Debug.Log("[LobbySessionContext] Đã dừng Host Heartbeat.");
        }

        private static async Task ClientKeepAliveRoutine(string lobbyId, CancellationToken ct)
        {
            Debug.Log($"[LobbySessionContext] Bắt đầu Client Keep-Alive cho Lobby: {lobbyId}");
            while (!ct.IsCancellationRequested && Application.isPlaying)
            {
                try
                {
                    await Task.Delay(15000, ct);
                }
                catch
                {
                    break;
                }

                if (ct.IsCancellationRequested || !Application.isPlaying) break;

                try
                {
                    // Non-host players query lobby periodically to refresh player activity (prevents UGS 30s inactivity kick).
                    // Skip when the Lobby screen's poll already read the lobby recently: it refreshes activity too.
                    if ((DateTime.UtcNow - LastLobbyReadUtc).TotalSeconds < 10) continue;
                    await GetLobbyThrottledAsync(lobbyId);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[LobbySessionContext] Client keep-alive ping warning: {ex.Message}");
                }
            }
            Debug.Log("[LobbySessionContext] Đã dừng Client Keep-Alive.");
        }

        public static void Clear()
        {
            if (!string.IsNullOrEmpty(CurrentLobbyCode)) ClientEventLog.Session("RoomLeft");
            StopHeartbeat();
            CurrentLobbyId = null;
            CurrentLobbyCode = null;
            IsHost = false;
            AutoJoinSuppressed = false;
            AutoJoinFailures = 0;
            IsRejoiningMatch = false;
        }

        // ── Vào lại phiên đang chơi (rejoin) ─────────────────────────────────────────────

        /// <summary>
        /// Lobby đang "InGame" nhưng chủ phòng đã thoát/mất kết nối: không tự động vào game nữa
        /// (tránh vòng lặp kết nối tới một Host không còn tồn tại) cho tới khi phòng về "Waiting".
        /// </summary>
        public static bool AutoJoinSuppressed { get; set; }

        /// <summary>True khi người chơi vừa bấm "TIẾP TỤC TRẬN ĐẤU" để vào lại trận đang dở (bỏ qua cutscene mở màn).</summary>
        public static bool IsRejoiningMatch { get; set; }

        /// <summary>Thông báo nổi bật hiện ở Lobby khi Chủ phòng bị văng/thoát trận (để Client biết rõ, không hiện popup Rejoin).</summary>
        public static string HostDisconnectedPopupMessage { get; set; }

        /// <summary>True khi Client cần rời khỏi phòng cũ đã chết ngay khi quay về Lobby (do Chủ phòng bị văng).</summary>
        public static bool LeaveLobbyOnReturn { get; set; }

        /// <summary>Số lần tự vào lại liên tiếp thất bại (chưa từng gặp được chủ phòng).</summary>
        public static int AutoJoinFailures { get; set; }

        private const string RejoinLobbyKey = "HMH.Rejoin.LobbyId";
        private const string RejoinCodeKey = "HMH.Rejoin.LobbyCode";
        private const string RejoinOwnerKey = "HMH.Rejoin.Owner";
        private const string RejoinTimeKey = "HMH.Rejoin.SavedAtUtc";
        private const double RejoinLifetimeMinutes = 15;

        /// <summary>
        /// Người được mời ghi lại phòng đang chơi để nếu game bị tắt/crash thì lần mở lại sẽ tự vào lại phiên.
        /// (Chủ phòng không cần: tiến trình của chủ phòng nằm trong phiên lưu, chỉ cần tạo phòng và "Tiếp tục".)
        /// </summary>
        public static void RememberForRejoin()
        {
            if (IsHost || string.IsNullOrEmpty(CurrentLobbyId) || string.IsNullOrEmpty(CurrentLobbyCode)) return;
            PlayerPrefs.SetString(RejoinLobbyKey, CurrentLobbyId);
            PlayerPrefs.SetString(RejoinCodeKey, CurrentLobbyCode);
            PlayerPrefs.SetString(RejoinOwnerKey, ApiClient.UserId ?? "");
            PlayerPrefs.SetString(RejoinTimeKey, DateTime.UtcNow.ToBinary().ToString());
            PlayerPrefs.Save();
        }

        public static bool TryGetRejoin(out string lobbyId, out string lobbyCode)
        {
            lobbyId = PlayerPrefs.GetString(RejoinLobbyKey, "");
            lobbyCode = PlayerPrefs.GetString(RejoinCodeKey, "");
            if (string.IsNullOrEmpty(lobbyId) || string.IsNullOrEmpty(lobbyCode)) return false;
            bool sameUser = PlayerPrefs.GetString(RejoinOwnerKey, "") == (ApiClient.UserId ?? "");
            bool fresh = long.TryParse(PlayerPrefs.GetString(RejoinTimeKey, ""), out long raw) &&
                         (DateTime.UtcNow - DateTime.FromBinary(raw)).TotalMinutes < RejoinLifetimeMinutes;
            if (sameUser && fresh) return true;
            ForgetRejoin();
            return false;
        }

        public static void ForgetRejoin()
        {
            PlayerPrefs.DeleteKey(RejoinLobbyKey);
            PlayerPrefs.DeleteKey(RejoinCodeKey);
            PlayerPrefs.DeleteKey(RejoinOwnerKey);
            PlayerPrefs.DeleteKey(RejoinTimeKey);
            PlayerPrefs.Save();
        }
    }
}
