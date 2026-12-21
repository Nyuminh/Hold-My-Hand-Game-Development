using System.Collections;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

namespace Blocks.Gameplay.Core
{
    public enum CourtyardQuestStep
    {
        NotStarted = 0,
        TalkToFrontGuard = 1,      // Nói chuyện với warrior_2
        TalkToRearGuard = 2,       // Đi tới cổng sau gặp warrior_1
        FindKey = 3,               // Tìm chìa khóa trên tường thành
        ReturnKeyToRearGuard = 4,  // Mang chìa khóa về cho warrior_1
        RearGateUnlocked = 5,      // Cổng sau đã mở, bước ra cầu đá
        Completed = 6              // Hoàn thành màn 1
    }

    /// <summary>
    /// Manages the post-climax courtyard questline in PlayScene1.
    /// Synchronizes quest steps, dialogue subtitles, HUD tracker, and level transition across Netcode.
    /// </summary>
    public class CastleCourtyardQuestManager : NetworkBehaviour
    {
        public static CastleCourtyardQuestManager Instance { get; private set; }

        [Header("Scene References")]
        [SerializeField] private MonoBehaviour gateDriver;
        [SerializeField] private CastleGateClimaxManager climaxManager;

        private readonly NetworkVariable<int> currentStep = new NetworkVariable<int>((int)CourtyardQuestStep.NotStarted);
        private readonly NetworkVariable<bool> hasKey = new NetworkVariable<bool>(false);

        public CourtyardQuestStep CurrentStep => (CourtyardQuestStep)currentStep.Value;
        public bool HasKey => hasKey.Value;

        // Subtitle UI State
        private string activeSpeaker = "";
        private string activeSubtitle = "";
        private int activePage = 1;
        private int activeTotalPages = 1;
        private float subtitleTimer = 0f;
        private Coroutine subtitleCoroutine;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            EnsureGateDriverRef();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            EnsureGateDriverRef();
            if (climaxManager == null)
            {
                climaxManager = Object.FindFirstObjectByType<CastleGateClimaxManager>();
            }

            currentStep.OnValueChanged += OnStepChanged;

            // If client spawns into a session where gate was already unlocked, open immediately
            if (CurrentStep >= CourtyardQuestStep.RearGateUnlocked)
            {
                ApplyRearGateState(true, immediate: true);
            }
        }

        public override void OnNetworkDespawn()
        {
            currentStep.OnValueChanged -= OnStepChanged;
            base.OnNetworkDespawn();
        }

        private void OnStepChanged(int oldStep, int newStep)
        {
            if (newStep >= (int)CourtyardQuestStep.RearGateUnlocked)
            {
                // Ensure gate is open if RPC was missed or late
                ApplyRearGateState(true, immediate: false);
            }
        }

        private void EnsureGateDriverRef()
        {
            if (gateDriver == null)
            {
                foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                {
                    if (mb is ILevelOneGateDriver)
                    {
                        gateDriver = mb;
                        break;
                    }
                }
            }
        }

        private void Update()
        {
            if (subtitleTimer > 0f)
            {
                subtitleTimer -= Time.deltaTime;
                if (subtitleTimer <= 0f)
                {
                    activeSubtitle = "";
                    activeSpeaker = "";
                }
            }

            if (IsSpawned && GameplayHudRouter.IsUnifiedHudActive &&
                CurrentStep != CourtyardQuestStep.NotStarted && CurrentStep != CourtyardQuestStep.Completed)
            {
                GetQuestCardContent(out string title, out string detail, out string subNote);
                GameplayHudRouter.SetContinuousQuest(this, 20, "MÀN 1 · SÂN THÀNH", title, detail, subNote);
            }
            if (IsSpawned) GameplayHudRouter.SetObjective(this, 20, ObjectiveText());
        }

        private string ObjectiveText()
        {
            switch (CurrentStep)
            {
                case CourtyardQuestStep.TalkToFrontGuard: return "Nói chuyện với Người Gác Cổng Trước";
                case CourtyardQuestStep.TalkToRearGuard: return "Đi tới cuối sân thành gặp Đội Trưởng Cổng Sau";
                case CourtyardQuestStep.FindKey: return "Leo lên tường thành tìm Chìa Khóa Cổng Sau";
                case CourtyardQuestStep.ReturnKeyToRearGuard: return "Mang chìa khóa về cho Đội Trưởng Cổng Sau";
                case CourtyardQuestStep.RearGateUnlocked: return "Đi qua cổng sau và cầu đá để rời lâu đài";
                default: return null;
            }
        }

        /// <summary>
        /// Initiates the courtyard questline once the front portcullis is secured.
        /// </summary>
        public void StartQuest()
        {
            if (!IsServer) return;
            if (currentStep.Value == (int)CourtyardQuestStep.NotStarted)
            {
                currentStep.Value = (int)CourtyardQuestStep.TalkToFrontGuard;
                ShowQuestNoticeRpc("Nhiệm vụ mới", "Cổng trước đã bị chặn! Hãy tìm người trong sân lâu đài để tìm cách thoát.", 5f);
            }
        }

        public void AdvanceStep(CourtyardQuestStep nextStep)
        {
            if (!IsServer) return;
            if ((int)nextStep > currentStep.Value)
            {
                currentStep.Value = (int)nextStep;
            }
        }

        public void KeyCollected()
        {
            if (!IsServer) return;
            hasKey.Value = true;
            AdvanceStep(CourtyardQuestStep.ReturnKeyToRearGuard);
            ShowQuestNoticeRpc("Nhặt vật phẩm", "Đã tìm thấy Chìa Khóa Cổng Sau! Mau quay lại gặp Người Gác Cổng Sau.", 5f);
        }

        public void UnlockRearGate()
        {
            if (!IsServer) return;
            AdvanceStep(CourtyardQuestStep.RearGateUnlocked);
            OpenRearGateWithAnimationRpc();
            ShowQuestNoticeRpc("Đội Trưởng Cổng Sau", "Cổng sau đã mở! Mau bước qua cầu đá phía sau để thoát khỏi lâu đài!", 6f);
        }

        [Rpc(SendTo.Everyone)]
        private void ShowQuestNoticeRpc(string speaker, string message, float duration)
        {
            if (GameplayHudRouter.IsUnifiedHudActive)
            {
                GameplayHudRouter.PushNotice($"{speaker}: {message}", duration, HudNoticeKind.Action);
            }
            else
            {
                activeSpeaker = speaker;
                activeSubtitle = message;
                activePage = 1;
                activeTotalPages = 1;
                subtitleTimer = duration;
            }
        }

        [Rpc(SendTo.Everyone)]
        public void OpenRearGateWithAnimationRpc()
        {
            ApplyRearGateState(true, immediate: false);
        }

        private void ApplyRearGateState(bool open, bool immediate)
        {
            EnsureGateDriverRef();
            if (gateDriver is ILevelOneGateDriver driver)
            {
                if (immediate)
                    driver.SetRearGateImmediate(open);
                else
                    driver.SetRearGate(open);
            }
        }

        public void ReachExit()
        {
            if (IsServer)
            {
                ProcessReachExit();
            }
            else
            {
                ReachExitServerRpc();
            }
        }

        [Rpc(SendTo.Server, RequireOwnership = false)]
        private void ReachExitServerRpc()
        {
            ProcessReachExit();
        }

        private void ProcessReachExit()
        {
            if (CurrentStep == CourtyardQuestStep.RearGateUnlocked)
            {
                currentStep.Value = (int)CourtyardQuestStep.Completed;
                TriggerVictoryRpc();
            }
        }

        [Rpc(SendTo.Everyone)]
        public void ShowDialogueRpc(string speaker, string message, float duration)
        {
            ShowDialoguePagedRpc(speaker, message, 1, 1, duration);
        }

        [Rpc(SendTo.Everyone)]
        public void ShowDialoguePagedRpc(string speaker, string message, int page, int totalPages, float duration)
        {
            activeSpeaker = speaker;
            activeSubtitle = message;
            activePage = page;
            activeTotalPages = totalPages;
            subtitleTimer = duration;
        }

        [Rpc(SendTo.Everyone)]
        public void CloseDialogueRpc()
        {
            activeSpeaker = "";
            activeSubtitle = "";
            subtitleTimer = 0f;
        }

        [Rpc(SendTo.Everyone)]
        private void TriggerVictoryRpc()
        {
            if (climaxManager != null)
            {
                climaxManager.OnCourtyardQuestVictory();
            }
        }

        private void GetQuestCardContent(out string title, out string detail, out string subNote)
        {
            subNote = null;
            switch (CurrentStep)
            {
                case CourtyardQuestStep.TalkToFrontGuard:
                    title = "Tìm Người Gác Cổng Trước";
                    detail = "Nói chuyện với Người Gác Cổng Trước ([E]) để hỏi lối thoát.";
                    break;
                case CourtyardQuestStep.TalkToRearGuard:
                    title = "Gặp Đội Trưởng Cổng Sau";
                    detail = "Đi tới cuối sân thành, nói chuyện với Đội Trưởng Cổng Sau ([E]).";
                    break;
                case CourtyardQuestStep.FindKey:
                    title = "Tìm Chìa Khóa Cổng Sau";
                    detail = "Leo cầu thang lên Tường Thành để tìm Chìa Khóa Cổng Sau.";
                    subNote = "! Cảnh báo: Không nhảy xuống bên ngoài tường thành!";
                    break;
                case CourtyardQuestStep.ReturnKeyToRearGuard:
                    title = "Mở Cổng Sau Lâu Đài";
                    detail = "Đem Chìa Khóa quay lại giao cho Đội Trưởng Cổng Sau ([E]).";
                    break;
                case CourtyardQuestStep.RearGateUnlocked:
                    title = "Thoát Khỏi Lâu Đài";
                    detail = "Bước qua Cổng Sau và cầu đá để hoàn thành màn chơi!";
                    break;
                default:
                    title = "";
                    detail = "";
                    break;
            }
        }

        public string GetCurrentObjectiveHint()
        {
            switch (CurrentStep)
            {
                case CourtyardQuestStep.TalkToFrontGuard:
                    return "Mục tiêu: Nói chuyện với Người Gác Cổng Trước ([E])";
                case CourtyardQuestStep.TalkToRearGuard:
                    return "Mục tiêu: Đi tới Cổng Sau gặp Đội Trưởng Cổng Sau ([E])";
                case CourtyardQuestStep.FindKey:
                    return "Mục tiêu: Tìm Chìa Khóa Cổng Sau (chú ý khu vực trên Tường Thành)";
                case CourtyardQuestStep.ReturnKeyToRearGuard:
                    return "Mục tiêu: Đem Chìa Khóa giao cho Đội Trưởng Cổng Sau ([E])";
                case CourtyardQuestStep.RearGateUnlocked:
                    return "Mục tiêu: Bước qua Cổng Sau và cầu đá để rời khỏi Lâu Đài!";
                case CourtyardQuestStep.Completed:
                    return "ĐÃ HOÀN THÀNH MÀN 1!";
                default:
                    return "";
            }
        }

        private GUIStyle m_HudStyle;
        private GUIStyle m_SpeakerStyle;
        private GUIStyle m_TextStyle;

        private void EnsureCourtyardStyles()
        {
            if (m_HudStyle != null) return;
            m_HudStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.9f, 0.4f) }
            };
            m_SpeakerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.95f, 0.75f, 0.25f) }
            };
            m_TextStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                wordWrap = true,
                normal = { textColor = Color.white }
            };
        }

        private void OnGUI()
        {
            if (CurrentStep == CourtyardQuestStep.NotStarted || CurrentStep == CourtyardQuestStep.Completed)
                return;

            EnsureCourtyardStyles();

            // 1. Objective HUD Tracker (Top-Center fallback only when CoreHUD unified card is inactive)
            if (!GameplayHudRouter.IsUnifiedHudActive)
            {
                string objective = GetCurrentObjectiveHint();
                if (!string.IsNullOrEmpty(objective))
                {
                    float hudWidth = Mathf.Min(580f, Screen.width - 40f);
                    float hudHeight = 36f;
                    Rect hudRect = new Rect((Screen.width - hudWidth) / 2f, 20f, hudWidth, hudHeight);

                    GUI.color = new Color(0f, 0f, 0f, 0.75f);
                    GUI.DrawTexture(hudRect, Texture2D.whiteTexture);
                    GUI.color = Color.white;

                    GUI.Label(hudRect, GameLocalization.Tr(objective), m_HudStyle);
                }
            }

            // 2. Subtitle Dialogue Box (Bottom-Center, tránh đè HP/Stamina góc dưới trái và [F1] góc dưới phải)
            if (!string.IsNullOrEmpty(activeSubtitle))
            {
                float subWidth = Mathf.Clamp(Screen.width - 400f, 420f, 740f);
                float subHeight = 110f;
                Rect subRect = new Rect((Screen.width - subWidth) / 2f, Screen.height - subHeight - 45f, subWidth, subHeight);

                GUI.color = new Color(0.05f, 0.08f, 0.14f, 0.94f);
                GUI.DrawTexture(subRect, Texture2D.whiteTexture);
                GUI.color = new Color(0.95f, 0.78f, 0.25f, 0.90f);
                GUI.DrawTexture(new Rect(subRect.x, subRect.y, subRect.width, 2f), Texture2D.whiteTexture);
                GUI.color = Color.white;

                GUI.Label(new Rect(subRect.x + 20f, subRect.y + 10f, subWidth - 40f, 24f), GameLocalization.Tr(activeSpeaker), m_SpeakerStyle);
                GUI.Label(new Rect(subRect.x + 20f, subRect.y + 36f, subWidth - 40f, 65f), GameLocalization.Tr(activeSubtitle), m_TextStyle);

                if (activeTotalPages > 1)
                {
                    string pageHint = GameLocalization.Tr(activePage < activeTotalPages
                        ? $"[E] Tiếp tục ▶ ({activePage}/{activeTotalPages})"
                        : $"[E] Đóng ✓ ({activePage}/{activeTotalPages})");

                    var pageStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleRight,
                        fontSize = 13,
                        fontStyle = FontStyle.Bold,
                        normal = { textColor = new Color(0.3f, 0.85f, 1f) }
                    };
                    GUI.Label(new Rect(subRect.x + subWidth - 240f, subRect.y + subHeight - 26f, 220f, 20f), GameLocalization.Tr(pageHint), pageStyle);
                }
            }
        }
    }
}
