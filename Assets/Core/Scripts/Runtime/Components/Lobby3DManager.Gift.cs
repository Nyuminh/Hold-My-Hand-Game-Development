using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Tặng quà cho bạn bè: nút hộp quà trên mỗi dòng ở tab BẠN BÈ mở bảng chọn skin trong shop.
    /// Người tặng trả coin, skin được thêm vào kho của người bạn (POST /store/gift).
    /// </summary>
    public partial class Lobby3DManager
    {
        [Serializable] private class GiftSkin { public string skinId, name, role; public int price; }
        [Serializable] private class GiftCatalog { public GiftSkin[] skins; }
        [Serializable] private class GiftOwned { public string[] skinIds; }
        [Serializable] private class GiftBalance { public int coins; }
        [Serializable] private class GiftRequest { public string recipientId, skinId; }

        private static readonly Color GiftGold = new Color(.95f, .76f, .22f);
        private static readonly Color GiftRibbon = new Color(.86f, .27f, .27f);

        private GameObject m_GiftModal;
        private TMP_Text m_GiftTitle, m_GiftCoins, m_GiftStatus;
        private ScrollRect m_GiftScroll;
        private Person m_GiftFriend;
        private GiftSkin[] m_GiftCatalog;
        private readonly HashSet<string> m_GiftOwned = new HashSet<string>();
        private string m_GiftConfirm;
        private int m_GiftBalance = -1;
        private int m_GiftLoadId;
        private bool m_GiftBusy;

        private void SetupGift(RectTransform socialPanel)
        {
            var center = new Vector2(.5f, .5f);
            var overlay = SocialRect(socialPanel, "gift-popup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            m_GiftModal = overlay.gameObject;
            SocialImage(overlay, new Color(0f, 0f, 0f, .72f));
            var panel = SocialRect(overlay, "gift-panel", center, center, new Vector2(-300f, -290f), new Vector2(300f, 290f));
            SocialImage(panel, SaveDialogBg);

            m_GiftTitle = SocialText(panel, "gift-title", 22f);
            PlaceTop(m_GiftTitle.rectTransform, 24, 16, 440, 40);
            SocialButton(panel, "gift-close", "ĐÓNG", 486, 14, 90, CloseGift);
            m_GiftCoins = SocialText(panel, "gift-coins", 16f);
            m_GiftCoins.color = GiftGold;
            PlaceTop(m_GiftCoins.rectTransform, 24, 64, 552, 28);

            var scroll = SocialRect(panel, "gift-scroll", Vector2.zero, Vector2.one, new Vector2(24, 64), new Vector2(-24, -100));
            SocialImage(scroll, new Color(.028f, .041f, .06f));
            m_GiftScroll = scroll.gameObject.AddComponent<ScrollRect>();
            scroll.gameObject.AddComponent<RectMask2D>();
            var content = SocialRect(scroll, "gift-rows", new Vector2(0f, 1f), Vector2.one, Vector2.zero, Vector2.zero);
            content.pivot = new Vector2(0f, 1f);
            m_GiftScroll.viewport = scroll;
            m_GiftScroll.content = content;
            m_GiftScroll.horizontal = false;
            m_GiftScroll.movementType = ScrollRect.MovementType.Clamped;
            m_GiftScroll.scrollSensitivity = 35f;

            m_GiftStatus = SocialText(panel, "gift-status", 16f);
            m_GiftStatus.color = SaveMutedText;
            PlaceTop(m_GiftStatus.rectTransform, 24, 526, 552, 40);
            m_GiftModal.SetActive(false);
        }

        private void AddGiftButton(Transform row, Person friend, float x, float y)
        {
            var button = SocialButton(row, "gift-friend", "", x, y, 46, () => OpenGift(friend));
            DrawGiftIcon(button.transform);
        }

        private static void DrawGiftIcon(Transform button)
        {
            void Part(string name, float x, float y, float w, float h, Color color, float angle = 0f)
            {
                var c = new Vector2(.5f, .5f);
                var rect = SocialRect(button, name, c, c, new Vector2(x - w / 2, y - h / 2), new Vector2(x + w / 2, y + h / 2));
                rect.localRotation = Quaternion.Euler(0, 0, angle);
                SocialImage(rect, color).raycastTarget = false;
            }
            Part("gift-box", 0, -4, 20, 13, GiftGold);
            Part("gift-lid", 0, 5, 24, 6, GiftGold);
            Part("gift-ribbon", 0, -1, 4, 20, GiftRibbon);
            Part("gift-bow-left", -4, 10, 6, 6, GiftRibbon, 45f);
            Part("gift-bow-right", 4, 10, 6, 6, GiftRibbon, 45f);
        }

        private async void OpenGift(Person friend)
        {
            if (m_GiftModal == null || friend == null) return;
            int load = ++m_GiftLoadId;
            m_GiftFriend = friend;
            m_GiftCatalog = null;
            m_GiftOwned.Clear();
            m_GiftConfirm = null;
            m_GiftBalance = -1;
            m_GiftTitle.text = $"TẶNG QUÀ CHO {friend.name}";
            m_GiftStatus.text = "";
            m_GiftModal.transform.SetAsLastSibling();
            m_GiftModal.SetActive(true);
            RenderGift(resetScroll: true);

            var catalogTask = ApiClient.GetAsync("/store/catalog");
            var ownedTask = ApiClient.GetAsync("/store/friends/" + Uri.EscapeDataString(friend.id) + "/owned");
            var balanceTask = ApiClient.GetAsync("/wallet/balance");
            try
            {
                await Task.WhenAll(catalogTask, ownedTask, balanceTask);
                if (!this || load != m_GiftLoadId) return;
                m_GiftCatalog = JsonUtility.FromJson<GiftCatalog>(catalogTask.Result)?.skins ?? Array.Empty<GiftSkin>();
                foreach (var id in JsonUtility.FromJson<GiftOwned>(ownedTask.Result)?.skinIds ?? Array.Empty<string>())
                    m_GiftOwned.Add(id);
                m_GiftBalance = JsonUtility.FromJson<GiftBalance>(balanceTask.Result)?.coins ?? 0;
            }
            catch (Exception ex)
            {
                if (!this || load != m_GiftLoadId) return;
                m_GiftCatalog = Array.Empty<GiftSkin>();
                m_GiftStatus.text = GiftError(ex, "Chưa tải được cửa hàng. Hãy thử lại.");
                Debug.LogWarning($"[LobbyGift] Load failed: {ex.Message}");
            }
            RenderGift(resetScroll: true);
        }

        private void CloseGift()
        {
            if (m_GiftModal == null) return;
            m_GiftLoadId++;
            m_GiftFriend = null;
            m_GiftConfirm = null;
            m_GiftModal.SetActive(false);
        }

        private void RenderGift(bool resetScroll = false)
        {
            m_GiftCoins.text = m_GiftBalance < 0 ? "Số dư: …" : $"Số dư: {m_GiftBalance:N0} Coins";
            float previousScroll = m_GiftScroll.verticalNormalizedPosition;
            ClearScroll(m_GiftScroll);
            float y = 8;
            var catalog = m_GiftCatalog ?? Array.Empty<GiftSkin>();
            if (catalog.Length == 0)
                GiftRow(ref y, m_GiftCatalog == null ? "Đang tải cửa hàng…" : "Cửa hàng chưa có vật phẩm.", "");
            foreach (var skin in catalog)
            {
                bool owned = m_GiftOwned.Contains(skin.skinId);
                bool affordable = m_GiftBalance >= skin.price;
                bool confirming = m_GiftConfirm == skin.skinId;
                var row = GiftRow(ref y, skin.name, $"{GiftRoleName(skin.role)}  •  {skin.price:N0} Coins");
                string label = owned ? "ĐÃ CÓ" : !affordable ? "THIẾU COIN" : confirming ? "XÁC NHẬN" : "TẶNG";
                var button = SocialButton(row, "gift-send", label, 396, 9, 132, () => OnGiftClicked(skin));
                button.interactable = !owned && affordable && !m_GiftBusy;
                if (confirming) SetSelected(button, true);
            }
            m_GiftScroll.content.sizeDelta = new Vector2(0, y);
            UISoundManager.BindUGuiButtons(m_GiftScroll.content);
            Canvas.ForceUpdateCanvases();
            m_GiftScroll.verticalNormalizedPosition = resetScroll ? 1f : Mathf.Clamp01(previousScroll);
        }

        private Transform GiftRow(ref float y, string title, string detail)
        {
            const float height = 60f;
            var row = SocialRect(m_GiftScroll.content, "gift-row", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            PlaceTop(row, 8, y, 536, height);
            SocialImage(row, new Color(.075f, .10f, .143f));
            var name = SocialText(row, "gift-name", 17f);
            PlaceTop(name.rectTransform, 12, detail.Length == 0 ? 4 : 6, 370, detail.Length == 0 ? height - 8 : 26);
            name.text = title;
            if (detail.Length > 0)
            {
                var info = SocialText(row, "gift-detail", 13.5f);
                info.color = new Color(.95f, .82f, .42f);
                PlaceTop(info.rectTransform, 12, 33, 370, 22);
                info.text = detail;
            }
            y += height + 6;
            return row;
        }

        private static string GiftRoleName(string role) =>
            role == "Dad" ? "Trang phục Bố" : role == "Child" ? "Trang phục Con" : "Trang phục";

        private async void OnGiftClicked(GiftSkin skin)
        {
            if (m_GiftBusy || m_GiftFriend == null) return;
            if (m_GiftConfirm != skin.skinId)
            {
                // Bấm lần đầu chỉ chọn món; bấm XÁC NHẬN lần nữa mới trừ coin.
                m_GiftConfirm = skin.skinId;
                m_GiftStatus.text = $"Bấm XÁC NHẬN để tặng {skin.name} ({skin.price:N0} Coins).";
                RenderGift();
                return;
            }

            var friend = m_GiftFriend;
            int load = m_GiftLoadId;
            m_GiftBusy = true;
            m_GiftConfirm = null;
            m_GiftStatus.text = "Đang gửi quà…";
            RenderGift();
            try
            {
                var json = await ApiClient.PostAsync("/store/gift",
                    JsonUtility.ToJson(new GiftRequest { recipientId = friend.id, skinId = skin.skinId }));
                if (!this || load != m_GiftLoadId) return;
                m_GiftBalance = JsonUtility.FromJson<GiftBalance>(json).coins;
                m_GiftOwned.Add(skin.skinId);
                m_GiftStatus.text = $"Đã tặng {skin.name} cho {friend.name}!";
            }
            catch (Exception ex)
            {
                if (!this || load != m_GiftLoadId) return;
                m_GiftStatus.text = GiftError(ex, "Tặng quà thất bại. Hãy thử lại.");
            }
            finally
            {
                m_GiftBusy = false;
                if (this && load == m_GiftLoadId) RenderGift();
            }
        }

        private static string GiftError(Exception error, string fallback)
        {
            string message = null;
            if (error is ApiException api && !string.IsNullOrEmpty(api.ResponseBody))
            {
                try { message = JsonUtility.FromJson<SocialError>(api.ResponseBody)?.message; }
                catch (ArgumentException) { }
            }
            switch (message)
            {
                case "Insufficient balance": return "Không đủ coin để tặng món này.";
                case "Skin is out of stock.": return "Món này đã hết hàng.";
                case "Skin unavailable.": return "Món này không còn bán.";
                case null: case "": return fallback;
                default: return message;
            }
        }
    }
}
