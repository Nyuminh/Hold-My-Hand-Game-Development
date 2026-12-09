using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Cursor = UnityEngine.Cursor;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Bảng Cheat Code / Demo Nhanh dành riêng cho PlayScene3 khi thuyết trình trước Hội Đồng:
    /// - Nhấn [TAB] để bật / tắt khung nhập mã.
    /// - Nhập số 1..8 (hoặc bấm trực tiếp nút) rồi nhấn [Enter] để dịch chuyển cả Ba & Con tới đúng Checkpoint:
    ///   1: Điểm xuất phát & Cầu rút (Zone 1)
    ///   2: Bục Cần Cẩu & Thang máy (Zone 2)
    ///   3: Cao nguyên Bàn Xoay & Cầu Cove (Zone 3)
    ///   4: Tàu Đắm Sao Bắc Đẩu & Lăng Kính (Zone 4)
    ///   5: Đỉnh Tháp Canh & Đường trượt Zipline (Zone 5)
    ///   6: Trước Cổng Cổ Thành (Zone 6)
    ///   7: Sân Lâu Đài — Bia Thái Dương & Nguyệt Quang (Zone 7)
    ///   8: Khinh Khí Cầu Zephyr (Zone 8 - End Game)
    /// - Mã "key": Cấp ngay Chìa Khóa Cổ Thành để test mở cổng Lâu Đài.
    /// </summary>
    public class PlayScene3DemoCheatConsole : MonoBehaviour
    {
        public static PlayScene3DemoCheatConsole Instance { get; private set; }
        public static bool IsOpen { get; private set; }

        private struct DemoCheckpoint
        {
            public int code;
            public string label;
            public Vector3 position;
            public float yaw;
            public int objectiveStage;
        }

        private DemoCheckpoint[] m_Checkpoints;
        private bool m_IsOpen;
        private bool m_FocusInput;
        private string m_InputText = "";
        private string m_Feedback = "";
        private float m_FeedbackUntil;

        // Cached player lock state while console is open
        private CorePlayerManager m_LockedManager;
        private CoreCameraController m_LockedCam;
        private bool m_PrevInputEnabled;
        private CursorLockMode m_PrevLockMode;
        private bool m_PrevCursorVisible;

        private Texture2D m_BgTex;
        private GUIStyle m_BoxStyle;
        private GUIStyle m_TitleStyle;
        private GUIStyle m_HintStyle;
        private GUIStyle m_InputStyle;
        private GUIStyle m_ButtonStyle;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            InitCheckpoints();
        }

        private void OnDestroy()
        {
            if (m_IsOpen) SetOpen(false);
            if (m_BgTex != null) Destroy(m_BgTex);
            if (Instance == this) Instance = null;
        }

        private void InitCheckpoints()
        {
            m_Checkpoints = new DemoCheckpoint[]
            {
                new DemoCheckpoint { code = 1, label = "[1] Zone 1: Xuất phát & Cầu Rút",          position = new Vector3(-20.20f, 6.55f, 2.80f),   yaw = 120f, objectiveStage = 0 },
                new DemoCheckpoint { code = 2, label = "[2] Zone 2: Cần Cẩu & Thang Máy",         position = new Vector3(-10.20f, 9.13f, -14.00f), yaw = 140f, objectiveStage = 1 },
                new DemoCheckpoint { code = 3, label = "[3] Zone 3: Cao Nguyên & Cầu Cove",       position = new Vector3(-2.00f, 14.31f, -52.00f), yaw = 180f, objectiveStage = 2 },
                new DemoCheckpoint { code = 4, label = "[4] Zone 4: Tàu Đắm & Lăng Kính",         position = new Vector3(40.00f, 6.10f, -54.00f),  yaw = 90f,  objectiveStage = 3 },
                new DemoCheckpoint { code = 5, label = "[5] Zone 5: Tháp Canh & Zipline",         position = new Vector3(11.20f, 31.95f, -87.00f), yaw = 200f, objectiveStage = 4 },
                new DemoCheckpoint { code = 6, label = "[6] Zone 6: Trước Cổng Lâu Đài",          position = new Vector3(5.00f, 24.60f, -101.00f), yaw = 215f, objectiveStage = 5 },
                new DemoCheckpoint { code = 7, label = "[7] Zone 7: Sân Lâu Đài (Bia Đá)",        position = new Vector3(0.00f, 24.64f, -118.50f), yaw = 180f, objectiveStage = 6 },
                new DemoCheckpoint { code = 8, label = "[8] Zone 8: Khinh Khí Cầu Zephyr",        position = new Vector3(0.00f, 63.44f, -237.50f), yaw = 180f, objectiveStage = 7 },
            };
        }

        private void Update()
        {
            if (PlayScene3IntroCutscene.IsPlaying)
            {
                if (m_IsOpen) SetOpen(false);
                return;
            }

            if (WasTabPressed())
            {
                SetOpen(!m_IsOpen);
            }
            else if (m_IsOpen && WasEscapePressed())
            {
                SetOpen(false);
            }
        }

        public void SetOpen(bool open)
        {
            if (m_IsOpen == open) return;
            m_IsOpen = open;
            IsOpen = open;

            if (open)
            {
                m_InputText = "";
                m_FocusInput = true;
                m_PrevLockMode = Cursor.lockState;
                m_PrevCursorVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                var lp = NetworkManager.Singleton?.LocalClient?.PlayerObject;
                if (lp != null)
                {
                    m_LockedManager = lp.GetComponent<CorePlayerManager>();
                    m_LockedCam = lp.GetComponent<CoreCameraController>();
                    if (m_LockedManager != null)
                    {
                        m_PrevInputEnabled = m_LockedManager.MovementInputEnabled;
                        m_LockedManager.SetMovementInputEnabled(false);
                    }
                    if (m_LockedCam != null)
                    {
                        m_LockedCam.SetCutsceneInputBlocked(true);
                    }
                }
            }
            else
            {
                if (m_LockedManager != null) m_LockedManager.SetMovementInputEnabled(m_PrevInputEnabled);
                if (m_LockedCam != null) m_LockedCam.SetCutsceneInputBlocked(false);
                m_LockedManager = null;
                m_LockedCam = null;

                Cursor.lockState = m_PrevLockMode;
                Cursor.visible = m_PrevCursorVisible;
            }
        }

        private void ExecuteCommand(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string cmd = raw.Trim().ToLowerInvariant();
            if (cmd.StartsWith("tp ")) cmd = cmd.Substring(3).Trim();
            else if (cmd.StartsWith("zone ")) cmd = cmd.Substring(5).Trim();

            if (cmd == "key" || cmd == "chiakhoa")
            {
                CastleKeyPickup.MarkKeyCollected();
                UISoundManager.PlaySuccess();
                ShowFeedback("🔑 Đã cấp Chìa Khóa Cổ Thành!");
                SetOpen(false);
                return;
            }

            if (int.TryParse(cmd, out int idx) && idx >= 1 && idx <= m_Checkpoints.Length)
            {
                TeleportToCheckpoint(m_Checkpoints[idx - 1]);
                return;
            }

            UISoundManager.PlayError();
            ShowFeedback("⚠️ Nhập số từ 1 đến 8 (hoặc 'key')!");
        }

        private void TeleportToCheckpoint(DemoCheckpoint cp)
        {
            Quaternion rot = Quaternion.Euler(0f, cp.yaw, 0f);
            Vector3 offset = rot * (Vector3.right * 1.35f);

            var players = new List<Transform>();
            var controllers = FindObjectsByType<CharacterController>(FindObjectsSortMode.None);
            foreach (var cc in controllers)
            {
                if (cc != null && cc.gameObject.activeInHierarchy)
                {
                    players.Add(cc.transform);
                }
            }

            if (players.Count == 0 && NetworkManager.Singleton?.LocalClient?.PlayerObject != null)
            {
                players.Add(NetworkManager.Singleton.LocalClient.PlayerObject.transform);
            }

            for (int i = 0; i < players.Count; i++)
            {
                Vector3 targetPos = i == 0 ? cp.position : cp.position + offset * i;
                TeleportTransform(players[i], targetPos, rot);
            }

            if (PlayScene3ObjectiveDirector.Instance != null)
            {
                PlayScene3ObjectiveDirector.Instance.SetStageIndex(cp.objectiveStage);
            }

            UISoundManager.PlaySuccess();
            ShowFeedback($"⚡ Đã dịch chuyển tới {cp.label}");
            SetOpen(false);
        }

        private static void TeleportTransform(Transform target, Vector3 pos, Quaternion rot)
        {
            if (target == null) return;
            var cc = target.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            target.SetPositionAndRotation(pos, rot);
            var mv = target.GetComponent<CoreMovement>();
            if (mv != null) { mv.SetPosition(pos); mv.ResetMovementForces(); }
            if (cc != null) cc.enabled = true;
            PlayScene3RespawnManager.Instance?.NotifyTeleported(target, pos);
        }

        private void ShowFeedback(string msg)
        {
            m_Feedback = msg;
            m_FeedbackUntil = Time.unscaledTime + 3.5f;
        }

        private static bool WasTabPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Tab);
#endif
        }

        private static bool WasEscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private void EnsureStyles()
        {
            if (m_BgTex == null)
            {
                m_BgTex = new Texture2D(1, 1);
                m_BgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.13f, 0.94f));
                m_BgTex.Apply();
            }
            if (m_BoxStyle == null)
            {
                m_BoxStyle = new GUIStyle(GUI.skin.box);
                m_BoxStyle.normal.background = m_BgTex;

                m_TitleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 16,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(1f, 0.85f, 0.30f) }
                };

                m_HintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(0.75f, 0.88f, 1f) }
                };

                m_InputStyle = new GUIStyle(GUI.skin.textField)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };

                m_ButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
            }
        }

        private void OnGUI()
        {
            if (PlayScene3IntroCutscene.IsPlaying) return;
            EnsureStyles();

            if (!string.IsNullOrEmpty(m_Feedback) && Time.unscaledTime < m_FeedbackUntil)
            {
                GUI.Box(new Rect((Screen.width - 420f) * 0.5f, 92f, 420f, 34f), m_Feedback, m_BoxStyle);
            }

            if (!m_IsOpen)
            {
                // Gợi ý nhỏ gọn ở góc phải trên để người thuyết trình nhớ phím [TAB]
                GUI.Box(new Rect(Screen.width - 210f, 14f, 196f, 28f), "[TAB] Cheat Demo (1–8)", m_HintStyle);
                return;
            }

            GUI.depth = -200;
            float w = 430f;
            float h = 420f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, m_BoxStyle);
            GUI.Label(new Rect(x + 12f, y + 10f, w - 24f, 26f), "⚡ CHEAT DEMO HỘI ĐỒNG (PLAYSCENE 3)", m_TitleStyle);
            GUI.Label(new Rect(x + 12f, y + 36f, w - 24f, 20f), "Nhập mã 1–8 (hoặc 'key') rồi Enter, hoặc bấm nút:", m_HintStyle);

            // Xử lý phím Enter trong TextField
            Event e = Event.current;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
            {
                ExecuteCommand(m_InputText);
                e.Use();
            }

            GUI.SetNextControlName("DemoCheatInput");
            m_InputText = GUI.TextField(new Rect(x + 20f, y + 64f, w - 150f, 34f), m_InputText, 16, m_InputStyle);
            if (m_FocusInput)
            {
                GUI.FocusControl("DemoCheatInput");
                m_FocusInput = false;
            }

            if (GUI.Button(new Rect(x + w - 122f, y + 64f, 102f, 34f), "Dịch chuyển"))
            {
                ExecuteCommand(m_InputText);
            }

            float btnY = y + 110f;
            for (int i = 0; i < m_Checkpoints.Length; i++)
            {
                if (GUI.Button(new Rect(x + 20f, btnY + i * 32f, w - 40f, 28f), m_Checkpoints[i].label, m_ButtonStyle))
                {
                    TeleportToCheckpoint(m_Checkpoints[i]);
                }
            }

            if (GUI.Button(new Rect(x + 20f, y + h - 42f, 230f, 28f), "🔑 [key] Cấp Chìa Khóa Cổ Thành", m_ButtonStyle))
            {
                ExecuteCommand("key");
            }
            if (GUI.Button(new Rect(x + w - 115f, y + h - 42f, 95f, 28f), "Đóng [TAB]"))
            {
                SetOpen(false);
            }
        }
    }
}
