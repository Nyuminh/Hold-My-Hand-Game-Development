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

            var creditsObject = new GameObject("Final Credits", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            creditsObject.transform.SetParent(transform, false);
            var cr = creditsObject.GetComponent<RectTransform>();
            cr.anchorMin = new Vector2(.2f, .18f); cr.anchorMax = new Vector2(.8f, .82f);
            cr.offsetMin = cr.offsetMax = Vector2.zero;
            creditsObject.GetComponent<Image>().color = new Color(.01f, .015f, .035f, .9f);
            credits = creditsObject.GetComponent<CanvasGroup>();
            credits.alpha = 0; credits.interactable = credits.blocksRaycasts = false;

            var title = Label("Title", creditsObject.transform, 48, TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            title.text = "HOLD MY HAND · NẮM TAY CHA";
            Anchor(title.rectTransform, .62f, .9f);
            var body = Label("Message", creditsObject.transform, 28, TextAnchor.MiddleCenter);
            body.text = "Cảm ơn hai cha con đã nắm tay nhau đi đến cuối hành trình.";
            Anchor(body.rectTransform, .36f, .64f);
            lobbyButton = MakeButton("Quay về Lobby", creditsObject.transform, new Vector2(.28f, .12f), new Vector2(.49f, .28f));
            replayButton = MakeButton("Xem lại ký ức", creditsObject.transform, new Vector2(.51f, .12f), new Vector2(.72f, .28f));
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
            credits.alpha = Mathf.Clamp01(alpha);
            credits.interactable = credits.blocksRaycasts = interactive;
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

        static Button MakeButton(string caption, Transform parent, Vector2 min, Vector2 max)
        {
            var go = new GameObject(caption, typeof(RectTransform), typeof(Image), typeof(Button)); go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>(); rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = new Color(.18f, .25f, .4f, .96f);
            var label = Label("Label", go.transform, 23, TextAnchor.MiddleCenter); label.text = caption;
            label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            return go.GetComponent<Button>();
        }

        void OnDestroy()
        {
            if (eyelidMaterial != null) Destroy(eyelidMaterial);
        }
    }
}
