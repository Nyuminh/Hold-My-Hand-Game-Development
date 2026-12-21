using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hộp quà của người nhận: nút chuông góc trên phải (bên trái ô Coins) có huy hiệu số quà chưa xem.
    /// Bấm chuông mở danh sách quà đã nhận và đánh dấu tất cả là đã xem (GET /store/gifts, POST /store/gifts/read).
    /// </summary>
    public partial class Lobby3DManager
    {
        [Serializable] private class ReceivedGift { public string id, skinId, skinName; public Person from; public int minutesAgo; public bool read; }
        [Serializable] private class GiftInbox { public int unread; public ReceivedGift[] gifts; }

        private const float GiftBellX = -655f; // Ngay bên trái ô Coins (x -485..-645) của StoreUIController.
        private static readonly Color GiftBadgeColor = new Color(.9f, .2f, .22f);

        private Button m_GiftBell;
        private GameObject m_GiftBadge;
        private TMP_Text m_GiftBadgeText;
        private GameObject m_GiftInboxModal;
        private ScrollRect m_GiftInboxScroll;
        private TMP_Text m_GiftInboxStatus;
        private GiftInbox m_GiftInbox;
        private readonly HashSet<string> m_GiftsSeen = new HashSet<string>();
        private bool m_GiftInboxLoaded, m_GiftInboxPolling;

        private void SetupGiftInbox()
        {
            m_GiftBell = MenuButtonFactory.CreateAnchored(lobbyCanvas.transform, "gift-inbox-button", "",
                new Vector2(42f, 42f), new Vector2(1f, 1f), new Vector2(GiftBellX, -20f));
            ((RectTransform)m_GiftBell.transform).anchoredPosition = new Vector2(GiftBellX, -20f);
            m_GiftBell.onClick.AddListener(OpenGiftInbox);
            DrawBellIcon(m_GiftBell.transform);

            var badge = SocialRect(m_GiftBell.transform, "gift-badge", Vector2.one, Vector2.one,
                new Vector2(-14f, -8f), new Vector2(6f, 12f));
            SocialImage(badge, GiftBadgeColor).raycastTarget = false;
            m_GiftBadge = badge.gameObject;
            m_GiftBadgeText = SocialText(badge, "gift-badge-count", 13f);
            m_GiftBadgeText.alignment = TextAlignmentOptions.Center;
            m_GiftBadgeText.fontStyle = FontStyles.Bold;
            m_GiftBadgeText.overflowMode = TextOverflowModes.Overflow;
            m_GiftBadgeText.raycastTarget = false;
            m_GiftBadge.SetActive(false);
            m_GiftBell.gameObject.SetActive(ApiClient.IsLoggedIn);

            var center = new Vector2(.5f, .5f);
            var overlay = SocialRect(lobbyCanvas.transform, "gift-inbox-popup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            m_GiftInboxModal = overlay.gameObject;
            SocialImage(overlay, new Color(0f, 0f, 0f, .68f));
            var panel = SocialRect(overlay, "gift-inbox-panel", center, center, new Vector2(-300f, -260f), new Vector2(300f, 260f));
            SocialImage(panel, SaveDialogBg);
            var title = SocialText(panel, "gift-inbox-title", 24f);
            title.text = "QUÀ ĐÃ NHẬN";
            PlaceTop(title.rectTransform, 24, 16, 400, 40);
            SocialButton(panel, "gift-inbox-close", "ĐÓNG", 486, 14, 90, () => m_GiftInboxModal.SetActive(false));

            var scroll = SocialRect(panel, "gift-inbox-scroll", Vector2.zero, Vector2.one, new Vector2(24, 76), new Vector2(-24, -70));
            SocialImage(scroll, new Color(.028f, .041f, .06f));
            m_GiftInboxScroll = scroll.gameObject.AddComponent<ScrollRect>();
            scroll.gameObject.AddComponent<RectMask2D>();
            var content = SocialRect(scroll, "gift-inbox-rows", new Vector2(0f, 1f), Vector2.one, Vector2.zero, Vector2.zero);
            content.pivot = new Vector2(0f, 1f);
            m_GiftInboxScroll.viewport = scroll;
            m_GiftInboxScroll.content = content;
            m_GiftInboxScroll.horizontal = false;
            m_GiftInboxScroll.movementType = ScrollRect.MovementType.Clamped;
            m_GiftInboxScroll.scrollSensitivity = 35f;

            m_GiftInboxStatus = SocialText(panel, "gift-inbox-status", 15f);
            m_GiftInboxStatus.color = SaveMutedText;
            PlaceTop(m_GiftInboxStatus.rectTransform, 24, 462, 380, 42);
            SocialButton(panel, "gift-inbox-store", "MỞ CỬA HÀNG", 416, 462, 160, () =>
            {
                m_GiftInboxModal.SetActive(false);
                if (m_StoreUIController != null) m_StoreUIController.OpenStore();
            });
            m_GiftInboxModal.SetActive(false);
            InvokeRepeating(nameof(PollGiftInbox), 1.5f, 15f);
        }

        private static void DrawBellIcon(Transform button)
        {
            var color = new Color(.96f, .94f, .88f);
            void Part(float x, float y, float w, float h)
            {
                var c = new Vector2(.5f, .5f);
                var rect = SocialRect(button, "bell-part", c, c, new Vector2(x - w / 2, y - h / 2), new Vector2(x + w / 2, y + h / 2));
                SocialImage(rect, color).raycastTarget = false;
            }
            Part(0, 10, 4, 3);    // móc treo
            Part(0, 6, 10, 4);    // vai chuông
            Part(0, 0, 14, 9);    // thân chuông
            Part(0, -6, 20, 3);   // vành chuông
            Part(0, -10, 5, 3);   // quả lắc
        }

        private async void PollGiftInbox()
        {
            if (m_GiftBell == null) return;
            bool loggedIn = ApiClient.IsLoggedIn;
            if (m_GiftBell.gameObject.activeSelf != loggedIn) m_GiftBell.gameObject.SetActive(loggedIn);
            if (!loggedIn || m_GiftInboxPolling || m_GoingHome) return;
            m_GiftInboxPolling = true;
            try
            {
                var json = await ApiClient.GetAsync("/store/gifts");
                if (!this || !isActiveAndEnabled) return;
                ApplyGiftInbox(JsonUtility.FromJson<GiftInbox>(json));
            }
            catch (Exception ex) { Debug.LogWarning($"[LobbyGift] Inbox refresh failed: {ex.Message}"); }
            finally { m_GiftInboxPolling = false; }
        }

        private void ApplyGiftInbox(GiftInbox inbox)
        {
            if (inbox == null) return;
            var fresh = new List<ReceivedGift>();
            foreach (var gift in inbox.gifts ?? Array.Empty<ReceivedGift>())
                if (m_GiftsSeen.Add(gift.id) && !gift.read) fresh.Add(gift);

            // Lần tải đầu chỉ báo tổng số; về sau báo từng món mới đến.
            if (!m_GiftInboxLoaded && inbox.unread > 0)
                ShowToast($"Bạn có {inbox.unread} món quà mới!");
            else if (m_GiftInboxLoaded && fresh.Count == 1)
                ShowToast($"{fresh[0].from?.name} đã tặng bạn {fresh[0].skinName}!");
            else if (m_GiftInboxLoaded && fresh.Count > 1)
                ShowToast($"Bạn có {fresh.Count} món quà mới!");
            m_GiftInboxLoaded = true;

            bool wasEmpty = m_GiftInbox == null;
            m_GiftInbox = inbox;
            UpdateGiftBadge();
            if (!m_GiftInboxModal.activeSelf) return;
            MarkGiftsRead();
            // Chỉ vẽ lại khi có quà mới để danh sách đang xem không bị nhảy về đầu.
            if (wasEmpty || fresh.Count > 0) RenderGiftInbox();
        }

        private void UpdateGiftBadge()
        {
            int unread = m_GiftInbox?.unread ?? 0;
            m_GiftBadge.SetActive(unread > 0);
            m_GiftBadgeText.text = unread > 9 ? "9+" : unread.ToString();
        }

        private void OpenGiftInbox()
        {
            UISoundManager.PlayClick();
            if (!ApiClient.IsLoggedIn)
            {
                ShowToast("Hãy đăng nhập để xem quà.");
                return;
            }
            m_GiftInboxModal.transform.SetAsLastSibling();
            m_GiftInboxModal.SetActive(true);
            RenderGiftInbox();
            MarkGiftsRead();
            PollGiftInbox();
        }

        private async void MarkGiftsRead()
        {
            if ((m_GiftInbox?.unread ?? 0) == 0) return;
            // Giữ nhãn MỚI trên danh sách đang mở, chỉ tắt huy hiệu trên chuông.
            m_GiftInbox.unread = 0;
            UpdateGiftBadge();
            try { await ApiClient.PostAsync("/store/gifts/read", "{}"); }
            catch (Exception ex) { Debug.LogWarning($"[LobbyGift] Mark read failed: {ex.Message}"); }
        }

        private void RenderGiftInbox()
        {
            ClearScroll(m_GiftInboxScroll);
            float y = 8;
            var gifts = m_GiftInbox?.gifts ?? Array.Empty<ReceivedGift>();
            m_GiftInboxStatus.text = m_GiftInbox == null ? "Đang tải…" : gifts.Length == 0 ? "Bạn chưa nhận được quà nào." : "Quà đã được thêm vào kho đồ.";
            foreach (var gift in gifts)
            {
                const float height = 60f;
                var row = SocialRect(m_GiftInboxScroll.content, "gift-inbox-row", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                PlaceTop(row, 8, y, 536, height);
                SocialImage(row, new Color(.075f, .10f, .143f));
                var label = SocialText(row, "gift-inbox-text", 16f);
                PlaceTop(label.rectTransform, 12, 6, 440, 26);
                label.text = $"{gift.from?.name} tặng bạn {gift.skinName}";
                var when = SocialText(row, "gift-inbox-when", 13.5f);
                when.color = OfflineColor;
                PlaceTop(when.rectTransform, 12, 33, 300, 22);
                when.text = AgoText(gift.minutesAgo);
                if (!gift.read)
                {
                    var tag = SocialText(row, "gift-inbox-new", 14f);
                    tag.color = new Color(.95f, .82f, .42f);
                    tag.fontStyle = FontStyles.Bold;
                    tag.alignment = TextAlignmentOptions.MidlineRight;
                    PlaceTop(tag.rectTransform, 456, 17, 68, 26);
                    tag.text = "MỚI";
                }
                y += height + 6;
            }
            m_GiftInboxScroll.content.sizeDelta = new Vector2(0, y);
            Canvas.ForceUpdateCanvases();
            m_GiftInboxScroll.verticalNormalizedPosition = 1f;
        }

        private static string AgoText(int minutes)
        {
            if (minutes < 1) return "Vừa xong";
            if (minutes < 60) return $"{minutes} phút trước";
            if (minutes < 24 * 60) return $"{minutes / 60} giờ trước";
            return $"{minutes / (24 * 60)} ngày trước";
        }
    }
}
