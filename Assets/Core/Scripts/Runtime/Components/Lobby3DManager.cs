using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.SceneManagement;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System;
using Unity.Services.Core;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Quản lý Lobby 3D kiểu PUBG:
    /// - Hiện nhân vật 3D idle trong scene
    /// - UI overlay nổi lên trên
    /// - Tạo/join phòng qua backend API
    /// - Khi đủ người + bấm PLAY → load game scene
    /// </summary>
    public class Lobby3DManager : MonoBehaviour
    {
        [Header("UI")]
        [Tooltip("Canvas uGUI phủ lên Lobby 3D")]
        [SerializeField] private Canvas lobbyCanvas;

        [Header("3D Preview")]
        [Tooltip("GameObject nhân vật Player 1 (mình) — luôn hiện")]
        [SerializeField] private GameObject player1Preview;

        [Tooltip("GameObject nhân vật Player 2 (bạn) — ẩn ban đầu, hiện khi có người join")]
        [SerializeField] private GameObject player2Preview;

        [Tooltip("Humanoid idle clips chosen independently for each lobby character.")]
        [SerializeField] private AnimationClip[] lobbyIdleClips;

        private TextMeshProUGUI m_DadNameplate;
        private TextMeshProUGUI m_ChildNameplate;
        private readonly Dictionary<string, string> m_LobbyDisplayNames = new Dictionary<string, string>();
        // Skin đang trang bị của từng người chơi trong lobby (đồng bộ qua Lobby player data).
        private readonly Dictionary<string, string> m_LobbyDadSkins = new Dictionary<string, string>();
        private readonly Dictionary<string, string> m_LobbyChildSkins = new Dictionary<string, string>();
        private string m_LobbyDadUserId;
        private string m_LobbyChildUserId;
        // Skin đã áp lên preview gần nhất; null = bắt buộc áp lại ở lần cập nhật kế tiếp.
        private string m_AppliedDadSkin;
        private string m_AppliedChildSkin;

        [Header("Scene")]
        [Tooltip("Tên scene game sẽ load khi bấm PLAY")]
        [SerializeField] private string gameSceneName = "[BB] Core MultiplayerSession";

        [Tooltip("Scene trang chủ (màn hình đăng nhập) khi bấm nút TRANG CHỦ")]
        [SerializeField] private string homeSceneName = "LoginScene";

        [Header("Polling")]
        [Tooltip("Khoảng cách giữa các lần poll lobby state (giây)")]
        [SerializeField] private float pollInterval = 3f;

        // ─── UI Elements ────────────────────────────────────────
        // Top
        private TextMeshProUGUI m_PlayerNameLabel;
        private TextMeshProUGUI m_PlayerRoleLabel;
        private GameObject m_RoomInfoPanel;
        private TextMeshProUGUI m_RoomCodeLabel;
        private TextMeshProUGUI m_RoomStatusLabel;
        private Button m_CopyCodeButton;
        private GameObject m_RemoteProfileCard;
        private TextMeshProUGUI m_RemotePlayerLabel;
        private TextMeshProUGUI m_LocalSpeakingIndicator;
        private TextMeshProUGUI m_RemoteSpeakingIndicator;

        // Bottom right — main
        private GameObject m_MainButtonsPanel;
        private Button m_CreateRoomButton;
        private Button m_JoinRoomButton;
        private Button m_BrowseSessionsButton;

        // Bottom right — tutorial
        private GameObject m_TutorialDialogPanel;
        private Button m_TutorialButton;
        private Button m_SelectDadButton;
        private Button m_SelectChildButton;
        private Button m_ConfirmTutorialButton;
        private Button m_CancelTutorialButton;
        private bool m_TutorialRoleIsDad = true;

        // Bottom right — join code
        private GameObject m_JoinCodePanel;
        private TMP_InputField m_JoinCodeInput;
        private Button m_ConfirmJoinButton;
        private Button m_CancelJoinButton;

        // Bottom right — in-lobby
        private GameObject m_LobbyButtonsPanel;
        private Button m_PlayButton;
        private Button m_SwapRoleButton;
        private Button m_LeaveRoomButton;
        private Button m_VoiceMicButton;
        private Button m_VoiceSettingsButton;
        private GameObject m_VoiceSettingsPanel;
        private Button m_VoicePttButton;
        private Button m_VoiceAutoButton;
        private Slider m_VoiceThresholdSlider;
        private Button m_MusicToggleButton;
        private Slider m_MusicSlider;
        private Slider m_VoiceVolumeSlider;

        // Bottom left — session list
        private GameObject m_SessionListPanel;
        private GameObject m_BottomLeftSpacer;
        private ScrollRect m_SessionScroll;
        private TextMeshProUGUI m_NoSessionsLabel;
        private Button m_RefreshSessionsButton;
        private Button m_CloseSessionsButton;

        private GameObject m_ChatPanel;
        private ScrollRect m_ChatScroll;
        private TMP_InputField m_ChatInput;
        private Button m_ChatSendButton;
        private readonly HashSet<string> m_SeenChatMessages = new HashSet<string>();
        private readonly List<ChatMessage> m_OwnChatMessages = new List<ChatMessage>();
        private bool m_ChatSending;

        [Serializable]
        private class ChatMessage
        {
            public string id;
            public string sender;
            public string content;
        }

        [Serializable]
        private class ChatFeed
        {
            public ChatMessage[] messages;
        }

        // Center toast
        private TextMeshProUGUI m_ToastLabel;
        private GameObject m_ToastPanel;

        // ─── State ──────────────────────────────────────────────
        private string m_CurrentLobbyCode;
        private string m_CurrentLobbyId;
        private bool m_IsHost;
        private int m_LevelChoice;
        private bool m_StartingGame;
        private Button m_ContinueCampaign, m_LevelOne, m_LevelTwo, m_LevelThree;
        private TextMeshProUGUI m_LevelSelectionLabel;
        private CancellationTokenSource m_PollCts;
        private StoreUIController m_StoreUIController;
        private Button m_BackToHomeButton;
        private bool m_GoingHome;

        public static Lobby3DManager Instance { get; private set; }
        public GameObject Player1Preview => player1Preview;
        public GameObject Player2Preview => player2Preview;
        public AnimationClip[] LobbyIdleClips => lobbyIdleClips;

        private void Awake()
        {
            Instance = this;
        }

        // ────────────────────────────────────────────────────────
        #region Unity Lifecycle

        private void OnEnable()
        {
            if (lobbyCanvas == null)
            {
                Debug.LogError("[Lobby3DManager] lobbyCanvas is not assigned.", this);
                return;
            }

            SetupUI();
            SetupPreview();

            // Show player info
            UpdatePlayerInfo();
        }

        private async void Start()
        {
            // RẤT QUAN TRỌNG: Đảm bảo chuột hiện lên để có thể click UI
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;

            try
            {
                await EnsureUnityServicesReadyAsync();

                Debug.Log($"[Lobby3D] Signed in to Unity Services: {AuthenticationService.Instance.PlayerId}");

                // Tự động khôi phục phòng chờ nếu vừa từ trận đấu trở về sảnh
                if (!string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId))
                {
                    _ = RestorePreservedLobbyAsync();
                }

                // Tải trước chỉ số nhân vật từ backend để sẵn sàng trước khi vào scene
                _ = CharacterStatsService.FetchCharacterStatsAsync();
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Lobby3D] Unity Services Error: {ex.Message}");
                ShowToast("Lỗi kết nối máy chủ Unity!");
            }
        }

        private Task m_UgsReadyTask;

        /// <summary>
        /// Khởi tạo Unity Services + đăng nhập ẩn danh (dùng chung 1 task). Các nút Tạo/Vào phòng phải chờ
        /// task này: nếu bấm trước khi sign-in xong, Lobby Service nhận request không có token và trả 401.
        /// </summary>
        private Task EnsureUnityServicesReadyAsync()
        {
            if (m_UgsReadyTask == null || m_UgsReadyTask.IsFaulted || m_UgsReadyTask.IsCanceled
                || (m_UgsReadyTask.IsCompleted && !AuthenticationService.Instance.IsSignedIn))
                m_UgsReadyTask = InitializeUnityServicesAsync();
            return m_UgsReadyTask;
        }

        private static async Task InitializeUnityServicesAsync()
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var initOptions = new InitializationOptions();
#if !UNITY_EDITOR
                initOptions.SetProfile($"Player_{System.Diagnostics.Process.GetCurrentProcess().Id}");
#endif
                await UnityServices.InitializeAsync(initOptions);
            }
            else if (UnityServices.State == ServicesInitializationState.Initializing)
            {
                while (UnityServices.State == ServicesInitializationState.Initializing) await Task.Yield();
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        /// <summary>
        /// Chạy một lệnh Lobby Service; nếu bị 401 (token Unity Services hết hạn/chưa có) thì đăng nhập lại và thử lại 1 lần.
        /// </summary>
        private async Task<T> RunLobbyCallAsync<T>(Func<Task<T>> call)
        {
            await EnsureUnityServicesReadyAsync();
            try
            {
                return await call();
            }
            catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.Unauthorized || ex.ErrorCode == 401)
            {
                Debug.LogWarning($"[Lobby3D] Lobby Service trả 401, đăng nhập lại Unity Services và thử lại: {ex.Message}");
                if (AuthenticationService.Instance.IsSignedIn)
                    AuthenticationService.Instance.SignOut();
                m_UgsReadyTask = null;
                await EnsureUnityServicesReadyAsync();
                return await call();
            }
        }

        private async Task RestorePreservedLobbyAsync()
        {
            if (string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId)) return;

            try
            {
                ShowToast("Đang kết nối lại phòng chờ...");
                await Task.Delay(300); // Tránh rate-limit 429 của UGS khi vừa load scene

                m_IsHost = LobbySessionContext.IsHost;
                Lobby lobby = null;

                try
                {
                    lobby = await LobbySessionContext.GetLobbyThrottledAsync(LobbySessionContext.CurrentLobbyId);
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[Lobby3D] GetLobbyAsync failed on restore: {ex.Message}");
                    // Nếu là Client và bị UGS timeout loại khỏi phòng trong trận đấu, tự động rejoin bằng mã phòng
                    if (!m_IsHost && !string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode))
                    {
                        try
                        {
                            Debug.Log($"[Lobby3D] Đang tự động kết nối lại phòng {LobbySessionContext.CurrentLobbyCode}...");
                            lobby = await LobbyService.Instance.JoinLobbyByCodeAsync(LobbySessionContext.CurrentLobbyCode, new JoinLobbyByCodeOptions { Player = LocalLobbyPlayer() });
                        }
                        catch (System.Exception joinEx)
                        {
                            Debug.LogWarning($"[Lobby3D] Auto rejoin failed: {joinEx.Message}");
                        }
                    }
                }

                if (lobby != null)
                {
                    m_CurrentLobbyId = lobby.Id;
                    m_CurrentLobbyCode = lobby.LobbyCode;
                    if (AuthenticationService.Instance.IsSignedIn && !string.IsNullOrEmpty(lobby.HostId))
                    {
                        m_IsHost = (lobby.HostId == AuthenticationService.Instance.PlayerId);
                    }
                    LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, m_IsHost);

                    try
                    {
                        lobby = await LobbyService.Instance.UpdatePlayerAsync(lobby.Id, AuthenticationService.Instance.PlayerId,
                            new UpdatePlayerOptions { Data = LocalLobbyPlayer().Data });
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Lobby3D] Could not refresh lobby display name: {ex.Message}");
                    }

                    if (m_IsHost)
                    {
                        try
                        {
                            var updateOptions = new UpdateLobbyOptions
                            {
                                Data = new Dictionary<string, DataObject>
                                {
                                    { "status", new DataObject(DataObject.VisibilityOptions.Public, "Waiting") },
                                    { "sessionId", new DataObject(DataObject.VisibilityOptions.Public, "") }
                                }
                            };
                            lobby = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, updateOptions);
                        }
                        catch (System.Exception updateEx)
                        {
                            Debug.LogWarning($"[Lobby3D] Host UpdateLobbyAsync warning: {updateEx.Message}");
                        }
                    }

                    UpdateLobbyUI(MapToFakeResponse(lobby));
                    ShowLobbyButtons();
                    ReceiveChatMessages(lobby);
                    StartVoiceForCurrentLobby();
                    StartPolling();
                    ShowToast($"Đã trở lại phòng: {m_CurrentLobbyCode}");
                }
                else
                {
                    Debug.LogWarning("[Lobby3D] Không thể kết nối lại phòng cũ.");
                    LobbySessionContext.Clear();
                    ShowMainButtons();
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] RestorePreservedLobbyAsync unhandled exception: {ex.Message}");
                LobbySessionContext.Clear();
                ShowMainButtons();
            }
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(RefreshLobbyCatalog));
            StopPolling();
            if (VoiceChatManager.Instance != null) VoiceChatManager.Instance.SuppressPushToTalk = false;
        }

        private void OnDestroy()
        {
            StopPolling();
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region UI Setup

        private T FindUI<T>(string name) where T : Component
        {
            foreach (var item in lobbyCanvas.GetComponentsInChildren<T>(true))
                if (item.gameObject.name == name) return item;
            Debug.LogError($"[Lobby3DManager] Missing UI component: {name}", this);
            return null;
        }

        private GameObject FindPanel(string name)
        {
            foreach (var item in lobbyCanvas.GetComponentsInChildren<Transform>(true))
                if (item.name == name) return item.gameObject;
            Debug.LogError($"[Lobby3DManager] Missing UI panel: {name}", this);
            return null;
        }

        private void SetupUI()
        {
            m_PlayerNameLabel = FindUI<TextMeshProUGUI>("player-name-label");
            m_PlayerRoleLabel = FindUI<TextMeshProUGUI>("player-role-label");
            m_RoomInfoPanel = FindPanel("room-info-panel");
            m_RoomCodeLabel = FindUI<TextMeshProUGUI>("room-code-label");
            m_RoomStatusLabel = FindUI<TextMeshProUGUI>("room-status-label");
            m_CopyCodeButton = FindUI<Button>("copy-code-button");
            m_RemoteProfileCard = FindPanel("remote-profile-card");
            m_RemotePlayerLabel = FindUI<TextMeshProUGUI>("remote-player-label");
            m_LocalSpeakingIndicator = FindUI<TextMeshProUGUI>("local-speaking-indicator");
            m_RemoteSpeakingIndicator = FindUI<TextMeshProUGUI>("remote-speaking-indicator");
            m_MainButtonsPanel = FindPanel("main-buttons-panel");
            m_CreateRoomButton = FindUI<Button>("create-room-button");
            m_JoinRoomButton = FindUI<Button>("join-room-button");
            m_BrowseSessionsButton = FindUI<Button>("browse-sessions-button");
            m_JoinCodePanel = FindPanel("join-code-panel");
            m_JoinCodeInput = FindUI<TMP_InputField>("join-code-input");
            m_ConfirmJoinButton = FindUI<Button>("confirm-join-button");
            m_CancelJoinButton = FindUI<Button>("cancel-join-button");
            m_LobbyButtonsPanel = FindPanel("lobby-buttons-panel");
            m_PlayButton = FindUI<Button>("play-button");
            InvokeRepeating(nameof(RefreshLobbyCatalog), 0f, 30f);
            m_ContinueCampaign = FindUI<Button>("campaign-continue-button");
            m_LevelOne = FindUI<Button>("campaign-level1-button");
            m_LevelTwo = FindUI<Button>("campaign-level2-button");
            m_LevelThree = FindUI<Button>("campaign-level3-button");
            m_LevelSelectionLabel = FindUI<TextMeshProUGUI>("campaign-selection-label");
            if (m_ContinueCampaign != null) m_ContinueCampaign.onClick.AddListener(() => ChooseCampaign(0));
            if (m_LevelOne != null) m_LevelOne.onClick.AddListener(() => ChooseCampaign(1));
            if (m_LevelTwo != null) m_LevelTwo.onClick.AddListener(() => ChooseCampaign(2));
            if (m_LevelThree != null) m_LevelThree.onClick.AddListener(() => ChooseCampaign(3));
            RefreshCampaignSelection();
            m_SwapRoleButton = FindUI<Button>("swap-role-button");
            m_LeaveRoomButton = FindUI<Button>("leave-room-button");
            m_VoiceMicButton = FindUI<Button>("voice-mic-button");
            m_VoiceSettingsButton = FindUI<Button>("voice-settings-button");
            m_VoiceSettingsPanel = FindPanel("voice-settings-panel");
            m_VoicePttButton = FindUI<Button>("voice-ptt-button");
            m_VoiceAutoButton = FindUI<Button>("voice-auto-button");
            m_VoiceThresholdSlider = FindUI<Slider>("voice-threshold-slider");
            m_VoiceVolumeSlider = FindUI<Slider>("voice-volume-slider");
            m_SessionListPanel = FindPanel("session-list-panel");
            m_BottomLeftSpacer = FindPanel("bottom-left-spacer");
            m_SessionScroll = FindUI<ScrollRect>("session-scroll");
            m_NoSessionsLabel = FindUI<TextMeshProUGUI>("no-sessions-label");
            m_RefreshSessionsButton = FindUI<Button>("refresh-sessions-button");
            m_CloseSessionsButton = FindUI<Button>("close-sessions-button");
            m_ChatPanel = FindPanel("chat-panel");
            m_ChatScroll = FindUI<ScrollRect>("chat-scroll");
            m_ChatInput = FindUI<TMP_InputField>("chat-input");
            m_ChatSendButton = FindUI<Button>("chat-send-button");
            m_ToastLabel = FindUI<TextMeshProUGUI>("toast-label");
            m_ToastPanel = FindPanel("toast-panel");
            if (m_ToastLabel != null) m_ToastLabel.text = "";
            m_TutorialDialogPanel = FindPanel("tutorial-dialog-panel");
            m_TutorialButton = FindUI<Button>("tutorial-button");
            m_SelectDadButton = FindUI<Button>("select-dad-button");
            m_SelectChildButton = FindUI<Button>("select-child-button");
            m_ConfirmTutorialButton = FindUI<Button>("confirm-tutorial-button");
            m_CancelTutorialButton = FindUI<Button>("cancel-tutorial-button");

            if (m_JoinCodeInput != null)
            {
                m_JoinCodeInput.characterLimit = 6;
                m_JoinCodeInput.contentType = TMP_InputField.ContentType.Alphanumeric;
            }
            if (m_ChatInput != null) m_ChatInput.characterLimit = 240;
            if (m_CreateRoomButton != null) m_CreateRoomButton.onClick.AddListener(OnCreateRoomClicked);
            if (m_JoinRoomButton != null) m_JoinRoomButton.onClick.AddListener(OnJoinRoomClicked);
            if (m_BrowseSessionsButton != null) m_BrowseSessionsButton.onClick.AddListener(OnBrowseSessionsClicked);
            if (m_ConfirmJoinButton != null) m_ConfirmJoinButton.onClick.AddListener(OnConfirmJoinClicked);
            if (m_CancelJoinButton != null) m_CancelJoinButton.onClick.AddListener(OnCancelJoinClicked);
            if (m_CopyCodeButton != null) m_CopyCodeButton.onClick.AddListener(OnCopyCodeClicked);
            if (m_PlayButton != null) m_PlayButton.onClick.AddListener(OnPlayClicked);
            if (m_SwapRoleButton != null) m_SwapRoleButton.onClick.AddListener(OnSwapRoleClicked);
            if (m_LeaveRoomButton != null) m_LeaveRoomButton.onClick.AddListener(OnLeaveRoomClicked);
            if (m_VoiceMicButton != null) m_VoiceMicButton.onClick.AddListener(OnVoiceMicClicked);
            if (m_VoiceSettingsButton != null) m_VoiceSettingsButton.onClick.AddListener(OnVoiceSettingsClicked);
            if (m_VoicePttButton != null) m_VoicePttButton.onClick.AddListener(() => SetVoiceMode(true));
            if (m_VoiceAutoButton != null) m_VoiceAutoButton.onClick.AddListener(() => SetVoiceMode(false));
            if (m_VoiceThresholdSlider != null)
            {
                // Slider is mic sensitivity (right = picks up quieter speech), not a raw loudness threshold.
                m_VoiceThresholdSlider.minValue = 0f;
                m_VoiceThresholdSlider.maxValue = 1f;
                m_VoiceThresholdSlider.onValueChanged.AddListener(value => VoiceChatManager.EnsureInstance().Sensitivity = value);
                var label = FindUI<TMP_Text>("voice-threshold-slider-label");
                if (label != null) label.text = "Độ nhạy mic";
            }
            BuildMusicControls();
            FixSliderVisuals(m_VoiceThresholdSlider);
            FixSliderVisuals(m_VoiceVolumeSlider);
            FixSliderVisuals(m_MusicSlider);
            if (m_VoiceVolumeSlider != null) m_VoiceVolumeSlider.onValueChanged.AddListener(value => VoiceChatManager.EnsureInstance().PlaybackVolume = value);
            if (m_RefreshSessionsButton != null) m_RefreshSessionsButton.onClick.AddListener(OnRefreshSessionsClicked);
            if (m_CloseSessionsButton != null) m_CloseSessionsButton.onClick.AddListener(OnCloseSessionsClicked);
            if (m_ChatSendButton != null) m_ChatSendButton.onClick.AddListener(OnChatSendClicked);
            if (m_ChatInput != null) m_ChatInput.onSubmit.AddListener(_ => OnChatSendClicked());
            if (m_TutorialButton != null) m_TutorialButton.onClick.AddListener(OnTutorialButtonClicked);
            if (m_SelectDadButton != null) m_SelectDadButton.onClick.AddListener(() => SelectTutorialRole(true));
            if (m_SelectChildButton != null) m_SelectChildButton.onClick.AddListener(() => SelectTutorialRole(false));
            if (m_ConfirmTutorialButton != null) m_ConfirmTutorialButton.onClick.AddListener(OnConfirmTutorialClicked);
            if (m_CancelTutorialButton != null) m_CancelTutorialButton.onClick.AddListener(OnCancelTutorialClicked);

            m_StoreUIController = lobbyCanvas.GetComponentInChildren<StoreUIController>(true);
            if (m_StoreUIController == null)
            {
                m_StoreUIController = lobbyCanvas.gameObject.AddComponent<StoreUIController>();
            }

            // Góc trên phải, bên trái ô Coins (-410) và nút CỬA HÀNG (-235) của StoreUIController.
            m_BackToHomeButton = MenuButtonFactory.CreateAnchored(lobbyCanvas.transform, "back-to-home-button", "← TRANG CHỦ",
                new Vector2(165f, 42f), new Vector2(1f, 1f), new Vector2(-585f, -20f));
            m_BackToHomeButton.onClick.RemoveListener(OnBackToHomeClicked);
            m_BackToHomeButton.onClick.AddListener(OnBackToHomeClicked);

            ShowMainButtons();
        }

        /// <summary>Rời phòng (nếu đang ở trong phòng) rồi quay về màn hình trang chủ / đăng nhập.</summary>
        private async void OnBackToHomeClicked()
        {
            if (m_GoingHome || m_StartingGame) return;
            m_GoingHome = true;
            if (m_BackToHomeButton != null) m_BackToHomeButton.interactable = false;
            UISoundManager.PlayCancel();
            StopPolling();

            if (!string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                try
                {
                    await LobbyService.Instance.RemovePlayerAsync(m_CurrentLobbyId, AuthenticationService.Instance.PlayerId);
                }
                catch (Exception ex)
                {
                    // Không chặn việc về trang chủ: phòng Unity sẽ tự dọn khi người chơi mất heartbeat.
                    Debug.LogWarning($"[Lobby3D] Leave before going home failed: {ex.Message}");
                }
            }

            LobbySessionContext.Clear();
            VoiceChatManager.Instance?.LeaveLobby();
            m_CurrentLobbyId = null;
            m_CurrentLobbyCode = null;

            SceneManager.LoadScene(homeSceneName);
        }

        private void SetupPreview()
        {
            EnsurePreviewNameplates();
            SetPreviewName(m_DadNameplate, LocalDisplayName, "CHA");
            SetPreviewName(m_ChildNameplate, LocalDisplayName, "CON");
            // Player 1 luôn hiện (nhân vật mình)
            if (player1Preview != null)
            {
                EnsurePreviewAnimator(player1Preview);
                player1Preview.SetActive(true);
            }

            // Player 2 ẩn ban đầu
            if (player2Preview != null)
            {
                EnsurePreviewAnimator(player2Preview);
                player2Preview.SetActive(false);
            }

            RefreshEquippedSkinsInLobby();
        }

        public void UpdatePreviewSkin(string role, string skinId)
        {
            bool isDad = string.Equals(role, "Dad", StringComparison.OrdinalIgnoreCase);
            var target = isDad ? player1Preview : player2Preview;
            if (target == null) return;

            if (!target.TryGetComponent<LobbyPreviewSkin>(out var previewSkin))
            {
                previewSkin = target.AddComponent<LobbyPreviewSkin>();
                previewSkin.Initialize(isDad);
            }
            previewSkin.ApplySkin(skinId);
        }

        private static string LocalEquippedSkin(string role) => ApiClient.IsLoggedIn
            ? PlayerPrefs.GetString($"HMH.Store.{ApiClient.UserId}.{role}", string.Empty)
            : PlayerPrefs.GetString($"HMH.Store.Local{role}", string.Empty);

        private static string LocalLobbyPlayerId =>
            UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn
                ? AuthenticationService.Instance.PlayerId : null;

        public void RefreshEquippedSkinsInLobby()
        {
            // Bỏ cache để preview được áp lại (ví dụ sau khi thử đồ trong cửa hàng).
            m_AppliedDadSkin = m_AppliedChildSkin = null;

            if (string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                // Chưa vào phòng: cả 2 preview đều là nhân vật của mình.
                ApplyPreviewSkins(LocalEquippedSkin("Dad"), LocalEquippedSkin("Child"));
                return;
            }

            string self = LocalLobbyPlayerId;
            if (!string.IsNullOrEmpty(self))
            {
                m_LobbyDadSkins[self] = LocalEquippedSkin("Dad");
                m_LobbyChildSkins[self] = LocalEquippedSkin("Child");
            }
            ApplyLobbySkins();
            _ = PublishLocalSkinsAsync();
        }

        private async Task PublishLocalSkinsAsync()
        {
            string lobbyId = m_CurrentLobbyId, self = LocalLobbyPlayerId;
            if (string.IsNullOrEmpty(lobbyId) || string.IsNullOrEmpty(self)) return;
            try
            {
                await LobbyService.Instance.UpdatePlayerAsync(lobbyId, self, new UpdatePlayerOptions { Data = LocalSkinData() });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] Could not publish equipped skins: {ex.Message}");
            }
        }

        private static Dictionary<string, PlayerDataObject> LocalSkinData() => new Dictionary<string, PlayerDataObject>
        {
            { "dadSkin", new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, LocalEquippedSkin("Dad")) },
            { "childSkin", new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, LocalEquippedSkin("Child")) }
        };

        private string LobbySkinOf(Dictionary<string, string> skins, string playerId, string role)
        {
            if (!string.IsNullOrEmpty(playerId) && playerId == LocalLobbyPlayerId) return LocalEquippedSkin(role);
            return !string.IsNullOrEmpty(playerId) && skins.TryGetValue(playerId, out var skin) ? skin : string.Empty;
        }

        private void ApplyLobbySkins() => ApplyPreviewSkins(
            LobbySkinOf(m_LobbyDadSkins, m_LobbyDadUserId, "Dad"),
            LobbySkinOf(m_LobbyChildSkins, m_LobbyChildUserId, "Child"));

        private void ApplyPreviewSkins(string dadSkin, string childSkin)
        {
            dadSkin ??= string.Empty;
            childSkin ??= string.Empty;
            // Chỉ áp khi có thay đổi để vòng poll không ghi đè lúc đang thử đồ trong cửa hàng.
            if (dadSkin != m_AppliedDadSkin) { UpdatePreviewSkin("Dad", dadSkin); m_AppliedDadSkin = dadSkin; }
            if (childSkin != m_AppliedChildSkin) { UpdatePreviewSkin("Child", childSkin); m_AppliedChildSkin = childSkin; }
        }

        private void EnsurePreviewAnimator(GameObject preview)
        {
            if (preview == null) return;
            if (!preview.TryGetComponent<LobbyPreviewAnimator>(out var previewAnimator))
            {
                previewAnimator = preview.AddComponent<LobbyPreviewAnimator>();
            }
            previewAnimator.enabled = true;
            previewAnimator.Configure(lobbyIdleClips);

            // Đảm bảo các mô hình 3D mannequin trong Lobby không hiển thị HUD cá nhân.
            if (preview.TryGetComponent<CoreHUD>(out var hud))
            {
                hud.enabled = false;
            }
        }

        private void UpdatePlayerInfo()
        {
            if (m_PlayerNameLabel != null)
            {
                string name = ApiClient.IsLoggedIn
                    ? (!string.IsNullOrEmpty(ApiClient.DisplayName) ? ApiClient.DisplayName : ApiClient.Username)
                    : "Player";
                m_PlayerNameLabel.text = $"Xin chào, {name}!";
            }

            if (m_PlayerRoleLabel != null)
                m_PlayerRoleLabel.text = "Vai trò: ---";
        }

        private static string LocalDisplayName => !string.IsNullOrWhiteSpace(ApiClient.DisplayName)
            ? ApiClient.DisplayName : (!string.IsNullOrWhiteSpace(ApiClient.Username) ? ApiClient.Username : "Player");

        private static Player LocalLobbyPlayer()
        {
            var data = LocalSkinData();
            data["displayName"] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, LocalDisplayName);
            return new Player { Data = data };
        }

        private void EnsurePreviewNameplates()
        {
            if (lobbyCanvas == null) return;
            if (m_DadNameplate == null) m_DadNameplate = CreatePreviewNameplate("dad-nameplate");
            if (m_ChildNameplate == null) m_ChildNameplate = CreatePreviewNameplate("child-nameplate");
        }

        private TextMeshProUGUI CreatePreviewNameplate(string objectName)
        {
            foreach (var existing in lobbyCanvas.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (existing.name == objectName) return existing;
            var plate = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            plate.transform.SetParent(lobbyCanvas.transform, false);
            var rect = (RectTransform)plate.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(230f, 58f);
            var background = plate.GetComponent<UnityEngine.UI.Image>();
            background.color = new Color(0.04f, 0.04f, 0.05f, 0.8f);
            background.raycastTarget = false;
            var labelObject = new GameObject("label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(plate.transform, false);
            var labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(8f, 3f);
            labelRect.offsetMax = new Vector2(-8f, -3f);
            var label = labelObject.GetComponent<TextMeshProUGUI>();
            // Match the lobby's font, including its Vietnamese fallback glyphs.
            if (m_PlayerNameLabel != null) label.font = m_PlayerNameLabel.font;
            label.fontSize = 19f;
            label.fontStyle = FontStyles.Bold;
            label.color = new Color(1f, 0.85f, 0.45f);
            label.alignment = TextAlignmentOptions.Center;
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            // The lookup uses the text object name to reuse plates after script reloads.
            labelObject.name = objectName;
            return label;
        }

        private static void SetPreviewName(TextMeshProUGUI label, string displayName, string role)
        {
            if (label == null) return;
            displayName = string.IsNullOrWhiteSpace(displayName) ? "Người chơi" : displayName.Trim();
            label.text = displayName.Replace('\n', ' ').Replace('\r', ' ') + "\n" + role;
        }

        private string ResolveLobbyDisplayName(string playerId)
        {
            if (string.IsNullOrEmpty(playerId)) return null;
            if (UnityServices.State == ServicesInitializationState.Initialized &&
                AuthenticationService.Instance.IsSignedIn && playerId == AuthenticationService.Instance.PlayerId)
                return LocalDisplayName;
            return m_LobbyDisplayNames.TryGetValue(playerId, out var displayName) ? displayName : null;
        }

        private void LateUpdate()
        {
            PositionPreviewNameplate(m_DadNameplate, player1Preview);
            PositionPreviewNameplate(m_ChildNameplate, player2Preview);
        }

        private void PositionPreviewNameplate(TextMeshProUGUI label, GameObject preview)
        {
            if (label == null) return;
            var plate = label.transform.parent.gameObject;
            var camera = Camera.main;
            bool visible = preview != null && preview.activeInHierarchy && camera != null;
            if (!visible) { plate.SetActive(false); return; }
            var animator = preview.GetComponentInChildren<Animator>();
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            var anchor = head != null ? head.position : preview.transform.position + Vector3.up * 1.8f;
            var screen = camera.WorldToScreenPoint(anchor + Vector3.up * 0.3f);
            plate.SetActive(screen.z > 0f);
            if (screen.z <= 0f) return;
            var canvasCamera = lobbyCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : lobbyCanvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)lobbyCanvas.transform, screen, canvasCamera, out var point))
                ((RectTransform)plate.transform).anchoredPosition = point;
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region UI State Switching

        private void ShowMainButtons()
        {
            if (m_ChatPanel != null) m_ChatPanel.SetActive(false);
            if (m_RemoteProfileCard != null) m_RemoteProfileCard.SetActive(false);
            if (m_VoiceSettingsPanel != null) m_VoiceSettingsPanel.SetActive(false);
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(true);
            if (m_LobbyButtonsPanel != null) m_LobbyButtonsPanel.SetActive(false);
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(false);
            if (m_RoomInfoPanel != null) m_RoomInfoPanel.SetActive(false);
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(true);
        }

        private void ShowLobbyButtons()
        {
            if (m_ChatPanel != null) m_ChatPanel.SetActive(true);
            if (m_ChatScroll != null) ClearScroll(m_ChatScroll);
            m_SeenChatMessages.Clear();
            m_OwnChatMessages.Clear();
            if (m_SessionListPanel != null) m_SessionListPanel.SetActive(false);
            if (m_BottomLeftSpacer != null) m_BottomLeftSpacer.SetActive(true);
            var voice = VoiceChatManager.EnsureInstance();
            if (m_VoiceThresholdSlider != null) m_VoiceThresholdSlider.SetValueWithoutNotify(voice.Sensitivity);
            if (m_VoiceVolumeSlider != null) m_VoiceVolumeSlider.value = voice.PlaybackVolume;
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(true);
            RefreshVoiceUI();
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(false);
            if (m_LobbyButtonsPanel != null) m_LobbyButtonsPanel.SetActive(true);
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(false);
            if (m_RoomInfoPanel != null) m_RoomInfoPanel.SetActive(true);
        }

        private void ShowJoinCodePanel()
        {
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(true);
        }

        private void HideJoinCodePanel()
        {
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Tutorial Handlers

        private void OnTutorialButtonClicked()
        {
            UISoundManager.PlayClick();
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(false);
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(true);
            SelectTutorialRole(m_TutorialRoleIsDad);
        }

        private void SelectTutorialRole(bool isDad)
        {
            m_TutorialRoleIsDad = isDad;
            AmIDad = isDad;
            UISoundManager.PlayClick();

            if (m_SelectDadButton != null)
            {
                if (isDad) SetSelected(m_SelectDadButton, true);
                else SetSelected(m_SelectDadButton, false);
            }

            if (m_SelectChildButton != null)
            {
                if (!isDad) SetSelected(m_SelectChildButton, true);
                else SetSelected(m_SelectChildButton, false);
            }

            // Cập nhật mô hình preview 3D tương ứng trong Lobby
            if (player1Preview != null) player1Preview.SetActive(isDad);
            if (player2Preview != null) player2Preview.SetActive(!isDad);
            SetPreviewName(m_DadNameplate, LocalDisplayName, "CHA");
            SetPreviewName(m_ChildNameplate, LocalDisplayName, "CON");
        }

        private void OnCancelTutorialClicked()
        {
            UISoundManager.PlayCancel();
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(false);
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(true);
            SetupPreview();
        }

        private async void OnConfirmTutorialClicked()
        {
            UISoundManager.PlayConfirm();
            AmIDad = m_TutorialRoleIsDad;
            StopPolling();
            ShowToast("Đang nạp chỉ số và vào chế độ Tập Luyện...");
            
            // Tải chỉ số từ backend trước khi vào Scene Tutorial
            await CharacterStatsService.EnsureLoadedAsync();

            LobbySessionContext.Clear();
            SceneManager.LoadScene("Tutorial");
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Button Handlers

        private async void OnCreateRoomClicked()
        {
            if (m_CreateRoomButton != null) m_CreateRoomButton.interactable = false;
            ShowToast("Đang tạo phòng...");

            try
            {
                await EnsureUnityServicesReadyAsync();
                var options = new CreateLobbyOptions {
                    IsPrivate = false,
                    Player = LocalLobbyPlayer(),
                    Data = new Dictionary<string, DataObject> {
                        { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, AuthenticationService.Instance.PlayerId) },
                        { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, "") },
                        { "status", new DataObject(DataObject.VisibilityOptions.Public, "Waiting") }
                    }
                };
                var lobby = await RunLobbyCallAsync(() => LobbyService.Instance.CreateLobbyAsync("HoldMyHand", 2, options));
                
                m_CurrentLobbyId = lobby.Id;
                m_CurrentLobbyCode = lobby.LobbyCode;
                m_IsHost = true;
                AmIDad = true; // Host tạo phòng mặc định đóng vai Ba
                LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, true);

                Debug.Log($"[Lobby3D] Created Unity lobby: {lobby.LobbyCode}");
                UpdateLobbyUI(MapToFakeResponse(lobby));
                ShowLobbyButtons();
                ReceiveChatMessages(lobby);
                StartVoiceForCurrentLobby();
                StartPolling();
                UISoundManager.PlaySuccess();
                ShowToast("Phòng đã được tạo!");
            }
            catch (LobbyServiceException ex)
            {
                UISoundManager.PlayError();
                ShowToast($"Tạo phòng thất bại: {ex.Message}");
                Debug.LogError($"[Lobby3D] Create lobby error: {ex}");
            }
            finally
            {
                if (m_CreateRoomButton != null) m_CreateRoomButton.interactable = true;
            }
        }

        private void OnJoinRoomClicked()
        {
            ShowJoinCodePanel();
            if (m_JoinCodeInput != null) m_JoinCodeInput.text = "";
        }

        private void OnCancelJoinClicked()
        {
            UISoundManager.PlayCancel();
            HideJoinCodePanel();
        }

        private async void OnConfirmJoinClicked()
        {
            string code = m_JoinCodeInput?.text?.Trim().Replace(" ", "").Replace("\t", "").Replace("\r", "").Replace("\n", "").ToUpper();
            if (string.IsNullOrWhiteSpace(code))
            {
                UISoundManager.PlayError();
                ShowToast("Nhập mã phòng!");
                return;
            }

            if (m_ConfirmJoinButton != null) m_ConfirmJoinButton.interactable = false;
            ShowToast("Đang tham gia...");

            try
            {
                if (!string.IsNullOrEmpty(m_CurrentLobbyId))
                {
                    StopPolling();
                    try { await LobbyService.Instance.RemovePlayerAsync(m_CurrentLobbyId, AuthenticationService.Instance.PlayerId); } catch { }
                }

                await EnsureUnityServicesReadyAsync();
                var lobby = await RunLobbyCallAsync(() => LobbyService.Instance.JoinLobbyByCodeAsync(code, new JoinLobbyByCodeOptions { Player = LocalLobbyPlayer() }));
                
                m_CurrentLobbyId = lobby.Id;
                m_CurrentLobbyCode = lobby.LobbyCode;
                m_IsHost = false;
                LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, false);

                Debug.Log($"[Lobby3D] Joined Unity lobby: {lobby.LobbyCode}");
                HideJoinCodePanel();
                UpdateLobbyUI(MapToFakeResponse(lobby));
                ShowLobbyButtons();
                ReceiveChatMessages(lobby);
                StartVoiceForCurrentLobby();
                StartPolling();
                UISoundManager.PlaySuccess();
                ShowToast("Đã vào phòng!");
            }
            catch (LobbyServiceException ex)
            {
                UISoundManager.PlayError();
                if (ex.Reason == LobbyExceptionReason.LobbyNotFound || ex.ErrorCode == 16010 || (ex.Message != null && ex.Message.ToLower().Contains("not found")))
                {
                    ShowToast("Không tìm thấy phòng! Hãy kiểm tra lại mã hoặc phòng đã hết hạn.");
                    Debug.LogWarning($"[Lobby3D] Tham gia phòng '{code}' thất bại: Phòng không tồn tại hoặc đã hết hạn (404 Not Found).");
                }
                else
                {
                    ShowToast($"Lỗi vào phòng: {ex.Message}");
                    Debug.LogWarning($"[Lobby3D] Join lobby error: {ex.Message}");
                }
            }
            finally
            {
                if (m_ConfirmJoinButton != null) m_ConfirmJoinButton.interactable = true;
            }
        }

        private void OnCopyCodeClicked()
        {
            if (!string.IsNullOrEmpty(m_CurrentLobbyCode))
            {
                GUIUtility.systemCopyBuffer = m_CurrentLobbyCode;
                UISoundManager.PlayClick();
                ShowToast("Đã copy mã phòng!");
            }
        }

        private async void OnSwapRoleClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = false;

            try
            {
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                var currentDad = lobby.Data.ContainsKey("dadUserId") ? lobby.Data["dadUserId"].Value : "";
                var currentChild = lobby.Data.ContainsKey("childUserId") ? lobby.Data["childUserId"].Value : "";

                // Nếu currentChild đang rỗng trong Data, tìm trong lobby.Players người chơi thứ 2
                if (string.IsNullOrEmpty(currentChild) && lobby.Players.Count > 1)
                {
                    foreach (var p in lobby.Players)
                    {
                        if (p.Id != currentDad)
                        {
                            currentChild = p.Id;
                            break;
                        }
                    }
                }

                if (string.IsNullOrEmpty(currentDad) && lobby.Players.Count > 0)
                {
                    currentDad = lobby.HostId;
                }

                var options = new UpdateLobbyOptions {
                    Data = new Dictionary<string, DataObject> {
                        { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, currentChild) },
                        { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, currentDad) }
                    }
                };
                lobby = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, options);
                AmIDad = (AuthenticationService.Instance.PlayerId == currentChild);

                UpdateLobbyUI(MapToFakeResponse(lobby));
                UISoundManager.PlaySwapRole();
                ShowToast("Đã đổi vai!");
            }
            catch (System.Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast("Đổi vai thất bại!");
                Debug.LogError($"[Lobby3D] Swap error: {ex}");
            }
            finally
            {
                if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = true;
            }
        }

        private async void OnLeaveRoomClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            StopPolling();
            if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = false;

            try
            {
                await LobbyService.Instance.RemovePlayerAsync(m_CurrentLobbyId, AuthenticationService.Instance.PlayerId);
                Debug.Log($"[Lobby3D] Left Unity lobby.");
                
                LobbySessionContext.Clear();
                VoiceChatManager.Instance?.LeaveLobby();
                m_CurrentLobbyId = null;
                m_CurrentLobbyCode = null;

                SetupPreview();
                ShowMainButtons();
                UISoundManager.PlayCancel();
                ShowToast("Đã rời phòng.");
            }
            catch (System.Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast("Rời phòng thất bại!");
                Debug.LogError($"[Lobby3D] Leave error: {ex}");
            }
            finally
            {
                if (m_CreateRoomButton != null) m_CreateRoomButton.interactable = true;
                if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = true;
            }
        }

        public static bool AmIDad = true; // Lưu role của bản thân để dùng lúc Spawn

        private async void RefreshLobbyCatalog()
        {
            try { await CampaignProgress.RefreshCatalog(); }
            catch (Exception ex) { if (this) ShowToast("Chưa tải được danh sách màn. " + ex.Message); }
            if (this) RefreshCampaignSelection();
        }

        private int SelectedLevel => m_LevelChoice == 0 ? CampaignProgress.LastLevel : m_LevelChoice;
        private int SelectedCheckpoint => m_LevelChoice == 0 ? CampaignProgress.SavedCheckpoint(SelectedLevel) : 0;
        private async void ChooseCampaign(int choice)
        {
            if (m_StartingGame || (!string.IsNullOrEmpty(m_CurrentLobbyId) && !m_IsHost)) return;
            int target = choice == 0 ? CampaignProgress.LastLevel : choice;
            if (!CampaignProgress.Unlocked(target))
            {
                UISoundManager.PlayError();
                if (CampaignProgress.Available(target)) ShowToast(LockedMessage(target));
                return;
            }
            m_LevelChoice = choice;
            RefreshCampaignSelection();
            if (string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            try { await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, new UpdateLobbyOptions { Data = CampaignLobbyData() }); }
            catch (Exception ex) { ShowToast("Chưa đồng bộ lựa chọn màn. Bấm PLAY để thử lại."); Debug.LogWarning(ex.Message); }
        }
        private Dictionary<string, DataObject> CampaignLobbyData() => new Dictionary<string, DataObject>
        {
            { "campaignScene", new DataObject(DataObject.VisibilityOptions.Member, CampaignProgress.Scene(SelectedLevel)) },
            { "campaignCheckpoint", new DataObject(DataObject.VisibilityOptions.Member, SelectedCheckpoint.ToString()) }
        };
        private void RefreshCampaignSelection()
        {
            bool canChoose = !m_StartingGame && (string.IsNullOrEmpty(m_CurrentLobbyId) || m_IsHost);
            // Levels unlock in order from the host's account progress stored on the backend.
            if (m_ContinueCampaign != null) m_ContinueCampaign.interactable = canChoose && CampaignProgress.Unlocked(CampaignProgress.LastLevel);
            if (m_LevelOne != null) m_LevelOne.interactable = canChoose && CampaignProgress.Unlocked(1);
            if (m_LevelTwo != null) m_LevelTwo.interactable = canChoose && CampaignProgress.Unlocked(2);
            if (m_LevelThree != null) m_LevelThree.interactable = canChoose && CampaignProgress.Unlocked(3);
            if (m_LevelSelectionLabel != null && canChoose)
                m_LevelSelectionLabel.text = !CampaignProgress.Available(SelectedLevel) ? "Màn đã chọn chưa khả dụng."
                    : !CampaignProgress.Unlocked(SelectedLevel) ? LockedMessage(SelectedLevel)
                    : (m_LevelChoice == 0 ? "Tiếp tục: " : "Chơi từ đầu: ") + CampaignProgress.Description(SelectedLevel, SelectedCheckpoint);
        }
        private static string LockedMessage(int level)
        {
            int required = CampaignProgress.RequiredBefore(level);
            return "Màn " + level + " đang khóa. " + (required > 0 ? "Hãy vượt qua Màn " + required + " trước." : "Chưa tải được tiến trình.");
        }
        private void ReadCampaignSelection(Lobby lobby)
        {
            RefreshCampaignSelection();
            if (m_IsHost || m_LevelSelectionLabel == null) return;
            int level = lobby.Data.TryGetValue("campaignScene", out var scene) ? CampaignProgress.Level(scene.Value) : 1;
            int checkpoint = lobby.Data.TryGetValue("campaignCheckpoint", out var cp) && int.TryParse(cp.Value, out var value) ? value : 0;
            m_LevelSelectionLabel.text = "Chủ phòng chọn: " + CampaignProgress.Description(level == 0 ? 1 : level, checkpoint);
        }

        private async void OnPlayClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || !m_IsHost || m_StartingGame) return;
            m_StartingGame = true;
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(false);
            RefreshCampaignSelection();
            UISoundManager.PlayConfirm();
            if (m_PlayButton != null) m_PlayButton.interactable = false;
            if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = false;
            if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = false;
            ShowToast("Đang chuẩn bị vào game...");

            try
            {
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                if (lobby.HostId != AuthenticationService.Instance.PlayerId || lobby.Players.Count < 2)
                    throw new InvalidOperationException("Chỉ chủ phòng đủ hai người mới bắt đầu được.");
                string dadId = lobby.Data.ContainsKey("dadUserId") ? lobby.Data["dadUserId"].Value : "";
                if (string.IsNullOrEmpty(dadId)) dadId = lobby.HostId;
                AmIDad = (AuthenticationService.Instance.PlayerId == dadId);

                await CampaignProgress.RefreshCatalog();
                int level = SelectedLevel, checkpoint = SelectedCheckpoint;
                if (!CampaignProgress.Available(level))
                    throw new InvalidOperationException("Màn đã được tắt. Vui lòng chọn màn khác.");
                if (!CampaignProgress.Unlocked(level))
                    throw new InvalidOperationException(LockedMessage(level));
                var data = CampaignLobbyData();
                data["status"] = new DataObject(DataObject.VisibilityOptions.Public, "InGame");
                var options = new UpdateLobbyOptions { Data = data };
                await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, options);
                StopPolling();

                ShowToast("Đang nạp chỉ số và Load Game Scene...");

                // Đảm bảo chỉ số nhân vật đã được nạp từ Backend trước khi load scene
                await CharacterStatsService.EnsureLoadedAsync();

                // Sinh ra bộ tự động Start Session cho Host mang sang Game Scene
                GameObject bootstrapper = new GameObject("AutoSessionBootstrapper");
                DontDestroyOnLoad(bootstrapper);
                var starter = bootstrapper.AddComponent<AutoSessionStarter>();
                starter.Setup(true, m_CurrentLobbyId);

                CampaignProgress.Select(level, checkpoint);
                SceneManager.LoadScene(CampaignProgress.Scene(level));
            }
            catch (System.Exception ex)
            {
                ShowToast("Bắt đầu game thất bại: " + ex.Message);
                Debug.LogError($"[Lobby3D] Play error: {ex}");
                if (m_PlayButton != null) m_PlayButton.interactable = true;
                if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = true;
                if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = true;
                m_StartingGame = false;
                RefreshCampaignSelection();
            }
        }

        // ─── Session Browser ────────────────────────────────────
        private void OnBrowseSessionsClicked()
        {
            if (m_SessionListPanel != null) m_SessionListPanel.SetActive(true);
            if (m_BottomLeftSpacer != null) m_BottomLeftSpacer.SetActive(false);
            OnRefreshSessionsClicked();
        }

        private void OnCloseSessionsClicked()
        {
            if (m_SessionListPanel != null) m_SessionListPanel.SetActive(false);
            if (m_BottomLeftSpacer != null) m_BottomLeftSpacer.SetActive(true);
        }

        private void OnRefreshSessionsClicked()
        {
            if (m_RefreshSessionsButton != null) m_RefreshSessionsButton.interactable = false;
            ShowToast("Đang tải danh sách phòng...");

            try
            {
                // Hiện tại backend chưa có endpoint list lobbies, nên hiện thông báo
                if (m_NoSessionsLabel != null)
                    m_NoSessionsLabel.text = "Tính năng tìm phòng đang được phát triển.\nHãy dùng mã phòng để join!";
                ShowToast("");
            }
            catch (System.Exception ex)
            {
                ShowToast("Không thể tải danh sách!");
                Debug.LogError($"[Lobby3D] Refresh sessions error: {ex}");
            }
            finally
            {
                if (m_RefreshSessionsButton != null) m_RefreshSessionsButton.interactable = true;
            }
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Polling

        private void OnVoiceMicClicked()
        {
            var voice = VoiceChatManager.EnsureInstance();
            voice.SetMuted(!voice.IsMuted);
            if (voice.IsMuted && !string.IsNullOrEmpty(voice.MicError)) ShowToast(voice.MicError);
            else if (voice.IsMuted && Microphone.devices.Length == 0) ShowToast("Không tìm thấy micro.");
            RefreshVoiceUI();
        }

        private void OnVoiceSettingsClicked()
        {
            if (m_VoiceSettingsPanel == null) return;
            m_VoiceSettingsPanel.SetActive(!m_VoiceSettingsPanel.activeSelf);
        }

        private void SetVoiceMode(bool pushToTalk)
        {
            VoiceChatManager.EnsureInstance().PushToTalk = pushToTalk;
            RefreshVoiceUI();
        }

        private void Update()
        {
            var voice = VoiceChatManager.Instance;
            var focused = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            if (voice != null) voice.SuppressPushToTalk = focused != null && m_ChatInput != null && (focused == m_ChatInput.gameObject || focused.transform.IsChildOf(m_ChatInput.transform));
            RefreshVoiceUI();
        }

        private void RefreshVoiceUI()
        {
            var voice = VoiceChatManager.Instance;
            if (voice == null) return;
            bool speaking = voice.IsLocalSpeaking;
            bool blink = Mathf.Sin(Time.unscaledTime * 14f) > -0.2f;
            if (m_VoiceMicButton != null)
            {
                SetButtonText(m_VoiceMicButton, voice.IsMuted ? (string.IsNullOrEmpty(voice.MicError) ? "MIC: TẮT" : "MIC: LỖI") : voice.IsConnected ? speaking ? "MIC: ĐANG NÓI" : "MIC: BẬT" : "MIC: ĐANG KẾT NỐI");
            }
            if (m_LocalSpeakingIndicator != null) m_LocalSpeakingIndicator.gameObject.SetActive(speaking && blink);
            if (m_RemoteSpeakingIndicator != null) m_RemoteSpeakingIndicator.gameObject.SetActive(voice.IsRemoteSpeaking && blink);
            if (m_VoicePttButton != null)
            SetSelected(m_VoicePttButton, voice.PushToTalk);
            if (m_VoiceAutoButton != null)
            SetSelected(m_VoiceAutoButton, !voice.PushToTalk);
        }

        private async void StartVoiceForCurrentLobby()
        {
            try
            {
                var voice = VoiceChatManager.EnsureInstance();
                await voice.JoinLobbyAsync(m_CurrentLobbyId, m_CurrentLobbyCode, m_IsHost);
            }
            catch (Exception ex) { Debug.LogWarning($"[Lobby3D] Voice connection unavailable: {ex.Message}"); }
        }

        private async void OnChatSendClicked()
        {
            if (m_ChatSending || string.IsNullOrEmpty(m_CurrentLobbyId) || m_ChatInput == null) return;
            var content = m_ChatInput.text?.Trim();
            if (string.IsNullOrEmpty(content)) return;
            var sender = !string.IsNullOrEmpty(ApiClient.DisplayName) ? ApiClient.DisplayName : ApiClient.Username;
            var message = new ChatMessage { id = Guid.NewGuid().ToString("N"), sender = sender ?? "Player", content = content };
            m_OwnChatMessages.Add(message);
            while (m_OwnChatMessages.Count > 5) m_OwnChatMessages.RemoveAt(0);
            m_ChatSending = true;
            if (m_ChatSendButton != null) m_ChatSendButton.interactable = false;
            try
            {
                var options = new UpdatePlayerOptions {
                    Data = new Dictionary<string, PlayerDataObject> {
                        { "lobbyChat", new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, JsonUtility.ToJson(new ChatFeed { messages = m_OwnChatMessages.ToArray() })) }
                    }
                };
                await LobbyService.Instance.UpdatePlayerAsync(m_CurrentLobbyId, AuthenticationService.Instance.PlayerId, options);
                m_ChatInput.text = "";
                AddChatMessage(message);
            }
            catch (Exception ex)
            {
                m_OwnChatMessages.Remove(message);
                ShowToast($"Không gửi được tin nhắn: {ex.Message}");
            }
            finally
            {
                m_ChatSending = false;
                if (m_ChatSendButton != null) m_ChatSendButton.interactable = true;
                m_ChatInput.ActivateInputField();
            }
        }

        private void ReceiveChatMessages(Lobby lobby)
        {
            if (lobby?.Players == null) return;
            foreach (var player in lobby.Players)
            {
                if (player.Data == null || !player.Data.TryGetValue("lobbyChat", out var data) || string.IsNullOrEmpty(data.Value)) continue;
                try
                {
                    var feed = JsonUtility.FromJson<ChatFeed>(data.Value);
                    if (feed?.messages == null) continue;
                    foreach (var message in feed.messages) AddChatMessage(message);
                }
                catch (Exception ex) { Debug.LogWarning($"[Lobby3D] Invalid chat message: {ex.Message}"); }
            }
        }

        private void AddChatMessage(ChatMessage message)
        {
            if (message == null || string.IsNullOrEmpty(message.id) || !m_SeenChatMessages.Add(message.id) || m_ChatScroll?.content == null) return;
            var row = new GameObject("ChatMessage", typeof(RectTransform), typeof(TextMeshProUGUI));
            row.transform.SetParent(m_ChatScroll.content, false);
            var label = row.GetComponent<TextMeshProUGUI>();
            label.text = $"{message.sender}: {message.content}";
            label.fontSize = 12;
            label.color = new Color(0.92f, 0.92f, 0.94f);
            label.textWrappingMode = TextWrappingModes.Normal;
            row.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            while (m_ChatScroll.content.childCount > 60)
                Destroy(m_ChatScroll.content.GetChild(0).gameObject);
            Canvas.ForceUpdateCanvases();
            m_ChatScroll.verticalNormalizedPosition = 0;
        }

        private static void ClearScroll(ScrollRect scroll)
        {
            if (scroll?.content == null) return;
            foreach (Transform child in scroll.content) Destroy(child.gameObject);
        }
        private static void SetSelected(Button button, bool selected)
        {
            if (button == null) return;
            if (button.targetGraphic != null)
                button.targetGraphic.color = selected ? new Color(0.9f, 0.66f, 0.16f) : new Color(0.16f, 0.17f, 0.21f, 0.94f);
            SetButtonTextColor(button, selected ? new Color(0.08f, 0.06f, 0.02f) : Color.white);
        }
        /// <summary>
        /// Music on/off + volume bar at the top centre of the Lobby, visible on every lobby screen.
        /// Built from clones of the voice controls so it matches the existing UI style.
        /// </summary>
        private void BuildMusicControls()
        {
            if (lobbyCanvas == null || m_VoiceSettingsButton == null || m_VoiceVolumeSlider == null) return;

            var bar = new GameObject("music-controls", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)bar.transform;
            rect.SetParent(lobbyCanvas.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -24f);
            rect.sizeDelta = new Vector2(372f, 44f);
            var background = bar.GetComponent<Image>();
            var panelImage = m_VoiceSettingsPanel != null ? m_VoiceSettingsPanel.GetComponent<Image>() : null;
            if (panelImage != null)
            {
                background.sprite = panelImage.sprite;
                background.type = panelImage.type;
                background.color = panelImage.color;
            }
            else background.color = new Color(0f, 0f, 0f, 0.55f);

            m_MusicToggleButton = Instantiate(m_VoiceSettingsButton, rect);
            m_MusicToggleButton.name = "music-toggle-button";
            m_MusicToggleButton.onClick.RemoveAllListeners();
            for (int i = 0; i < m_MusicToggleButton.onClick.GetPersistentEventCount(); i++)
                m_MusicToggleButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            PlaceInBar(m_MusicToggleButton.transform, new Vector2(6f, 6f), new Vector2(124f, 32f));
            // The cloned label kept the original 174 px width: stretch it to the smaller button.
            var musicLabel = m_MusicToggleButton.GetComponentInChildren<TextMeshProUGUI>(true);
            if (musicLabel != null)
            {
                var labelRect = musicLabel.rectTransform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
                musicLabel.enableAutoSizing = true;
                musicLabel.fontSizeMax = musicLabel.fontSize;
                musicLabel.fontSizeMin = 10f;
            }
            m_MusicToggleButton.onClick.AddListener(() =>
            {
                LobbyMusicPlayer.Muted = !LobbyMusicPlayer.Muted;
                RefreshMusicUI();
            });

            m_MusicSlider = Instantiate(m_VoiceVolumeSlider, rect);
            m_MusicSlider.name = "music-volume-slider";
            m_MusicSlider.onValueChanged.RemoveAllListeners();
            for (int i = 0; i < m_MusicSlider.onValueChanged.GetPersistentEventCount(); i++)
                m_MusicSlider.onValueChanged.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            PlaceInBar(m_MusicSlider.transform, new Vector2(142f, 12f), new Vector2(220f, 20f));
            m_MusicSlider.minValue = 0f;
            m_MusicSlider.maxValue = 1f;
            m_MusicSlider.SetValueWithoutNotify(LobbyMusicPlayer.UserVolume);
            m_MusicSlider.onValueChanged.AddListener(value =>
            {
                LobbyMusicPlayer.UserVolume = value;
                // Dragging the volume up is a clear "I want music": unmute.
                if (value > 0f && LobbyMusicPlayer.Muted) LobbyMusicPlayer.Muted = false;
                RefreshMusicUI();
            });
            RefreshMusicUI();
        }

        /// <summary>
        /// The scene's slider handles carry an anchoredPosition offset (x = 110). Slider only moves the
        /// handle's anchors to the value, so that offset kept the knob 110 px right of the real value.
        /// Centre the knob on its anchor and make the fill end exactly at the value.
        /// </summary>
        private static void FixSliderVisuals(Slider slider)
        {
            if (slider == null) return;
            if (slider.handleRect != null)
            {
                slider.handleRect.pivot = new Vector2(0.5f, 0.5f);
                slider.handleRect.anchoredPosition = Vector2.zero;
            }
            if (slider.fillRect != null)
            {
                slider.fillRect.anchoredPosition = Vector2.zero;
                slider.fillRect.sizeDelta = Vector2.zero;
            }
            slider.SetValueWithoutNotify(slider.value); // re-layout handle/fill with the corrected rects
        }

        private static void PlaceInBar(Transform item, Vector2 position, Vector2 size)
        {
            var rt = (RectTransform)item;
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        private void RefreshMusicUI()
        {
            if (m_MusicToggleButton != null)
                SetButtonText(m_MusicToggleButton, LobbyMusicPlayer.Muted ? "NHẠC: TẮT" : "NHẠC: BẬT");
        }

        private static void SetButtonText(Button button, string text)
        {
            var label = button?.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.text = text;
        }
        private static void SetButtonColor(Button button, Color color)
        {
            if (button?.targetGraphic != null) button.targetGraphic.color = color;
        }
        private static void SetButtonTextColor(Button button, Color color)
        {
            var label = button?.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.color = color;
        }

        private void StartPolling()
        {
            StopPolling();
            m_PollCts = new CancellationTokenSource();
            _ = PollLobbyLoop(m_PollCts.Token);
        }

        private void StopPolling()
        {
            if (m_PollCts != null)
            {
                m_PollCts.Cancel();
                m_PollCts.Dispose();
                m_PollCts = null;
            }
        }

        private async Task PollLobbyLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && !string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                try { await Task.Delay((int)(Mathf.Clamp(pollInterval, 1f, 3f) * 1000), ct); }
                catch (TaskCanceledException) { break; }
                if (ct.IsCancellationRequested) break;

                try
                {
                    var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                    UpdateLobbyUI(MapToFakeResponse(lobby));
                    ReceiveChatMessages(lobby);
                    ReadCampaignSelection(lobby);
                    VoiceChatManager.Instance?.ApplyLobbyData(lobby.Data);

                    if (lobby.Data.ContainsKey("status") && lobby.Data["status"].Value == "InGame" && !m_IsHost)
                    {
                        StopPolling();
                        LobbySessionContext.StopHeartbeat(); // Dừng keep-alive trước khi vào game scene
                        ShowToast("Đang Load Game Scene...");

                        string dadId = lobby.Data.ContainsKey("dadUserId") ? lobby.Data["dadUserId"].Value : "";
                        if (string.IsNullOrEmpty(dadId)) dadId = lobby.HostId;
                        AmIDad = (AuthenticationService.Instance.PlayerId == dadId);

                        // Tải trước chỉ số nhân vật cho Client trước khi load scene
                        await CharacterStatsService.EnsureLoadedAsync();

                        // Sinh ra bộ tự động Start Session cho Client mang sang Game Scene
                        GameObject bootstrapper = new GameObject("AutoSessionBootstrapper");
                        DontDestroyOnLoad(bootstrapper);
                        var starter = bootstrapper.AddComponent<AutoSessionStarter>();
                        starter.Setup(false, m_CurrentLobbyId);

                        int level = lobby.Data.TryGetValue("campaignScene", out var selectedScene) ? CampaignProgress.Level(selectedScene.Value) : 1;
                        if (level == 0) level = 1;
                        int checkpoint = lobby.Data.TryGetValue("campaignCheckpoint", out var selectedCheckpoint) && int.TryParse(selectedCheckpoint.Value, out var saved) ? saved : 0;
                        CampaignProgress.Select(level, checkpoint);
                        SceneManager.LoadScene(CampaignProgress.Scene(level));
                        
                        break;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[Lobby3D] Poll Unity Lobby: {ex.Message}");
                }
            }
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region UI Helpers

        private ApiClient.LobbyResponseData MapToFakeResponse(Lobby lobby)
        {
            m_LobbyDisplayNames.Clear();
            m_LobbyDadSkins.Clear();
            m_LobbyChildSkins.Clear();
            foreach (var player in lobby.Players)
            {
                if (player.Data == null) continue;
                if (player.Data.TryGetValue("displayName", out var displayName))
                    m_LobbyDisplayNames[player.Id] = displayName.Value;
                if (player.Data.TryGetValue("dadSkin", out var dadSkin))
                    m_LobbyDadSkins[player.Id] = dadSkin.Value ?? string.Empty;
                if (player.Data.TryGetValue("childSkin", out var childSkin))
                    m_LobbyChildSkins[player.Id] = childSkin.Value ?? string.Empty;
            }
            var p2Id = lobby.Players.Count > 1 ? lobby.Players[1].Id : null;
            
            string dadId = lobby.Data.ContainsKey("dadUserId") ? lobby.Data["dadUserId"].Value : "";
            string childId = lobby.Data.ContainsKey("childUserId") ? lobby.Data["childUserId"].Value : "";

            // Nếu 1 trong 2 role đang trống, tự động điền bằng Host hoặc P2
            if (string.IsNullOrEmpty(dadId)) 
            {
                if (string.IsNullOrEmpty(childId) || childId != lobby.HostId) dadId = lobby.HostId;
                else dadId = p2Id;
            }
            if (string.IsNullOrEmpty(childId))
            {
                if (string.IsNullOrEmpty(dadId) || dadId != lobby.HostId) childId = lobby.HostId;
                else childId = p2Id;
            }

            return new ApiClient.LobbyResponseData
            {
                lobbyCode = lobby.LobbyCode,
                player1Id = lobby.HostId,
                player2Id = p2Id,
                dadUserId = dadId,
                childUserId = childId,
                status = lobby.Data.ContainsKey("status") ? lobby.Data["status"].Value : "Waiting"
            };
        }

        private void UpdateLobbyUI(ApiClient.LobbyResponseData lobby)
        {
            EnsurePreviewNameplates();
            SetPreviewName(m_DadNameplate, ResolveLobbyDisplayName(lobby.dadUserId), "CHA");
            SetPreviewName(m_ChildNameplate, ResolveLobbyDisplayName(lobby.childUserId), "CON");
            m_LobbyDadUserId = lobby.dadUserId;
            m_LobbyChildUserId = lobby.childUserId;
            ApplyLobbySkins();
            // Room code
            if (m_RoomCodeLabel != null)
                m_RoomCodeLabel.text = lobby.lobbyCode ?? "------";

            // Status
            bool hasPlayer2 = !string.IsNullOrEmpty(lobby.player2Id);
            if (m_RemoteProfileCard != null) m_RemoteProfileCard.SetActive(hasPlayer2);
            if (hasPlayer2 && m_RemotePlayerLabel != null)
            {
                string self = UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn
                    ? AuthenticationService.Instance.PlayerId : null;
                string remoteId = lobby.player1Id == self ? lobby.player2Id : lobby.player1Id;
                m_RemotePlayerLabel.text = "Người chơi " + (string.IsNullOrEmpty(remoteId) ? "2" : remoteId.Substring(0, Mathf.Min(6, remoteId.Length)));
            }
            if (m_RoomStatusLabel != null)
            {
                if (hasPlayer2)
                {
                    m_RoomStatusLabel.text = "Sẵn sàng!";
                    m_RoomStatusLabel.color = new Color(0.3f, 1f, 0.5f);
                }
                else
                {
                    m_RoomStatusLabel.text = "Đang chờ người chơi thứ 2... (1/2)";
                    m_RoomStatusLabel.color = new Color(1f, 0.8f, 0.4f);
                }
            }

            // Role display
            if (m_PlayerRoleLabel != null)
            {
                string myId = UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn
                    ? AuthenticationService.Instance.PlayerId : null;
                if (!string.IsNullOrEmpty(myId))
                {
                    if (myId == lobby.dadUserId)
                        m_PlayerRoleLabel.text = "Vai trò: Ba";
                    else if (myId == lobby.childUserId)
                        m_PlayerRoleLabel.text = "Vai trò: Con";
                    else
                        m_PlayerRoleLabel.text = "Vai trò: ---";
                }
            }

            // Player Previews:
            // player1Preview = Dad model
            // player2Preview = Child model
            bool hasDad = !string.IsNullOrEmpty(lobby.dadUserId);
            bool hasChild = !string.IsNullOrEmpty(lobby.childUserId);
            
            if (player1Preview != null)
            {
                EnsurePreviewAnimator(player1Preview);
                player1Preview.SetActive(hasDad);
            }

            if (player2Preview != null)
            {
                EnsurePreviewAnimator(player2Preview);
                player2Preview.SetActive(hasChild);
            }

            // PLAY button — chỉ enable khi đủ 2 người + status Waiting
            bool canPlay = m_IsHost && !m_StartingGame && hasPlayer2 && lobby.status == "Waiting";
            RefreshCampaignSelection();
            if (m_PlayButton != null)
            {
                m_PlayButton.interactable = canPlay && CampaignProgress.Unlocked(SelectedLevel);
                if (canPlay)
                {
                    SetButtonColor(m_PlayButton, new Color(0.90f, 0.66f, 0.16f)); // Vàng hoàng kim
                    SetButtonTextColor(m_PlayButton, new Color(0.08f, 0.06f, 0.02f)); // Chữ tối màu
                }
                else
                {
                    SetButtonColor(m_PlayButton, new Color(1f, 1f, 1f, 0.1f));
                    SetButtonTextColor(m_PlayButton, new Color(1f, 1f, 1f, 0.3f));
                }
            }

            // Swap: Chỉ Host mới được phép Swap (vì chỉ Host mới có quyền update Unity Lobby)
            if (m_SwapRoleButton != null)
                m_SwapRoleButton.interactable = m_IsHost;
        }

        private void ShowToast(string message)
        {
            if (m_ToastLabel != null)
            {
                m_ToastLabel.text = message;
                if (m_ToastPanel != null) m_ToastPanel.SetActive(!string.IsNullOrEmpty(message));
            }
        }

        #endregion
    }
}
