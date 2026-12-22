using System;
using System.Threading.Tasks;
using Unity.Services.Lobbies;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Giao diện bổ trợ đồng bộ phong cách Navy-Gold của Lobby 3D (không chồng chéo UI):
    /// 1. Nút CÔNG KHAI / RIÊNG TƯ (Host) đặt ĐÚNG BÊN DƯỚI hộp MÃ PHÒNG (hiện hoặc ẩn khỏi mục Tìm phòng).
    /// 2. Popup xác nhận đổi vai cho Chủ phòng khi Khách bấm nút Đổi vai.
    /// 3. Banner cảnh báo đỏ khi mất mạng & nút 1 chạm vào lại phòng cũ.
    /// 4. 2 thẻ chọn vai gọn nhẹ (VAI BA / VAI CON) ngay dưới 2 nhân vật 3D.
    /// </summary>
    public partial class Lobby3DManager
    {
        private bool m_IsRoomPublic = true;
        private bool m_UserApprovedRejoin;
        private bool m_DeclineRejoinBusy;
        private bool m_DismissedSavedRejoinPopup;
        private string m_CrossDeviceRejoinCode;
        private string m_CrossDeviceRejoinSessionId;

        [Serializable]
        private class ActiveMatchHistoryItem
        {
            public string sessionId;
            public string lobbyCode;
            public string status;
            public string startedAt;
        }

        [Serializable]
        private class ActiveMatchHistoryPage
        {
            public ActiveMatchHistoryItem[] items;
        }

        /// <summary>
        /// Khi đăng nhập trên thiết bị KHÁC (chưa có PlayerPrefs cục bộ), truy vấn API sẵn có
        /// GET /api/game/me/matches?status=Active&limit=1 để phát hiện trận đang dở và hiện popup "TIẾP TỤC TRẬN ĐẤU?".
        /// </summary>
        private async Task CheckCrossDeviceActiveMatchAsync()
        {
            if (!ApiClient.IsLoggedIn || !string.IsNullOrEmpty(m_CurrentLobbyId) || m_DismissedSavedRejoinPopup) return;
            try
            {
                string json = await ApiClient.GetAsync("/game/me/matches?status=Active&limit=1");
                if (this == null || !string.IsNullOrEmpty(m_CurrentLobbyId) || m_DismissedSavedRejoinPopup) return;
                if (string.IsNullOrEmpty(json)) return;

                var page = JsonUtility.FromJson<ActiveMatchHistoryPage>(json);
                if (page == null || page.items == null || page.items.Length == 0) return;

                var active = page.items[0];
                if (active == null || string.IsNullOrWhiteSpace(active.lobbyCode)) return;
                if (!string.Equals(active.status, "Active", StringComparison.OrdinalIgnoreCase)) return;

                // Bỏ qua trận treo quá cũ (> 2 giờ) để tránh hiện popup giả
                if (!string.IsNullOrEmpty(active.startedAt) &&
                    DateTime.TryParse(active.startedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime startedUtc))
                {
                    if ((DateTime.UtcNow - startedUtc.ToUniversalTime()).TotalHours > 2.0)
                        return;
                }

                m_CrossDeviceRejoinCode = active.lobbyCode.Trim().ToUpperInvariant();
                m_CrossDeviceRejoinSessionId = active.sessionId;
                Debug.Log($"[Lobby3D] Phát hiện trận Active xuyên thiết bị: lobbyCode={m_CrossDeviceRejoinCode}, sessionId={m_CrossDeviceRejoinSessionId}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] Không kiểm tra được trận Active xuyên thiết bị: {ex.Message}");
            }
        }

        private GUIStyle m_HudBoxStyle;
        private GUIStyle m_HudTitleStyle;
        private GUIStyle m_HudBodyStyle;
        private GUIStyle m_HudBtnStyle;
        private GUIStyle m_GoldBtnStyle;
        private GUIStyle m_LockBtnStyle;
        private GUIStyle m_PublicBtnStyle;
        private GUIStyle m_PrivateBtnStyle;
        private GUIStyle m_CardTitleStyle;
        private GUIStyle m_CardSelectedStyle;
        private GUIStyle m_CardTakenStyle;
        private GUIStyle m_OfflineBannerStyle;
        private Texture2D m_HudBgTex;
        private Texture2D m_HudBtnTex;
        private Texture2D m_HudBtnHoverTex;
        private Texture2D m_GoldTex;
        private Texture2D m_GoldHoverTex;
        private Texture2D m_DangerTex;
        private Texture2D m_PublicTex;
        private Texture2D m_PrivateTex;

        private readonly Vector3[] m_RoomPanelCorners = new Vector3[4];

        private void EnsureDemoHudStyles()
        {
            if (m_HudBoxStyle != null && m_PublicBtnStyle != null && m_PrivateBtnStyle != null) return;
            m_HudBgTex = MakeSolidTex(new Color(0.06f, 0.09f, 0.15f, 0.94f));
            m_HudBtnTex = MakeSolidTex(new Color(0.10f, 0.14f, 0.22f, 0.96f));
            m_HudBtnHoverTex = MakeSolidTex(new Color(0.18f, 0.25f, 0.38f, 0.98f));
            m_GoldTex = MakeSolidTex(new Color(0.88f, 0.66f, 0.14f, 0.98f));
            m_GoldHoverTex = MakeSolidTex(new Color(0.98f, 0.78f, 0.24f, 1.0f));
            m_DangerTex = MakeSolidTex(new Color(0.72f, 0.16f, 0.16f, 0.96f));
            m_PublicTex = MakeSolidTex(new Color(0.11f, 0.42f, 0.28f, 0.96f));
            m_PrivateTex = MakeSolidTex(new Color(0.24f, 0.27f, 0.36f, 0.96f));

            m_HudBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = m_HudBgTex, textColor = Color.white },
                padding = new RectOffset(14, 14, 12, 12)
            };
            m_HudTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.84f, 0.32f) }
            };
            m_HudBodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = true,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.93f, 0.95f, 0.99f) }
            };
            m_HudBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = m_HudBtnTex, textColor = new Color(0.96f, 0.94f, 0.88f) },
                hover = { background = m_HudBtnHoverTex, textColor = new Color(1f, 0.86f, 0.35f) },
                padding = new RectOffset(6, 6, 3, 3)
            };
            m_GoldBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = m_GoldTex, textColor = new Color(0.08f, 0.06f, 0.02f) },
                hover = { background = m_GoldHoverTex, textColor = Color.black },
                padding = new RectOffset(6, 6, 3, 3)
            };
            m_LockBtnStyle = new GUIStyle(m_HudBtnStyle)
            {
                normal = { background = m_DangerTex, textColor = Color.white },
                hover = { background = m_DangerTex, textColor = new Color(1f, 0.92f, 0.72f) }
            };
            m_PublicBtnStyle = new GUIStyle(m_HudBtnStyle)
            {
                normal = { background = m_PublicTex, textColor = new Color(0.92f, 1f, 0.94f) },
                hover = { background = m_PublicTex, textColor = Color.white }
            };
            m_PrivateBtnStyle = new GUIStyle(m_HudBtnStyle)
            {
                normal = { background = m_PrivateTex, textColor = new Color(0.90f, 0.92f, 0.98f) },
                hover = { background = m_HudBtnHoverTex, textColor = new Color(1f, 0.88f, 0.40f) }
            };
            m_CardTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.86f, 0.36f) }
            };
            m_CardSelectedStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.42f, 0.96f, 0.62f) }
            };
            m_CardTakenStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.95f, 0.78f, 0.42f) }
            };
            m_OfflineBannerStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = m_DangerTex, textColor = Color.white }
            };
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void CleanupDemoHudResources()
        {
            if (m_HudBgTex != null) Destroy(m_HudBgTex);
            if (m_HudBtnTex != null) Destroy(m_HudBtnTex);
            if (m_HudBtnHoverTex != null) Destroy(m_HudBtnHoverTex);
            if (m_GoldTex != null) Destroy(m_GoldTex);
            if (m_GoldHoverTex != null) Destroy(m_GoldHoverTex);
            if (m_DangerTex != null) Destroy(m_DangerTex);
            if (m_PublicTex != null) Destroy(m_PublicTex);
            if (m_PrivateTex != null) Destroy(m_PrivateTex);
            CleanupRoleSlotMaterials();
        }

        private static void DrawBorderedBox(Rect r, Color bg, Color border, float t = 1.5f)
        {
            Color prev = GUI.color;
            GUI.color = bg;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = border;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private bool IsAnyLobbyOverlayOpen()
        {
            return (m_SocialModal != null && m_SocialModal.activeInHierarchy)
                || (m_SaveDialog != null && m_SaveDialog.activeInHierarchy)
                || (m_JoinCodePanel != null && m_JoinCodePanel.activeInHierarchy)
                || (m_TutorialDialogPanel != null && m_TutorialDialogPanel.activeInHierarchy);
        }

        private void OnGUI()
        {
            EnsureDemoHudStyles();

            // 1. Banner đỏ cảnh báo nếu mất mạng tại màn Lobby
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                GUI.Box(new Rect((Screen.width - 540f) * 0.5f, 88f, 540f, 34f),
                    GameLocalization.Tr("MÁY ĐANG MẤT KẾT NỐI MẠNG! Vui lòng kiểm tra Wi-Fi / LAN."), m_OfflineBannerStyle);
            }

            if (IsAnyLobbyOverlayOpen()) return;

            // 2. Popup thông báo rõ ràng khi Chủ phòng bị văng / thoát trận (ưu tiên hiển thị và KHÔNG hiện popup Rejoin!)
            if (!string.IsNullOrEmpty(LobbySessionContext.HostDisconnectedPopupMessage))
            {
                DrawHostDisconnectedModal(LobbySessionContext.HostDisconnectedPopupMessage);
                return;
            }

            // 3. Khi đang trong phòng: nút CÔNG KHAI/RIÊNG TƯ (Host) + 2 thẻ chọn vai + popup đổi vai
            if (!string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                if (m_IsHost)
                {
                    DrawTopRightRoomControlBar();
                    DrawHostSwapRequestPopup();
                }

                DrawPedestalChooseButtons();

                // Chỉ hiện popup "TIẾP TỤC TRẬN ĐẤU?" khi Host vẫn sống (!AutoJoinSuppressed) và Client chưa bấm đồng ý
                if (!m_IsHost && m_LobbyStatus == "InGame" && !m_UserApprovedRejoin && !LobbySessionContext.AutoJoinSuppressed)
                {
                    DrawRejoinConfirmationModal(m_CurrentLobbyCode, isAlreadyInRoom: true);
                }
            }
            else if (!m_DismissedSavedRejoinPopup && !LobbySessionContext.AutoJoinSuppressed)
            {
                string rejoinCode = null;
                if (LobbySessionContext.TryGetRejoin(out _, out string savedRejoinCode))
                    rejoinCode = savedRejoinCode;
                else if (!string.IsNullOrEmpty(m_CrossDeviceRejoinCode))
                    rejoinCode = m_CrossDeviceRejoinCode;

                if (!string.IsNullOrEmpty(rejoinCode))
                {
                    // Nếu chính Client bị văng về màn chính (hoặc đăng nhập từ máy khác) -> hiện popup hỏi có muốn tiếp tục trận đấu cũ không!
                    DrawRejoinConfirmationModal(rejoinCode, isAlreadyInRoom: false);
                }
            }
        }

        private void DrawHostDisconnectedModal(string message)
        {
            const float w = 500f;
            const float h = 166f;
            Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.60f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;

            DrawBorderedBox(r, new Color(0.05f, 0.08f, 0.14f, 0.97f), new Color(1f, 0.42f, 0.35f, 0.98f), 2f);
            GUI.Label(new Rect(r.x + 14, r.y + 12, r.width - 28, 24), GameLocalization.Tr("CHỦ PHÒNG ĐÃ MẤT KẾT NỐI"), m_HudTitleStyle);
            GUI.Label(new Rect(r.x + 18, r.y + 44, r.width - 36, 56), GameLocalization.Tr(message), m_HudBodyStyle);

            const float btnW = 180f;
            const float btnH = 34f;
            if (GUI.Button(new Rect(r.x + (r.width - btnW) * 0.5f, r.y + 112f, btnW, btnH), GameLocalization.Tr("ĐÃ HIỂU"), m_GoldBtnStyle))
            {
                LobbySessionContext.HostDisconnectedPopupMessage = null;
                UISoundManager.PlayClick();
            }
        }

        /// <summary>Hộp thoại xác nhận khi quay lại trận đang dở: Tiếp tục hoặc Không tiếp tục (báo ngay cho người còn lại biết).</summary>
        private void DrawRejoinConfirmationModal(string roomCode, bool isAlreadyInRoom)
        {
            const float w = 470f;
            const float h = 152f;
            Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;

            DrawBorderedBox(r, new Color(0.05f, 0.08f, 0.14f, 0.97f), new Color(1f, 0.82f, 0.26f, 0.98f), 2f);
            GUI.Label(new Rect(r.x + 14, r.y + 12, r.width - 28, 24), GameLocalization.Tr("TIẾP TỤC TRẬN ĐẤU?"), m_HudTitleStyle);
            GUI.Label(new Rect(r.x + 18, r.y + 42, r.width - 36, 46),
                GameLocalization.Tr($"Phòng <b>{roomCode}</b> đang có trận đấu dở dang.\nBạn có muốn tiếp tục trận đấu này không?"), m_HudBodyStyle);

            const float btnW = 192f;
            const float btnH = 34f;
            const float btnGap = 18f;
            float startX = r.x + (r.width - (btnW * 2f + btnGap)) * 0.5f;
            float btnY = r.y + 100f;

            GUI.enabled = !m_RoomConnecting && !m_StartingGame && !m_DeclineRejoinBusy;
            if (GUI.Button(new Rect(startX, btnY, btnW, btnH), GameLocalization.Tr("TIẾP TỤC TRẬN ĐẤU"), m_GoldBtnStyle))
            {
                if (Application.internetReachability == NetworkReachability.NotReachable)
                {
                    ShowToast("Máy vẫn đang mất mạng! Hãy bật lại Wi-Fi/LAN rồi bấm lại.");
                }
                else
                {
                    m_UserApprovedRejoin = true;
                    LobbySessionContext.IsRejoiningMatch = true;
                    LobbySessionContext.AutoJoinSuppressed = false;
                    LobbySessionContext.AutoJoinFailures = 0;
                    m_CrossDeviceRejoinCode = null;
                    m_CrossDeviceRejoinSessionId = null;
                    if (isAlreadyInRoom)
                        ShowToast("Đang kết nối lại vào trận đang chơi...");
                    else
                        _ = JoinRoomByCodeAsync(roomCode);
                }
            }
            if (GUI.Button(new Rect(startX + btnW + btnGap, btnY, btnW, btnH), GameLocalization.Tr("KHÔNG TIẾP TỤC"), m_LockBtnStyle))
            {
                _ = DeclineRejoinAndNotifyHostAsync(roomCode, isAlreadyInRoom);
            }
            GUI.enabled = true;
        }

        /// <summary>Gửi tín hiệu "rejoinDeclined" vào Lobby để Host nhận biết ngay lập tức và quay về sảnh, sau đó hủy rejoin cục bộ.</summary>
        private async Task DeclineRejoinAndNotifyHostAsync(string roomCode, bool isAlreadyInRoom)
        {
            if (m_DeclineRejoinBusy) return;
            m_DeclineRejoinBusy = true;
            m_DismissedSavedRejoinPopup = true;
            m_UserApprovedRejoin = false;
            string crossDeviceSessionId = m_CrossDeviceRejoinSessionId;
            m_CrossDeviceRejoinCode = null;
            m_CrossDeviceRejoinSessionId = null;
            LobbySessionContext.ForgetRejoin();
            LobbySessionContext.AutoJoinSuppressed = true;
            ShowToast("Đã chọn không tiếp tục — đang báo cho đồng đội biết...");

            if (!string.IsNullOrEmpty(crossDeviceSessionId) && ApiClient.IsLoggedIn)
            {
                try { await ApiClient.PostAsync($"/game/sessions/{crossDeviceSessionId}/leave", "{}"); }
                catch { }
            }

            try
            {
                await EnsureUnityServicesReadyAsync();
                string me = LocalLobbyPlayerId;
                string ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();

                if (!string.IsNullOrEmpty(me))
                {
                    if (isAlreadyInRoom && !string.IsNullOrEmpty(m_CurrentLobbyId))
                    {
                        var pData = LocalLobbyPlayer().Data;
                        pData["rejoinDeclined"] = new Unity.Services.Lobbies.Models.PlayerDataObject(
                            Unity.Services.Lobbies.Models.PlayerDataObject.VisibilityOptions.Member, ts);
                        await LobbyService.Instance.UpdatePlayerAsync(m_CurrentLobbyId, me,
                            new UpdatePlayerOptions { Data = pData });
                        await Task.Delay(500);
                        OnLeaveRoomClicked();
                    }
                    else if (!string.IsNullOrEmpty(roomCode))
                    {
                        var p = LocalLobbyPlayer();
                        p.Data["rejoinDeclined"] = new Unity.Services.Lobbies.Models.PlayerDataObject(
                            Unity.Services.Lobbies.Models.PlayerDataObject.VisibilityOptions.Member, ts);
                        var tempLobby = await LobbyService.Instance.JoinLobbyByCodeAsync(roomCode,
                            new JoinLobbyByCodeOptions { Player = p });
                        await Task.Delay(500);
                        try { await LobbyService.Instance.RemovePlayerAsync(tempLobby.Id, me); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] Không gửi được thông báo hủy rejoin tới Host (có thể phòng đã đóng): {ex.Message}");
                if (isAlreadyInRoom && !string.IsNullOrEmpty(m_CurrentLobbyId)) OnLeaveRoomClicked();
            }
            finally
            {
                m_DeclineRejoinBusy = false;
            }
        }

        private void DrawRejoinMatchBanner(string label, Action onClick)
        {
            const float w = 420f;
            const float h = 42f;
            float y = Application.internetReachability == NetworkReachability.NotReachable ? 128f : 114f;
            Rect r = new Rect((Screen.width - w) * 0.5f, y, w, h);
            DrawBorderedBox(r, new Color(0.08f, 0.11f, 0.18f, 0.96f), new Color(1f, 0.82f, 0.24f, 1f), 2f);
            GUI.enabled = !m_RoomConnecting && !m_StartingGame;
            if (GUI.Button(new Rect(r.x + 4, r.y + 4, r.width - 8, r.height - 8), GameLocalization.Tr(label), m_GoldBtnStyle))
            {
                onClick?.Invoke();
            }
            GUI.enabled = true;
        }

        /// <summary>Tính chính xác vị trí đáy của hộp MÃ PHÒNG (m_RoomInfoPanel) theo tọa độ OnGUI để không bao giờ đè UI.</summary>
        private bool TryGetRoomInfoPanelGuiRect(out Rect guiRect)
        {
            guiRect = default;
            if (m_RoomInfoPanel == null || !m_RoomInfoPanel.activeInHierarchy) return false;
            var rt = m_RoomInfoPanel.GetComponent<RectTransform>();
            if (rt == null) return false;

            rt.GetWorldCorners(m_RoomPanelCorners);
            Camera cam = null;
            if (lobbyCanvas != null && lobbyCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                cam = lobbyCanvas.worldCamera;

            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, m_RoomPanelCorners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, m_RoomPanelCorners[2]);
            float x = bl.x;
            float y = Screen.height - tr.y;
            float w = Mathf.Max(140f, tr.x - bl.x);
            float h = Mathf.Max(40f, tr.y - bl.y);
            guiRect = new Rect(x, y, w, h);
            return true;
        }

        /// <summary>Nút gọn đẹp cho Host nằm ĐÚNG BÊN DƯỚI hộp Mã Phòng: [CÔNG KHAI / RIÊNG TƯ].</summary>
        private void DrawTopRightRoomControlBar()
        {
            float barX, barY, barW;
            if (TryGetRoomInfoPanelGuiRect(out Rect infoRect))
            {
                barW = Mathf.Max(180f, infoRect.width);
                barX = infoRect.xMax - barW;
                barY = infoRect.yMax + 8f; // luôn cách đáy hộp Mã Phòng đúng 8px -> KHÔNG BAO GIỜ ĐÈ!
            }
            else
            {
                barW = 200f;
                barX = Screen.width - barW - 18f;
                barY = 138f;
            }

            const float bh = 28f;
            Rect pubRect = new Rect(barX, barY, barW, bh);
            Color pubBorder = m_IsRoomPublic
                ? new Color(0.32f, 0.86f, 0.55f, 0.92f)
                : new Color(0.65f, 0.72f, 0.85f, 0.85f);
            DrawBorderedBox(pubRect, new Color(0.06f, 0.09f, 0.15f, 0.94f), pubBorder, 1.5f);
            GUI.enabled = !m_StartingGame;
            string pubLabel = m_IsRoomPublic ? "PHÒNG CÔNG KHAI (HIỆN TÌM PHÒNG)" : "PHÒNG RIÊNG TƯ (CHỈ VÀO BẰNG MÃ)";
            if (barW < 230f)
                pubLabel = m_IsRoomPublic ? "CÔNG KHAI • TÌM PHÒNG" : "RIÊNG TƯ • CHỈ MÃ PHÒNG";
            if (GUI.Button(pubRect, GameLocalization.Tr(pubLabel), m_IsRoomPublic ? m_PublicBtnStyle : m_PrivateBtnStyle))
            {
                ToggleRoomPublicVisibility();
            }
            GUI.enabled = true;
        }

        /// <summary>Popup xác nhận đổi vai hiện gọn gàng trên màn hình Host khi Client bấm Đổi vai.</summary>
        private void DrawHostSwapRequestPopup()
        {
            if (string.IsNullOrEmpty(m_IncomingSwapReqToken)) return;

            const float w = 390f;
            const float h = 104f;
            float y = Application.internetReachability == NetworkReachability.NotReachable ? 132f : 122f;
            Rect r = new Rect((Screen.width - w) * 0.5f, y, w, h);

            DrawBorderedBox(r, new Color(0.05f, 0.08f, 0.14f, 0.96f), new Color(1f, 0.82f, 0.26f, 0.98f), 2f);
            GUI.Label(new Rect(r.x + 12, r.y + 8, r.width - 24, 22), GameLocalization.Tr("YÊU CẦU ĐỔI VAI"), m_HudTitleStyle);

            string who = string.IsNullOrEmpty(m_IncomingSwapReqName) ? "Đồng đội" : m_IncomingSwapReqName;
            GUI.Label(new Rect(r.x + 14, r.y + 32, r.width - 28, 24),
                GameLocalization.Tr($"<b>{who}</b> muốn đổi vai (Ba ↔ Con) với bạn"), m_HudBodyStyle);

            const float btnW = 148f;
            const float btnH = 28f;
            const float btnGap = 16f;
            float startX = r.x + (r.width - (btnW * 2f + btnGap)) * 0.5f;
            float btnY = r.y + 64f;

            GUI.enabled = !m_SwapDecisionBusy && !m_StartingGame && !m_CountingDown;
            if (GUI.Button(new Rect(startX, btnY, btnW, btnH), GameLocalization.Tr("ĐỒNG Ý ĐỔI"), m_GoldBtnStyle))
            {
                _ = RespondToRoleSwapRequestAsync(true);
            }
            if (GUI.Button(new Rect(startX + btnW + btnGap, btnY, btnW, btnH), GameLocalization.Tr("TỪ CHỐI"), m_LockBtnStyle))
            {
                _ = RespondToRoleSwapRequestAsync(false);
            }
            GUI.enabled = true;
        }

        private void ToggleRoomPublicVisibility()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || !m_IsHost) return;
            m_IsRoomPublic = !m_IsRoomPublic;
            m_NextPresenceUpdate = 0f;
            m_PublishedState = null;
            UISoundManager.PlayClick();
            ShowToast(m_IsRoomPublic
                ? "Phòng CÔNG KHAI — hiển thị trong mục Tìm phòng."
                : "Phòng RIÊNG TƯ — ẩn khỏi Tìm phòng (chỉ vào bằng Mã phòng).");
            _ = RefreshSocialRoomVisibilityNowAsync();
        }

        private static void CleanupStaleGameplaySingletons()
        {
            foreach (var starter in UnityEngine.Object.FindObjectsByType<AutoSessionStarter>(FindObjectsSortMode.None))
                if (starter != null) Destroy(starter.gameObject);

            foreach (var gm in UnityEngine.Object.FindObjectsByType<GameManager>(FindObjectsSortMode.None))
                if (gm != null) Destroy(gm.gameObject);

            foreach (var net in UnityEngine.Object.FindObjectsByType<Unity.Netcode.NetworkManager>(FindObjectsSortMode.None))
            {
                if (net == null) continue;
                try { if (net.IsListening) net.Shutdown(); } catch { }
                Destroy(net.gameObject);
            }
        }

        private async Task RefreshSocialRoomVisibilityNowAsync()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || !m_IsHost) return;
            try
            {
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                if (lobby != null) ObserveSocialRoom(lobby);
            }
            catch (Exception) { }
        }
    }
}
