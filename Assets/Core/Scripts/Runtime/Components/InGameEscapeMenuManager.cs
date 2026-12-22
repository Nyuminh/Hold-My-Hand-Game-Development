using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Unity.Netcode;
using Unity.Services.Multiplayer;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Cursor = UnityEngine.Cursor;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Quản lý menu Pause / Escape khi đang ở trong scene gameplay ([BB] Core MultiplayerSession):
    /// - Lắng nghe phím ESC để bật/tắt UI Tạm dừng, khóa/mở chuột.
    /// - Nút "Tiếp tục" đóng menu và tiếp tục chơi.
    /// - Nút "Trở về sảnh chờ" (Back to Lobby): Đồng bộ đưa CẢ 2 NGƯỜI CHƠI cùng về scene Lobby.
    /// - Bất kể Host hay Client bấm thoát, cả phòng đều được điều hướng về sảnh chờ đồng bộ.
    /// - Tự động fallback đưa client về Lobby nếu Host ngắt kết nối đột ngột.
    /// </summary>
    public class InGameEscapeMenuManager : MonoBehaviour
    {
        public static InGameEscapeMenuManager Instance { get; private set; }

        private const string MsgReturnToLobby = "HMH_ReturnToLobby";
        private const string MsgRequestReturnToLobby = "HMH_RequestReturnToLobby";

        [Header("UI Document")]
        [Tooltip("UIDocument chứa InGameEscapeMenu.uxml")]
        [SerializeField] private UIDocument escapeUI;

        [Tooltip("VisualTreeAsset InGameEscapeMenu.uxml (nếu cần tự sinh)")]
        [SerializeField] private VisualTreeAsset escapeMenuUxml;

        [Header("Scene Configuration")]
        [Tooltip("Tên scene Lobby sẽ load khi thoát")]
        [SerializeField] private string lobbySceneName = "Lobby";

        // UI Elements
        private VisualElement m_Root;
        private Label m_StatusLabel;
        private Button m_ResumeButton;
        private Button m_BackToLobbyButton;
        private Button m_RestartLevelButton;
        private string m_RestartLevelOrigText;
        private float m_RestartConfirmUntil = -1f;

        private bool m_IsOpen = false;
        public bool IsOpen => m_IsOpen;
        private bool m_IsQuitting = false;
        /// <summary>Đang rời trận về sảnh (chủ động hoặc do mất kết nối).</summary>
        public bool IsLeaving => m_IsQuitting;
        private bool m_HandlersRegistered = false;
        private NetworkManager m_RegisteredNetwork;

        private CoreMovement m_LocalMovement;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            CheckSceneAndEnsureInstance(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CheckSceneAndEnsureInstance(scene);
        }

        private static void CheckSceneAndEnsureInstance(Scene scene)
        {
            if (!scene.IsValid()) return;
            string sName = scene.name.ToLower();
            if (!sName.Contains("lobby") && !sName.Contains("login"))
            {
                EnsureInstanceInScene();
            }
        }

        public static InGameEscapeMenuManager EnsureInstanceInScene()
        {
            if (Instance != null) return Instance;

            var existing = FindAnyObjectByType<InGameEscapeMenuManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var prefab = Resources.Load<GameObject>("Pfb_InGameEscapeMenu");
            if (prefab != null)
            {
                var go = Instantiate(prefab);
                go.name = "[InGameEscapeMenu]";
                Instance = go.GetComponent<InGameEscapeMenuManager>();
                Debug.Log($"[InGameEscapeMenu] Đã khởi tạo [InGameEscapeMenu] cho Scene: {SceneManager.GetActiveScene().name}");
                return Instance;
            }

            return null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            SetupUI();
        }

        private void Start()
        {
            RegisterNetworkHandlers();
        }

        private void OnEnable()
        {
            RegisterNetworkHandlers();
        }

        private void OnDisable()
        {
            UnregisterNetworkHandlers();
        }

        private void OnDestroy()
        {
            UnregisterNetworkHandlers();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnApplicationQuit() => m_IsQuitting = true;

        private void SetupUI()
        {
            if (escapeUI == null)
            {
                escapeUI = GetComponent<UIDocument>();
            }

            if (escapeUI == null)
            {
                escapeUI = gameObject.AddComponent<UIDocument>();
                if (escapeMenuUxml != null)
                {
                    escapeUI.visualTreeAsset = escapeMenuUxml;
                }
            }

            if (escapeUI == null || escapeUI.rootVisualElement == null) return;

            var root = escapeUI.rootVisualElement;
            m_Root = root.Q<VisualElement>("escape-menu-root");
            m_StatusLabel = root.Q<Label>("escape-status-label");
            m_ResumeButton = root.Q<Button>("resume-button");
            m_BackToLobbyButton = root.Q<Button>("back-to-lobby-button");

            if (m_ResumeButton != null)
            {
                m_ResumeButton.clicked -= OnResumeClicked;
                m_ResumeButton.clicked += OnResumeClicked;
            }

            if (m_BackToLobbyButton != null)
            {
                m_BackToLobbyButton.clicked -= OnBackToLobbyClicked;
                m_BackToLobbyButton.clicked += OnBackToLobbyClicked;
            }

            // Bind âm thanh Hover & Click
            var retry = root.Q<Button>("restart-stage-button");
            var restart = root.Q<Button>("restart-level-button");
            bool campaign = CampaignProgress.Level(SceneManager.GetActiveScene().name) != 0;
            if (retry != null) { retry.style.display = campaign ? DisplayStyle.Flex : DisplayStyle.None; retry.clicked += () => RestartCampaign(false); }
            if (restart != null)
            {
                m_RestartLevelButton = restart;
                m_RestartLevelOrigText = restart.text;
                restart.style.display = campaign ? DisplayStyle.Flex : DisplayStyle.None;
                restart.clicked += OnRestartLevelClicked;
            }
            UISoundManager.BindButtons(root);

            // Ban đầu ẩn menu
            if (m_Root != null)
            {
                m_Root.style.display = DisplayStyle.None;
            }
            m_IsOpen = false;
        }

        private void Update()
        {
            if (m_IsQuitting) return;

            // Đảm bảo handlers được đăng ký ngay khi NetworkManager bắt đầu listening
            if (!m_HandlersRegistered && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                RegisterNetworkHandlers();
            }

            // The intro consumes ESC for Skip, including the camera's return blend.
            if (TutorialIntroCutscene.IsAnyPlaying) return;
            // Chặn mở chồng menu ESC khi đang hiện bảng mất kết nối (tránh khóa nhầm con trỏ chuột)
            if (CoopConnectionMonitor.Instance != null && CoopConnectionMonitor.Instance.IsShowingLostPanel) return;

            if (m_RestartLevelButton != null && m_RestartConfirmUntil > 0f && Time.unscaledTime > m_RestartConfirmUntil)
            {
                m_RestartConfirmUntil = -1f;
                m_RestartLevelButton.text = m_RestartLevelOrigText;
            }

            bool escPressed = false;

#if ENABLE_INPUT_SYSTEM
            try
            {
                if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    escPressed = true;
                }
                else if (Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame)
                {
                    escPressed = true;
                }
            }
            catch { }
#endif

            if (!escPressed)
            {
                try
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        escPressed = true;
                    }
                }
                catch { }
            }

            if (escPressed)
            {
                ToggleMenu();
            }
        }

        private void OnRestartLevelClicked()
        {
            if (m_RestartLevelButton != null && Time.unscaledTime > m_RestartConfirmUntil)
            {
                m_RestartConfirmUntil = Time.unscaledTime + 3.5f;
                m_RestartLevelButton.text = "Bấm lại để xác nhận chơi lại từ đầu!";
                UISoundManager.PlayClick();
                return;
            }
            m_RestartConfirmUntil = -1f;
            if (m_RestartLevelButton != null) m_RestartLevelButton.text = m_RestartLevelOrigText;
            RestartCampaign(true);
        }

        private void RestartCampaign(bool fromBeginning)
        {
            var castle = FindAnyObjectByType<LevelThreeManager>();
            if (castle != null && castle.IsSpawned)
            {
                castle.RequestRestart(fromBeginning);
                CloseMenu();
                return;
            }
            var campaign = FindAnyObjectByType<CampaignCheckpointController>();
            if (campaign == null || !campaign.IsSpawned) return;
            campaign.RequestRestart(fromBeginning);
            CloseMenu();
        }

        public void ToggleMenu()
        {
            if (m_IsOpen)
            {
                CloseMenu();
            }
            else
            {
                OpenMenu();
            }
        }

        public void OpenMenu()
        {
            if (m_Root == null) SetupUI();
            if (m_Root == null) return;
            m_IsOpen = true;
            m_Root.style.display = DisplayStyle.Flex;

            // Mở khóa chuột
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            // Khóa di chuyển tạm thời
            SetPlayerMovementLocked(true);

            UISoundManager.PlayClick();
        }

        public void CloseMenu()
        {
            if (m_Root == null) return;
            m_IsOpen = false;
            m_Root.style.display = DisplayStyle.None;

            // Khóa lại chuột nếu không ở trong phòng chờ
            var waitRoom = FindAnyObjectByType<WaitRoomManager>();
            bool isInWaitRoom = waitRoom != null && (waitRoom.GetComponent<UIDocument>()?.rootVisualElement?.style.display == DisplayStyle.Flex);

            if (!isInWaitRoom)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                SetPlayerMovementLocked(false);
            }

            UISoundManager.PlayCancel();
        }

        private void SetPlayerMovementLocked(bool locked)
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClient != null)
            {
                var playerObj = NetworkManager.Singleton.LocalClient.PlayerObject;
                if (playerObj != null)
                {
                    if (m_LocalMovement == null)
                        m_LocalMovement = playerObj.GetComponent<CoreMovement>();

                    if (m_LocalMovement != null)
                    {
                        m_LocalMovement.enabled = !locked;
                        if (locked) m_LocalMovement.ResetMovementForces();
                    }
                }
            }
        }

        private void OnResumeClicked()
        {
            CloseMenu();
        }

        public void ReturnToLobby() => OnBackToLobbyClicked();

        private void OnBackToLobbyClicked()
        {
            if (m_IsQuitting) return;
            m_IsQuitting = true;

            UISoundManager.PlayConfirm();

            if (m_BackToLobbyButton != null) m_BackToLobbyButton.SetEnabled(false);
            if (m_ResumeButton != null) m_ResumeButton.SetEnabled(false);

            SetStatus("Đang đưa cả 2 người chơi về sảnh chờ...");

            StartCoroutine(ReturnToLobbyRoutine(isInitiator: true));
        }

        /// <summary>
        /// Về sảnh vì sự cố kết nối: hiện rõ thông báo vài giây rồi mới chuyển cảnh,
        /// và để lại một thông báo cho màn hình sảnh (CoopConnectionMonitor.PendingLobbyNotice).
        /// </summary>
        public void ReturnToLobbyAfterConnectionLoss(string status, string lobbyNotice)
        {
            if (m_IsQuitting) return;
            m_IsQuitting = true;
            CoopConnectionMonitor.PendingLobbyNotice = lobbyNotice;
            if (m_BackToLobbyButton != null) m_BackToLobbyButton.SetEnabled(false);
            if (m_ResumeButton != null) m_ResumeButton.SetEnabled(false);
            SetStatus(status);
            StartCoroutine(ReturnToLobbyRoutine(isInitiator: false, holdSeconds: 3f, connectionLost: true));
        }

        public void SetStatus(string text)
        {
            if (m_StatusLabel != null)
            {
                m_StatusLabel.text = text;
            }
        }

        #region Multiplayer 2-Player Synchronization

        private void RegisterNetworkHandlers()
        {
            if (m_HandlersRegistered || NetworkManager.Singleton == null) return;

            // Đăng ký disconnect callback
            m_RegisteredNetwork = NetworkManager.Singleton;
            // OnEnable can run before messaging is ready; repeated registration must stay idempotent.
            m_RegisteredNetwork.OnClientDisconnectCallback -= OnNetworkClientDisconnected;
            m_RegisteredNetwork.OnClientDisconnectCallback += OnNetworkClientDisconnected;

            // Đăng ký custom messaging nếu có CustomMessagingManager
            var msgMgr = NetworkManager.Singleton.CustomMessagingManager;
            if (msgMgr != null)
            {
                msgMgr.RegisterNamedMessageHandler(MsgReturnToLobby, HandleReturnToLobbyMessage);
                msgMgr.RegisterNamedMessageHandler(MsgRequestReturnToLobby, HandleRequestReturnToLobbyMessage);
                m_HandlersRegistered = true;
                Debug.Log("[InGameEscapeMenu] Đã đăng ký Network Message Handlers thành công.");
            }
        }

        private void UnregisterNetworkHandlers()
        {
            if (m_RegisteredNetwork == null) { m_HandlersRegistered = false; return; }
            m_RegisteredNetwork.OnClientDisconnectCallback -= OnNetworkClientDisconnected;
            var msgMgr = m_RegisteredNetwork.CustomMessagingManager;
            if (msgMgr != null)
            {
                msgMgr.UnregisterNamedMessageHandler(MsgReturnToLobby);
                msgMgr.UnregisterNamedMessageHandler(MsgRequestReturnToLobby);
            }

            m_HandlersRegistered = false;
            m_RegisteredNetwork = null;
        }

        /// <summary>
        /// Xử lý khi Host nhận được yêu cầu thoát phòng từ Client.
        /// </summary>
        private void HandleRequestReturnToLobbyMessage(ulong senderClientId, FastBufferReader reader)
        {
            Debug.Log($"[InGameEscapeMenu] Server nhận yêu cầu về Lobby từ Client {senderClientId}.");
            if (m_IsQuitting) return;
            m_IsQuitting = true;

            SetStatus("Người chơi cùng đã yêu cầu về sảnh. Đang chuyển cảnh...");
            StartCoroutine(ReturnToLobbyRoutine(isInitiator: true));
        }

        /// <summary>
        /// Xử lý khi Client nhận được broadcast yêu cầu về Lobby từ Host.
        /// </summary>
        private void HandleReturnToLobbyMessage(ulong senderClientId, FastBufferReader reader)
        {
            Debug.Log("[InGameEscapeMenu] Client nhận lệnh về Lobby từ Host.");
            if (m_IsQuitting) return;
            m_IsQuitting = true;

            SetStatus("Trưởng phòng đã đưa phòng về sảnh chờ...");
            StartCoroutine(ReturnToLobbyRoutine(isInitiator: false));
        }

        /// <summary>
        /// Fallback an toàn: nếu Host hoặc Client ngắt kết nối đột ngột, người còn lại sẽ tự động về Lobby.
        /// </summary>
        private void OnNetworkClientDisconnected(ulong clientId)
        {
            if (this == null || !isActiveAndEnabled || !Application.isPlaying) return;
            if (m_IsQuitting) return;

            // Nếu người bị ngắt là bản thân, hoặc người ngắt là Host (ServerClientId).
            // Người chơi cùng (Client) rớt khỏi Host do CoopConnectionMonitor xử lý: Host tạm dừng và chờ họ vào lại.
            if (clientId == NetworkManager.Singleton.LocalClientId || clientId == NetworkManager.ServerClientId)
            {
                // Client mất kết nối giữa trận co-op: CoopConnectionMonitor giữ popup "đang kết nối lại",
                // chờ có mạng trở lại rồi mới về sảnh (không về ngay với thông báo sai "Chủ phòng bị văng").
                if (!NetworkManager.Singleton.IsServer && CoopConnectionMonitor.Instance != null &&
                    CoopConnectionMonitor.Instance.HandleConnectionClosed())
                    return;

                Debug.LogWarning("[InGameEscapeMenu] Mất kết nối session. Đang tự động chuyển về Lobby...");
                CoopConnectionMonitor.DescribeConnectionClosed(out string status, out string notice);
                ReturnToLobbyAfterConnectionLoss(status, notice);
            }
        }

        private IEnumerator ReturnToLobbyRoutine(bool isInitiator, float holdSeconds = 0f, bool connectionLost = false)
        {
            // Trận có thể đang tạm dừng (timeScale = 0) do chờ người chơi cùng.
            Time.timeScale = 1f;

            // Mở menu nếu chưa mở để hiện thông báo rõ ràng
            if (!m_IsOpen && m_Root != null)
            {
                m_Root.style.display = DisplayStyle.Flex;
                m_IsOpen = true;
            }

            // Mở chuột
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            // Rời trận chủ động: không cần tự vào lại phòng này khi mở lại game.
            if (!connectionLost) LobbySessionContext.ForgetRejoin();

            // Giữ thông báo sự cố kết nối trên màn hình đủ lâu để người chơi đọc được.
            if (holdSeconds > 0f) yield return new WaitForSecondsRealtime(holdSeconds);

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                var msgMgr = NetworkManager.Singleton.CustomMessagingManager;

                if (NetworkManager.Singleton.IsServer)
                {
                    // Host cập nhật UGS Lobby về Waiting trước khi báo Client và chuyển cảnh
                    if (!string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId))
                    {
                        var updateTask = UpdateLobbyStatusToWaiting(LobbySessionContext.CurrentLobbyId);
                        while (!updateTask.IsCompleted)
                        {
                            yield return null;
                        }
                    }

                    // Host thông báo cho tất cả Client cùng về
                    if (msgMgr != null)
                    {
                        using (var writer = new FastBufferWriter(sizeof(byte), Unity.Collections.Allocator.Temp))
                        {
                            writer.WriteValueSafe((byte)1);
                            msgMgr.SendNamedMessageToAll(MsgReturnToLobby, writer);
                            Debug.Log("[InGameEscapeMenu] Host đã phát sóng lệnh ReturnToLobby cho tất cả client.");
                        }

                        // Chờ 500ms để đảm bảo gói tin mạng được gửi qua Relay tới tất cả client
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                }
                else
                {
                    // Client gửi yêu cầu lên Host
                    if (isInitiator && msgMgr != null)
                    {
                        using (var writer = new FastBufferWriter(sizeof(byte), Unity.Collections.Allocator.Temp))
                        {
                            writer.WriteValueSafe((byte)1);
                            msgMgr.SendNamedMessage(MsgRequestReturnToLobby, NetworkManager.ServerClientId, writer);
                            Debug.Log("[InGameEscapeMenu] Client đã gửi yêu cầu ReturnToLobby lên Server.");
                        }
                        // Chờ phản hồi hoặc timeout 1.5s
                        yield return new WaitForSecondsRealtime(1.2f);
                    }
                }
            }

            // Cleanup Network & Multiplayer Services (chờ hoàn tất đóng session và huỷ NetworkManager)
            var cleanupTask = CleanupNetworkSessionAsync();
            while (!cleanupTask.IsCompleted)
            {
                yield return null;
            }

            // Huỷ GameManager của ván chơi cũ để khi vào ván mới sẽ khởi tạo GameManager với scene references mới tinh
            if (GameManager.Instance != null)
            {
                Destroy(GameManager.Instance.gameObject);
            }

            yield return new WaitForSecondsRealtime(0.2f);

            // Chuyển về Scene Lobby
            Debug.Log($"[InGameEscapeMenu] Đang load scene: {lobbySceneName}");
            SceneManager.LoadScene(lobbySceneName);
        }

        private async Task UpdateLobbyStatusToWaiting(string lobbyId)
        {
            try
            {
                var options = new UpdateLobbyOptions
                {
                    Data = new System.Collections.Generic.Dictionary<string, DataObject>
                    {
                        { "status", new DataObject(DataObject.VisibilityOptions.Public, "Waiting") },
                        { "sessionId", new DataObject(DataObject.VisibilityOptions.Public, "") }
                    }
                };
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, options);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[InGameEscapeMenu] UpdateLobbyStatusToWaiting warning: {ex.Message}");
            }
        }

        private async Task CleanupNetworkSessionAsync()
        {
            try
            {
                if (MultiplayerService.Instance?.Sessions != null)
                {
                    var sessionsList = new System.Collections.Generic.List<ISession>(MultiplayerService.Instance.Sessions.Values);
                    foreach (var s in sessionsList)
                    {
                        try { await s.LeaveAsync(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[InGameEscapeMenu] LeaveAsync warning: {ex.Message}");
            }

            try
            {
                if (NetworkManager.Singleton != null)
                {
                    if (NetworkManager.Singleton.IsServer && NetworkManager.Singleton.SpawnManager != null)
                    {
                        var spawned = new List<NetworkObject>(NetworkManager.Singleton.SpawnManager.SpawnedObjectsList);
                        foreach (var no in spawned)
                        {
                            if (no != null && no.IsSpawned)
                            {
                                try { no.Despawn(true); } catch { }
                            }
                        }
                    }

                    if (NetworkManager.Singleton.IsListening)
                    {
                        NetworkManager.Singleton.Shutdown();
                    }
                    AutoSessionStarter.RestoreUnityTransport(NetworkManager.Singleton);
                    Destroy(NetworkManager.Singleton.gameObject);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[InGameEscapeMenu] NetworkManager Shutdown warning: {ex.Message}");
            }
        }

        #endregion
    }
}
