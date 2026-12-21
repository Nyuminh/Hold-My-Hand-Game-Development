using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Phòng chờ: cơ chế Sẵn sàng, đếm ngược bắt đầu trận, chuyển quyền chủ phòng và thông báo sự kiện.
    ///
    /// Sẵn sàng được lưu ở player data "ready" của người khách dưới dạng "chữ ký" thiết lập phòng
    /// (vai Ba/Con + màn + checkpoint). Khi chủ phòng đổi vai hay đổi màn, chữ ký đổi nên trạng thái
    /// sẵn sàng cũ tự mất hiệu lực mà không cần ghi thêm request nào: người khách luôn đồng ý đúng
    /// thiết lập sẽ được chơi.
    /// </summary>
    public partial class Lobby3DManager
    {
        private const string ReadyKey = "ready";
        private const string StatusWaiting = "Waiting";
        private const string StatusStarting = "Starting";
        private const int StartCountdownSeconds = 3;

        private sealed class LobbySnapshot
        {
            public string HostId, GuestId, DadId, ChildId, Signature, Status, Campaign, CampaignText;
            public bool GuestReady;
            public readonly Dictionary<string, string> Names = new Dictionary<string, string>();
        }

        private LobbyNotificationFeed m_NoticeFeed;
        private LobbySnapshot m_LastSnapshot;
        private string m_ReadySignature;
        private bool m_GuestReady;
        private bool m_HasGuest;
        private string m_GuestName;
        private string m_LobbyStatus = StatusWaiting;
        private bool m_ReadyBusy;
        private bool m_CountingDown;
        private Coroutine m_CountdownRoutine;
        private bool m_RoleCleanupBusy;
        private Task m_StatusWrite = Task.CompletedTask;
        private float m_ToastHideAt = -1f;

        // ────────────────────────────────────────────────────────
        #region Setup

        private void SetupNotifications()
        {
            if (m_NoticeFeed == null)
                m_NoticeFeed = lobbyCanvas.GetComponentInChildren<LobbyNotificationFeed>(true);
            if (m_NoticeFeed == null)
                // Ngay dưới thanh Nhạc (-24) và thanh Chế độ mạng (-74).
                m_NoticeFeed = LobbyNotificationFeed.Create(lobbyCanvas.transform,
                    m_PlayerNameLabel != null ? m_PlayerNameLabel.font : null, new Vector2(0f, -124f));
        }

        private void Notice(string message, LobbyNoticeKind kind)
        {
            if (m_NoticeFeed != null) m_NoticeFeed.Push(message, kind);
            else ShowToast(message);
        }

        /// <summary>Tên người chơi an toàn để chèn vào rich text (không cho tên chứa thẻ định dạng).</summary>
        private static string Bold(string name) => "<b><noparse>" + (string.IsNullOrWhiteSpace(name) ? "Người chơi" : name.Trim()) + "</noparse></b>";

        /// <summary>Quên trạng thái phòng cũ khi rời phòng / phòng bị đóng.</summary>
        private void ResetLobbyTracking()
        {
            CancelStartCountdown(null);
            m_LastSnapshot = null;
            m_ReadySignature = null;
            m_GuestReady = false;
            m_HasGuest = false;
            m_GuestName = null;
            m_LobbyStatus = StatusWaiting;
            m_IsRoomPublic = true;
            m_UserApprovedRejoin = false;
            m_DismissedSavedRejoinPopup = false;
            ResetRoleSwapState();
            m_NoticeFeed?.Clear();
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Lobby state

        private static string LobbyValue(Lobby lobby, string key) =>
            lobby?.Data != null && lobby.Data.TryGetValue(key, out var value) ? value.Value ?? "" : "";

        private static string ReadySignature(Lobby lobby, string dadId, string childId) =>
            string.IsNullOrEmpty(dadId) || string.IsNullOrEmpty(childId)
                ? null
                : dadId + "|" + childId + "|" + LobbyValue(lobby, "campaignScene") + "|" + LobbyValue(lobby, "campaignCheckpoint");

        private static bool IsPlayerReady(Lobby lobby, string playerId, string signature)
        {
            if (lobby?.Players == null || string.IsNullOrEmpty(playerId) || string.IsNullOrEmpty(signature)) return false;
            foreach (var player in lobby.Players)
                if (player.Id == playerId)
                    return player.Data != null && player.Data.TryGetValue(ReadyKey, out var ready) && ready.Value == signature;
            return false;
        }

        /// <summary>
        /// Điểm vào duy nhất khi có dữ liệu phòng mới (poll, tạo/vào phòng, đổi vai, sẵn sàng):
        /// cập nhật quyền chủ phòng, trạng thái sẵn sàng, phát thông báo thay đổi rồi vẽ lại UI.
        /// </summary>
        private void ApplyLobbyState(Lobby lobby, bool notify = true)
        {
            if (lobby == null) return;
            string me = LocalLobbyPlayerId;

            // Chủ phòng rời đi → Unity Lobby tự chuyển quyền cho người còn lại; client phải nhận ra điều đó.
            bool promoted = false;
            if (!string.IsNullOrEmpty(me) && !string.IsNullOrEmpty(lobby.HostId) && (lobby.HostId == me) != m_IsHost)
            {
                promoted = lobby.HostId == me;
                m_IsHost = promoted;
                LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, m_IsHost); // host mới phải gửi heartbeat
                StartVoiceForCurrentLobby(); // host mới mở lại kênh voice relay
                if (!m_IsHost) CancelStartCountdown(null);
                Debug.Log($"[Lobby3D] Quyền chủ phòng thay đổi, host mới: {lobby.HostId}");
            }

            var roles = MapToFakeResponse(lobby);
            string guestId = roles.player2Id;
            m_ReadySignature = ReadySignature(lobby, roles.dadUserId, roles.childUserId);
            m_HasGuest = !string.IsNullOrEmpty(guestId);
            m_GuestReady = m_HasGuest && IsPlayerReady(lobby, guestId, m_ReadySignature);
            m_GuestName = m_HasGuest ? ResolveLobbyDisplayName(guestId) : null;
            m_LobbyStatus = string.IsNullOrEmpty(roles.status) ? StatusWaiting : roles.status;
            // Nếu người chơi đang ở sẵn trong phòng lúc Waiting/Starting rồi Host bấm Bắt đầu -> vào thẳng trận, không hiện popup Rejoin
            if (m_LobbyStatus == StatusWaiting || m_LobbyStatus == StatusStarting)
            {
                m_UserApprovedRejoin = true;
                LobbySessionContext.IsRejoiningMatch = false;
            }

            int level = CampaignProgress.Level(LobbyValue(lobby, "campaignScene"));
            if (level == 0) level = 1;
            int.TryParse(LobbyValue(lobby, "campaignCheckpoint"), out int checkpoint);

            var snapshot = new LobbySnapshot
            {
                HostId = lobby.HostId,
                GuestId = guestId,
                DadId = roles.dadUserId,
                ChildId = roles.childUserId,
                Signature = m_ReadySignature,
                Status = m_LobbyStatus,
                Campaign = LobbyValue(lobby, "campaignScene") + "|" + LobbyValue(lobby, "campaignCheckpoint"),
                CampaignText = CampaignProgress.Description(level, checkpoint),
                GuestReady = m_GuestReady,
            };
            foreach (var player in lobby.Players)
                snapshot.Names[player.Id] = ResolveLobbyDisplayName(player.Id);

            if (notify && m_LastSnapshot != null) AnnounceChanges(m_LastSnapshot, snapshot, me, promoted);
            m_LastSnapshot = snapshot;

            if (m_IsHost)
            {
                CleanupDepartedRoles(lobby);
                // "Starting" còn sót lại (host cũ rời giữa lúc đếm ngược) sẽ chặn phòng: trả về Waiting.
                if (m_LobbyStatus == StatusStarting && !m_CountingDown && !m_StartingGame)
                    QueueLobbyStatus(StatusWaiting);
            }

            if (m_CountingDown && !m_GuestReady)
                CancelStartCountdown(m_HasGuest
                    ? "Người chơi kia đã hủy sẵn sàng — đã dừng đếm ngược."
                    : "Người chơi kia đã rời phòng — đã dừng đếm ngược.");

            ObserveRoleSwapRequest(lobby);
            UpdateLobbyUI(roles);
        }

        private void AnnounceChanges(LobbySnapshot prev, LobbySnapshot now, string me, bool promoted)
        {
            foreach (var entry in now.Names)
                if (entry.Key != me && !prev.Names.ContainsKey(entry.Key))
                    Notice(Bold(entry.Value) + (m_IsHost ? " đã vào phòng — chờ bạn ấy bấm Sẵn sàng." : " đã vào phòng."), LobbyNoticeKind.Join);
            foreach (var entry in prev.Names)
                if (entry.Key != me && !now.Names.ContainsKey(entry.Key))
                    Notice(Bold(entry.Value) + " đã rời phòng.", LobbyNoticeKind.Leave);
            if (promoted)
                Notice("Chủ phòng cũ đã rời — <b>bạn trở thành chủ phòng</b>.", LobbyNoticeKind.Info);

            // Các thay đổi dưới đây chỉ có nghĩa khi vẫn là đúng hai người cũ.
            if (now.GuestId == null || prev.GuestId != now.GuestId || prev.HostId != now.HostId) return;

            if (m_IsHost)
            {
                if (prev.GuestReady == now.GuestReady) return;
                string guest = Bold(now.Names.TryGetValue(now.GuestId, out var name) ? name : null);
                if (now.GuestReady) Notice(guest + " đã sẵn sàng!", LobbyNoticeKind.Ready);
                else if (prev.Signature != now.Signature) Notice("Thiết lập đã đổi — chờ " + guest + " bấm Sẵn sàng lại.", LobbyNoticeKind.Unready);
                else Notice(guest + " đã hủy sẵn sàng.", LobbyNoticeKind.Unready);
                return;
            }

            bool lostReady = prev.GuestReady && !now.GuestReady && prev.Signature != now.Signature;
            string again = lostReady ? " Hãy bấm <b>SẴN SÀNG</b> lại." : "";
            var kind = lostReady ? LobbyNoticeKind.Unready : LobbyNoticeKind.Info;
            string prevRole = RoleName(prev, me), nowRole = RoleName(now, me);
            if (prevRole != null && nowRole != null && prevRole != nowRole)
                Notice("Chủ phòng đã đổi vai — bạn giờ là <b>" + nowRole + "</b>." + again, kind);
            else if (prev.Campaign != now.Campaign)
                Notice("Chủ phòng đã chọn: <b>" + now.CampaignText + "</b>." + again, kind);
            else if (lostReady)
                Notice("Thiết lập phòng vừa thay đổi." + again, kind);

            if (prev.Status != StatusStarting && now.Status == StatusStarting)
                Notice("Chủ phòng đã bấm bắt đầu — trận đấu sắp vào!", LobbyNoticeKind.Info);
            else if (prev.Status == StatusStarting && now.Status == StatusWaiting)
                Notice("Chủ phòng đã hủy bắt đầu trận.", LobbyNoticeKind.Unready);
        }

        private static string RoleName(LobbySnapshot snapshot, string playerId) =>
            playerId == null ? null : playerId == snapshot.DadId ? "Ba" : playerId == snapshot.ChildId ? "Con" : null;

        /// <summary>Chủ phòng xóa vai của người đã rời để người vào sau nhận đúng vai còn trống.</summary>
        private async void CleanupDepartedRoles(Lobby lobby)
        {
            if (m_RoleCleanupBusy || m_StartingGame || lobby?.Players == null) return;
            var present = new HashSet<string>();
            foreach (var player in lobby.Players) present.Add(player.Id);
            string dad = LobbyValue(lobby, "dadUserId"), child = LobbyValue(lobby, "childUserId");
            bool dadGone = dad.Length > 0 && !present.Contains(dad);
            bool childGone = child.Length > 0 && !present.Contains(child);
            if (!dadGone && !childGone) return;

            m_RoleCleanupBusy = true;
            try
            {
                await LobbyService.Instance.UpdateLobbyAsync(lobby.Id, new UpdateLobbyOptions
                {
                    Data = new Dictionary<string, DataObject>
                    {
                        { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, dadGone ? "" : dad) },
                        { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, childGone ? "" : child) }
                    }
                });
            }
            catch (Exception ex) { Debug.LogWarning($"[Lobby3D] Không dọn được vai của người đã rời: {ex.Message}"); }
            finally { m_RoleCleanupBusy = false; }
        }

        /// <summary>Ghi trạng thái phòng theo thứ tự (Starting rồi Waiting không bị đảo nhau).</summary>
        private void QueueLobbyStatus(string status)
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            m_StatusWrite = WriteLobbyStatusAsync(m_StatusWrite, m_CurrentLobbyId, status);
        }

        private static async Task WriteLobbyStatusAsync(Task previous, string lobbyId, string status)
        {
            try { await previous; } catch { }
            try
            {
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, new UpdateLobbyOptions
                {
                    Data = new Dictionary<string, DataObject> { { "status", new DataObject(DataObject.VisibilityOptions.Public, status) } }
                });
            }
            catch (Exception ex) { Debug.LogWarning($"[Lobby3D] Không cập nhật được trạng thái phòng ({status}): {ex.Message}"); }
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Ready + countdown

        /// <summary>Nút chính trong phòng: chủ phòng = BẮT ĐẦU (đếm ngược), người khách = SẴN SÀNG / HỦY.</summary>
        private void OnPlayButtonClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || m_StartingGame) return;
            if (!m_IsHost) { ToggleReady(); return; }
            if (m_CountingDown)
            {
                UISoundManager.PlayCancel();
                CancelStartCountdown("Đã hủy bắt đầu trận.");
                return;
            }
            if (!m_GuestReady)
            {
                UISoundManager.PlayError();
                ShowToast(m_HasGuest ? "Người chơi kia chưa sẵn sàng." : "Cần đủ 2 người chơi.");
                return;
            }
            UISoundManager.PlayConfirm();
            m_CountdownRoutine = StartCoroutine(StartCountdownRoutine());
        }

        private IEnumerator StartCountdownRoutine()
        {
            m_CountingDown = true;
            QueueLobbyStatus(StatusStarting);
            RefreshPlayButton();
            for (int i = StartCountdownSeconds; i > 0; i--)
            {
                if (m_PlayButton != null) SetButtonText(m_PlayButton, $"HỦY ({i})");
                ShowToast($"Trận đấu bắt đầu sau {i}...");
                UISoundManager.PlayCountdownTick();
                yield return new WaitForSecondsRealtime(1f);
                if (!m_CountingDown) yield break;
            }
            m_CountingDown = false;
            m_CountdownRoutine = null;
            UISoundManager.PlayCountdownGo();
            OnPlayClicked();
        }

        private void CancelStartCountdown(string message)
        {
            if (!m_CountingDown) return;
            m_CountingDown = false;
            if (m_CountdownRoutine != null)
            {
                StopCoroutine(m_CountdownRoutine);
                m_CountdownRoutine = null;
            }
            if (m_IsHost) QueueLobbyStatus(StatusWaiting);
            if (!string.IsNullOrEmpty(message)) ShowToast(message);
            RefreshPlayButton();
        }

        private async void ToggleReady()
        {
            string me = LocalLobbyPlayerId;
            if (m_ReadyBusy || string.IsNullOrEmpty(m_CurrentLobbyId) || string.IsNullOrEmpty(me)) return;
            if (string.IsNullOrEmpty(m_ReadySignature))
            {
                UISoundManager.PlayError();
                ShowToast("Cả 2 người chơi cần bấm chọn vai Ba và Con trước khi Sẵn sàng!");
                return;
            }

            bool wantReady = !m_GuestReady;
            m_ReadyBusy = true;
            RefreshPlayButton();
            if (wantReady) UISoundManager.PlayReady(); else UISoundManager.PlayUnready();
            try
            {
                var lobby = await LobbyService.Instance.UpdatePlayerAsync(m_CurrentLobbyId, me, new UpdatePlayerOptions
                {
                    Data = new Dictionary<string, PlayerDataObject>
                    {
                        { ReadyKey, new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, wantReady ? m_ReadySignature : "") }
                    }
                });
                if (!this || string.IsNullOrEmpty(m_CurrentLobbyId)) return;
                m_ReadyBusy = false;
                ApplyLobbyState(lobby);
                if (wantReady && !m_GuestReady)
                {
                    UISoundManager.PlayError();
                    ShowToast("Chủ phòng vừa đổi thiết lập — hãy kiểm tra rồi bấm SẴN SÀNG lại.");
                }
                else ShowToast(wantReady ? "Bạn đã sẵn sàng! Chờ chủ phòng bắt đầu." : "Đã hủy sẵn sàng.");
            }
            catch (Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast("Không cập nhật được trạng thái sẵn sàng: " + ex.Message);
            }
            finally
            {
                m_ReadyBusy = false;
                if (this) RefreshPlayButton();
            }
        }

        private void RefreshPlayButton()
        {
            if (m_SwapRoleButton != null)
            {
                if (m_IsHost)
                {
                    m_SwapRoleButton.interactable = !m_CountingDown && !m_StartingGame;
                    SetButtonText(m_SwapRoleButton, "ĐỔI VAI");
                }
                else
                {
                    bool waitingSwap = !string.IsNullOrEmpty(m_PendingClientSwapReqToken);
                    m_SwapRoleButton.interactable = !waitingSwap && !m_CountingDown && !m_StartingGame;
                    SetButtonText(m_SwapRoleButton, waitingSwap ? "ĐANG XIN ĐỔI..." : "ĐỔI VAI");
                }
            }
            if (m_PlayButton == null) return;

            bool roomOpen = m_LobbyStatus == StatusWaiting || m_LobbyStatus == StatusStarting;
            var gold = new Color(0.90f, 0.66f, 0.16f);
            var darkText = new Color(0.08f, 0.06f, 0.02f);

            if (m_IsHost)
            {
                if (m_CountingDown)
                {
                    // Chữ "HỦY (n)" do coroutine đếm ngược đặt.
                    m_PlayButton.interactable = true;
                    SetButtonColor(m_PlayButton, new Color(0.78f, 0.28f, 0.24f));
                    SetButtonTextColor(m_PlayButton, Color.white);
                    return;
                }
                bool rolesComplete = !string.IsNullOrEmpty(m_ReadySignature);
                bool canStart = !m_StartingGame && roomOpen && m_HasGuest && rolesComplete && m_GuestReady && CampaignProgress.PlayableFrom(SelectedLevel) > 0;
                SetButtonText(m_PlayButton, !m_HasGuest ? "CHỜ NGƯỜI CHƠI" : !rolesComplete ? "CHỌN VAI TRƯỚC" : !m_GuestReady ? "CHỜ SẴN SÀNG" : "BẮT ĐẦU");
                m_PlayButton.interactable = canStart;
                SetButtonColor(m_PlayButton, canStart ? gold : new Color(1f, 1f, 1f, 0.1f));
                SetButtonTextColor(m_PlayButton, canStart ? darkText : new Color(1f, 1f, 1f, 0.45f));
                return;
            }

            bool rolesPicked = !string.IsNullOrEmpty(m_ReadySignature);
            bool canToggle = !m_ReadyBusy && !m_StartingGame && roomOpen && rolesPicked;
            SetButtonText(m_PlayButton, !rolesPicked ? "CHỌN VAI TRƯỚC" : m_GuestReady ? "HỦY SẴN SÀNG" : "SẴN SÀNG");
            m_PlayButton.interactable = canToggle;
            if (!canToggle)
            {
                SetButtonColor(m_PlayButton, new Color(1f, 1f, 1f, 0.1f));
                SetButtonTextColor(m_PlayButton, new Color(1f, 1f, 1f, 0.45f));
            }
            else if (m_GuestReady)
            {
                SetButtonColor(m_PlayButton, new Color(0.2f, 0.55f, 0.32f));
                SetButtonTextColor(m_PlayButton, Color.white);
            }
            else
            {
                SetButtonColor(m_PlayButton, gold);
                SetButtonTextColor(m_PlayButton, darkText);
            }
        }

        private void RefreshRoomStatusLabel()
        {
            if (m_RoomStatusLabel == null) return;
            var green = new Color(0.3f, 1f, 0.5f);
            var amber = new Color(1f, 0.8f, 0.4f);
            if (!m_HasGuest)
            {
                m_RoomStatusLabel.text = "Đang chờ người chơi thứ 2... (1/2)";
                m_RoomStatusLabel.color = amber;
            }
            else if (m_IsHost)
            {
                m_RoomStatusLabel.text = m_GuestReady
                    ? "Cả hai đã sẵn sàng — bấm BẮT ĐẦU!"
                    : "Chờ " + (string.IsNullOrWhiteSpace(m_GuestName) ? "người chơi" : m_GuestName) + " sẵn sàng... (2/2)";
                m_RoomStatusLabel.color = m_GuestReady ? green : amber;
            }
            else if (m_LobbyStatus == StatusStarting)
            {
                m_RoomStatusLabel.text = "Chủ phòng đang bắt đầu trận...";
                m_RoomStatusLabel.color = green;
            }
            else
            {
                m_RoomStatusLabel.text = m_GuestReady
                    ? "Bạn đã sẵn sàng — chờ chủ phòng bắt đầu"
                    : "Bấm SẴN SÀNG khi bạn đã chuẩn bị xong";
                m_RoomStatusLabel.color = m_GuestReady ? green : amber;
            }
        }

        /// <summary>Dòng thứ hai trên bảng tên nhân vật 3D: vai + trạng thái.</summary>
        private string NameplateRole(string role, string playerId, string hostId)
        {
            if (string.IsNullOrEmpty(playerId)) return role;
            if (playerId == hostId) return role + " · CHỦ PHÒNG";
            return role + (m_GuestReady ? " · SẴN SÀNG" : " · CHƯA SẴN SÀNG");
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Toast auto-hide

        private static float ToastDuration(string message)
        {
            string trimmed = message.TrimEnd();
            // Thông báo tiến trình ("Đang ...") giữ lâu hơn vì thường được thay bởi kết quả.
            if (trimmed.EndsWith("...") || trimmed.EndsWith("…")) return 10f;
            return Mathf.Clamp(2.2f + message.Length * 0.045f, 2.5f, 7f);
        }

        private void TickToast()
        {
            if (m_ToastHideAt < 0f || Time.unscaledTime < m_ToastHideAt) return;
            m_ToastHideAt = -1f;
            if (m_ToastLabel != null) m_ToastLabel.text = "";
            if (m_ToastPanel != null) m_ToastPanel.SetActive(false);
        }

        #endregion
    }
}
