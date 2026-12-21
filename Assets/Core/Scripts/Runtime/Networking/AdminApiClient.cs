using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// API Client dành riêng cho các tính năng quản trị Admin của Hold My Hand.
    /// Tái sử dụng phiên đăng nhập và token từ ApiClient.
    /// </summary>
    public static class AdminApiClient
    {
        // ─── Accounts CRUD ──────────────────────────────────────────

        /// <summary>Lấy danh sách tất cả tài khoản trong hệ thống.</summary>
        public static async Task<AccountDto[]> GetAccountsAsync()
        {
            var json = await ApiClient.GetAsync("/admin/accounts");
            return JsonHelper.FromJsonArray<AccountDto>(json);
        }

        /// <summary>Lấy thông tin chi tiết một tài khoản theo ID.</summary>
        public static async Task<AccountDto> GetAccountByIdAsync(string id)
        {
            var json = await ApiClient.GetAsync($"/admin/accounts/{id}");
            return JsonUtility.FromJson<AccountDto>(json);
        }

        /// <summary>Tạo tài khoản mới (Admin / Moderator / Player).</summary>
        public static async Task<AccountDto> CreateAccountAsync(CreateAccountRequest req)
        {
            var body = JsonUtility.ToJson(req);
            var json = await ApiClient.PostAsync("/admin/accounts", body);
            return JsonUtility.FromJson<AccountDto>(json);
        }

        /// <summary>Cập nhật thông tin tài khoản (email, displayName, avatarUrl, isActive).</summary>
        public static async Task<AccountDto> UpdateAccountAsync(string id, UpdateAccountRequest req)
        {
            var body = JsonUtility.ToJson(req);
            var json = await ApiClient.PutAsync($"/admin/accounts/{id}", body);
            return JsonUtility.FromJson<AccountDto>(json);
        }

        /// <summary>Xoá tài khoản vĩnh viễn.</summary>
        public static async Task DeleteAccountAsync(string id)
        {
            await ApiClient.DeleteAsync($"/admin/accounts/{id}");
        }

        /// <summary>Khoá tài khoản (Ban) và buộc ngắt kết nối phiên hiện tại.</summary>
        public static async Task BanAccountAsync(string id, string reason)
        {
            var body = JsonUtility.ToJson(new BanAccountRequest { reason = reason });
            await ApiClient.PostAsync($"/admin/accounts/{id}/ban", body);
        }

        /// <summary>Mở khoá tài khoản (Unban).</summary>
        public static async Task UnbanAccountAsync(string id)
        {
            await ApiClient.PostAsync($"/admin/accounts/{id}/unban", "{}");
        }

        // ─── Audit Logs ─────────────────────────────────────────────

        /// <summary>Lấy danh sách 500 hành động quản trị gần nhất.</summary>
        public static async Task<AuditLogDto[]> GetLogsAsync()
        {
            var json = await ApiClient.GetAsync("/admin/logs");
            return JsonHelper.FromJsonArray<AuditLogDto>(json);
        }

        // ─── Lobbies Management ─────────────────────────────────────

        /// <summary>Lấy danh sách toàn bộ phòng chờ đang mở trong Redis.</summary>
        public static async Task<AdminLobbyDto[]> GetLobbiesAsync()
        {
            var json = await ApiClient.GetAsync("/admin/lobbies");
            return JsonHelper.FromJsonArray<AdminLobbyDto>(json);
        }

        /// <summary>Cưỡng chế đóng/xoá phòng chờ.</summary>
        public static async Task ForceCloseLobbyAsync(string lobbyCode)
        {
            await ApiClient.DeleteAsync($"/admin/lobbies/{lobbyCode}");
        }

        // ─── Unity Gaming Services Lobbies (qua Backend) ────────────

        /// <summary>
        /// Danh sách phòng UGS (public + private đã đăng ký) do Backend đọc bằng Service Account,
        /// kèm trạng thái kết nối từng người chơi (Connected / Unstable / Disconnected / InLobby / Unknown).
        /// </summary>
        public static async Task<UgsLobbyList> GetUgsLobbiesAsync()
        {
            var json = await ApiClient.GetAsync("/admin/ugs/lobbies");
            return JsonUtility.FromJson<UgsLobbyList>(json);
        }

        /// <summary>Chi tiết 1 phòng UGS kèm trạng thái kết nối.</summary>
        public static async Task<UgsLobbyDto> GetUgsLobbyAsync(string lobbyId)
        {
            var json = await ApiClient.GetAsync("/admin/ugs/lobbies/" + Uri.EscapeDataString(lobbyId));
            return JsonUtility.FromJson<UgsLobbyDto>(json);
        }

        /// <summary>Force đóng phòng UGS (Backend xoá bằng quyền host + ghi audit log).</summary>
        public static async Task ForceCloseUgsLobbyAsync(string lobbyId)
        {
            await ApiClient.DeleteAsync("/admin/ugs/lobbies/" + Uri.EscapeDataString(lobbyId));
        }

        [Serializable]
        public class UgsLobbyList
        {
            public string generatedAt;
            public UgsLobbySummary summary;
            public UgsThresholds thresholds;
            public UgsLobbyDto[] lobbies = Array.Empty<UgsLobbyDto>();
        }

        [Serializable]
        public class UgsLobbySummary
        {
            public int totalLobbies;
            public int playersInLobbies;
            public int fullLobbies;
            public int lobbiesInGame;
            public int lobbiesWithIssues;
            public int orphanedLobbies;
            public int disconnectedPlayers;
            public int unstablePlayers;
        }

        [Serializable]
        public class UgsThresholds
        {
            public int unstableAfterSec;
            public int disconnectedAfterSec;
        }

        [Serializable]
        public class UgsLobbyDto
        {
            public string id;
            public string lobbyCode;
            public string name;
            public string hostId;
            public int maxPlayers;
            public int playerCount;
            public bool isPrivate;
            public bool isLocked;
            public UgsLobbyData data;
            public UgsPlayerDto[] players = Array.Empty<UgsPlayerDto>();
            public UgsLobbyConnection connection;
        }

        /// <summary>Các key lobby data mà game ghi (Backend đã phẳng hoá { key: { value } } → { key: value }).</summary>
        [Serializable]
        public class UgsLobbyData
        {
            public string status;
            public string sessionId;
            public string dadUserId;
            public string childUserId;
        }

        [Serializable]
        public class UgsPlayerDto
        {
            public string id;
            public bool isHost;
            public string role;
            public UgsPlayerData data;
            public UgsPlayerConnection connection;
        }

        [Serializable]
        public class UgsPlayerData
        {
            public string displayName;
        }

        [Serializable]
        public class UgsPlayerConnection
        {
            /// <summary>Connected | Unstable | Disconnected | InLobby | Unknown</summary>
            public string state;
            public bool inUgsLobby;
            public string lastPing;
            public string username;
            public string displayName;
        }

        [Serializable]
        public class UgsMissingPlayer
        {
            public string role;
            public UgsPlayerConnection connection;
        }

        [Serializable]
        public class UgsLobbyConnection
        {
            /// <summary>Healthy | Unstable | Disconnected | Waiting | Unknown | Orphaned</summary>
            public string status;
            public bool inGame;
            /// <summary>Phòng treo: UGS vẫn báo InGame nhưng trận trên backend đã kết thúc.</summary>
            public bool orphaned;
            public string sessionId;
            public string currentScene;
            public string lastActivityAt;
            public int connected;
            public int unstable;
            public int disconnected;
            public int unknown;
            public UgsMissingPlayer[] missingPlayers = Array.Empty<UgsMissingPlayer>();
        }

        // ─── Game Sessions Management ───────────────────────────────

        /// <summary>Lấy danh sách các trận đấu trong MongoDB (lọc theo status nếu cần).</summary>
        public static async Task<AdminSessionDto[]> GetSessionsAsync(string status = null)
        {
            var endpoint = string.IsNullOrEmpty(status) ? "/admin/sessions" : $"/admin/sessions?status={status}";
            var json = await ApiClient.GetAsync(endpoint);
            return JsonHelper.FromJsonArray<AdminSessionDto>(json);
        }

        /// <summary>Cưỡng chế dừng phiên trận đấu đang diễn ra.</summary>
        public static async Task AbortSessionAsync(string sessionId)
        {
            await ApiClient.PostAsync($"/admin/sessions/{sessionId}/abort", "{}");
        }

        [Serializable]
        public class StoreSkin
        {
            public string skinId;
            public string name;
            public string role;
            public int price;
            public bool isActive;
        }

        [Serializable]
        private class Catalog { public StoreSkin[] skins = Array.Empty<StoreSkin>(); }

        [Serializable]
        private class SkinUpdate
        {
            public int price;
            public bool isActive;
        }

        [Serializable]
        public class StoreTransaction
        {
            public string transactionId;
            public string accountId;
            public string type;
            public int amount;
            public int coins;
            public string skinId;
            public string reason;
            public string adminId;
            public string createdAt;
            public string status;
        }

        [Serializable]
        private class Ledger { public StoreTransaction[] transactions = Array.Empty<StoreTransaction>(); }

        [Serializable]
        private class Adjustment
        {
            public int amount;
            public string reason;
            public string requestId;
        }

        [Serializable]
        public class AdjustmentResult
        {
            public int coins;
            public string transactionId;
        }

        public static async Task<StoreSkin[]> GetStoreSkinsAsync()
        {
            var json = await ApiClient.GetAsync("/admin/store/skins");
            return JsonUtility.FromJson<Catalog>(json).skins;
        }

        public static async Task<StoreSkin> CreateStoreSkinAsync(StoreSkin skin)
        {
            var json = await ApiClient.PostAsync("/admin/store/skins", JsonUtility.ToJson(skin));
            return JsonUtility.FromJson<StoreSkin>(json);
        }

        public static async Task<StoreSkin> UpdateStoreSkinAsync(StoreSkin skin)
        {
            var update = new SkinUpdate { price = skin.price, isActive = skin.isActive };
            var json = await ApiClient.PutAsync("/admin/store/skins/" + Uri.EscapeDataString(skin.skinId), JsonUtility.ToJson(update));
            return JsonUtility.FromJson<StoreSkin>(json);
        }

        public static async Task<AdjustmentResult> AdjustWalletAsync(string accountId, int amount, string reason, string requestId)
        {
            var request = new Adjustment { amount = amount, reason = reason, requestId = requestId };
            var json = await ApiClient.PostAsync("/admin/wallets/" + Uri.EscapeDataString(accountId) + "/adjust", JsonUtility.ToJson(request));
            return JsonUtility.FromJson<AdjustmentResult>(json);
        }

        public static async Task<StoreTransaction[]> GetStoreTransactionsAsync()
        {
            var json = await ApiClient.GetAsync("/admin/store/transactions");
            return JsonUtility.FromJson<Ledger>(json).transactions;
        }

        // ─── DTOs & Models ──────────────────────────────────────────

        [Serializable]
        public class AccountDto
        {
            public string id;
            public string username;
            public string email;
            public string role;
            public bool isActive;
            public bool isBanned;
            public string banReason;
            public string displayName;
            public string avatarUrl;
            public string createdAt;
            public string lastLoginAt;
        }

        [Serializable]
        public class CreateAccountRequest
        {
            public string username;
            public string email;
            public string password;
            public string role; // "Admin", "Moderator", "Player"
        }

        [Serializable]
        public class UpdateAccountRequest
        {
            public string email;
            public string displayName;
            public string avatarUrl;
            public bool isActive = true;
        }

        [Serializable]
        public class BanAccountRequest
        {
            public string reason;
        }

        [Serializable]
        public class AuditLogDto
        {
            public string id;
            public string adminId;
            public string targetType;
            public string targetId;
            public string action;
            public string createdAt;
        }

        [Serializable]
        public class AdminLobbyDto
        {
            public string lobbyCode;
            public string player1Id;
            public string player2Id;
            public string dadUserId;
            public string childUserId;
            public string status;
            public string chapterId;
            public string createdAt;
        }

        [Serializable]
        public class AdminSessionDto
        {
            public string _id;
            public string lobbyCode;
            public string chapterId;
            public string status;
            public string startedAt;
            public string endedAt;
        }
    }
}
