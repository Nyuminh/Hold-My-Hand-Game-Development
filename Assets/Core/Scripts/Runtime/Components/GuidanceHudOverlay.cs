using System.Collections.Generic;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Draws the player guidance layer on top of every gameplay scene:
    ///  • a banner at the top of the screen with the current objective ("Chạy trốn khỏi quái đá theo đường mòn"),
    ///  • key prompts floating in the world right where they apply ("Bấm [E] để nâng cây gỗ").
    /// Content comes from <see cref="GameplayHudRouter.SetObjective"/> and <see cref="GameplayHudRouter.SetWorldPrompt"/>.
    /// </summary>
    public sealed class GuidanceHudOverlay : MonoBehaviour
    {
        const int MaxWorldPrompts = 3;
        const float ObjectiveFlashSeconds = 1.2f;

        static readonly Color PanelColor = new Color(0.04f, 0.05f, 0.07f, 0.84f);
        static readonly Color AccentColor = new Color(1f, 0.78f, 0.25f, 1f);
        static readonly Color KeyCapColor = new Color(0.97f, 0.97f, 0.97f, 1f);
        static readonly Color KeyTextColor = new Color(0.06f, 0.07f, 0.09f, 1f);

        readonly List<GameplayHudRouter.WorldPromptSnapshot> prompts = new List<GameplayHudRouter.WorldPromptSnapshot>(8);
        readonly List<Rect> placed = new List<Rect>(MaxWorldPrompts);

        GUIStyle objectiveHeader, objectiveText, promptText, keyText;
        int stylesForHeight = -1;
        string lastObjective;
        float objectiveChangedAt = -10f;

        public static float ObjectiveBannerBottomScreenPx { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            ObjectiveBannerBottomScreenPx = 0f;
            var overlay = new GameObject("Guidance HUD").AddComponent<GuidanceHudOverlay>();
            DontDestroyOnLoad(overlay.gameObject);
        }

        static bool CanDraw(out CoreHUD hud)
        {
            hud = CoreHUD.LocalInstance;
            if (hud == null || !hud.IsAlertBannerEnabled || hud.IsOverlaySuppressed) return false;
            if (StoryImagePopup.IsShowing || CampaignStoryCutscene.BlocksGameplay) return false;
            return true;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!CanDraw(out var hud))
            {
                ObjectiveBannerBottomScreenPx = 0f;
                return;
            }
            GUI.depth = -900;
            EnsureStyles();

            if (hud.IsUnifiedQuestCardEnabled) DrawObjective();
            else ObjectiveBannerBottomScreenPx = 0f;
            DrawWorldPrompts();
        }

        float Scale => Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);

        void EnsureStyles()
        {
            if (stylesForHeight == Screen.height && objectiveText != null) return;
            stylesForHeight = Screen.height;
            float s = Scale;
            objectiveHeader = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(14 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter,
                normal = { textColor = AccentColor }, wordWrap = false, clipping = TextClipping.Overflow
            };
            objectiveText = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(24 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter,
                normal = { textColor = Color.white }, wordWrap = true
            };
            promptText = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(19 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Color.white }, wordWrap = false, clipping = TextClipping.Overflow
            };
            keyText = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(19 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter,
                normal = { textColor = KeyTextColor }, wordWrap = false, clipping = TextClipping.Overflow
            };
        }

        // ── Objective banner ───────────────────────────────────────────────

        void DrawObjective()
        {
            string objective = GameplayHudRouter.GetObjective();
            if (string.IsNullOrEmpty(objective))
            {
                lastObjective = null;
                ObjectiveBannerBottomScreenPx = 0f;
                return;
            }
            if (objective != lastObjective)
            {
                lastObjective = objective;
                objectiveChangedAt = Time.unscaledTime;
            }

            float s = Scale;
            // Objective banner stays anchored at top-center; CoreHUD places any red alert banner directly below it.
            float top = 16f * s;
            float maxWidth = Mathf.Min(720f * s, Screen.width - 2f * 350f * s); // keep clear of the top-right quest card
            maxWidth = Mathf.Max(maxWidth, 320f * s);

            var content = new GUIContent(objective);
            float textWidth = Mathf.Min(objectiveText.CalcSize(content).x, maxWidth - 48f * s);
            float textHeight = objectiveText.CalcHeight(content, textWidth);
            string header = GameLocalization.IsEnglish ? "OBJECTIVE" : "NHIỆM VỤ";
            float headerHeight = objectiveHeader.CalcHeight(new GUIContent(header), textWidth);
            float width = Mathf.Max(textWidth + 48f * s, 300f * s);
            float height = headerHeight + textHeight + 20f * s;

            float age = Time.unscaledTime - objectiveChangedAt;
            float appear = Mathf.Clamp01(age / 0.25f);
            float flash = age < ObjectiveFlashSeconds ? 1f - age / ObjectiveFlashSeconds : 0f;

            var rect = new Rect((Screen.width - width) * 0.5f, top - (1f - appear) * 12f * s, width, height);
            ObjectiveBannerBottomScreenPx = top + height;
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, appear);
            Fill(rect, PanelColor);
            Fill(new Rect(rect.x, rect.y, rect.width, 3f * s), AccentColor);
            if (flash > 0f) Fill(rect, new Color(AccentColor.r, AccentColor.g, AccentColor.b, 0.22f * flash));

            GUI.Label(new Rect(rect.x, rect.y + 8f * s, rect.width, headerHeight), header, objectiveHeader);
            GUI.Label(new Rect(rect.x + 24f * s, rect.y + 8f * s + headerHeight, textWidth + 0.5f, textHeight), content, objectiveText);
            GUI.color = old;
        }

        // ── World prompts ──────────────────────────────────────────────────

        void DrawWorldPrompts()
        {
            GameplayHudRouter.GetWorldPrompts(prompts);
            if (prompts.Count == 0) return;
            var cam = Camera.main;
            if (cam == null) return;

            placed.Clear();
            int drawn = 0;
            float s = Scale;
            for (int i = 0; i < prompts.Count && drawn < MaxWorldPrompts; i++)
            {
                var p = prompts[i];
                Vector3 screen = cam.WorldToScreenPoint(p.worldPosition);
                if (screen.z <= 0.1f) continue;

                string sentence = Sentence(p);
                var keyContent = new GUIContent(p.key);
                var textContent = new GUIContent(sentence);
                float keySize = Mathf.Max(34f * s, keyText.CalcSize(keyContent).x + 16f * s);
                Vector2 textSize = promptText.CalcSize(textContent);
                float pad = 10f * s;
                float height = 44f * s;
                float width = pad + keySize + pad + textSize.x + pad * 1.4f;

                float x = Mathf.Clamp(screen.x - width * 0.5f, 8f * s, Screen.width - width - 8f * s);
                float y = Mathf.Clamp(Screen.height - screen.y - height, 8f * s, Screen.height - height - 120f * s);
                var rect = new Rect(x, y, width, height);
                for (int guard = 0; guard < MaxWorldPrompts && Overlaps(rect); guard++) rect.y -= height + 6f * s;
                placed.Add(rect);
                drawn++;

                float alpha = p.ready ? 1f : 0.6f;
                float pulse = p.ready ? 1f + 0.06f * Mathf.Sin(Time.unscaledTime * 6f) : 1f;
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                Fill(rect, PanelColor);
                Fill(new Rect(rect.x, rect.y, 3f * s, rect.height), p.ready ? AccentColor : new Color(0.7f, 0.7f, 0.7f, 1f));

                float capH = 32f * s * pulse, capW = keySize * pulse;
                var cap = new Rect(rect.x + pad + (keySize - capW) * 0.5f, rect.y + (height - capH) * 0.5f, capW, capH);
                Fill(cap, p.ready ? KeyCapColor : new Color(0.75f, 0.75f, 0.75f, 1f));
                Fill(new Rect(cap.x, cap.yMax - 3f * s, cap.width, 3f * s), new Color(0f, 0f, 0f, 0.35f));
                GUI.Label(cap, keyContent, keyText);

                GUI.Label(new Rect(rect.x + pad + keySize + pad, rect.y, textSize.x + pad, height), textContent, promptText);
                GUI.color = old;
            }
        }

        static string Sentence(GameplayHudRouter.WorldPromptSnapshot p)
        {
            string action = GameLocalization.Tr(p.action);
            if (GameLocalization.IsEnglish)
            {
                string who = p.role == "Ba" ? "Dad: " : p.role == "Con" ? "Child: " : string.Empty;
                return who + (p.hold ? "Hold " : "Press ") + p.key + " to " + action;
            }
            return (string.IsNullOrEmpty(p.role) ? string.Empty : p.role + ": ") + (p.hold ? "Giữ " : "Bấm ") + p.key + " để " + action;
        }

        bool Overlaps(Rect rect)
        {
            for (int i = 0; i < placed.Count; i++) if (placed[i].Overlaps(rect)) return true;
            return false;
        }

        static void Fill(Rect rect, Color color)
        {
            var old = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, color.a * old.a);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
