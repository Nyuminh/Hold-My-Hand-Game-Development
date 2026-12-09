using System.Collections;
using System.Collections.Generic;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Cutscene Mở Màn Điện Ảnh dành riêng cho PlayScene3 ("Vịnh Cổ Thành — Đường Tới Khinh Khí Cầu Zephyr"):
    /// - Phát tự động khi vào màn (cả chế độ Solo Test lẫn Multiplayer 2 người sau khi rời phòng chờ).
    /// - 5 góc máy bay mượt qua toàn bộ các công trình biểu tượng của PlayScene3:
    ///   1. Bến xuất phát & Cầu rút Vực Đá (kèm tiêu đề chương)
    ///   2. Thang cẩu cáp treo & Cao nguyên Zone 3
    ///   3. Vịnh Cove, Con tàu đắm Sao Bắc Đẩu & Cầu treo vách núi
    ///   4. Đường trượt Zipline & Cổng Cổ Thành
    ///   5. Khinh khí cầu Zephyr trên đỉnh núi cao nhất
    /// - Hỗ trợ nhấn [Space] / [ESC] / Click chuột để bỏ qua, hoặc nhấn [F9] trong game để xem lại bất cứ lúc nào.
    /// - Chỉ điều khiển camera cục bộ, không can thiệp sở hữu mạng Netcode.
    /// </summary>
    public class PlayScene3IntroCutscene : MonoBehaviour
    {
        public static PlayScene3IntroCutscene Instance { get; private set; }
        public static bool IsPlaying { get; private set; }

        private struct CutsceneShot
        {
            public Vector3 camFrom;
            public Vector3 camTo;
            public Vector3 lookFrom;
            public Vector3 lookTo;
            public float duration;
            public string speaker;
            public string line;
            public Color speakerColor;
        }

        private const float ReturnBlendDuration = 0.85f;

        private CutsceneShot[] m_Shots;
        private float m_TotalDuration;
        private bool m_HasAutoPlayed;
        private bool m_IsRunning;
        private bool m_SkipRequested;
        private bool m_Returning;

        private float m_Elapsed;
        private string m_ActiveSpeaker = "";
        private string m_ActiveLine = "";
        private Color m_ActiveSpeakerColor = Color.white;
        private float m_ChapterTitleAlpha = 0f;

        // Player & Camera lock state
        private NetworkObject m_LocalPlayer;
        private CoreMovement m_Movement;
        private CorePlayerManager m_PlayerManager;
        private CoreCameraController m_PlayerCamera;
        private bool m_PlayerLocked;
        private bool m_MovementWasEnabled;
        private bool m_InputWasEnabled;

        private CinemachineBrain m_Brain;
        private CinemachineCamera m_CineCam;
        private CinemachineBlendDefinition m_PrevBlend;
        private bool m_PrevIgnoreTimeScale;

        private readonly Dictionary<VisualElement, StyleEnum<DisplayStyle>> m_HiddenUIs = new Dictionary<VisualElement, StyleEnum<DisplayStyle>>();
        private readonly Dictionary<Behaviour, bool> m_DisabledAbilities = new Dictionary<Behaviour, bool>();

        // Cached GUI styles/textures
        private Texture2D m_BlackTex;
        private Texture2D m_SubtitleBgTex;
        private GUIStyle m_TitleStyle;
        private GUIStyle m_SubtitleTopStyle;
        private GUIStyle m_SpeakerStyle;
        private GUIStyle m_DialogStyle;
        private GUIStyle m_SkipHintStyle;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            InitializeShots();
            CancelDefaultCampaignIntroIfPresent();
        }

        private void Start()
        {
            CancelDefaultCampaignIntroIfPresent();
            StartCoroutine(AutoStartRoutine());
        }

        private void OnDestroy()
        {
            ForceRestoreImmediate();
            if (m_BlackTex != null) Destroy(m_BlackTex);
            if (m_SubtitleBgTex != null) Destroy(m_SubtitleBgTex);
            if (Instance == this) Instance = null;
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            ForceRestoreImmediate();
        }

        private void InitializeShots()
        {
            Color colorDad = new Color(1f, 0.84f, 0.36f, 1f);
            Color colorChild = new Color(0.45f, 0.90f, 1f, 1f);

            m_Shots = new CutsceneShot[]
            {
                // Cảnh 1: Điểm xuất phát & Cầu rút Vực Đá
                new CutsceneShot
                {
                    camFrom = new Vector3(-16.2f, 8.2f, 6.4f),
                    camTo = new Vector3(-14.5f, 11.2f, 9.2f),
                    lookFrom = new Vector3(-20.2f, 7.2f, 2.8f),
                    lookTo = new Vector3(-16.5f, 7.5f, -3.5f),
                    duration = 3.6f,
                    speaker = "👦 Con",
                    line = "Ba ơi, bên kia vực xa quá… Cây cầu vẫn đang bị treo ngược kìa!",
                    speakerColor = colorChild
                },
                // Cảnh 2: Khu Thang cẩu cáp treo & Cao nguyên Zone 3
                new CutsceneShot
                {
                    camFrom = new Vector3(-11.0f, 15.8f, -12.5f),
                    camTo = new Vector3(-9.5f, 18.2f, -22.5f),
                    lookFrom = new Vector3(-1.0f, 10.8f, -24.8f),
                    lookTo = new Vector3(0.0f, 14.2f, -43.0f),
                    duration = 3.6f,
                    speaker = "👨 Ba",
                    line = "Đừng lo con, máy móc ở đây nối liền nhau hết. Ba kéo tời, con sửa mạch điện — hai cha con phối hợp là qua được.",
                    speakerColor = colorDad
                },
                // Cảnh 3: Vịnh Cove, Con tàu đắm Sao Bắc Đẩu & Cầu treo lên núi
                new CutsceneShot
                {
                    camFrom = new Vector3(14.5f, 16.5f, -32.0f),
                    camTo = new Vector3(21.5f, 15.0f, -41.5f),
                    lookFrom = new Vector3(36.0f, 5.5f, -58.0f),
                    lookTo = new Vector3(38.5f, 6.5f, -62.0f),
                    duration = 3.6f,
                    speaker = "👦 Con",
                    line = "Nhìn kìa Ba! Có cả con tàu đắm dưới vịnh và cầu treo vắt ngang lên núi nữa!",
                    speakerColor = colorChild
                },
                // Cảnh 4: Đường trượt Zipline & Cổng Cổ Thành
                new CutsceneShot
                {
                    camFrom = new Vector3(19.5f, 36.5f, -77.5f),
                    camTo = new Vector3(14.5f, 34.5f, -86.5f),
                    lookFrom = new Vector3(3.5f, 26.5f, -102.0f),
                    lookTo = new Vector3(0.0f, 28.5f, -107.0f),
                    duration = 3.6f,
                    speaker = "👨 Ba",
                    line = "Chỉ cần vượt qua Cổng Cổ Thành kia là tới đỉnh núi rồi…",
                    speakerColor = colorDad
                },
                // Cảnh 5: Khinh khí cầu Zephyr trên đỉnh cao nhất
                new CutsceneShot
                {
                    camFrom = new Vector3(18.0f, 71.5f, -210.0f),
                    camTo = new Vector3(-12.0f, 69.5f, -214.0f),
                    lookFrom = new Vector3(0.0f, 65.5f, -237.5f),
                    lookTo = new Vector3(0.0f, 66.0f, -238.5f),
                    duration = 3.6f,
                    speaker = "👨 Ba",
                    line = "Nhìn kìa con — Khinh khí cầu Zephyr vẫn đang chờ mình. Nắm chặt tay Ba, xuất phát thôi!",
                    speakerColor = colorDad
                }
            };

            m_TotalDuration = 0f;
            for (int i = 0; i < m_Shots.Length; i++)
            {
                m_TotalDuration += m_Shots[i].duration;
            }
        }

        private void CancelDefaultCampaignIntroIfPresent()
        {
            var defaultIntro = GameObject.Find("Campaign Intro");
            if (defaultIntro != null)
            {
                Destroy(defaultIntro);
            }
            var defaultLetterbox = GameObject.Find("Tutorial Intro Letterbox");
            if (defaultLetterbox != null)
            {
                Destroy(defaultLetterbox);
            }
            var defaultCam = GameObject.Find("Intro Camera (local)");
            if (defaultCam != null)
            {
                Destroy(defaultCam);
            }
        }

        private IEnumerator AutoStartRoutine()
        {
            // Giữ việc dọn CampaignIntro nếu nó được tạo trong vài frame đầu
            float waitTimeout = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < waitTimeout)
            {
                CancelDefaultCampaignIntroIfPresent();

                bool isSoloActive = PlayScene3SoloPracticeManager.Instance != null &&
                                    PlayScene3SoloPracticeManager.Instance.IsSoloPracticeActive;

                var player = ResolveLocalPlayer();
                bool waitRoomBusy = !isSoloActive && IsWaitRoomActive();
                bool entryVisible = !isSoloActive && GameManager.Instance != null && GameManager.Instance.EntryScreenVisible;

                if (player != null &&
                    player.IsSpawned &&
                    !waitRoomBusy &&
                    !entryVisible &&
                    Camera.main != null &&
                    Camera.main.TryGetComponent<CinemachineBrain>(out _))
                {
                    var coreCam = player.GetComponent<CoreCameraController>();
                    if (coreCam != null && coreCam.ActiveCameraMode != null)
                    {
                        break;
                    }
                }

                yield return null;
            }

            // Chờ SoloPracticeManager (nếu đang bật) spawn xong đồng đội & mở khóa ban đầu trước khi Cutscene khóa điều khiển
            float soloTimeout = Time.realtimeSinceStartup + 4f;
            var soloMgr = FindAnyObjectByType<PlayScene3SoloPracticeManager>();
            while (soloMgr != null && soloMgr.enabled && !soloMgr.IsSoloPracticeActive && Time.realtimeSinceStartup < soloTimeout)
            {
                CancelDefaultCampaignIntroIfPresent();
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.25f);
            CancelDefaultCampaignIntroIfPresent();

            if (!m_HasAutoPlayed && !m_IsRunning)
            {
                m_HasAutoPlayed = true;
                Debug.Log("<color=cyan>[PlayScene3IntroCutscene] 🎬 Bắt đầu trình chiếu Cutscene mở màn PlayScene3 (5 góc máy)!</color>");
                yield return StartCoroutine(PlayCutsceneRoutine());
            }
        }

        private void Update()
        {
            CancelDefaultCampaignIntroIfPresent();

            if (m_IsRunning && !m_Returning)
            {
                if (IsSkipPressed())
                {
                    m_SkipRequested = true;
                }
                return;
            }

            // Phím tắt [F9] để xem lại Cutscene bất cứ lúc nào khi đang test map
            if (!m_IsRunning && IsReplayPressed())
            {
                if (ZephyrVictoryClimaxManager.Instance != null &&
                    GameObject.Find("Zephyr_Airship_Flight_Root") != null &&
                    GameObject.Find("Zephyr_Airship_Flight_Root").transform.position.y > 10f)
                {
                    return;
                }
                StartCoroutine(PlayCutsceneRoutine());
            }
        }

        public void PlayNow()
        {
            if (m_IsRunning) return;
            StartCoroutine(PlayCutsceneRoutine());
        }

        private IEnumerator PlayCutsceneRoutine()
        {
            var player = ResolveLocalPlayer();
            if (player == null || Camera.main == null) yield break;

            m_Brain = Camera.main.GetComponent<CinemachineBrain>();
            if (m_Brain == null) yield break;

            m_IsRunning = true;
            IsPlaying = true;
            m_SkipRequested = false;
            m_Returning = false;
            m_Elapsed = 0f;

            try
            {
                LockLocalPlayer(player);
                HideSceneHUDs();

                m_PrevBlend = m_Brain.DefaultBlend;
                m_PrevIgnoreTimeScale = m_Brain.IgnoreTimeScale;
                m_Brain.IgnoreTimeScale = true;
                m_Brain.DefaultBlend = new CinemachineBlendDefinition(
                    CinemachineBlendDefinition.Styles.Cut, 0f);

                var camGo = new GameObject("PlayScene3_Intro_CineCam");
                camGo.SetActive(false);
                m_CineCam = camGo.AddComponent<CinemachineCamera>();
                m_CineCam.Priority = 2500;
                m_CineCam.Lens.FieldOfView = 55f;
                m_CineCam.Lens.FarClipPlane = 1000f;

                ApplyShotPose(m_Shots[0], 0f);
                camGo.SetActive(true);

                float startReal = Time.realtimeSinceStartup;
                int lastShotIndex = -1;

                while (!m_SkipRequested && Time.realtimeSinceStartup - startReal < m_TotalDuration)
                {
                    if (m_LocalPlayer == null || !m_LocalPlayer.IsSpawned) break;

                    m_Elapsed = Time.realtimeSinceStartup - startReal;

                    // Xác định cảnh hiện tại
                    float accum = 0f;
                    int shotIdx = m_Shots.Length - 1;
                    float localT = 1f;
                    for (int i = 0; i < m_Shots.Length; i++)
                    {
                        float nextAccum = accum + m_Shots[i].duration;
                        if (m_Elapsed <= nextAccum || i == m_Shots.Length - 1)
                        {
                            shotIdx = i;
                            localT = Mathf.Clamp01((m_Elapsed - accum) / Mathf.Max(0.01f, m_Shots[i].duration));
                            break;
                        }
                        accum = nextAccum;
                    }

                    if (shotIdx != lastShotIndex)
                    {
                        lastShotIndex = shotIdx;
                        m_ActiveSpeaker = m_Shots[shotIdx].speaker;
                        m_ActiveLine = m_Shots[shotIdx].line;
                        m_ActiveSpeakerColor = m_Shots[shotIdx].speakerColor;
                    }

                    // Title chương chỉ hiện mượt ở Cảnh 1 (0s - 3.6s)
                    if (m_Elapsed < 3.6f)
                    {
                        float fadeIn = Mathf.Clamp01(m_Elapsed / 0.65f);
                        float fadeOut = Mathf.Clamp01((3.6f - m_Elapsed) / 0.65f);
                        m_ChapterTitleAlpha = Mathf.Min(fadeIn, fadeOut);
                    }
                    else
                    {
                        m_ChapterTitleAlpha = 0f;
                    }

                    ApplyShotPose(m_Shots[shotIdx], localT);
                    yield return null;
                }

                // Bắt đầu trả camera mượt về sau lưng người chơi
                m_Returning = true;
                m_ActiveSpeaker = "";
                m_ActiveLine = "";
                m_ChapterTitleAlpha = 0f;

                if (m_Brain != null)
                {
                    m_Brain.DefaultBlend = new CinemachineBlendDefinition(
                        CinemachineBlendDefinition.Styles.EaseInOut, ReturnBlendDuration);
                }
                if (m_CineCam != null)
                {
                    m_CineCam.Priority = -1000;
                }

                RestoreSceneHUDs();
                UnlockLocalPlayer();

                float returnWait = m_SkipRequested ? 0.35f : ReturnBlendDuration;
                float returnStart = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - returnStart < returnWait)
                {
                    yield return null;
                }
            }
            finally
            {
                ForceRestoreImmediate();
            }
        }

        private void ApplyShotPose(CutsceneShot shot, float linearT)
        {
            if (m_CineCam == null) return;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(linearT));
            Vector3 pos = Vector3.Lerp(shot.camFrom, shot.camTo, t);
            Vector3 lookAt = Vector3.Lerp(shot.lookFrom, shot.lookTo, t);
            Vector3 dir = lookAt - pos;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
            m_CineCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir.normalized, Vector3.up));
        }

        private void LockLocalPlayer(NetworkObject player)
        {
            m_LocalPlayer = player;
            m_Movement = player.GetComponent<CoreMovement>();
            m_PlayerManager = player.GetComponent<CorePlayerManager>();
            m_PlayerCamera = player.GetComponent<CoreCameraController>();

            m_MovementWasEnabled = m_Movement != null && m_Movement.IsMovementEnabled;
            m_InputWasEnabled = m_PlayerManager != null && m_PlayerManager.MovementInputEnabled;

            m_PlayerLocked = true;
            if (m_Movement != null)
            {
                m_Movement.SetMoveInput(Vector2.zero);
                m_Movement.SetSprintState(false);
            }
            m_PlayerManager?.SetMovementInputEnabled(false);
            m_PlayerCamera?.SetCutsceneInputBlocked(true);

            DisableAbility(player.GetComponent<CoopHoldHandAbility>());
            DisableAbility(player.GetComponent<CoopBoostThrowAbility>());
        }

        private void UnlockLocalPlayer()
        {
            if (!m_PlayerLocked) return;
            m_PlayerLocked = false;

            if (m_Movement != null)
            {
                m_Movement.SetMoveInput(Vector2.zero);
                m_Movement.SetSprintState(false);
                m_Movement.IsMovementEnabled = m_MovementWasEnabled;
            }
            m_PlayerManager?.SetMovementInputEnabled(m_InputWasEnabled);
            m_PlayerCamera?.SetCutsceneInputBlocked(false);

            foreach (var kv in m_DisabledAbilities)
            {
                if (kv.Key != null) kv.Key.enabled = kv.Value;
            }
            m_DisabledAbilities.Clear();
        }

        private void DisableAbility(Behaviour ability)
        {
            if (ability == null || m_DisabledAbilities.ContainsKey(ability)) return;
            m_DisabledAbilities[ability] = ability.enabled;
            ability.enabled = false;
        }

        private void HideSceneHUDs()
        {
            m_HiddenUIs.Clear();
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                if (doc == null || doc.rootVisualElement == null) continue;
                m_HiddenUIs[doc.rootVisualElement] = doc.rootVisualElement.style.display;
                doc.rootVisualElement.style.display = DisplayStyle.None;
            }
        }

        private void RestoreSceneHUDs()
        {
            foreach (var kv in m_HiddenUIs)
            {
                if (kv.Key != null)
                {
                    kv.Key.style.display = kv.Value;
                }
            }
            m_HiddenUIs.Clear();
        }

        private void ForceRestoreImmediate()
        {
            UnlockLocalPlayer();
            RestoreSceneHUDs();

            if (m_CineCam != null)
            {
                m_CineCam.gameObject.SetActive(false);
                Destroy(m_CineCam.gameObject);
                m_CineCam = null;
            }
            if (m_Brain != null)
            {
                m_Brain.DefaultBlend = m_PrevBlend;
                m_Brain.IgnoreTimeScale = m_PrevIgnoreTimeScale;
                m_Brain = null;
            }

            m_ActiveSpeaker = "";
            m_ActiveLine = "";
            m_ChapterTitleAlpha = 0f;
            m_IsRunning = false;
            m_Returning = false;
            IsPlaying = false;
        }

        private NetworkObject ResolveLocalPlayer()
        {
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.IsListening &&
                NetworkManager.Singleton.LocalClient != null &&
                NetworkManager.Singleton.LocalClient.PlayerObject != null)
            {
                return NetworkManager.Singleton.LocalClient.PlayerObject;
            }

            var actor = LevelTwoActors.Local;
            if (actor != null) return actor.NetworkObject;
            return null;
        }

        private bool IsWaitRoomActive()
        {
            if (PlayScene3SoloPracticeManager.Instance != null &&
                PlayScene3SoloPracticeManager.Instance.IsSoloPracticeActive)
            {
                return false;
            }

            var waitRoom = FindAnyObjectByType<WaitRoomManager>();
            if (waitRoom == null || !waitRoom.isActiveAndEnabled) return false;

            var doc = waitRoom.GetComponent<UIDocument>();
            if (doc != null && doc.rootVisualElement != null &&
                doc.rootVisualElement.resolvedStyle.display != DisplayStyle.None)
            {
                return true;
            }
            return false;
        }

        private bool IsSkipPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null &&
                   (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.escapeKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private bool IsReplayPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F9);
#endif
        }

        private void EnsureGuiResources()
        {
            if (m_BlackTex == null)
            {
                m_BlackTex = new Texture2D(1, 1);
                m_BlackTex.SetPixel(0, 0, Color.black);
                m_BlackTex.Apply();
            }
            if (m_SubtitleBgTex == null)
            {
                m_SubtitleBgTex = new Texture2D(1, 1);
                m_SubtitleBgTex.SetPixel(0, 0, new Color(0.05f, 0.06f, 0.09f, 0.82f));
                m_SubtitleBgTex.Apply();
            }
            if (m_TitleStyle == null)
            {
                m_TitleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 34,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }
            if (m_SubtitleTopStyle == null)
            {
                m_SubtitleTopStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Italic,
                    alignment = TextAnchor.MiddleCenter
                };
            }
            if (m_SpeakerStyle == null)
            {
                m_SpeakerStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
            }
            if (m_DialogStyle == null)
            {
                m_DialogStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 19,
                    fontStyle = FontStyle.Normal,
                    alignment = TextAnchor.MiddleLeft,
                    wordWrap = true
                };
                m_DialogStyle.normal.textColor = new Color(0.96f, 0.96f, 0.98f, 1f);
            }
            if (m_SkipHintStyle == null)
            {
                m_SkipHintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleRight
                };
                m_SkipHintStyle.normal.textColor = new Color(0.85f, 0.88f, 0.92f, 0.9f);
            }
        }

        private void OnGUI()
        {
            if (!m_IsRunning || m_Returning) return;

            EnsureGuiResources();
            GUI.depth = -100;

            float barH = Mathf.Max(62f, Screen.height * 0.115f);

            // Viền đen điện ảnh trên & dưới (Letterbox)
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, barH), m_BlackTex);
            GUI.DrawTexture(new Rect(0f, Screen.height - barH, Screen.width, barH), m_BlackTex);

            // Tiêu đề chương ở Cảnh 1
            if (m_ChapterTitleAlpha > 0.01f)
            {
                float cardY = barH + 22f;
                Color titleCol = new Color(1f, 0.86f, 0.35f, m_ChapterTitleAlpha);
                Color subCol = new Color(0.92f, 0.95f, 1f, m_ChapterTitleAlpha);

                m_TitleStyle.normal.textColor = new Color(0f, 0f, 0f, 0.7f * m_ChapterTitleAlpha);
                GUI.Label(new Rect(2f, cardY + 2f, Screen.width, 44f), "CHƯƠNG CUỐI: VỊNH CỔ THÀNH", m_TitleStyle);
                m_TitleStyle.normal.textColor = titleCol;
                GUI.Label(new Rect(0f, cardY, Screen.width, 44f), "CHƯƠNG CUỐI: VỊNH CỔ THÀNH", m_TitleStyle);

                m_SubtitleTopStyle.normal.textColor = new Color(0f, 0f, 0f, 0.7f * m_ChapterTitleAlpha);
                GUI.Label(new Rect(1f, cardY + 43f, Screen.width, 28f), "Cổ máy tời, Hải đăng Sao Bắc Đẩu & Chuyến bay cuối cùng", m_SubtitleTopStyle);
                m_SubtitleTopStyle.normal.textColor = subCol;
                GUI.Label(new Rect(0f, cardY + 42f, Screen.width, 28f), "Cổ máy tời, Hải đăng Sao Bắc Đẩu & Chuyến bay cuối cùng", m_SubtitleTopStyle);
            }

            // Phụ đề hội thoại Cha - Con nằm gọn trong dải đen dưới
            if (!string.IsNullOrEmpty(m_ActiveLine))
            {
                float boxW = Mathf.Min(920f, Screen.width - 280f);
                float boxX = 36f;
                float boxY = Screen.height - barH + 8f;
                float boxH = barH - 16f;

                GUI.DrawTexture(new Rect(boxX - 10f, boxY, boxW + 16f, boxH), m_SubtitleBgTex);
                m_SpeakerStyle.normal.textColor = m_ActiveSpeakerColor;
                GUI.Label(new Rect(boxX, boxY + 2f, boxW, 24f), m_ActiveSpeaker, m_SpeakerStyle);
                GUI.Label(new Rect(boxX, boxY + 24f, boxW, boxH - 26f), m_ActiveLine, m_DialogStyle);
            }

            // Gợi ý Skip ở góc phải dưới
            GUI.Label(
                new Rect(Screen.width - 260f, Screen.height - barH, 232f, barH),
                "[Space / ESC] Bỏ qua",
                m_SkipHintStyle
            );
        }
    }
}
