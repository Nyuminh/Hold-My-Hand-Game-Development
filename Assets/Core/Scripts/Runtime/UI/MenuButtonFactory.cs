using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Dựng nút uGUI lúc runtime cùng tông với các nút trong Lobby canvas
    /// (nút phụ: nền đen xanh trong mờ + vạch vàng; nút chính: nền vàng, chữ tối),
    /// để thêm nút mà không phải sửa file scene.
    /// </summary>
    public static class MenuButtonFactory
    {
        // Lấy đúng màu của các nút lobby trong scene (join-room-button / create-room-button).
        public static readonly Color SecondaryColor = new Color(0.039f, 0.047f, 0.071f, 0.9f);
        public static readonly Color PrimaryColor = new Color(0.902f, 0.667f, 0.157f, 1f);
        private static readonly Color SecondaryText = new Color(0.94f, 0.94f, 0.96f, 1f);
        private static readonly Color PrimaryText = new Color(0.08f, 0.06f, 0.02f, 1f);
        private const float AccentWidth = 4f;

        /// <summary>
        /// Tạo nút neo theo <paramref name="anchor"/> (vd. (1,1) = góc trên phải) với pivot trùng anchor.
        /// Nếu canvas đã có object cùng tên (vd. scene reload) thì dùng lại.
        /// </summary>
        public static Button CreateAnchored(Transform parent, string name, string label, Vector2 size, Vector2 anchor,
            Vector2 anchoredPosition, bool primary = false)
        {
            var existing = parent.Find(name);
            if (existing != null && existing.TryGetComponent<Button>(out var existingButton))
                return existingButton;

            var root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.sizeDelta = size;
            rect.anchoredPosition = anchoredPosition;

            var background = root.GetComponent<Image>();
            background.color = primary ? PrimaryColor : SecondaryColor;

            float textLeft = 10f;
            if (!primary)
            {
                // Vạch vàng bên trái thay cho icon vàng của các nút lobby.
                var accent = new GameObject("accent", typeof(RectTransform), typeof(Image));
                var accentRect = (RectTransform)accent.transform;
                accentRect.SetParent(rect, false);
                accentRect.anchorMin = new Vector2(0f, 0f);
                accentRect.anchorMax = new Vector2(0f, 1f);
                accentRect.pivot = new Vector2(0f, 0.5f);
                accentRect.sizeDelta = new Vector2(AccentWidth, 0f);
                accentRect.anchoredPosition = Vector2.zero;
                var accentImage = accent.GetComponent<Image>();
                accentImage.color = PrimaryColor;
                accentImage.raycastTarget = false;
                textLeft += AccentWidth;
            }

            var text = new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)text.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(textLeft, 0f);
            textRect.offsetMax = new Vector2(-10f, 0f);
            var tmp = text.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.color = primary ? PrimaryText : SecondaryText;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 11f;
            tmp.fontSizeMax = primary ? 18f : 14f;
            tmp.raycastTarget = false;

            var button = root.GetComponent<Button>();
            button.targetGraphic = background;
            var colors = button.colors;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            colors.colorMultiplier = 1.2f;
            button.colors = colors;

            rect.SetAsLastSibling();
            return button;
        }
    }
}
