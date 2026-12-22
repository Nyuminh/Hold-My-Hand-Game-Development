using System;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Bảng hướng dẫn phím điều khiển nhanh ([F1]) dành cho người mới chơi / hội đồng test trực tiếp trong trận.
    /// Chỉ hiện ở các màn chơi (Tutorial, PlayScene1/2/3/4), tự ẩn ở LoginScene / Lobby / Ending.
    /// </summary>
    public sealed class QuickControlsHelpOverlay : MonoBehaviour
    {
        private static QuickControlsHelpOverlay s_Instance;
        private bool m_ShowHelp;

        private GUIStyle m_PillStyle;
        private GUIStyle m_TitleStyle;
        private GUIStyle m_RowStyle;
        private GUIStyle m_CloseBtnStyle;
        private Texture2D m_BgTex;
        private Texture2D m_GoldTex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_Instance != null) return;
            var go = new GameObject("[QuickControlsHelpOverlay]");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<QuickControlsHelpOverlay>();
        }

        private void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            if (m_BgTex != null) Destroy(m_BgTex);
            if (m_GoldTex != null) Destroy(m_GoldTex);
        }

        private static bool IsGameplayScene()
        {
            string s = SceneManager.GetActiveScene().name;
            if (string.IsNullOrEmpty(s)) return false;
            return s.IndexOf("PlayScene", StringComparison.OrdinalIgnoreCase) >= 0
                || s.IndexOf("Tutorial", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void Update()
        {
            if (!IsGameplayScene())
            {
                m_ShowHelp = false;
                return;
            }

            bool f1 = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) f1 = true;
#else
            if (Input.GetKeyDown(KeyCode.F1)) f1 = true;
#endif
            if (f1) m_ShowHelp = !m_ShowHelp;
        }

        private void EnsureStyles()
        {
            if (m_PillStyle != null) return;
            m_BgTex = MakeTex(new Color(0.06f, 0.09f, 0.15f, 0.90f));
            m_GoldTex = MakeTex(new Color(0.90f, 0.68f, 0.18f, 0.96f));

            m_PillStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = m_BgTex, textColor = new Color(1f, 0.88f, 0.42f) }
            };
            m_TitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.85f, 0.30f) }
            };
            m_RowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                wordWrap = true,
                normal = { textColor = new Color(0.94f, 0.96f, 1f) }
            };
            m_CloseBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { background = m_GoldTex, textColor = Color.black }
            };
        }

        private static Texture2D MakeTex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void OnGUI()
        {
            if (!IsGameplayScene()) return;
            if (CoopConnectionMonitor.Instance != null && CoopConnectionMonitor.Instance.IsShowingLostPanel) return;

            EnsureStyles();
            GUI.depth = -120;

            // Gợi ý nhỏ gọn góc dưới phải (không bao giờ che thanh HP/Stamina ở góc dưới trái hay Quest ở góc trên phải)
            if (GUI.Button(new Rect(Screen.width - 184f, Screen.height - 38f, 170f, 26f), GameLocalization.Tr("[F1] Phím điều khiển"), m_PillStyle))
            {
                m_ShowHelp = !m_ShowHelp;
            }

            if (!m_ShowHelp) return;

            const float w = 440f;
            const float h = 330f;
            Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            Color old = GUI.color;
            GUI.color = new Color(0.05f, 0.08f, 0.14f, 0.95f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(0.92f, 0.74f, 0.24f, 0.92f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), Texture2D.whiteTexture);
            GUI.color = old;

            GUILayout.BeginArea(new Rect(r.x + 18, r.y + 14, r.width - 36, r.height - 28));
            GUILayout.Label(GameLocalization.Tr("HƯỚNG DẪN PHÍM ĐIỀU KHIỂN"), m_TitleStyle);
            GUILayout.Space(8);
            GUILayout.Label(GameLocalization.Tr("• <b>W / A / S / D</b> : Di chuyển nhân vật"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>Shift (giữ)</b> : Chạy nhanh (tốn thể lực)"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>Space</b> : Nhảy / vượt chướng ngại vật"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>E</b> : Tương tác (mở cửa, gạt cần, nâng vật, lên thuyền)"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>H (giữ)</b> : Nắm tay dẫn đường (Ctrl + H để buông tay)"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>F (giữ)</b> : Ba tung Con qua vực / hỗ trợ leo cao"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>G</b> : Gọi đồng đội / đánh dấu vị trí"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>V</b> : Nói chuyện qua Mic (Push-to-Talk)"), m_RowStyle);
            GUILayout.Label(GameLocalization.Tr("• <b>ESC</b> : Mở Menu / Chơi lại Checkpoint / Về Sảnh"), m_RowStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(GameLocalization.Tr("ĐÓNG (F1)"), m_CloseBtnStyle, GUILayout.Height(28)))
            {
                m_ShowHelp = false;
            }
            GUILayout.EndArea();
        }
    }
}
