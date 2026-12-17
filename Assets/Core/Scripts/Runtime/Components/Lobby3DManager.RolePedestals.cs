using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hệ thống Chọn Vai 3D sạch đẹp trong Lobby (không dùng bục đứng dưới chân):
    /// - Khi vai chưa được chọn: model 3D thật (Ba / Con) hiện dưới dạng Bóng Bí Ẩn (Silhouette) đứng trực tiếp
    ///   trên sàn gỗ phòng khách + dấu "?" vàng phát sáng kèm khung kim cương xoay mượt phía TRƯỚC ngực.
    /// - Khi bấm CHỌN VAI: dấu "?" biến mất, model lập tức lộ diện đầy đủ màu sắc + skin đang trang bị.
    /// - Hỗ trợ cả Host lẫn Client tự chọn vai, tự đổi sang vai trống đối diện bằng 1 chạm (có nonce chống xung đột với nút Đổi vai).
    /// </summary>
    public partial class Lobby3DManager
    {
        private const string ExplicitRolesKey = "explicitRoles";
        private const string DesiredRoleKey = "desiredRole";

        private sealed class RoleSlotVisual
        {
            public GameObject Root;
            public GameObject QuestionGroup;
            public Transform QuestionTextTransform;
            public Transform DiamondFrameTransform;
            public Light RimLight;
            public Vector3 BaseQuestionLocalPos;
            public bool IsRevealed;
            public bool IsSilhouetteApplied;
            public readonly Dictionary<Renderer, Material[]> SavedMaterials = new Dictionary<Renderer, Material[]>();
        }

        private RoleSlotVisual m_DadSlotVisual;
        private RoleSlotVisual m_ChildSlotVisual;
        private Material m_SilhouetteMat;
        private Material m_DiamondFrameMat;
        private bool m_RolePickBusy;
        private bool m_LobbyUsesExplicitRoles;
        private string m_LastProcessedGuestPickToken = "";
        private Vector3 m_OrigDadPos;
        private Vector3 m_OrigChildPos;
        private bool m_SavedOrigPreviewPos;

        private static readonly Color ColWaitingSapphire = new Color(0.28f, 0.74f, 1.0f, 1f);
        private static readonly Color ColRevealedWarm = new Color(1.0f, 0.84f, 0.45f, 1f);

        private void EnsureRolePedestals()
        {
            if (!m_SavedOrigPreviewPos && player1Preview != null && player2Preview != null)
            {
                m_OrigDadPos = player1Preview.transform.position;
                m_OrigChildPos = player2Preview.transform.position;
                m_SavedOrigPreviewPos = true;
            }

            if (m_DadSlotVisual == null && player1Preview != null)
            {
                CleanupStaleSlotObj("Lobby_Pedestal_Dad");
                CleanupStaleSlotObj("Lobby_RoleSlot_Dad");
                m_DadSlotVisual = BuildRoleSlotVisual(player1Preview.transform.position, "Lobby_RoleSlot_Dad", 1.12f);
            }
            if (m_ChildSlotVisual == null && player2Preview != null)
            {
                CleanupStaleSlotObj("Lobby_Pedestal_Child");
                CleanupStaleSlotObj("Lobby_RoleSlot_Child");
                m_ChildSlotVisual = BuildRoleSlotVisual(player2Preview.transform.position, "Lobby_RoleSlot_Child", 0.78f);
            }
        }

        private static void CleanupStaleSlotObj(string objName)
        {
            var old = GameObject.Find(objName);
            if (old != null) Destroy(old);
        }

        private RoleSlotVisual BuildRoleSlotVisual(Vector3 footPos, string rootName, float questionHeight)
        {
            var litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            if (m_SilhouetteMat == null)
            {
                m_SilhouetteMat = new Material(litShader) { color = new Color(0.03f, 0.04f, 0.08f, 1f) };
                if (m_SilhouetteMat.HasProperty("_Metallic")) m_SilhouetteMat.SetFloat("_Metallic", 0.05f);
                if (m_SilhouetteMat.HasProperty("_Smoothness")) m_SilhouetteMat.SetFloat("_Smoothness", 0.18f);
                m_SilhouetteMat.EnableKeyword("_EMISSION");
                if (m_SilhouetteMat.HasProperty("_EmissionColor"))
                    m_SilhouetteMat.SetColor("_EmissionColor", new Color(0.04f, 0.09f, 0.18f) * 0.45f);
            }
            if (m_DiamondFrameMat == null)
            {
                m_DiamondFrameMat = new Material(litShader) { color = new Color(1f, 0.84f, 0.30f) };
                m_DiamondFrameMat.EnableKeyword("_EMISSION");
                if (m_DiamondFrameMat.HasProperty("_EmissionColor"))
                    m_DiamondFrameMat.SetColor("_EmissionColor", new Color(1f, 0.80f, 0.22f) * 1.8f);
            }

            var root = new GameObject(rootName);
            root.transform.position = footPos;

            // Đèn hắt dịu phía trước để làm nổi bật bóng bí ẩn / nhân vật (không dựng bục dưới chân)
            var lightGo = new GameObject("Role_RimLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, questionHeight, -0.55f);
            var pl = lightGo.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.color = ColWaitingSapphire;
            pl.range = 2.2f;
            pl.intensity = 1.1f;
            pl.shadows = LightShadows.None;

            // Biểu tượng "?" vàng phát sáng + Khung kim cương mảnh đặt PHÍA TRƯỚC ngực nhân vật (-Z hướng về Camera)
            var qGroup = new GameObject("Mystery_Question_Group");
            qGroup.transform.SetParent(root.transform, false);
            qGroup.transform.localPosition = new Vector3(0f, questionHeight, -0.40f);

            var diamond = new GameObject("Diamond_Frame");
            diamond.transform.SetParent(qGroup.transform, false);
            diamond.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            float barLen = 0.36f;
            float barT = 0.014f;
            CreateRoleSlotPart(diamond.transform, "Bar_T", PrimitiveType.Cube, new Vector3(0f, barLen * 0.5f, 0.02f), new Vector3(barLen + barT, barT, barT), m_DiamondFrameMat);
            CreateRoleSlotPart(diamond.transform, "Bar_B", PrimitiveType.Cube, new Vector3(0f, -barLen * 0.5f, 0.02f), new Vector3(barLen + barT, barT, barT), m_DiamondFrameMat);
            CreateRoleSlotPart(diamond.transform, "Bar_L", PrimitiveType.Cube, new Vector3(-barLen * 0.5f, 0f, 0.02f), new Vector3(barT, barLen + barT, barT), m_DiamondFrameMat);
            CreateRoleSlotPart(diamond.transform, "Bar_R", PrimitiveType.Cube, new Vector3(barLen * 0.5f, 0f, 0.02f), new Vector3(barT, barLen + barT, barT), m_DiamondFrameMat);

            var qTextGo = new GameObject("Question_Glyph");
            qTextGo.transform.SetParent(qGroup.transform, false);
            qTextGo.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            var tmp = qTextGo.AddComponent<TextMeshPro>();
            tmp.text = "?";
            tmp.fontSize = 4.6f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(1f, 0.88f, 0.32f);
            tmp.rectTransform.sizeDelta = new Vector2(1.2f, 1.2f);

            return new RoleSlotVisual
            {
                Root = root,
                QuestionGroup = qGroup,
                QuestionTextTransform = qTextGo.transform,
                DiamondFrameTransform = diamond.transform,
                RimLight = pl,
                BaseQuestionLocalPos = qGroup.transform.localPosition,
                IsRevealed = false
            };
        }

        private static GameObject CreateRoleSlotPart(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return go;
        }

        private void SetCharacterSilhouette(GameObject previewGo, RoleSlotVisual slot, bool silhouette)
        {
            if (previewGo == null || slot == null) return;
            if (slot.IsSilhouetteApplied == silhouette) return;

            var renderers = previewGo.GetComponentsInChildren<Renderer>(true);
            if (silhouette)
            {
                slot.SavedMaterials.Clear();
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    slot.SavedMaterials[r] = r.sharedMaterials;
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = m_SilhouetteMat;
                    r.sharedMaterials = mats;
                }
                slot.IsSilhouetteApplied = true;
            }
            else
            {
                foreach (var kv in slot.SavedMaterials)
                {
                    if (kv.Key != null && kv.Value != null)
                        kv.Key.sharedMaterials = kv.Value;
                }
                slot.SavedMaterials.Clear();
                slot.IsSilhouetteApplied = false;
                m_AppliedDadSkin = null;
                m_AppliedChildSkin = null;
                ApplyLobbySkins();
            }
        }

        /// <summary>Cập nhật trạng thái bóng bí ẩn "?" hoặc lộ diện nhân vật thật (đứng trực tiếp trên sàn, không bục).</summary>
        public void UpdateRolePedestalsVisual(bool inRoom, bool hasDad, bool hasChild)
        {
            EnsureRolePedestals();

            if (m_SavedOrigPreviewPos)
            {
                Vector3 dadPos = inRoom ? new Vector3(-0.56f, m_OrigDadPos.y, -0.78f) : m_OrigDadPos;
                Vector3 childPos = inRoom ? new Vector3(0.56f, m_OrigChildPos.y, -0.78f) : m_OrigChildPos;
                if (player1Preview != null) player1Preview.transform.position = dadPos;
                if (player2Preview != null) player2Preview.transform.position = childPos;
                if (m_DadSlotVisual != null) m_DadSlotVisual.Root.transform.position = dadPos;
                if (m_ChildSlotVisual != null) m_ChildSlotVisual.Root.transform.position = childPos;
            }

            if (m_DadSlotVisual != null && player1Preview != null)
            {
                bool showMystery = inRoom && !hasDad;
                m_DadSlotVisual.Root.SetActive(showMystery);
                if (showMystery)
                {
                    player1Preview.SetActive(true);
                    EnsurePreviewAnimator(player1Preview);
                    SetCharacterSilhouette(player1Preview, m_DadSlotVisual, true);
                }
                else
                {
                    SetCharacterSilhouette(player1Preview, m_DadSlotVisual, false);
                    player1Preview.SetActive(hasDad || !inRoom);
                }
                ApplySlotState(m_DadSlotVisual, revealed: hasDad || !inRoom, showMystery: showMystery);
            }

            if (m_ChildSlotVisual != null && player2Preview != null)
            {
                bool showMystery = inRoom && !hasChild;
                m_ChildSlotVisual.Root.SetActive(showMystery);
                if (showMystery)
                {
                    player2Preview.SetActive(true);
                    EnsurePreviewAnimator(player2Preview);
                    SetCharacterSilhouette(player2Preview, m_ChildSlotVisual, true);
                }
                else
                {
                    SetCharacterSilhouette(player2Preview, m_ChildSlotVisual, false);
                    player2Preview.SetActive(hasChild);
                }
                ApplySlotState(m_ChildSlotVisual, revealed: hasChild, showMystery: showMystery);
            }
        }

        private static void ApplySlotState(RoleSlotVisual slot, bool revealed, bool showMystery)
        {
            if (slot == null) return;
            slot.IsRevealed = revealed;
            if (slot.QuestionGroup != null) slot.QuestionGroup.SetActive(showMystery);
            if (slot.RimLight != null)
            {
                slot.RimLight.color = revealed ? ColRevealedWarm : ColWaitingSapphire;
                slot.RimLight.intensity = showMystery ? 1.25f : 0f;
            }
        }

        private void UpdateRolePedestalsAnimation()
        {
            AnimateRoleSlotVisual(m_DadSlotVisual, 0f);
            AnimateRoleSlotVisual(m_ChildSlotVisual, 1.8f);
        }

        private static void AnimateRoleSlotVisual(RoleSlotVisual slot, float phase)
        {
            if (slot == null || slot.QuestionGroup == null || !slot.QuestionGroup.activeSelf) return;
            float dt = Time.unscaledDeltaTime;

            float bob = Mathf.Sin(Time.unscaledTime * 2.4f + phase) * 0.045f;
            slot.QuestionGroup.transform.localPosition = slot.BaseQuestionLocalPos + new Vector3(0f, bob, 0f);

            if (slot.DiamondFrameTransform != null)
                slot.DiamondFrameTransform.Rotate(Vector3.forward, 28f * dt, Space.Self);

            if (slot.QuestionTextTransform != null)
            {
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 3.2f + phase) * 0.06f;
                slot.QuestionTextTransform.localScale = Vector3.one * pulse;
            }
        }

        /// <summary>Người chơi (Host hoặc Client) bấm chọn trực tiếp vai Ba (wantDad=true) hoặc Con (wantDad=false).</summary>
        private async Task PickRoleAsync(bool wantDad)
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || m_RolePickBusy || m_CountingDown || m_StartingGame) return;
            m_RolePickBusy = true;
            try
            {
                string me = AuthenticationService.Instance.PlayerId;
                string roleTag = (wantDad ? "dad" : "child") + "|" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                if (m_IsHost)
                {
                    var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                    string curDad = lobby.Data != null && lobby.Data.TryGetValue("dadUserId", out var d) ? d.Value : "";
                    string curChild = lobby.Data != null && lobby.Data.TryGetValue("childUserId", out var c) ? c.Value : "";

                    if (wantDad && !string.IsNullOrEmpty(curDad) && curDad != me)
                    {
                        UISoundManager.PlayError();
                        ShowToast("Vai Ba đã có người chọn! Bấm Đổi vai nếu muốn hoán đổi.");
                        return;
                    }
                    if (!wantDad && !string.IsNullOrEmpty(curChild) && curChild != me)
                    {
                        UISoundManager.PlayError();
                        ShowToast("Vai Con đã có người chọn! Bấm Đổi vai nếu muốn hoán đổi.");
                        return;
                    }

                    if (curDad == me) curDad = "";
                    if (curChild == me) curChild = "";
                    if (wantDad) curDad = me; else curChild = me;

                    var updated = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, new UpdateLobbyOptions
                    {
                        Data = new Dictionary<string, DataObject>
                        {
                            { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, curDad) },
                            { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, curChild) },
                            { ExplicitRolesKey, new DataObject(DataObject.VisibilityOptions.Public, "1") }
                        }
                    });
                    AmIDad = wantDad;
                    ApplyLobbyState(updated);
                    UISoundManager.PlaySuccess();
                    ShowToast(wantDad ? "Bạn đã chọn vai BA!" : "Bạn đã chọn vai CON!");
                }
                else
                {
                    var pData = LocalLobbyPlayer().Data;
                    pData[DesiredRoleKey] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, roleTag);
                    await LobbyService.Instance.UpdatePlayerAsync(m_CurrentLobbyId, me, new UpdatePlayerOptions { Data = pData });
                    UISoundManager.PlayClick();
                    ShowToast(wantDad ? "Đang nhận vai BA..." : "Đang nhận vai CON...");
                }
            }
            catch (Exception ex)
            {
                UISoundManager.PlayError();
                Debug.LogWarning($"[Lobby3D] PickRoleAsync failed: {ex.Message}");
                ShowToast("Chưa chọn được vai, thử lại nhé!");
            }
            finally
            {
                m_RolePickBusy = false;
            }
        }

        private async Task ProcessGuestRolePickIfHostAsync(Lobby lobby)
        {
            if (!m_IsHost || lobby == null || lobby.Players == null || m_RolePickBusy || m_StartingGame) return;
            string me = AuthenticationService.Instance.PlayerId;
            string curDad = lobby.Data != null && lobby.Data.TryGetValue("dadUserId", out var d) ? d.Value : "";
            string curChild = lobby.Data != null && lobby.Data.TryGetValue("childUserId", out var c) ? c.Value : "";

            foreach (var p in lobby.Players)
            {
                if (p.Id == me || p.Data == null) continue;
                if (!p.Data.TryGetValue(DesiredRoleKey, out var wantObj) || string.IsNullOrEmpty(wantObj.Value)) continue;

                // Dùng token có timestamp để không bao giờ xử lý lặp lại sau khi Host đã bấm Đổi vai
                string token = p.Id + ":" + wantObj.Value;
                if (token == m_LastProcessedGuestPickToken) continue;

                bool wantDad = wantObj.Value.StartsWith("dad", StringComparison.OrdinalIgnoreCase);
                if (wantDad && !string.IsNullOrEmpty(curDad) && curDad != p.Id) { m_LastProcessedGuestPickToken = token; continue; }
                if (!wantDad && !string.IsNullOrEmpty(curChild) && curChild != p.Id) { m_LastProcessedGuestPickToken = token; continue; }

                m_LastProcessedGuestPickToken = token;
                if ((wantDad && curDad == p.Id) || (!wantDad && curChild == p.Id)) continue;

                if (curDad == p.Id) curDad = "";
                if (curChild == p.Id) curChild = "";
                if (wantDad) curDad = p.Id; else curChild = p.Id;

                m_RolePickBusy = true;
                try
                {
                    var updated = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, new UpdateLobbyOptions
                    {
                        Data = new Dictionary<string, DataObject>
                        {
                            { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, curDad) },
                            { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, curChild) },
                            { ExplicitRolesKey, new DataObject(DataObject.VisibilityOptions.Public, "1") }
                        }
                    });
                    ApplyLobbyState(updated);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Lobby3D] Sync guest role pick warning: {ex.Message}");
                }
                finally
                {
                    m_RolePickBusy = false;
                }
                break;
            }
        }

        private void CleanupRoleSlotMaterials()
        {
            if (m_SilhouetteMat != null) { Destroy(m_SilhouetteMat); m_SilhouetteMat = null; }
            if (m_DiamondFrameMat != null) { Destroy(m_DiamondFrameMat); m_DiamondFrameMat = null; }
        }

        /// <summary>Vẽ 2 thẻ chọn vai cân đối phía dưới 2 nhân vật — tự ẩn khi mở Cửa hàng / Hộp thoại lưu.</summary>
        private void DrawPedestalChooseButtons()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || m_ShowHistoryPanel) return;
            if (m_SaveDialog != null && m_SaveDialog.activeInHierarchy) return;
            EnsureRolePedestals();

            string me = AuthenticationService.Instance.IsSignedIn ? AuthenticationService.Instance.PlayerId : "";
            float centerX = Screen.width * 0.5f;
            const float cardW = 206f;
            const float cardH = 74f;
            const float gap = 26f;
            float cardY = Screen.height - 148f;

            DrawSinglePedestalCard(new Rect(centerX - gap * 0.5f - cardW, cardY, cardW, cardH), true, m_LobbyDadUserId, me);
            DrawSinglePedestalCard(new Rect(centerX + gap * 0.5f, cardY, cardW, cardH), false, m_LobbyChildUserId, me);
        }

        private void DrawSinglePedestalCard(Rect rect, bool isDadSlot, string occupantId, string myId)
        {
            bool occupied = !string.IsNullOrEmpty(occupantId);
            bool isMine = occupied && occupantId == myId;
            Color borderCol = occupied ? new Color(0.95f, 0.76f, 0.22f, 0.95f) : new Color(0.28f, 0.74f, 1.0f, 0.90f);

            DrawBorderedBox(rect, new Color(0.06f, 0.09f, 0.15f, 0.90f), borderCol, 2f);

            string title = isDadSlot ? "VAI BA  •  SỨC MẠNH" : "VAI CON  •  NHANH NHẸN";
            string sub = isDadSlot ? "Tung Con • Chèo thuyền" : "Leo cao • Lái hướng";
            GUI.Label(new Rect(rect.x + 8, rect.y + 5, rect.width - 16, 20), title, m_CardTitleStyle);
            GUI.Label(new Rect(rect.x + 8, rect.y + 23, rect.width - 16, 17), sub, m_CardSubStyle);

            Rect btnRect = new Rect(rect.x + 12, rect.y + 42, rect.width - 24, 24);
            if (!occupied)
            {
                bool alreadyHasOtherRole = (isDadSlot && m_LobbyChildUserId == myId) || (!isDadSlot && m_LobbyDadUserId == myId);
                string btnLabel = alreadyHasOtherRole
                    ? (isDadSlot ? "ĐỔI SANG VAI BA" : "ĐỔI SANG VAI CON")
                    : (isDadSlot ? "CHỌN VAI BA" : "CHỌN VAI CON");
                GUI.enabled = !m_RolePickBusy && !m_CountingDown && !m_StartingGame;
                if (GUI.Button(btnRect, btnLabel, m_GoldBtnStyle))
                {
                    _ = PickRoleAsync(isDadSlot);
                }
                GUI.enabled = true;
            }
            else if (isMine)
            {
                GUI.Label(btnRect, "ĐÃ CHỌN (BẠN)", m_CardSelectedStyle);
            }
            else
            {
                string who = ResolveRolePlainName(occupantId);
                GUI.Label(btnRect, $"ĐÃ CHỌN: {who}", m_CardTakenStyle);
            }
        }

        private string ResolveRolePlainName(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return "---";
            if (m_LobbyDisplayNames.TryGetValue(playerId, out string name) && !string.IsNullOrWhiteSpace(name))
                return name.Length > 12 ? name.Substring(0, 12) : name;
            return playerId.Length > 6 ? playerId.Substring(0, 6) : playerId;
        }
    }
}
