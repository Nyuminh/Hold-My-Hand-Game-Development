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
    public partial class Lobby3DManager : MonoBehaviour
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

        // Top bar (below music controls) — Network Mode (EOS P2P / LAN Direct IP / Unity Relay)
        private const string PrefNetMode = "HMH.NetMode";
        private const string PrefLanHostIp = "HMH.LanHostIp";
        private const int NetModeEosP2P = 0;
        private const int NetModeLanDirect = 1;
        private const int NetModeUnityRelay = 2;
        private GameObject m_NetModeBar;
        private Button m_NetModeToggleButton;
        private TMP_InputField m_LanIpInput;
        private int m_NetMode = NetModeEosP2P;
        private Slider m_VoiceVolumeSlider;

        // Bottom left — session list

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
        private bool m_StartingGame;
        // Save slots: GAME MỚI (đặt tên) / TIẾP TỤC (chọn phiên lưu cũ) trước khi tạo phòng.
        private Button m_ContinueGameButton;
        private GameObject m_CampaignPanel;
        private GameObject m_SaveDialog;
        private TextMeshProUGUI m_SaveDialogTitle;
        private TextMeshProUGUI m_SaveDialogMessage;
        private TMP_InputField m_SaveNameInput;
        private Button m_SaveConfirmButton;
        private Button m_SaveCancelButton;
        private Transform m_SaveListRoot;
        private string m_PendingDeleteId;
        private bool m_SaveBusy;
        // Phiên mà chủ phòng đang chơi, đọc từ Lobby data (người được mời / chủ phòng mới sau host migration).
        private int m_LobbyLevel = 1;
        private int m_LobbyCheckpoint;
        private string m_LobbySaveName;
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
            // RẤT QUAN TRỌNG: Đảm bảo chuột hiện lên để có thể click UI và dọn sạch GameManager/NetworkManager cũ từ trận trước!
            Time.timeScale = 1f;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
            CleanupStaleGameplaySingletons();

            try
            {
                await EnsureUnityServicesReadyAsync();

                Debug.Log($"[Lobby3D] Signed in to Unity Services: {AuthenticationService.Instance.PlayerId}");

                // Nếu quay về Lobby vì Chủ phòng đã bị văng -> rời khỏi phòng cũ đã chết ngay lập tức (không giữ Client kẹt trong phòng zombie!)
                if (LobbySessionContext.LeaveLobbyOnReturn)
                {
                    LobbySessionContext.LeaveLobbyOnReturn = false;
                    string deadLobbyId = LobbySessionContext.CurrentLobbyId;
                    LobbySessionContext.Clear();
                    if (!string.IsNullOrEmpty(deadLobbyId))
                    {
                        try { await LobbyService.Instance.RemovePlayerAsync(deadLobbyId, AuthenticationService.Instance.PlayerId); } catch { }
                    }
                }

                // Tự động khôi phục phòng chờ nếu vừa từ trận đấu trở về sảnh
                if (!string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId))
                {
                    _ = RestorePreservedLobbyAsync();
                }
                // Game bị tắt/crash giữa trận: mở lại thì vào lại đúng phòng; nếu trận vẫn đang diễn ra,
                // vòng poll sẽ tự đưa người chơi vào lại phiên.
                else if (LobbySessionContext.TryGetRejoin(out string rejoinLobbyId, out string rejoinCode))
                {
                    LobbySessionContext.CurrentLobbyId = rejoinLobbyId;
                    LobbySessionContext.CurrentLobbyCode = rejoinCode;
                    LobbySessionContext.IsHost = false;
                    _ = RestorePreservedLobbyAsync();
                }
                else
                {
                    ShowPendingConnectionNotice(null);
                    if (ApiClient.IsLoggedIn && !LobbySessionContext.AutoJoinSuppressed && string.IsNullOrEmpty(LobbySessionContext.HostDisconnectedPopupMessage))
                    {
                        _ = CheckCrossDeviceActiveMatchAsync();
                    }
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
            if (string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId) || m_RoomConnecting) return;
            m_RoomConnecting = true;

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
                            // Đẩy tiến độ mới nhất của phiên lưu (vừa chơi xong) để người được mời thấy đúng.
                            ReadCampaignSelection(lobby);
                            var data = CampaignLobbyData();
                            data["status"] = new DataObject(DataObject.VisibilityOptions.Public, "Waiting");
                            data["sessionId"] = new DataObject(DataObject.VisibilityOptions.Public, "");
                            var updateOptions = new UpdateLobbyOptions { Data = data, IsPrivate = true };
                            lobby = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, updateOptions);
                        }
                        catch (System.Exception updateEx)
                        {
                            Debug.LogWarning($"[Lobby3D] Host UpdateLobbyAsync warning: {updateEx.Message}");
                        }
                    }

                    if (!m_IsHost) CampaignProgress.ClearSlot();
                    ApplyLobbyState(lobby);
                    ShowLobbyButtons();
                    ReadCampaignSelection(lobby);
                    ReceiveChatMessages(lobby);
                    StartVoiceForCurrentLobby();
                    StartPolling();
                    bool matchRunning = !m_IsHost && lobby.Data != null && lobby.Data.TryGetValue("status", out var statusObj) &&
                                        statusObj.Value == "InGame" && !LobbySessionContext.AutoJoinSuppressed;
                    if (!matchRunning) LobbySessionContext.ForgetRejoin();
                    ShowPendingConnectionNotice(matchRunning
                        ? $"Đã trở lại phòng {m_CurrentLobbyCode}. Trận vẫn đang diễn ra — đang vào lại phiên chơi..."
                        : $"Đã trở lại phòng: {m_CurrentLobbyCode}");
                }
                else
                {
                    Debug.LogWarning("[Lobby3D] Không thể kết nối lại phòng cũ.");
                    bool offline = Application.internetReachability == NetworkReachability.NotReachable;
                    LobbySessionContext.Clear();
                    // KHÔNG xóa mã phòng đã lưu nếu máy đang rớt mạng — để khi có mạng lại người chơi bấm 1 nút "VÀO LẠI TRẬN" được ngay!
                    if (!offline) LobbySessionContext.ForgetRejoin();
                    ShowMainButtons();
                    ShowPendingConnectionNotice(offline
                        ? "Đang mất mạng — khi có mạng lại, bấm nút VÀO LẠI TRẬN ĐANG CHƠI phía trên!"
                        : "Không vào lại được phòng cũ (phòng đã đóng hoặc đã đủ người).");
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[Lobby3D] RestorePreservedLobbyAsync unhandled exception: {ex.Message}");
                bool offline = Application.internetReachability == NetworkReachability.NotReachable;
                LobbySessionContext.Clear();
                if (!offline) LobbySessionContext.ForgetRejoin();
                ShowMainButtons();
                ShowPendingConnectionNotice(offline
                    ? "Đang mất mạng — khi có mạng lại, bấm nút VÀO LẠI TRẬN ĐANG CHƠI phía trên!"
                    : "Không vào lại được phòng cũ.");
            }
            finally { m_RoomConnecting = false; }
        }

        /// <summary>Hiện thông báo sự cố kết nối của trận vừa rời (nếu có), kèm trạng thái phòng.</summary>
        private void ShowPendingConnectionNotice(string status)
        {
            string notice = CoopConnectionMonitor.ConsumeLobbyNotice();
            if (string.IsNullOrEmpty(notice))
            {
                if (!string.IsNullOrEmpty(status)) ShowToast(status);
                return;
            }
            UISoundManager.PlayError();
            ShowToast(string.IsNullOrEmpty(status) ? notice : notice + "\n" + status);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(RefreshLobbyCatalog));
            CancelInvoke(nameof(PollSocial));
            StopPolling();
            if (VoiceChatManager.Instance != null) VoiceChatManager.Instance.SuppressPushToTalk = false;
        }

        private void OnDestroy()
        {
            StopPolling();
            CleanupDemoHudResources();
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
            SetupCampaignPanel();
            m_SwapRoleButton = FindUI<Button>("swap-role-button");
            m_LeaveRoomButton = FindUI<Button>("leave-room-button");
            m_VoiceMicButton = FindUI<Button>("voice-mic-button");
            m_VoiceSettingsButton = FindUI<Button>("voice-settings-button");
            m_VoiceSettingsPanel = FindPanel("voice-settings-panel");
            m_VoicePttButton = FindUI<Button>("voice-ptt-button");
            m_VoiceAutoButton = FindUI<Button>("voice-auto-button");
            m_VoiceThresholdSlider = FindUI<Slider>("voice-threshold-slider");
            m_VoiceVolumeSlider = FindUI<Slider>("voice-volume-slider");
            FindPanel("session-list-panel")?.SetActive(false);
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
            SetupSaveButtons();
            if (m_JoinRoomButton != null) m_JoinRoomButton.onClick.AddListener(OnJoinRoomClicked);
            if (m_BrowseSessionsButton != null) m_BrowseSessionsButton.onClick.AddListener(() => OpenSocial(SocialTab.Rooms));
            if (m_ConfirmJoinButton != null) m_ConfirmJoinButton.onClick.AddListener(OnConfirmJoinClicked);
            if (m_CancelJoinButton != null) m_CancelJoinButton.onClick.AddListener(OnCancelJoinClicked);
            if (m_CopyCodeButton != null) m_CopyCodeButton.onClick.AddListener(OnCopyCodeClicked);
            if (m_PlayButton != null) m_PlayButton.onClick.AddListener(OnPlayButtonClicked);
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
            BuildNetworkModeControls();
            FixSliderVisuals(m_VoiceThresholdSlider);
            FixSliderVisuals(m_VoiceVolumeSlider);
            FixSliderVisuals(m_MusicSlider);
            if (m_VoiceVolumeSlider != null) m_VoiceVolumeSlider.onValueChanged.AddListener(value => VoiceChatManager.EnsureInstance().PlaybackVolume = value);
            if (m_ChatSendButton != null) m_ChatSendButton.onClick.AddListener(OnChatSendClicked);
            if (m_ChatInput != null) m_ChatInput.onSubmit.AddListener(_ => OnChatSendClicked());
            if (m_TutorialButton != null) m_TutorialButton.onClick.AddListener(OnTutorialButtonClicked);
            if (m_SelectDadButton != null) m_SelectDadButton.onClick.AddListener(() => SelectTutorialRole(true));
            if (m_SelectChildButton != null) m_SelectChildButton.onClick.AddListener(() => SelectTutorialRole(false));
            if (m_ConfirmTutorialButton != null) m_ConfirmTutorialButton.onClick.AddListener(OnConfirmTutorialClicked);
            if (m_CancelTutorialButton != null) m_CancelTutorialButton.onClick.AddListener(OnCancelTutorialClicked);

            BuildSaveDialog();

            m_StoreUIController = lobbyCanvas.GetComponentInChildren<StoreUIController>(true);
            if (m_StoreUIController == null)
            {
                m_StoreUIController = lobbyCanvas.gameObject.AddComponent<StoreUIController>();
            }

            // Góc trên phải, bên trái ô Coins và nút CỬA HÀNG của StoreUIController.
            m_BackToHomeButton = MenuButtonFactory.CreateAnchored(lobbyCanvas.transform, "back-to-home-button", "← TRANG CHỦ",
                new Vector2(165f, 42f), new Vector2(1f, 1f), new Vector2(StoreUIController.TopHomeX, -20f));
            ((RectTransform)m_BackToHomeButton.transform).anchoredPosition = new Vector2(StoreUIController.TopHomeX, -20f);
            m_BackToHomeButton.onClick.RemoveListener(OnBackToHomeClicked);
            m_BackToHomeButton.onClick.AddListener(OnBackToHomeClicked);

            ShowMainButtons();
            SetupSocial();
            SetupGiftInbox();
            SetupNotifications();
            UISoundManager.BindUGuiButtons(lobbyCanvas.transform);
        }

        /// <summary>Rời phòng (nếu đang ở trong phòng) rồi quay về màn hình trang chủ / đăng nhập.</summary>
        private async void OnBackToHomeClicked()
        {
            if (m_GoingHome || m_StartingGame || m_RoomConnecting) return;
            m_GoingHome = true;
            if (m_BackToHomeButton != null) m_BackToHomeButton.interactable = false;
            UISoundManager.PlayCancel();
            StopPolling();
            ResetLobbyTracking();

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

            _ = RemoveSocialRoomAsync();
            LobbySessionContext.Clear();
            LobbySessionContext.ForgetRejoin();
            CampaignProgress.ClearSlot();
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

            UpdateRolePedestalsVisual(false, true, false);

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
            // Mỗi lần vào / quay lại phòng đều bắt đầu ở trạng thái CHƯA sẵn sàng.
            data[ReadyKey] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, "");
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
            rect.sizeDelta = new Vector2(270f, 58f); // đủ chỗ cho "CON · CHƯA SẴN SÀNG"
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
            UpdateRolePedestalsAnimation();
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
            if (m_NetModeBar != null) m_NetModeBar.SetActive(false);
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(false);
            if (m_RoomInfoPanel != null) m_RoomInfoPanel.SetActive(false);
            if (m_CampaignPanel != null) m_CampaignPanel.SetActive(false);
            if (m_SaveDialog != null) m_SaveDialog.SetActive(false);
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(true);
        }

        private void ShowLobbyButtons()
        {
            if (m_ChatPanel != null) m_ChatPanel.SetActive(true);
            if (m_ChatScroll != null) ClearScroll(m_ChatScroll);
            m_SeenChatMessages.Clear();
            m_OwnChatMessages.Clear();
            m_SocialModal?.SetActive(false);
            var voice = VoiceChatManager.EnsureInstance();
            if (m_VoiceThresholdSlider != null) m_VoiceThresholdSlider.SetValueWithoutNotify(voice.Sensitivity);
            if (m_VoiceVolumeSlider != null) m_VoiceVolumeSlider.value = voice.PlaybackVolume;
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(true);
            RefreshVoiceUI();
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(false);
            if (m_LobbyButtonsPanel != null) m_LobbyButtonsPanel.SetActive(true);
            if (m_NetModeBar != null) m_NetModeBar.SetActive(true);
            RefreshNetworkModeUI();
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
            if (m_TutorialDialogPanel != null) m_TutorialDialogPanel.SetActive(false);
            if (m_RoomInfoPanel != null) m_RoomInfoPanel.SetActive(true);
            if (m_CampaignPanel != null) m_CampaignPanel.SetActive(true);
            if (m_SaveDialog != null) m_SaveDialog.SetActive(false);
            RefreshCampaignSelection();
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
            if (m_RoomConnecting || m_GoingHome) return;
            UISoundManager.PlayConfirm();
            AmIDad = m_TutorialRoleIsDad;
            StopPolling();
            ShowToast("Đang nạp chỉ số và vào chế độ Tập Luyện...");
            
            // Tải chỉ số từ backend trước khi vào Scene Tutorial
            await CharacterStatsService.EnsureLoadedAsync();

            LobbySessionContext.Clear();
            CampaignProgress.ClearSlot();
            SceneManager.LoadScene("Tutorial");
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Button Handlers

        /// <summary>Tạo phòng với phiên lưu đã chọn (GAME MỚI hoặc TIẾP TỤC); người được mời chơi theo phiên này.</summary>
        private async Task CreateRoomAsync()
        {
            if (m_RoomConnecting || m_GoingHome || !string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            m_RoomConnecting = true;
            SetSaveButtonsInteractable(false);
            ShowToast("Đang tạo phòng...");

            try
            {
                await EnsureUnityServicesReadyAsync();
                var data = CampaignLobbyData();
                // Bắt đầu ở trạng thái CHƯA CHỌN VAI (hiện 2 bục dấu "?" bí ẩn -> bấm chọn mới lộ nhân vật 3D!)
                data["dadUserId"] = new DataObject(DataObject.VisibilityOptions.Public, "");
                data["childUserId"] = new DataObject(DataObject.VisibilityOptions.Public, "");
                data[ExplicitRolesKey] = new DataObject(DataObject.VisibilityOptions.Public, "1");
                data["status"] = new DataObject(DataObject.VisibilityOptions.Public, "Waiting");
                var options = new CreateLobbyOptions {
                    IsPrivate = true,
                    Player = LocalLobbyPlayer(),
                    Data = data
                };
                var lobby = await RunLobbyCallAsync(() => LobbyService.Instance.CreateLobbyAsync("HoldMyHand", 2, options));
                
                m_CurrentLobbyId = lobby.Id;
                m_CurrentLobbyCode = lobby.LobbyCode;
                m_IsHost = true;
                AmIDad = true; // Host tạo phòng mặc định đóng vai Ba
                LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, true);
                ClientEventLog.Session("RoomCreated");

                Debug.Log($"[Lobby3D] Created Unity lobby: {lobby.LobbyCode}");
                ApplyLobbyState(lobby);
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
                m_RoomConnecting = false;
                SetSaveButtonsInteractable(true);
            }
        }

        private void OnJoinRoomClicked()
        {
            UISoundManager.PlayClick();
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

            await JoinRoomByCodeAsync(code);
        }

        private async Task<bool> JoinRoomByCodeAsync(string code)
        {
            code = code?.Trim().ToUpperInvariant() ?? "";
            if (string.IsNullOrEmpty(code))
            {
                UISoundManager.PlayError();
                ShowToast("Vui lòng nhập mã phòng!");
                return false;
            }
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                UISoundManager.PlayError();
                ShowToast("Máy đang mất kết nối mạng! Vui lòng kiểm tra Wi-Fi / LAN.");
                return false;
            }
            if (m_RoomConnecting || m_GoingHome || m_StartingGame || !string.IsNullOrEmpty(m_CurrentLobbyId))
            {
                ShowToast("Hãy rời phòng hiện tại trước khi vào phòng khác.");
                return false;
            }
            m_RoomConnecting = true;
            if (m_ConfirmJoinButton != null) m_ConfirmJoinButton.interactable = false;
            ShowToast("Đang tham gia...");

            try
            {
                await EnsureUnityServicesReadyAsync();
                Debug.Log($"[ROOM_JOIN_AUDIT] ATTEMPT | user={ApiClient.Username} ({ApiClient.UserId}) | code={code} | timeUtc={DateTime.UtcNow:O}");
                var lobby = await RunLobbyCallAsync(() => LobbyService.Instance.JoinLobbyByCodeAsync(code, new JoinLobbyByCodeOptions { Player = LocalLobbyPlayer() }));
                
                m_CurrentLobbyId = lobby.Id;
                m_CurrentLobbyCode = lobby.LobbyCode;
                m_IsHost = false;
                CampaignProgress.ClearSlot(); // Người được mời chơi theo phiên lưu của chủ phòng.
                LobbySessionContext.SetCurrentLobby(lobby.Id, lobby.LobbyCode, false);

                Debug.Log($"[ROOM_JOIN_AUDIT] SUCCESS | user={ApiClient.Username} ({ApiClient.UserId}) | code={lobby.LobbyCode} | players={lobby.Players?.Count ?? 0}/{lobby.MaxPlayers} | timeUtc={DateTime.UtcNow:O}");
                HideJoinCodePanel();
                ApplyLobbyState(lobby);
                ClientEventLog.Session("RoomJoined", "players", $"{lobby.Players?.Count ?? 0}/{lobby.MaxPlayers}");
                ShowLobbyButtons();
                ReadCampaignSelection(lobby);
                ReceiveChatMessages(lobby);
                StartVoiceForCurrentLobby();
                StartPolling();
                UISoundManager.PlaySuccess();
                ShowToast("Đã vào phòng!");
                return true;
            }
            catch (LobbyServiceException ex)
            {
                UISoundManager.PlayError();
                if (ex.Reason == LobbyExceptionReason.LobbyFull || ex.ErrorCode == 16006 || (ex.Message != null && ex.Message.ToLower().Contains("full")))
                {
                    ShowToast("Phòng đã đủ 2/2 người! Không thể tham gia thêm.");
                    Debug.LogWarning($"[ROOM_JOIN_AUDIT] REJECTED_FULL | user={ApiClient.Username} ({ApiClient.UserId}) | code={code} | reason={ex.Reason} ({ex.ErrorCode}) | timeUtc={DateTime.UtcNow:O}");
                }
                else if (ex.Reason == LobbyExceptionReason.LobbyLocked || (ex.Message != null && ex.Message.ToLower().Contains("locked")))
                {
                    ShowToast("Phòng đang bị khóa bởi chủ phòng! Không thể tham gia.");
                    Debug.LogWarning($"[ROOM_JOIN_AUDIT] REJECTED_LOCKED | user={ApiClient.Username} ({ApiClient.UserId}) | code={code} | reason={ex.Reason} ({ex.ErrorCode}) | timeUtc={DateTime.UtcNow:O}");
                }
                else if (ex.Reason == LobbyExceptionReason.LobbyNotFound || ex.ErrorCode == 16010 || (ex.Message != null && ex.Message.ToLower().Contains("not found")))
                {
                    ShowToast("Không tìm thấy phòng! Hãy kiểm tra lại mã hoặc phòng đã hết hạn.");
                    Debug.LogWarning($"[ROOM_JOIN_AUDIT] REJECTED_NOT_FOUND | user={ApiClient.Username} ({ApiClient.UserId}) | code={code} | timeUtc={DateTime.UtcNow:O}");
                }
                else
                {
                    ShowToast($"Lỗi vào phòng: {ex.Message}");
                    Debug.LogWarning($"[ROOM_JOIN_AUDIT] REJECTED_ERROR | user={ApiClient.Username} ({ApiClient.UserId}) | code={code} | reason={ex.Reason} | msg={ex.Message}");
                }
                return false;
            }
            finally
            {
                m_RoomConnecting = false;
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
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || m_CountingDown || m_StartingGame) return;
            if (!m_IsHost)
            {
                await SendClientSwapRequestAsync();
                return;
            }
            if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = false;

            try
            {
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                var roles = MapToFakeResponse(lobby);
                string me = AuthenticationService.Instance.PlayerId;
                string currentDad = roles.dadUserId ?? "";
                string currentChild = roles.childUserId ?? "";

                string nextDad, nextChild;
                if (string.IsNullOrEmpty(currentDad) || string.IsNullOrEmpty(currentChild) || currentDad == currentChild)
                {
                    // Cho phép Host tự chọn sẵn vai Ba hoặc Con ngay cả khi phòng mới có 1 người!
                    bool currentlyDad = (currentDad == me) || string.IsNullOrEmpty(currentChild);
                    nextDad = currentlyDad ? "" : me;
                    nextChild = currentlyDad ? me : "";
                }
                else
                {
                    nextDad = currentChild;
                    nextChild = currentDad;
                }

                var data = new Dictionary<string, DataObject> {
                    { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, nextDad) },
                    { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, nextChild) }
                };
                if (!string.IsNullOrEmpty(m_IncomingSwapReqToken))
                {
                    data[SwapRespKey] = new DataObject(DataObject.VisibilityOptions.Public, m_IncomingSwapReqToken + "|accepted");
                    m_HandledSwapReqToken = m_IncomingSwapReqToken;
                    m_IncomingSwapReqToken = "";
                }
                var options = new UpdateLobbyOptions { Data = data };
                lobby = await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, options);
                AmIDad = (me == nextDad);
                ClientEventLog.Session("RoleSwapped");

                ApplyLobbyState(lobby);
                UISoundManager.PlaySwapRole();
                ShowToast("Đã đổi vai — bạn giờ là " + (AmIDad ? "Ba." : "Con."));
            }
            catch (System.Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast(ex is InvalidOperationException ? ex.Message : "Đổi vai thất bại!");
                Debug.LogError($"[Lobby3D] Swap error: {ex}");
            }
            finally
            {
                if (this) RefreshPlayButton();
            }
        }

        private async void OnLeaveRoomClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId)) return;
            StopPolling();
            CancelStartCountdown(null);
            if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = false;

            try
            {
                await LobbyService.Instance.RemovePlayerAsync(m_CurrentLobbyId, AuthenticationService.Instance.PlayerId);
                _ = RemoveSocialRoomAsync();
                Debug.Log($"[Lobby3D] Left Unity lobby.");
                
                LobbySessionContext.Clear();
                LobbySessionContext.ForgetRejoin();
                CampaignProgress.ClearSlot();
                VoiceChatManager.Instance?.LeaveLobby();
                m_CurrentLobbyId = null;
                m_CurrentLobbyCode = null;
                ResetLobbyTracking();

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
                StartPolling();
            }
            finally
            {
                if (m_CreateRoomButton != null) m_CreateRoomButton.interactable = true;
                if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = true;
            }
        }

        public static bool AmIDad = true; // Lưu role của bản thân để dùng lúc Spawn

        // ─── Save slots: GAME MỚI / TIẾP TỤC ─────────────────────
        private static readonly Color SaveDialogBg = new Color(.045f, .065f, .09f, .97f);
        private static readonly Color SaveMutedText = new Color(.62f, .67f, .74f);

        /// <summary>Panel trong phòng chỉ còn hiện tên phiên lưu + màn/chặng; không chọn màn tự do nữa.</summary>
        private void SetupCampaignPanel()
        {
            foreach (var button in new[] { m_ContinueCampaign, m_LevelOne, m_LevelTwo, m_LevelThree })
                if (button != null) button.gameObject.SetActive(false);
            if (m_LevelSelectionLabel == null) return;
            m_CampaignPanel = m_LevelSelectionLabel.transform.parent.gameObject;
            var panel = (RectTransform)m_CampaignPanel.transform;
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, 64f);
            var label = m_LevelSelectionLabel.rectTransform;
            label.anchorMin = Vector2.zero; label.anchorMax = Vector2.one; label.pivot = new Vector2(.5f, .5f);
            label.offsetMin = new Vector2(10f, 6f); label.offsetMax = new Vector2(-10f, -6f);
            m_LevelSelectionLabel.richText = true;
            m_LevelSelectionLabel.enableAutoSizing = true;
            m_LevelSelectionLabel.fontSizeMin = 11f; m_LevelSelectionLabel.fontSizeMax = 16f;
            m_CampaignPanel.SetActive(!string.IsNullOrEmpty(m_CurrentLobbyId));
        }

        /// <summary>Nút "Tạo phòng" tách thành GAME MỚI + TIẾP TỤC (cùng hàng).</summary>
        private void SetupSaveButtons()
        {
            if (m_CreateRoomButton == null) return;
            var create = (RectTransform)m_CreateRoomButton.transform;
            var existing = create.parent.Find("continue-game-button");
            m_ContinueGameButton = existing != null ? existing.GetComponent<Button>() : Instantiate(m_CreateRoomButton, create.parent);
            m_ContinueGameButton.name = "continue-game-button";
            m_ContinueGameButton.onClick = new Button.ButtonClickedEvent();
            m_CreateRoomButton.onClick.RemoveAllListeners();
            m_CreateRoomButton.onClick.AddListener(OnNewGameClicked);
            m_ContinueGameButton.onClick.AddListener(OnContinueGameClicked);

            float half = (create.sizeDelta.x - 12f) / 2f;
            var cont = (RectTransform)m_ContinueGameButton.transform;
            cont.anchorMin = create.anchorMin; cont.anchorMax = create.anchorMax; cont.pivot = create.pivot;
            cont.sizeDelta = create.sizeDelta = new Vector2(half, create.sizeDelta.y);
            cont.anchoredPosition = create.anchoredPosition + new Vector2(half + 12f, 0f);
            SetButtonText(m_CreateRoomButton, "GAME MỚI");
            SetButtonText(m_ContinueGameButton, "TIẾP TỤC");
            // Label gốc có kích thước cố định 360px: cho co giãn theo nút để chữ không bị cắt.
            foreach (var button in new[] { m_CreateRoomButton, m_ContinueGameButton })
            {
                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label == null) continue;
                var lr = label.rectTransform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one; lr.pivot = new Vector2(.5f, .5f);
                lr.offsetMin = new Vector2(8f, 0f); lr.offsetMax = new Vector2(-8f, 0f);
                label.alignment = TextAlignmentOptions.Center;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.enableAutoSizing = true;
                label.fontSizeMin = 12f; label.fontSizeMax = 19f;
            }
        }

        private void SetSaveButtonsInteractable(bool value)
        {
            if (m_CreateRoomButton != null) m_CreateRoomButton.interactable = value;
            if (m_ContinueGameButton != null) m_ContinueGameButton.interactable = value;
        }

        private TextMeshProUGUI CreateSaveText(Transform parent, string name, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<TextMeshProUGUI>();
            if (m_PlayerNameLabel != null) text.font = m_PlayerNameLabel.font;
            text.fontSize = size; text.color = Color.white; text.alignment = align;
            text.richText = true; text.raycastTarget = false;
            return text;
        }

        private static void PlaceTop(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private const float SaveDialogWidth = 560f;

        private void BuildSaveDialog()
        {
            var old = lobbyCanvas.transform.Find("save-dialog-panel");
            if (old != null) Destroy(old.gameObject);

            m_SaveDialog = new GameObject("save-dialog-panel", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)m_SaveDialog.transform;
            rect.SetParent(lobbyCanvas.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            m_SaveDialog.GetComponent<Image>().color = SaveDialogBg;

            m_SaveDialogTitle = CreateSaveText(rect, "save-dialog-title", 22f, TextAlignmentOptions.Center);
            m_SaveDialogTitle.fontStyle = FontStyles.Bold;
            PlaceTop(m_SaveDialogTitle.rectTransform, 16f, 14f, SaveDialogWidth - 32f, 34f);

            m_SaveDialogMessage = CreateSaveText(rect, "save-dialog-message", 15f, TextAlignmentOptions.Center);
            m_SaveDialogMessage.color = SaveMutedText;

            if (m_JoinCodeInput != null)
            {
                m_SaveNameInput = Instantiate(m_JoinCodeInput, rect);
                m_SaveNameInput.name = "save-name-input";
                m_SaveNameInput.onSubmit = new TMP_InputField.SubmitEvent();
                m_SaveNameInput.onValueChanged = new TMP_InputField.OnChangeEvent();
                m_SaveNameInput.onEndEdit = new TMP_InputField.SubmitEvent();
                m_SaveNameInput.contentType = TMP_InputField.ContentType.Standard;
                m_SaveNameInput.lineType = TMP_InputField.LineType.SingleLine;
                m_SaveNameInput.characterLimit = 32;
                if (m_SaveNameInput.placeholder is TMP_Text placeholder) placeholder.text = "Tên phiên lưu...";
                m_SaveNameInput.onSubmit.AddListener(_ => OnConfirmNewGameClicked());
                PlaceTop((RectTransform)m_SaveNameInput.transform, 40f, 96f, SaveDialogWidth - 80f, 50f);
            }

            m_SaveListRoot = new GameObject("save-list", typeof(RectTransform)).transform;
            m_SaveListRoot.SetParent(rect, false);
            PlaceTop((RectTransform)m_SaveListRoot, 20f, 60f, SaveDialogWidth - 40f, 10 * 44f);

            m_SaveConfirmButton = MenuButtonFactory.CreateAnchored(rect, "save-confirm-button", "TẠO PHÒNG",
                new Vector2(200f, 46f), new Vector2(.5f, 0f), new Vector2(-110f, 16f), primary: true);
            m_SaveConfirmButton.onClick.AddListener(OnConfirmNewGameClicked);
            m_SaveCancelButton = MenuButtonFactory.CreateAnchored(rect, "save-cancel-button", "HỦY",
                new Vector2(200f, 46f), new Vector2(.5f, 0f), new Vector2(110f, 16f));
            m_SaveCancelButton.onClick.AddListener(CloseSaveDialog);

            m_SaveDialog.SetActive(false);
        }

        private void OpenSaveDialog(bool newGame, float height)
        {
            if (m_SaveDialog == null) return;
            m_PendingDeleteId = null;
            ((RectTransform)m_SaveDialog.transform).sizeDelta = new Vector2(SaveDialogWidth, height);
            if (m_SaveNameInput != null) m_SaveNameInput.gameObject.SetActive(newGame);
            m_SaveListRoot.gameObject.SetActive(!newGame);
            m_SaveConfirmButton.gameObject.SetActive(newGame);
            var cancel = (RectTransform)m_SaveCancelButton.transform;
            cancel.anchoredPosition = new Vector2(newGame ? 110f : 0f, 16f);
            if (m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(false);
            if (m_JoinCodePanel != null) m_JoinCodePanel.SetActive(false);
            m_SaveDialog.SetActive(true);
            m_SaveDialog.transform.SetAsLastSibling();
        }

        private void CloseSaveDialog()
        {
            UISoundManager.PlayCancel();
            HideSaveDialog();
        }

        private void HideSaveDialog()
        {
            if (m_SaveDialog != null) m_SaveDialog.SetActive(false);
            if (string.IsNullOrEmpty(m_CurrentLobbyId) && m_MainButtonsPanel != null) m_MainButtonsPanel.SetActive(true);
        }

        private void SetSaveMessage(string text, float y)
        {
            m_SaveDialogMessage.text = text ?? "";
            PlaceTop(m_SaveDialogMessage.rectTransform, 20f, y, SaveDialogWidth - 40f, 30f);
        }

        // GAME MỚI → đặt tên → tạo phòng (bắt đầu từ màn 1).
        private void OnNewGameClicked()
        {
            if (m_SaveBusy) return;
            UISoundManager.PlayClick();
            m_SaveDialogTitle.text = "GAME MỚI";
            SetSaveMessage("Đặt tên cho phiên lưu để dễ nhận ra khi chơi tiếp:", 54f);
            OpenSaveDialog(true, 230f);
            if (m_SaveNameInput != null)
            {
                m_SaveNameInput.text = (GameLocalization.IsEnglish ? "Journey " : "Hành trình ") + DateTime.Now.ToString("dd/MM HH:mm");
                m_SaveNameInput.ActivateInputField();
                m_SaveNameInput.selectionAnchorPosition = 0;
                m_SaveNameInput.selectionFocusPosition = m_SaveNameInput.text.Length;
            }
        }

        private async void OnConfirmNewGameClicked()
        {
            if (m_SaveBusy || m_SaveDialog == null || !m_SaveDialog.activeSelf || m_SaveNameInput == null || !m_SaveNameInput.gameObject.activeSelf) return;
            string name = (m_SaveNameInput.text ?? "").Trim();
            if (name.Length == 0)
            {
                UISoundManager.PlayError();
                SetSaveMessage("<color=#FF8A7A>Hãy nhập tên phiên lưu.</color>", 54f);
                return;
            }

            m_SaveBusy = true;
            m_SaveConfirmButton.interactable = false;
            UISoundManager.PlayConfirm();
            try
            {
                if (ApiClient.IsLoggedIn)
                {
                    SetSaveMessage("Đang tạo phiên lưu...", 54f);
                    await CampaignProgress.RefreshCatalog();
                    CampaignProgress.UseSlot(await CampaignProgress.CreateSlot(name));
                }
                else
                {
                    CampaignProgress.ClearSlot();
                    ShowToast("Chưa đăng nhập: tiến độ chỉ lưu trên máy này.");
                }
                if (!this) return;
                HideSaveDialog();
                await CreateRoomAsync();
            }
            catch (Exception ex)
            {
                UISoundManager.PlayError();
                string message = ex is ApiException api && api.StatusCode == 409
                    ? "Đã đủ số phiên lưu tối đa. Hãy xóa bớt ở mục TIẾP TỤC."
                    : "Không tạo được phiên lưu: " + ex.Message;
                if (this) SetSaveMessage("<color=#FF8A7A>" + message + "</color>", 54f);
                Debug.LogWarning("[Lobby3D] Create save failed: " + ex.Message);
            }
            finally
            {
                m_SaveBusy = false;
                if (m_SaveConfirmButton != null) m_SaveConfirmButton.interactable = true;
            }
        }

        // TIẾP TỤC → chọn phiên lưu → tạo phòng.
        private void OnContinueGameClicked()
        {
            if (m_SaveBusy) return;
            UISoundManager.PlayClick();
            if (!ApiClient.IsLoggedIn)
            {
                UISoundManager.PlayError();
                ShowToast("Cần đăng nhập để xem các phiên lưu.");
                return;
            }
            m_SaveDialogTitle.text = "TIẾP TỤC — CHỌN PHIÊN LƯU";
            OpenSaveDialog(false, 150f);
            ReloadSaveList();
        }

        private async void ReloadSaveList()
        {
            ClearSaveList();
            SetSaveMessage("Đang tải phiên lưu...", 60f);
            CampaignProgress.SaveSlot[] saves;
            try
            {
                await CampaignProgress.RefreshCatalog();
                saves = await CampaignProgress.ListSlots();
            }
            catch (Exception ex)
            {
                if (this) SetSaveMessage("<color=#FF8A7A>Không tải được phiên lưu: " + ex.Message + "</color>", 60f);
                return;
            }
            if (!this || m_SaveDialog == null || !m_SaveDialog.activeSelf || m_SaveListRoot == null || !m_SaveListRoot.gameObject.activeSelf) return;
            ClearSaveList();
            if (saves.Length == 0)
            {
                SetSaveMessage("Chưa có phiên lưu nào. Hãy chọn GAME MỚI.", 60f);
                ((RectTransform)m_SaveDialog.transform).sizeDelta = new Vector2(SaveDialogWidth, 150f);
                return;
            }
            SetSaveMessage("", 60f);
            for (int i = 0; i < saves.Length; i++) AddSaveRow(saves[i], i);
            UISoundManager.BindUGuiButtons(m_SaveListRoot);
            ((RectTransform)m_SaveDialog.transform).sizeDelta = new Vector2(SaveDialogWidth, 60f + saves.Length * 44f + 82f);
        }

        private void ClearSaveList()
        {
            if (m_SaveListRoot == null) return;
            foreach (Transform child in m_SaveListRoot) Destroy(child.gameObject);
        }

        private void AddSaveRow(CampaignProgress.SaveSlot slot, int index)
        {
            // Mỗi hàng nằm trong container riêng để tên nút không trùng khi danh sách tải lại trong cùng frame.
            var row = new GameObject("save-row-" + index, typeof(RectTransform)).transform;
            row.SetParent(m_SaveListRoot, false);
            float width = SaveDialogWidth - 40f;
            PlaceTop((RectTransform)row, 0f, index * 44f, width, 38f);

            CampaignProgress.ResumePoint(slot, out int level, out int checkpoint);
            string when = DateTime.TryParse(slot.updatedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var updated)
                ? " · " + updated.ToLocalTime().ToString("dd/MM HH:mm") : "";
            var select = MenuButtonFactory.CreateAnchored(row, "select", "", new Vector2(width - 92f, 38f), new Vector2(0f, 1f), Vector2.zero);
            var label = select.GetComponentInChildren<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.Left;
            label.text = "<b>" + slot.name + "</b>   <size=80%><color=#A6AFBB>" + CampaignProgress.Description(level, checkpoint) + when + "</color></size>";
            select.onClick.AddListener(() => OnSaveSlotChosen(slot));

            var delete = MenuButtonFactory.CreateAnchored(row, "delete", "XÓA", new Vector2(84f, 38f), new Vector2(1f, 1f), Vector2.zero);
            delete.onClick.AddListener(() => OnDeleteSaveClicked(slot, delete));
        }

        private async void OnSaveSlotChosen(CampaignProgress.SaveSlot slot)
        {
            if (m_SaveBusy) return;
            UISoundManager.PlayConfirm();
            CampaignProgress.UseSlot(slot);
            HideSaveDialog();
            await CreateRoomAsync();
        }

        private async void OnDeleteSaveClicked(CampaignProgress.SaveSlot slot, Button button)
        {
            if (m_SaveBusy) return;
            if (m_PendingDeleteId != slot.id)
            {
                // Bấm lần 2 mới xóa, tránh lỡ tay mất tiến độ.
                m_PendingDeleteId = slot.id;
                UISoundManager.PlayClick();
                SetButtonText(button, "CHẮC?");
                return;
            }
            m_SaveBusy = true;
            try
            {
                await CampaignProgress.DeleteSlot(slot.id);
                UISoundManager.PlayCancel();
                ShowToast("Đã xóa phiên lưu \"" + slot.name + "\".");
            }
            catch (Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast("Xóa phiên lưu thất bại: " + ex.Message);
            }
            finally
            {
                m_SaveBusy = false;
                m_PendingDeleteId = null;
            }
            if (this && m_SaveDialog != null && m_SaveDialog.activeSelf) ReloadSaveList();
        }

        private async void RefreshLobbyCatalog()
        {
            try { await CampaignProgress.RefreshCatalog(); }
            catch (Exception ex) { if (this) ShowToast("Chưa tải được danh sách màn. " + ex.Message); }
            if (this) RefreshCampaignSelection();
        }

        // Chủ phòng chơi theo phiên lưu đã chọn; nếu không có (host migration, offline) thì theo Lobby data.
        private void ResolveSelection(out int level, out int checkpoint)
        {
            var slot = m_IsHost ? CampaignProgress.ActiveSlot : null;
            if (slot != null) { CampaignProgress.ResumePoint(slot, out level, out checkpoint); return; }
            level = m_LobbyLevel >= 1 ? m_LobbyLevel : 1;
            checkpoint = CampaignProgress.Clamp(level, m_LobbyCheckpoint);
        }
        private int SelectedLevel { get { ResolveSelection(out int level, out _); return level; } }
        private string SelectedSaveName => (m_IsHost ? CampaignProgress.ActiveSlot?.name : null) ?? m_LobbySaveName ?? "";

        private Dictionary<string, DataObject> CampaignLobbyData()
        {
            ResolveSelection(out int level, out int checkpoint);
            return CampaignLobbyData(level, checkpoint);
        }

        private Dictionary<string, DataObject> CampaignLobbyData(int level, int checkpoint)
        {
            return new Dictionary<string, DataObject>
            {
                { "campaignScene", new DataObject(DataObject.VisibilityOptions.Member, CampaignProgress.Scene(level)) },
                { "campaignCheckpoint", new DataObject(DataObject.VisibilityOptions.Member, checkpoint.ToString()) },
                { "saveName", new DataObject(DataObject.VisibilityOptions.Member, SelectedSaveName) }
            };
        }

        private void RefreshCampaignSelection()
        {
            if (m_LevelSelectionLabel == null) return;
            ResolveSelection(out int level, out int checkpoint);
            string name = SelectedSaveName;
            string head = string.IsNullOrEmpty(name) ? "" : "Phiên lưu: <b>" + name + "</b>\n";
            int playable = CampaignProgress.PlayableFrom(level);
            m_LevelSelectionLabel.text = !CampaignProgress.Available(level) && CampaignProgress.Available(1)
                ? head + "Màn " + level + " đang tạm tắt." + (playable > 0 ? " Sẽ chơi Màn " + playable + "." : "")
                : head + (m_IsHost ? "" : "Chủ phòng chơi: ") + CampaignProgress.Description(level, checkpoint);
        }

        private void ReadCampaignSelection(Lobby lobby)
        {
            if (lobby?.Data != null)
            {
                int level = lobby.Data.TryGetValue("campaignScene", out var scene) ? CampaignProgress.Level(scene.Value) : 1;
                m_LobbyLevel = level == 0 ? 1 : level;
                m_LobbyCheckpoint = lobby.Data.TryGetValue("campaignCheckpoint", out var cp) && int.TryParse(cp.Value, out var value) ? value : 0;
                m_LobbySaveName = lobby.Data.TryGetValue("saveName", out var saveName) ? saveName.Value : null;
            }
            RefreshCampaignSelection();
        }

        private async void OnPlayClicked()
        {
            if (string.IsNullOrEmpty(m_CurrentLobbyId) || !m_IsHost || m_StartingGame) return;
            m_StartingGame = true;
            if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(false);
            RefreshCampaignSelection();
            if (m_PlayButton != null) m_PlayButton.interactable = false;
            if (m_SwapRoleButton != null) m_SwapRoleButton.interactable = false;
            if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = false;
            ShowToast("Đang chuẩn bị vào game...");

            try
            {
                await m_StatusWrite; // "Starting" của đếm ngược phải ghi xong trước, không đè lên "InGame".
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_CurrentLobbyId);
                if (lobby.HostId != AuthenticationService.Instance.PlayerId || lobby.Players.Count < 2)
                    throw new InvalidOperationException("Chỉ chủ phòng đủ hai người mới bắt đầu được.");
                var roles = MapToFakeResponse(lobby);
                // Kiểm tra lại trên dữ liệu mới nhất: người khách có thể vừa hủy sẵn sàng trong lúc đếm ngược.
                if (!IsPlayerReady(lobby, roles.player2Id, ReadySignature(lobby, roles.dadUserId, roles.childUserId)))
                    throw new InvalidOperationException("Người chơi kia chưa sẵn sàng.");
                AmIDad = (AuthenticationService.Instance.PlayerId == roles.dadUserId);

                await CampaignProgress.RefreshCatalog();
                ResolveSelection(out int level, out int checkpoint);
                if (!CampaignProgress.Available(level))
                {
                    // Mod đã tắt màn đang lưu: chuyển sang màn đang bật kế tiếp, chơi từ đầu màn.
                    int next = CampaignProgress.PlayableFrom(level);
                    if (next == 0) throw new InvalidOperationException("Màn " + level + " đang tạm tắt.");
                    ShowToast("Màn " + level + " đang tạm tắt — chuyển sang Màn " + next + ".");
                    level = next;
                    checkpoint = 0;
                }
                var data = CampaignLobbyData(level, checkpoint);
                data["status"] = new DataObject(DataObject.VisibilityOptions.Public, "InGame");
                string lanIp = GetSelectedLanIp();
                int activeMode = m_NetMode;
                string hostEosPuid = null;

                if (activeMode == NetModeEosP2P)
                {
                    ShowToast("Đang khởi tạo kết nối EOS P2P...");
                    hostEosPuid = await EosBootstrap.EnsureLoggedInAsync();
                    if (string.IsNullOrEmpty(hostEosPuid))
                    {
                        ShowToast("Chưa cấu hình EOS (5 mã) — tự chuyển sang Relay dự phòng...");
                        activeMode = NetModeUnityRelay;
                    }
                }

                if (activeMode == NetModeEosP2P)
                {
                    data[AutoSessionStarter.NetModeKey] = new DataObject(DataObject.VisibilityOptions.Public, "eos");
                    data[AutoSessionStarter.EosHostPuidKey] = new DataObject(DataObject.VisibilityOptions.Public, hostEosPuid);
                }
                else if (activeMode == NetModeLanDirect)
                {
                    data[AutoSessionStarter.NetModeKey] = new DataObject(DataObject.VisibilityOptions.Public, "lan");
                    data[AutoSessionStarter.LanIpKey] = new DataObject(DataObject.VisibilityOptions.Public, lanIp);
                    data[AutoSessionStarter.LanPortKey] = new DataObject(DataObject.VisibilityOptions.Public, AutoSessionStarter.DefaultLanPort.ToString());
                }
                else
                {
                    data[AutoSessionStarter.NetModeKey] = new DataObject(DataObject.VisibilityOptions.Public, "relay");
                }
                var options = new UpdateLobbyOptions { Data = data };
                await LobbyService.Instance.UpdateLobbyAsync(m_CurrentLobbyId, options);
                StopPolling();
                _ = RemoveSocialRoomAsync();

                ShowToast(activeMode == NetModeEosP2P
                    ? "Đang mở phòng EOS P2P (ping ~15-35ms)..."
                    : activeMode == NetModeLanDirect
                        ? $"Đang mở phòng LAN ({lanIp})..."
                        : "Đang mở phòng Relay (Singapore)...");

                // Đảm bảo chỉ số nhân vật đã được nạp từ Backend trước khi load scene
                await CharacterStatsService.EnsureLoadedAsync();

                // Sinh ra bộ tự động Start Session cho Host mang sang Game Scene
                GameObject bootstrapper = new GameObject("AutoSessionBootstrapper");
                DontDestroyOnLoad(bootstrapper);
                var starter = bootstrapper.AddComponent<AutoSessionStarter>();
                if (activeMode == NetModeEosP2P)
                    starter.SetupEosP2P(true, m_CurrentLobbyId, hostEosPuid);
                else if (activeMode == NetModeLanDirect)
                    starter.SetupDirectIp(true, m_CurrentLobbyId, lanIp, AutoSessionStarter.DefaultLanPort);
                else
                    starter.Setup(true, m_CurrentLobbyId);

                CampaignProgress.Select(level, checkpoint);
                SceneManager.LoadScene(CampaignProgress.Scene(level));
            }
            catch (System.Exception ex)
            {
                UISoundManager.PlayError();
                ShowToast("Bắt đầu game thất bại: " + ex.Message);
                Debug.LogError($"[Lobby3D] Play error: {ex}");
                if (m_LeaveRoomButton != null) m_LeaveRoomButton.interactable = true;
                m_StartingGame = false;
                if (m_StoreUIController != null) m_StoreUIController.SetStoreInteractable(true);
                QueueLobbyStatus(StatusWaiting);
                RefreshCampaignSelection();
                RefreshPlayButton();
            }
        }

        #endregion

        // ────────────────────────────────────────────────────────
        #region Polling

        private void OnVoiceMicClicked()
        {
            var voice = VoiceChatManager.EnsureInstance();
            voice.SetMuted(!voice.IsMuted);
            bool micProblem = voice.IsMuted && (!string.IsNullOrEmpty(voice.MicError) || Microphone.devices.Length == 0);
            if (micProblem) UISoundManager.PlayError();
            else if (voice.IsMuted) UISoundManager.PlayCancel();
            else UISoundManager.PlayClick();
            if (voice.IsMuted && !string.IsNullOrEmpty(voice.MicError)) ShowToast(voice.MicError);
            else if (voice.IsMuted && Microphone.devices.Length == 0) ShowToast("Không tìm thấy micro.");
            RefreshVoiceUI();
        }

        private void OnVoiceSettingsClicked()
        {
            if (m_VoiceSettingsPanel == null) return;
            UISoundManager.PlayClick();
            m_VoiceSettingsPanel.SetActive(!m_VoiceSettingsPanel.activeSelf);
        }

        private void SetVoiceMode(bool pushToTalk)
        {
            UISoundManager.PlayClick();
            VoiceChatManager.EnsureInstance().PushToTalk = pushToTalk;
            RefreshVoiceUI();
        }

        private void Update()
        {
            var voice = VoiceChatManager.Instance;
            var focused = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            if (voice != null) voice.SuppressPushToTalk = focused != null &&
                ((m_ChatInput != null && focused.transform.IsChildOf(m_ChatInput.transform)) ||
                 (m_SocialInput != null && focused.transform.IsChildOf(m_SocialInput.transform)));
            RefreshVoiceUI();
            TickToast();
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
            ClientEventLog.NoteChatSent();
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
                UISoundManager.PlayClick();
            }
            catch (Exception ex)
            {
                m_OwnChatMessages.Remove(message);
                UISoundManager.PlayError();
                ShowToast($"Không gửi được tin nhắn: {ex.Message}");
            }
            finally
            {
                m_ChatSending = false;
                if (m_ChatSendButton != null) m_ChatSendButton.interactable = true;
                m_ChatInput.ActivateInputField();
            }
        }

        /// <param name="playSound">Phát âm báo khi có tin nhắn mới của người khác (tắt ở lần nạp lịch sử chat đầu tiên).</param>
        private void ReceiveChatMessages(Lobby lobby, bool playSound = false)
        {
            if (lobby?.Players == null) return;
            bool received = false;
            string me = LocalLobbyPlayerId;
            foreach (var player in lobby.Players)
            {
                if (player.Data == null || !player.Data.TryGetValue("lobbyChat", out var data) || string.IsNullOrEmpty(data.Value)) continue;
                try
                {
                    var feed = JsonUtility.FromJson<ChatFeed>(data.Value);
                    if (feed?.messages == null) continue;
                    foreach (var message in feed.messages)
                        if (AddChatMessage(message) && player.Id != me) received = true;
                }
                catch (Exception ex) { Debug.LogWarning($"[Lobby3D] Invalid chat message: {ex.Message}"); }
            }
            if (received && playSound) UISoundManager.PlayChatMessage();
        }

        private bool AddChatMessage(ChatMessage message)
        {
            if (message == null || string.IsNullOrEmpty(message.id) || !m_SeenChatMessages.Add(message.id) || m_ChatScroll?.content == null) return false;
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
            return true;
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
                UISoundManager.PlayClick();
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

        private void BuildNetworkModeControls()
        {
            if (lobbyCanvas == null || m_VoiceSettingsButton == null) return;

            m_NetMode = Mathf.Clamp(PlayerPrefs.GetInt(PrefNetMode, NetModeEosP2P), NetModeEosP2P, NetModeUnityRelay);
            string detectedIp = AutoSessionStarter.DetectLocalLanIp();
            string savedIp = PlayerPrefs.GetString(PrefLanHostIp, "");
            string initialIp = string.IsNullOrWhiteSpace(savedIp) ? detectedIp : savedIp;

            // Khởi tạo sẵn EOSManager ở nền nếu đã có cấu hình
            EosBootstrap.EnsureManager();

            m_NetModeBar = new GameObject("network-mode-controls", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)m_NetModeBar.transform;
            rect.SetParent(lobbyCanvas.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -74f);
            rect.sizeDelta = new Vector2(372f, 40f);

            var background = m_NetModeBar.GetComponent<Image>();
            var panelImage = m_VoiceSettingsPanel != null ? m_VoiceSettingsPanel.GetComponent<Image>() : null;
            if (panelImage != null)
            {
                background.sprite = panelImage.sprite;
                background.type = panelImage.type;
                background.color = panelImage.color;
            }
            else background.color = new Color(0f, 0f, 0f, 0.55f);

            m_NetModeToggleButton = Instantiate(m_VoiceSettingsButton, rect);
            m_NetModeToggleButton.name = "net-mode-toggle-button";
            m_NetModeToggleButton.onClick.RemoveAllListeners();
            for (int i = 0; i < m_NetModeToggleButton.onClick.GetPersistentEventCount(); i++)
                m_NetModeToggleButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            PlaceInBar(m_NetModeToggleButton.transform, new Vector2(6f, 4f), new Vector2(174f, 32f));
            var toggleLabel = m_NetModeToggleButton.GetComponentInChildren<TextMeshProUGUI>(true);
            if (toggleLabel != null)
            {
                var labelRect = toggleLabel.rectTransform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
                toggleLabel.enableAutoSizing = true;
                toggleLabel.fontSizeMax = 14f;
                toggleLabel.fontSizeMin = 10f;
            }
            m_NetModeToggleButton.onClick.AddListener(() =>
            {
                if (!m_IsHost)
                {
                    UISoundManager.PlayError();
                    ShowToast("Chỉ chủ phòng mới đổi được chế độ mạng EOS P2P / LAN / Relay.");
                    return;
                }
                UISoundManager.PlayClick();
                m_NetMode = (m_NetMode + 1) % 3;
                PlayerPrefs.SetInt(PrefNetMode, m_NetMode);
                PlayerPrefs.Save();
                RefreshNetworkModeUI();
                if (m_NetMode == NetModeEosP2P)
                {
                    ShowToast(EosBootstrap.IsPlatformReady
                        ? "Mạng: EOS P2P (Online) — đục lỗ NAT ping ~15-35ms."
                        : "Mạng: EOS P2P (chưa nhập 5 mã EOS → sẽ tự dự phòng sang Relay).");
                }
                else if (m_NetMode == NetModeLanDirect)
                {
                    ShowToast($"Mạng: LAN Direct IP ({GetSelectedLanIp()}) — ping ~1-15ms cùng Wi-Fi/LAN.");
                }
                else
                {
                    ShowToast("Mạng: Unity Relay (Dự phòng Singapore).");
                }
            });

            if (m_JoinCodeInput != null)
            {
                m_LanIpInput = Instantiate(m_JoinCodeInput, rect);
                m_LanIpInput.name = "lan-ip-input";
                m_LanIpInput.onValueChanged.RemoveAllListeners();
                m_LanIpInput.onEndEdit.RemoveAllListeners();
                PlaceInBar(m_LanIpInput.transform, new Vector2(186f, 4f), new Vector2(180f, 32f));
                m_LanIpInput.characterLimit = 45;
                m_LanIpInput.contentType = TMP_InputField.ContentType.Standard;
                m_LanIpInput.text = initialIp;
                if (m_LanIpInput.textComponent != null)
                {
                    m_LanIpInput.textComponent.fontSize = 13f;
                    m_LanIpInput.textComponent.alignment = TextAlignmentOptions.Center;
                }
                if (m_LanIpInput.placeholder is TMP_Text ph)
                {
                    ph.text = detectedIp;
                    ph.fontSize = 12f;
                }
                m_LanIpInput.onEndEdit.AddListener(val =>
                {
                    string cleaned = string.IsNullOrWhiteSpace(val) ? AutoSessionStarter.DetectLocalLanIp() : val.Trim();
                    m_LanIpInput.SetTextWithoutNotify(cleaned);
                    PlayerPrefs.SetString(PrefLanHostIp, cleaned);
                    PlayerPrefs.Save();
                });
            }

            m_NetModeBar.SetActive(false);
            RefreshNetworkModeUI();
        }

        private string GetSelectedLanIp()
        {
            string val = m_LanIpInput != null ? m_LanIpInput.text?.Trim() : null;
            return string.IsNullOrWhiteSpace(val) ? AutoSessionStarter.DetectLocalLanIp() : val;
        }

        private void RefreshNetworkModeUI()
        {
            bool showIpField = m_NetMode == NetModeLanDirect && m_IsHost;
            if (m_NetModeToggleButton != null)
            {
                m_NetModeToggleButton.interactable = m_IsHost;
                PlaceInBar(m_NetModeToggleButton.transform, new Vector2(6f, 4f), showIpField ? new Vector2(174f, 32f) : new Vector2(360f, 32f));
                var label = m_NetModeToggleButton.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null)
                {
                    label.text = m_NetMode == NetModeEosP2P
                        ? "Mạng: EOS P2P (Online)"
                        : m_NetMode == NetModeLanDirect
                            ? "Mạng: LAN (Direct IP)"
                            : "Mạng: Relay (Dự phòng)";
                }
                SetButtonColor(m_NetModeToggleButton, m_NetMode == NetModeEosP2P
                    ? new Color(0.18f, 0.42f, 0.72f)
                    : m_NetMode == NetModeLanDirect
                        ? new Color(0.14f, 0.56f, 0.42f)
                        : new Color(0.28f, 0.30f, 0.36f));
            }
            if (m_LanIpInput != null)
            {
                m_LanIpInput.gameObject.SetActive(showIpField);
                m_LanIpInput.interactable = m_IsHost;
            }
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
                    if (ct.IsCancellationRequested) break;
                    ApplyLobbyState(lobby);
                    if (m_IsHost) _ = ProcessGuestRolePickIfHostAsync(lobby);
                    ReceiveChatMessages(lobby, playSound: true);
                    ReadCampaignSelection(lobby);
                    VoiceChatManager.Instance?.ApplyLobbyData(lobby.Data);

                    bool inGame = lobby.Data.ContainsKey("status") && lobby.Data["status"].Value == "InGame";
                    if (!inGame && LobbySessionContext.AutoJoinSuppressed)
                    {
                        // Chủ phòng đã đưa phòng về trạng thái chờ: lần bấm Chơi sau được tự vào như bình thường.
                        LobbySessionContext.AutoJoinSuppressed = false;
                        LobbySessionContext.AutoJoinFailures = 0;
                    }
                    if (inGame && !m_IsHost && !m_UserApprovedRejoin)
                    {
                        if (m_RoomStatusLabel != null)
                        {
                            m_RoomStatusLabel.text = "Phòng đang có trận dở dang — hãy chọn Tiếp tục hoặc Không tiếp tục.";
                            m_RoomStatusLabel.color = new Color(1f, 0.82f, 0.35f);
                        }
                        continue;
                    }

                    if (inGame && !m_IsHost)
                    {
                        StopPolling();
                        LobbySessionContext.StopHeartbeat(); // Dừng keep-alive trước khi vào game scene
                        UISoundManager.PlayCountdownGo();
                        ShowToast("Chủ phòng đã bắt đầu — đang vào trận...");

                        // Chuẩn hóa vai chính xác cả lúc vào mới lẫn lúc Rejoin (khi Host đã xóa slot trống của người rớt mạng!)
                        var roleInfo = MapToFakeResponse(lobby);
                        string myLobbyId = AuthenticationService.Instance.PlayerId;
                        if (!string.IsNullOrEmpty(roleInfo.dadUserId) && roleInfo.dadUserId == myLobbyId) AmIDad = true;
                        else if (!string.IsNullOrEmpty(roleInfo.childUserId) && roleInfo.childUserId == myLobbyId) AmIDad = false;
                        else if (!string.IsNullOrEmpty(roleInfo.dadUserId)) AmIDad = false;
                        else if (!string.IsNullOrEmpty(roleInfo.childUserId)) AmIDad = true;

                        // Tải trước chỉ số nhân vật cho Client trước khi load scene
                        await CharacterStatsService.EnsureLoadedAsync();

                        // Sinh ra bộ tự động Start Session cho Client mang sang Game Scene
                        GameObject bootstrapper = new GameObject("AutoSessionBootstrapper");
                        DontDestroyOnLoad(bootstrapper);
                        var starter = bootstrapper.AddComponent<AutoSessionStarter>();
                        string netMode = lobby.Data.TryGetValue(AutoSessionStarter.NetModeKey, out var netModeObj)
                            ? netModeObj.Value
                            : "relay";
                        if (string.Equals(netMode, "eos", StringComparison.OrdinalIgnoreCase))
                        {
                            string hostPuid = lobby.Data.TryGetValue(AutoSessionStarter.EosHostPuidKey, out var puidObj) ? puidObj.Value : null;
                            starter.SetupEosP2P(false, m_CurrentLobbyId, hostPuid);
                        }
                        else if (string.Equals(netMode, "lan", StringComparison.OrdinalIgnoreCase))
                        {
                            string lanIp = lobby.Data.TryGetValue(AutoSessionStarter.LanIpKey, out var ipObj) ? ipObj.Value : "127.0.0.1";
                            ushort lanPort = lobby.Data.TryGetValue(AutoSessionStarter.LanPortKey, out var portObj) && ushort.TryParse(portObj.Value, out var parsedPort)
                                ? parsedPort
                                : AutoSessionStarter.DefaultLanPort;
                            starter.SetupDirectIp(false, m_CurrentLobbyId, lanIp, lanPort);
                        }
                        else
                        {
                            starter.Setup(false, m_CurrentLobbyId);
                        }

                        int level = lobby.Data.TryGetValue("campaignScene", out var selectedScene) ? CampaignProgress.Level(selectedScene.Value) : 1;
                        if (level == 0) level = 1;
                        int checkpoint = lobby.Data.TryGetValue("campaignCheckpoint", out var selectedCheckpoint) && int.TryParse(selectedCheckpoint.Value, out var saved) ? saved : 0;
                        CampaignProgress.Select(level, checkpoint);
                        SceneManager.LoadScene(CampaignProgress.Scene(level));
                        
                        break;
                    }
                }
                catch (LobbyServiceException ex) when (!m_IsHost && !string.IsNullOrEmpty(m_CurrentLobbyCode) &&
                    (ex.Reason == LobbyExceptionReason.Forbidden || ex.Reason == LobbyExceptionReason.PlayerNotFound))
                {
                    // Chủ phòng đã xóa chỗ cũ của mình (sau khi rớt mạng giữa trận): vào lại phòng bằng mã.
                    Debug.LogWarning($"[Lobby3D] Không còn là thành viên phòng ({ex.Reason}), vào lại bằng mã...");
                    try
                    {
                        var rejoined = await LobbyService.Instance.JoinLobbyByCodeAsync(m_CurrentLobbyCode,
                            new JoinLobbyByCodeOptions { Player = LocalLobbyPlayer() });
                        m_CurrentLobbyId = rejoined.Id;
                        LobbySessionContext.CurrentLobbyId = rejoined.Id;
                    }
                    catch (System.Exception joinEx)
                    {
                        Debug.LogWarning($"[Lobby3D] Vào lại phòng thất bại: {joinEx.Message}");
                    }
                }
                catch (LobbyServiceException ex) when (ex.Reason == LobbyExceptionReason.LobbyNotFound)
                {
                    Debug.LogWarning("[Lobby3D] Phòng đã bị đóng.");
                    LobbySessionContext.Clear();
                    LobbySessionContext.ForgetRejoin();
                    m_CurrentLobbyId = null;
                    m_CurrentLobbyCode = null;
                    ResetLobbyTracking();
                    VoiceChatManager.Instance?.LeaveLobby();
                    SetupPreview();
                    ShowMainButtons();
                    Notice("Phòng đã bị đóng (chủ phòng rời đi hoặc phòng hết hạn).", LobbyNoticeKind.Warning);
                    break;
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
            ObserveSocialRoom(lobby);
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
            // Người thứ 2 = người không phải chủ phòng (sau khi chuyển quyền, chủ phòng không còn là Players[0]).
            string p2Id = null;
            foreach (var player in lobby.Players)
                if (player.Id != lobby.HostId) { p2Id = player.Id; break; }
            
            string dadId = lobby.Data.ContainsKey("dadUserId") ? lobby.Data["dadUserId"].Value : "";
            string childId = lobby.Data.ContainsKey("childUserId") ? lobby.Data["childUserId"].Value : "";
            m_LobbyUsesExplicitRoles = lobby.Data != null && lobby.Data.TryGetValue(ExplicitRolesKey, out var expObj) && expObj.Value == "1";

            // Chỉ tự điền role cho phòng cũ; phòng mới dùng 2 bục "?" để người chơi tự bấm chọn vai!
            if (!m_LobbyUsesExplicitRoles)
            {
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
            SetPreviewName(m_DadNameplate, ResolveLobbyDisplayName(lobby.dadUserId), NameplateRole("CHA", lobby.dadUserId, lobby.player1Id));
            SetPreviewName(m_ChildNameplate, ResolveLobbyDisplayName(lobby.childUserId), NameplateRole("CON", lobby.childUserId, lobby.player1Id));
            m_LobbyDadUserId = lobby.dadUserId;
            m_LobbyChildUserId = lobby.childUserId;
            ApplyLobbySkins();
            // Room code
            if (m_RoomCodeLabel != null)
                m_RoomCodeLabel.text = lobby.lobbyCode ?? "------";

            // Thẻ người chơi còn lại: hiện tên hiển thị thay vì mã ID.
            bool hasPlayer2 = !string.IsNullOrEmpty(lobby.player2Id);
            if (m_RemoteProfileCard != null) m_RemoteProfileCard.SetActive(hasPlayer2);
            if (hasPlayer2 && m_RemotePlayerLabel != null)
            {
                string self = LocalLobbyPlayerId;
                string remoteId = lobby.player1Id == self ? lobby.player2Id : lobby.player1Id;
                string remoteName = ResolveLobbyDisplayName(remoteId);
                m_RemotePlayerLabel.text = !string.IsNullOrWhiteSpace(remoteName)
                    ? remoteName.Trim()
                    : "Người chơi " + (string.IsNullOrEmpty(remoteId) ? "2" : remoteId.Substring(0, Mathf.Min(6, remoteId.Length)));
            }
            RefreshRoomStatusLabel();

            // Role display
            if (m_PlayerRoleLabel != null)
            {
                string myId = LocalLobbyPlayerId;
                if (!string.IsNullOrEmpty(myId))
                {
                    string role = myId == lobby.dadUserId ? "Ba" : myId == lobby.childUserId ? "Con" : "---";
                    m_PlayerRoleLabel.text = "Vai trò: " + role + (m_IsHost ? " (Chủ phòng)" : "");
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

            UpdateRolePedestalsVisual(!string.IsNullOrEmpty(m_CurrentLobbyId), hasDad, hasChild);

            // Nút chính: chủ phòng BẮT ĐẦU (chỉ khi người kia đã sẵn sàng), người khách SẴN SÀNG / HỦY.
            RefreshCampaignSelection();
            RefreshPlayButton();
            RefreshNetworkModeUI();
        }

        private void ShowToast(string message)
        {
            if (m_ToastLabel != null)
            {
                m_ToastLabel.text = message;
                if (m_ToastPanel != null) m_ToastPanel.SetActive(!string.IsNullOrEmpty(message));
            }
            // Tự ẩn sau một khoảng theo độ dài, để thông báo cũ không đứng mãi trên màn hình.
            m_ToastHideAt = string.IsNullOrEmpty(message) ? -1f : Time.unscaledTime + ToastDuration(message);
        }

        #endregion
    }
}
