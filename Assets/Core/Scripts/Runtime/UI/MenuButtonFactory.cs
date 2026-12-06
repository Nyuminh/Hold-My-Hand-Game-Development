using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Dựng nút uGUI lúc runtime theo style chung của Lobby (nền xám đậm, viền trắng, chữ trắng),
    /// để thêm nút mà không phải sửa file scene.
    /// </summary>
    public static class MenuButtonFactory
    {
        private static readonly Color BackgroundColor = new Color(0.14f, 0.15f, 0.18f, 1f);
        private static readonly Color BorderColor = Color.white;
        private static readonly Color TextColor = Color.white;
        private const float BorderWidth = 1.5f;

        /// <summary>
        /// Tạo nút neo theo <paramref name="anchor"/> (vd. (1,1) = góc trên phải) với pivot trùng anchor.
        /// Nếu canvas đã có object cùng tên (vd. scene reload) thì dùng lại.
        /// </summary>
        public static Button CreateAnchored(Transform parent, string name, string label, Vector2 size, Vector2 anchor, Vector2 anchoredPosition)
        {
            var existing = parent.Find(name);
            if (existing != null && existing.TryGetComponent<Button>(out var existingButton))
                return existingButton;

            var border = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)border.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.sizeDelta = size;
            rect.anchoredPosition = anchoredPosition;

            var borderImage = border.GetComponent<Image>();
            borderImage.color = BorderColor;

            var fill = new GameObject("fill", typeof(RectTransform), typeof(Image));
            var fillRect = (RectTransform)fill.transform;
            fillRect.SetParent(rect, false);
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = new Vector2(BorderWidth, BorderWidth);
            fillRect.offsetMax = new Vector2(-BorderWidth, -BorderWidth);
            var fillImage = fill.GetComponent<Image>();
            fillImage.color = BackgroundColor;
            fillImage.raycastTarget = false;

            var text = new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)text.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(8f, 0f);
            textRect.offsetMax = new Vector2(-8f, 0f);
            var tmp = text.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.color = TextColor;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 12f;
            tmp.fontSizeMax = 20f;
            tmp.raycastTarget = false;

            var button = border.GetComponent<Button>();
            button.targetGraphic = fillImage;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            colors.pressedColor = new Color(0.65f, 0.65f, 0.65f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            button.colors = colors;

            rect.SetAsLastSibling();
            return button;
        }
    }
}
