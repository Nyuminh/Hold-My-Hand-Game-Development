using System;
using UnityEngine;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>Runtime-built ending UI. The two-panel eyelid remains available if the shader is stripped.</summary>
    public sealed class EndingTransitionOverlay : MonoBehaviour
    {
        Canvas canvas;
        Image whiteFlash, eyelid;
        RectTransform topLid, bottomLid;
        Material eyelidMaterial;
        Text subtitle, skipHint;
        Image creditsFrame;
        CanvasGroup credits;
        Button lobbyButton, replayButton;

        public static EndingTransitionOverlay Create(Transform parent)
        {
            var root = new GameObject("Ending Transition Overlay", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(parent, false);
            var overlay = root.AddComponent<EndingTransitionOverlay>();
            overlay.Build();
            return overlay;
        }

        void Build()
        {
            canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            whiteFlash = FullImage("White Flash", Color.white, transform);
            whiteFlash.raycastTarget = false;
            SetWhite(0);

            var shader = Shader.Find("UI/HMH/EyelidTransition");
            if (shader != null)
            {
                eyelid = FullImage("Curved Eyelids", Color.white, transform);
                eyelid.raycastTarget = false;
                eyelidMaterial = new Material(shader) { name = "Ending Eyelid (Runtime)" };
                eyelid.material = eyelidMaterial;
            }
            else
            {
                topLid = Panel("Top Eyelid", transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(.5f, 1));
                bottomLid = Panel("Bottom Eyelid", transform, Vector2.zero, new Vector2(1, 0), new Vector2(.5f, 0));
                Debug.LogWarning("[Level3 Ending] Eyelid shader unavailable; using panel fallback.");
            }
            SetEyes(1);

            subtitle = Label("Memory Subtitle", transform, 34, TextAnchor.MiddleCenter);
            var sr = subtitle.rectTransform;
            sr.anchorMin = new Vector2(.12f, .05f); sr.anchorMax = new Vector2(.88f, .17f);
            sr.offsetMin = sr.offsetMax = Vector2.zero;
            subtitle.color = new Color(.9f, .94f, 1f, 0);

            skipHint = Label("Skip Hint", transform, 21, TextAnchor.MiddleRight);
            var hr = skipHint.rectTransform;
            hr.anchorMin = new Vector2(.65f, 0); hr.anchorMax = new Vector2(.98f, .07f);
            hr.offsetMin = hr.offsetMax = Vector2.zero;
            skipHint.text = "Bỏ qua  [Space / ESC]";
            skipHint.color = new Color(1, 1, 1, 0);

            creditsFrame = FullImage("Final Credits Frame", new Color(.33f, .25f, .09f, 0f), transform);
            creditsFrame.raycastTarget = false;
            var frameRect = creditsFrame.rectTransform;
            frameRect.anchorMin = new Vector2(.205f, .145f); frameRect.anchorMax = new Vector2(.795f, .855f);
            frameRect.offsetMin = frameRect.offsetMax = Vector2.zero;

            var creditsObject = new GameObject("Final Credits", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            creditsObject.transform.SetParent(transform, false);
            var cr = creditsObject.GetComponent<RectTransform>();
            cr.anchorMin = new Vector2(.21f, .15f); cr.anchorMax = new Vector2(.79f, .85f);
            cr.offsetMin = cr.offsetMax = Vector2.zero;
            creditsObject.GetComponent<Image>().color = new Color(.012f, .02f, .04f, .97f);
            credits = creditsObject.GetComponent<CanvasGroup>();
            credits.alpha = 0; credits.interactable = credits.blocksRaycasts = false;

            var accent = FullImage("Golden Accent", new Color(.95f, .72f, .25f, 1f), creditsObject.transform);
            accent.raycastTarget = false;
            var accentRect = accent.rectTransform;
            accentRect.anchorMin = new Vector2(.39f, .91f); accentRect.anchorMax = new Vector2(.61f, .916f);
            accentRect.offsetMin = accentRect.offsetMax = Vector2.zero;

            var chapter = Label("Completion", creditsObject.transform, 17, TextAnchor.MiddleCenter);
            chapter.text = "HÀNH TRÌNH ĐÃ HOÀN THÀNH";
            chapter.color = new Color(.95f, .75f, .34f);
            chapter.fontStyle = FontStyle.Bold;
            Anchor(chapter.rectTransform, .80f, .9f);

            var title = Label("Title", creditsObject.transform, 38, TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            title.text = "CẢM ƠN BẠN ĐÃ ĐỒNG HÀNH";
            Anchor(title.rectTransform, .66f, .81f);

            var body = Label("Journey Message", creditsObject.transform, 24, TextAnchor.MiddleCenter);
            body.text = "Ba và Con đã đi đến cuối hành trình —\nkhông phải vì con đường dễ dàng,\nmà vì họ chưa từng buông tay nhau.";
            body.lineSpacing = 1.15f;
            body.color = new Color(.9f, .93f, .98f);
            Anchor(body.rectTransform, .40f, .66f);

            var message = Label("Player Message", creditsObject.transform, 19, TextAnchor.MiddleCenter);
            message.text = "Hy vọng câu chuyện nhỏ này sẽ nhắc chúng ta:\ndù đi xa đến đâu, vẫn luôn có một bàn tay chờ mình nắm lấy.";
            message.lineSpacing = 1.12f;
            message.fontStyle = FontStyle.Italic;
            message.color = new Color(.72f, .79f, .89f);
            Anchor(message.rectTransform, .25f, .42f);

            lobbyButton = MakeButton("Quay về Lobby", creditsObject.transform, new Vector2(.25f, .08f), new Vector2(.49f, .2f), false);
            replayButton = MakeButton("Xem lại ký ức", creditsObject.transform, new Vector2(.51f, .08f), new Vector2(.75f, .2f), true);
        }

        public void Bind(Action lobby, Action replay)
        {
            lobbyButton.onClick.RemoveAllListeners(); replayButton.onClick.RemoveAllListeners();
            lobbyButton.onClick.AddListener(() => lobby());
            replayButton.onClick.AddListener(() => replay());
        }

        public void SetWhite(float alpha)
        {
            var color = whiteFlash.color; color.a = Mathf.Clamp01(alpha); whiteFlash.color = color;
        }

        public void SetEyes(float openAmount)
        {
            openAmount = Mathf.Clamp01(openAmount);
            if (eyelidMaterial != null) eyelidMaterial.SetFloat("_OpenAmount", openAmount);
            if (topLid == null) return;
            float closed = (1f - openAmount) * .52f;
            topLid.anchorMin = new Vector2(0, 1f - closed); topLid.anchorMax = Vector2.one;
            bottomLid.anchorMin = Vector2.zero; bottomLid.anchorMax = new Vector2(1, closed);
        }

        public void SetSubtitle(string text, float alpha)
        {
            subtitle.text = text ?? string.Empty;
            var color = subtitle.color; color.a = Mathf.Clamp01(alpha); subtitle.color = color;
        }

        public void SetSkipVisible(bool visible)
        {
            var color = skipHint.color; color.a = visible ? .72f : 0; skipHint.color = color;
        }

        public void ShowCredits(bool visible)
        {
            SetCredits(visible ? 1 : 0, visible);
            SetSkipVisible(false);
        }

        public void SetCredits(float alpha, bool interactive)
        {
            alpha = Mathf.Clamp01(alpha);
            credits.alpha = alpha;
            credits.interactable = credits.blocksRaycasts = interactive;
            if (creditsFrame != null)
            {
                var color = creditsFrame.color; color.a = .9f * alpha; creditsFrame.color = color;
            }
        }

        static Image FullImage(string name, Color color, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>(); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>(); image.color = color; return image;
        }

        static RectTransform Panel(string name, Transform parent, Vector2 min, Vector2 max, Vector2 pivot)
        {
            var image = FullImage(name, Color.black, parent); var rect = image.rectTransform;
            rect.anchorMin = min; rect.anchorMax = max; rect.pivot = pivot; return rect;
        }

        static Text Label(string name, Transform parent, int size, TextAnchor alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size; text.alignment = alignment; text.color = Color.white; text.raycastTarget = false;
            return text;
        }

        static void Anchor(RectTransform rect, float minY, float maxY)
        {
            rect.anchorMin = new Vector2(.08f, minY); rect.anchorMax = new Vector2(.92f, maxY);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        static Button MakeButton(string caption, Transform parent, Vector2 min, Vector2 max, bool primary)
        {
            var go = new GameObject(caption, typeof(RectTransform), typeof(Image), typeof(Button)); go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>(); rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.color = primary ? new Color(.78f, .52f, .16f, .98f) : new Color(.12f, .18f, .29f, .98f);
            var button = go.GetComponent<Button>();
            var colors = button.colors;
            colors.highlightedColor = primary ? new Color(1f, .78f, .36f) : new Color(.22f, .32f, .48f);
            colors.pressedColor = primary ? new Color(.68f, .4f, .1f) : new Color(.08f, .13f, .22f);
            button.colors = colors;
            var label = Label("Label", go.transform, 20, TextAnchor.MiddleCenter); label.text = caption;
            label.fontStyle = FontStyle.Bold;
            label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            return button;
        }

        void OnDestroy()
        {
            if (eyelidMaterial != null) Destroy(eyelidMaterial);
        }
    }
}
