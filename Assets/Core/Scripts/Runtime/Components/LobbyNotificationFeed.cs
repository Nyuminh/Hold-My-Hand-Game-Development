using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    public enum LobbyNoticeKind { Info, Join, Leave, Ready, Unready, Warning }

    /// <summary>
    /// Thông báo sự kiện trong phòng chờ (người vào/rời, sẵn sàng, đổi vai...), xếp chồng tối đa vài dòng,
    /// mỗi dòng tự mờ dần. Mỗi loại thông báo có màu viền và âm thanh riêng.
    /// Tách khỏi toast trung tâm (dùng cho tiến trình thao tác) để hai loại không đè lên nhau.
    /// </summary>
    public class LobbyNotificationFeed : MonoBehaviour
    {
        private const int MaxVisible = 4;
        private const float Lifetime = 4.5f;
        private const float FadeTime = 0.5f;
        private const float RowHeight = 40f;
        private const float RowSpacing = 6f;
        private const float Width = 420f;

        private class Row
        {
            public RectTransform rect;
            public CanvasGroup group;
            public float bornAt;
        }

        private readonly List<Row> m_Rows = new List<Row>();
        private TMP_FontAsset m_Font;

        public static LobbyNotificationFeed Create(Transform canvas, TMP_FontAsset font, Vector2 topCenterOffset)
        {
            var go = new GameObject("lobby-notification-feed", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(canvas, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = topCenterOffset;
            rect.sizeDelta = new Vector2(Width, MaxVisible * (RowHeight + RowSpacing));
            var feed = go.AddComponent<LobbyNotificationFeed>();
            feed.m_Font = font;
            return feed;
        }

        public void Push(string message, LobbyNoticeKind kind, bool playSound = true)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            if (playSound) PlaySound(kind);

            while (m_Rows.Count >= MaxVisible)
            {
                Destroy(m_Rows[0].rect.gameObject);
                m_Rows.RemoveAt(0);
            }

            var go = new GameObject("notice", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            var rect = (RectTransform)go.transform;
            rect.SetParent(transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(Width, RowHeight);
            var bg = go.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.08f, 0.9f);
            bg.raycastTarget = false;

            var accent = new GameObject("accent", typeof(RectTransform), typeof(Image));
            var accentRect = (RectTransform)accent.transform;
            accentRect.SetParent(rect, false);
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.sizeDelta = new Vector2(5f, 0f);
            var accentImage = accent.GetComponent<Image>();
            accentImage.color = AccentColor(kind);
            accentImage.raycastTarget = false;

            var textGo = new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)textGo.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(16f, 2f);
            textRect.offsetMax = new Vector2(-10f, -2f);
            var label = textGo.GetComponent<TextMeshProUGUI>();
            if (m_Font != null) label.font = m_Font;
            label.text = message;
            label.richText = true;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = 17f;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.raycastTarget = false;

            m_Rows.Add(new Row { rect = rect, group = go.GetComponent<CanvasGroup>(), bornAt = Time.unscaledTime });
            transform.SetAsLastSibling();
            Layout();
        }

        public void Clear()
        {
            foreach (var row in m_Rows) if (row.rect != null) Destroy(row.rect.gameObject);
            m_Rows.Clear();
        }

        private void Update()
        {
            bool removed = false;
            for (int i = m_Rows.Count - 1; i >= 0; i--)
            {
                var row = m_Rows[i];
                float age = Time.unscaledTime - row.bornAt;
                if (row.rect == null || age >= Lifetime)
                {
                    if (row.rect != null) Destroy(row.rect.gameObject);
                    m_Rows.RemoveAt(i);
                    removed = true;
                    continue;
                }
                // Hiện dần 0.15s đầu, mờ dần FadeTime cuối.
                float fadeIn = Mathf.Clamp01(age / 0.15f);
                float fadeOut = Mathf.Clamp01((Lifetime - age) / FadeTime);
                row.group.alpha = Mathf.Min(fadeIn, fadeOut);
            }
            if (removed) Layout();
        }

        private void Layout()
        {
            // Thông báo mới nhất nằm trên cùng.
            for (int i = 0; i < m_Rows.Count; i++)
            {
                int slot = m_Rows.Count - 1 - i;
                m_Rows[i].rect.anchoredPosition = new Vector2(0f, -slot * (RowHeight + RowSpacing));
            }
        }

        private static Color AccentColor(LobbyNoticeKind kind)
        {
            switch (kind)
            {
                case LobbyNoticeKind.Join: return new Color(0.35f, 0.85f, 1f);
                case LobbyNoticeKind.Leave: return new Color(1f, 0.55f, 0.35f);
                case LobbyNoticeKind.Ready: return new Color(0.3f, 1f, 0.5f);
                case LobbyNoticeKind.Unready: return new Color(1f, 0.8f, 0.4f);
                case LobbyNoticeKind.Warning: return new Color(1f, 0.4f, 0.4f);
                default: return new Color(0.9f, 0.66f, 0.16f);
            }
        }

        private static void PlaySound(LobbyNoticeKind kind)
        {
            switch (kind)
            {
                case LobbyNoticeKind.Join: UISoundManager.PlayPlayerJoined(); break;
                case LobbyNoticeKind.Leave: UISoundManager.PlayPlayerLeft(); break;
                case LobbyNoticeKind.Ready: UISoundManager.PlayReady(); break;
                case LobbyNoticeKind.Unready: UISoundManager.PlayUnready(); break;
                case LobbyNoticeKind.Warning: UISoundManager.PlayError(); break;
                default: UISoundManager.PlayNotify(); break;
            }
        }
    }
}
