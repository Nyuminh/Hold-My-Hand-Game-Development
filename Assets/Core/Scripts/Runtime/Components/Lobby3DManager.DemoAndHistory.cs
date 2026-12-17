using System;
using System.Threading.Tasks;
using Unity.Services.Lobbies;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Giao diện bổ trợ đồng bộ phong cách Navy-Gold của Lobby 3D (không đè lên bất kỳ thẻ UI sẵn có nào):
    /// 1. Nút "LỊCH SỬ & GỢI Ý" đặt gọn trên thanh top bar (bên phải nút TRANG CHỦ).
    /// 2. Nút "KHÓA PHÒNG" (Host) / "XIN ĐỔI VAI" (Client) đặt gọn ngay dưới thẻ MÃ PHÒNG góc trên phải.
    /// 3. Banner cảnh báo đỏ khi máy mất mạng ngay tại Lobby.
    /// 4. 2 thẻ chọn vai cân đối ngay dưới 2 bục 3D (DrawPedestalChooseButtons).
    /// </summary>
    public partial class Lobby3DManager
    {
        private bool m_IsRoomLocked;
        private bool m_LockBusy;
        private bool m_ShowHistoryPanel;
        private bool m_HistoryLoading;
        private string m_HistoryError;
        private CampaignProgress.SaveSlot[] m_CachedHistorySlots = Array.Empty<CampaignProgress.SaveSlot>();
        private float m_LastRoleRequestTime = -10f;

        private GUIStyle m_HudBoxStyle;
        private GUIStyle m_HudTitleStyle;
        private GUIStyle m_HudBodyStyle;
        private GUIStyle m_HudBtnStyle;
        private GUIStyle m_GoldBtnStyle;
        private GUIStyle m_LockBtnStyle;
        private GUIStyle m_CardTitleStyle;
        private GUIStyle m_CardSubStyle;
        private GUIStyle m_CardSelectedStyle;
        private GUIStyle m_CardTakenStyle;
        private GUIStyle m_OfflineBannerStyle;
        private Texture2D m_HudBgTex;
        private Texture2D m_HudBtnTex;
        private Texture2D m_HudBtnHoverTex;
        private Texture2D m_GoldTex;
        private Texture2D m_GoldHoverTex;
        private Texture2D m_DangerTex;

        private void EnsureDemoHudStyles()
        {
            if (m_HudBoxStyle != null) return;
            m_HudBgTex = MakeSolidTex(new Color(0.06f, 0.09f, 0.15f, 0.94f));
            m_HudBtnTex = MakeSolidTex(new Color(0.10f, 0.14f, 0.22f, 0.96f));
            m_HudBtnHoverTex = MakeSolidTex(new Color(0.18f, 0.25f, 0.38f, 0.98f));
            m_GoldTex = MakeSolidTex(new Color(0.88f, 0.66f, 0.14f, 0.98f));
            m_GoldHoverTex = MakeSolidTex(new Color(0.98f, 0.78f, 0.24f, 1.0f));
            m_DangerTex = MakeSolidTex(new Color(0.72f, 0.16f, 0.16f, 0.96f));

            m_HudBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = m_HudBgTex, textColor = Color.white },
                padding = new RectOffset(14, 14, 12, 12)
            };
            m_HudTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.84f, 0.32f) }
            };
            m_HudBodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = true,
                richText = true,
                normal = { textColor = new Color(0.93f, 0.95f, 0.99f) }
            };
            m_HudBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = m_HudBtnTex, textColor = new Color(0.96f, 0.94f, 0.88f) },
                hover = { background = m_HudBtnHoverTex, textColor = new Color(1f, 0.86f, 0.35f) },
                padding = new RectOffset(8, 8, 4, 4)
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
            m_CardTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.86f, 0.36f) }
            };
            m_CardSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.75f, 0.82f, 0.92f) }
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

        private void OnGUI()
        {
            EnsureDemoHudStyles();

            // 1. Banner đỏ cảnh báo nếu mất mạng tại màn Lobby
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                GUI.Box(new Rect((Screen.width - 540f) * 0.5f, 88f, 540f, 34f),
                    "MÁY ĐANG MẤT KẾT NỐI MẠNG! Vui lòng kiểm tra Wi-Fi / LAN.", m_OfflineBannerStyle);
            }

            // 2. Nút "LỊCH SỬ & GỢI Ý" gọn gàng ở hàng trên (bên phải nút TRANG CHỦ, không đè thẻ tên người chơi!)
            float histX = Mathf.Clamp(Screen.width * 0.275f, 260f, Screen.width * 0.36f);
            Rect histRect = new Rect(histX, 16f, 152f, 30f);
            DrawBorderedBox(histRect, new Color(0.08f, 0.11f, 0.18f, 0.94f), new Color(0.85f, 0.68f, 0.24f, 0.75f), 1.5f);
            if (GUI.Button(histRect, m_ShowHistoryPanel ? "ĐÓNG LỊCH SỬ" : "LỊCH SỬ & GỢI Ý", m_HudBtnStyle))
            {
                m_ShowHistoryPanel = !m_ShowHistoryPanel;
                if (m_ShowHistoryPanel) _ = RefreshHistorySlotsAsync();
            }

            // 3. Khi đang trong phòng: nút KHÓA PHÒNG / XIN ĐỔI VAI gọn dưới thẻ MÃ PHÒNG (góc trên phải) + 2 thẻ chọn vai dưới 2 bục 3D
            if (!string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                DrawTopRightRoomActionButton();
                DrawPedestalChooseButtons();
            }

            // 4. Modal Lịch sử phiên lưu & Gợi ý chơi thông minh
            if (m_ShowHistoryPanel)
            {
                DrawHistoryAndSuggestionModal();
            }
        }

        private void DrawTopRightRoomActionButton()
        {
            const float bw = 172f;
            const float bh = 30f;
            Rect r = new Rect(Screen.width - bw - 18f, 108f, bw, bh);

            if (m_IsHost)
            {
                Color border = m_IsRoomLocked ? new Color(1f, 0.35f, 0.35f, 0.95f) : new Color(0.85f, 0.68f, 0.24f, 0.8f);
                DrawBorderedBox(r, new Color(0.08f, 0.11f, 0.18f, 0.94f), border, 1.5f);
                GUI.enabled = !m_LockBusy && !m_StartingGame;
                string label = m_IsRoomLocked ? "PHÒNG ĐANG KHÓA (MỞ)" : "KHÓA PHÒNG";
                if (GUI.Button(r, label, m_IsRoomLocked ? m_LockBtnStyle : m_HudBtnStyle))
                {
                    _ = ToggleRoomLockAsync();
                }
                GUI.enabled = true;
            }
            else
            {
                DrawBorderedBox(r, new Color(0.08f, 0.11f, 0.18f, 0.94f), new Color(0.85f, 0.68f, 0.24f, 0.8f), 1.5f);
                bool canRequest = Time.unscaledTime - m_LastRoleRequestTime > 4f;
                GUI.enabled = canRequest && !m_StartingGame;
                if (GUI.Button(r, canRequest ? "XIN HOST ĐỔI VAI" : "ĐÃ GỬI YÊU CẦU...", m_HudBtnStyle))
                {
                    m_LastRoleRequestTime = Time.unscaledTime;
                    SendRoleSwapRequestToChat();
                }
                GUI.enabled = true;
            }
        }

        private async Task ToggleRoomLockAsync()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || !m_IsHost || m_LockBusy) return;
            m_LockBusy = true;
            try
            {
                bool nextLocked = !m_IsRoomLocked;
                var lobby = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, new UpdateLobbyOptions
                {
                    IsLocked = nextLocked
                });
                m_IsRoomLocked = lobby.IsLocked;
                Debug.Log($"[ROOM_LOCK_AUDIT] host={ApiClient.Username} | code={m_CurrentLobbyCode} | isLocked={m_IsRoomLocked}");
                ShowToast(m_IsRoomLocked ? "Đã khóa phòng — người ngoài không thể vào thêm!" : "Đã mở khóa phòng!");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] ToggleRoomLock failed: {ex.Message}");
                ShowToast("Không thể đổi trạng thái khóa phòng!");
            }
            finally
            {
                m_LockBusy = false;
            }
        }

        private void SendRoleSwapRequestToChat()
        {
            if (m_ChatInput != null && m_ChatSendButton != null)
            {
                m_ChatInput.text = "Mình muốn xin đổi vai Ba <-> Con nhé!";
                m_ChatSendButton.onClick.Invoke();
            }
            ShowToast("Đã gửi yêu cầu đổi vai tới Chủ phòng!");
        }

        private async Task RefreshHistorySlotsAsync()
        {
            if (m_HistoryLoading) return;
            m_HistoryLoading = true;
            m_HistoryError = null;
            try
            {
                await CampaignProgress.RefreshCatalog();
                m_CachedHistorySlots = ApiClient.IsLoggedIn
                    ? await CampaignProgress.ListSlots()
                    : Array.Empty<CampaignProgress.SaveSlot>();
            }
            catch (Exception ex)
            {
                m_HistoryError = ex.Message;
            }
            finally
            {
                m_HistoryLoading = false;
            }
        }

        private void DrawHistoryAndSuggestionModal()
        {
            const float w = 520f;
            const float h = 400f;
            Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            DrawBorderedBox(r, new Color(0.05f, 0.08f, 0.14f, 0.96f), new Color(0.92f, 0.74f, 0.24f, 0.9f), 2f);

            GUILayout.BeginArea(new Rect(r.x + 16, r.y + 14, r.width - 32, r.height - 28));
            GUILayout.Label("DỮ LIỆU NGƯỜI CHƠI, LỊCH SỬ & GỢI Ý", m_HudTitleStyle);
            GUILayout.Space(6);

            string userText = ApiClient.IsLoggedIn
                ? $"Tài khoản: <b>{ApiClient.DisplayName ?? ApiClient.Username}</b> ({ApiClient.Username})  |  Quyền: <b>{ApiClient.Role ?? "Player"}</b>"
                : "Chế độ Offline (Chưa đăng nhập Backend)";
            GUILayout.Label(userText, m_HudBodyStyle);
            GUILayout.Space(8);

            GUILayout.Label("<b>Lịch sử phiên lưu (Save Slots từ Backend):</b>", m_HudBodyStyle);
            if (m_HistoryLoading)
            {
                GUILayout.Label("  Đang tải lịch sử từ máy chủ...", m_HudBodyStyle);
            }
            else if (!string.IsNullOrEmpty(m_HistoryError))
            {
                GUILayout.Label($"  <color=#FF8888>Lỗi tải dữ liệu: {m_HistoryError}</color>", m_HudBodyStyle);
            }
            else if (m_CachedHistorySlots == null || m_CachedHistorySlots.Length == 0)
            {
                GUILayout.Label("  Chưa có phiên lưu nào. Hãy bấm <b>GAME MỚI</b> để bắt đầu!", m_HudBodyStyle);
            }
            else
            {
                int shown = Mathf.Min(m_CachedHistorySlots.Length, 4);
                for (int i = 0; i < shown; i++)
                {
                    var s = m_CachedHistorySlots[i];
                    int doneCount = 0;
                    if (s.chapters != null)
                    {
                        foreach (var c in s.chapters) if (c != null && c.completed) doneCount++;
                    }
                    GUILayout.Label($"  • <b>{s.name}</b> — Màn {s.ResumeLevel} (CP {s.checkpoint}) | Hoàn thành: {doneCount}/3 màn", m_HudBodyStyle);
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("<b>Gợi ý thông minh cho lượt chơi tiếp theo:</b>", m_HudBodyStyle);
            GUILayout.Label(BuildSmartSuggestion(), m_HudBodyStyle);

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("LÀM MỚI DỮ LIỆU", m_HudBtnStyle, GUILayout.Height(30)))
            {
                _ = RefreshHistorySlotsAsync();
            }
            if (GUILayout.Button("ĐÓNG", m_GoldBtnStyle, GUILayout.Height(30), GUILayout.Width(100)))
            {
                m_ShowHistoryPanel = false;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private string BuildSmartSuggestion()
        {
            if (m_CachedHistorySlots == null || m_CachedHistorySlots.Length == 0)
            {
                return "• Gợi ý 1: Chơi thử <b>Tập Luyện (Tutorial)</b> để làm quen nắm tay & đẩy/kéo.\n" +
                       "• Gợi ý 2: Chọn <b>Ba</b> nếu thích dẫn đường & hỗ trợ lực; chọn <b>Con</b> nếu thích leo trèo & lái hướng.";
            }

            var latest = m_CachedHistorySlots[0];
            int lvl = latest.ResumeLevel;
            if (lvl == 1)
                return $"• Phiên <b>{latest.name}</b> đang ở <b>Màn 1 (Escape to the Castle — CP {latest.checkpoint})</b>.\n" +
                       "• Mẹo Co-op: Luôn giữ khoảng cách gần để nắm tay tránh quái vật và phối hợp mở cổng sắt lâu đài.";
            if (lvl == 2)
                return $"• Bạn đã vượt qua Màn 1! Tiếp tục <b>Màn 2 (River Expedition — CP {latest.checkpoint})</b>.\n" +
                       "• Mẹo Co-op: <b>Con</b> tập trung quan sát lái hướng tránh đá, <b>Ba</b> nhịp nhàng chèo tạo lực đẩy.";
            return $"• Bạn đã tiến tới <b>Màn 3 (Chained Parkour — CP {latest.checkpoint})</b>!\n" +
                   "• Mẹo Co-op: Khi Con nhảy hụt trên bệ đá, <b>Ba</b> đứng trụ vững làm điểm neo để kéo Con lên an toàn.";
        }
    }
}
