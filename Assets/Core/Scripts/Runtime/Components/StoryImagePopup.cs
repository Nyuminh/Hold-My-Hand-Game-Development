using System;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Local full-screen story image(s) from Resources/&lt;folder&gt; for a fixed time. "Tiếp tục" closes it at once.
    /// The local player is frozen while it is on screen. Each machine shows and closes its own copy.
    /// </summary>
    public sealed class StoryImagePopup : MonoBehaviour
    {
        const float FadeSeconds = 0.35f;

        Texture2D[] images;
        float secondsPerImage;
        int index;
        float shownAt;
        Action onClosed;
        CorePlayerManager lockedPlayer;
        CursorLockMode previousLock;
        bool previousVisible;
        GUIStyle buttonStyle, textStyle;

        public static bool IsShowing { get; private set; }

        /// <summary>Shows the images in name order, <paramref name="secondsPerImage"/> each. Returns false if there are none.</summary>
        public static bool Show(string resourcesFolder, float secondsPerImage, Action onClosed = null)
        {
            var images = Resources.LoadAll<Texture2D>(resourcesFolder)
                .OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (images.Length == 0)
            {
                Debug.LogWarning($"[StoryImagePopup] No images found in Resources/{resourcesFolder}.");
                onClosed?.Invoke();
                return false;
            }
            var popup = new GameObject("Story Image Popup").AddComponent<StoryImagePopup>();
            popup.images = images;
            popup.secondsPerImage = Mathf.Max(0.5f, secondsPerImage);
            popup.onClosed = onClosed;
            popup.shownAt = Time.unscaledTime;
            popup.previousLock = Cursor.lockState;
            popup.previousVisible = Cursor.visible;
            IsShowing = true;
            return true;
        }

        void Update()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            FreezeLocalPlayer();
            if (Time.unscaledTime - shownAt < secondsPerImage) return;
            if (index + 1 < images.Length) { index++; shownAt = Time.unscaledTime; }
            else Close();
        }

        void FreezeLocalPlayer()
        {
            if (lockedPlayer == null)
            {
                var nm = NetworkManager.Singleton;
                var obj = nm != null && nm.LocalClient != null ? nm.LocalClient.PlayerObject : null;
                lockedPlayer = obj != null ? obj.GetComponent<CorePlayerManager>() : null;
                if (lockedPlayer == null) return;
            }
            if (lockedPlayer.CoreInput != null && lockedPlayer.CoreInput.enabled)
            {
                lockedPlayer.CoreInput.enabled = false;
                lockedPlayer.SetMovementInputEnabled(false);
            }
        }

        void Close()
        {
            if (!enabled) return;
            enabled = false;
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            IsShowing = false;
            if (lockedPlayer != null && lockedPlayer.PlayerState != null && lockedPlayer.PlayerState.IsActive)
            {
                if (lockedPlayer.CoreInput != null) lockedPlayer.CoreInput.enabled = true;
                lockedPlayer.SetMovementInputEnabled(true);
            }
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
            var callback = onClosed;
            onClosed = null;
            callback?.Invoke();
        }

        void OnGUI()
        {
            if (!enabled || images == null) return;
            GUI.depth = -1000;
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            var previous = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
            GUI.color = new Color(1, 1, 1, Mathf.Clamp01((Time.unscaledTime - shownAt) / FadeSeconds));
            GUI.DrawTexture(screen, images[index], ScaleMode.ScaleAndCrop);
            GUI.color = previous;

            int size = Mathf.Max(16, Screen.height / 32);
            if (buttonStyle == null || buttonStyle.fontSize != Mathf.RoundToInt(size * 0.55f))
            {
                buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(size * 0.55f), fontStyle = FontStyle.Bold };
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * 0.5f), alignment = TextAnchor.MiddleRight };
                textStyle.normal.textColor = new Color(1, 1, 1, 0.85f);
            }
            float h = Mathf.Max(30, Screen.height * 0.042f), w = h * 3.2f, margin = h * 0.6f;
            var button = new Rect(Screen.width - w - margin, Screen.height - h - margin, w, h);
            float left = (images.Length - index - 1) * secondsPerImage + secondsPerImage - (Time.unscaledTime - shownAt);
            GUI.Label(new Rect(button.x - w * 1.6f - margin * 0.5f, button.y, w * 1.6f, h), GameLocalization.Tr($"Tự đóng sau {Mathf.CeilToInt(Mathf.Max(0, left))}s"), textStyle);
            if (GUI.Button(button, GameLocalization.Tr("Tiếp tục  »"), buttonStyle)) Close();

            var e = Event.current;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Space || e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
            {
                Close();
                e.Use();
            }
        }
    }
}
