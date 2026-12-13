using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;
using Cursor = UnityEngine.Cursor;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Giám sát kết nối của trận co-op 2 người trong các màn campaign (PlayScene1/2/4).
    /// - Host và Client gửi "ping" cho nhau mỗi giây qua Custom Message (chạy trên mọi transport: EOS, LAN, Relay),
    ///   nên phát hiện mất kết nối sau ~6 giây thay vì chờ transport timeout (~30 giây).
    /// - Người còn lại thấy thông báo, game tạm dừng (cần đủ 2 người). Host chờ người chơi cùng vào lại tối đa 2 phút.
    /// - Người bị rớt mạng thấy thông báo, được đưa về sảnh rồi tự vào lại phiên khi Host vẫn đang chơi.
    /// - Tắt game giữa trận: báo cho người kia biết ngay ("đã thoát game").
    /// </summary>
    public sealed class CoopConnectionMonitor : MonoBehaviour
    {
        private const string MsgPing = "HMH_CoopPing";
        private const string MsgQuit = "HMH_CoopQuit";
        private const string MsgPlaceNear = "HMH_CoopPlaceNear";

        private const float PingInterval = 1f;
        private const float LinkLostAfter = 6f;        // không nhận ping trong 6s -> coi là mất kết nối
        private const float RecoveredWithin = 2f;      // ping mới trong 2s -> kết nối đã ổn định lại
        private const float ClientGiveUpAfter = 20f;   // Client chờ Host tối đa 20s rồi về sảnh để vào lại
        private const float HostWaitSeconds = 120f;    // Host chờ người chơi cùng vào lại tối đa 2 phút
        private const float SceneEventGrace = 15f;     // đang chuyển màn: máy kia có thể khựng vài giây khi load

        public static CoopConnectionMonitor Instance { get; private set; }

        /// <summary>Thông báo hiển thị một lần ở sảnh sau khi rời trận vì sự cố kết nối.</summary>
        public static string PendingLobbyNotice { get; set; }

        public static string ConsumeLobbyNotice()
        {
            string notice = PendingLobbyNotice;
            PendingLobbyNotice = null;
            return notice;
        }

        private enum LinkState { Connecting, Playing, PartnerLost, HostLost }

        private LinkState m_State = LinkState.Connecting;
        private float m_StateSince;
        private float m_LastHeard = -100f;
        private float m_NextPing;
        private float m_LastSceneEvent = -100f;
        private ulong m_PartnerClientId = ulong.MaxValue;
        private bool m_PartnerDropped, m_PartnerQuit, m_HostQuit;
        private bool m_Leaving, m_Paused, m_QuitPending, m_QuitApproved;
        private string m_Banner;
        private float m_BannerUntil;

        private NetworkManager m_Net;
        private CustomMessagingManager m_Messaging;
        private NetworkSceneManager m_SceneManager;

        private GUIStyle m_TitleStyle, m_BodyStyle, m_ButtonStyle, m_BannerStyle;

        /// <summary>Đã từng chơi cùng người kia trong lần kết nối này (đã qua phòng chờ).</summary>
        public bool HadPartner => m_State != LinkState.Connecting;

        private static bool OwnNetworkDown => Application.internetReachability == NetworkReachability.NotReachable;

        #region Lifecycle

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single || !scene.IsValid()) return;
            bool coopLevel = CampaignProgress.Level(scene.name) != 0 &&
                             !string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId);
            if (coopLevel)
            {
                if (Instance == null)
                {
                    var go = new GameObject("[CoopConnectionMonitor]");
                    DontDestroyOnLoad(go);
                    go.AddComponent<CoopConnectionMonitor>();
                }
                Instance.OnLevelLoaded(scene.name);
            }
            else if (Instance != null)
            {
                Destroy(Instance.gameObject);
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            m_StateSince = Time.realtimeSinceStartup;
            Application.wantsToQuit += OnWantsToQuit;
        }

        private void OnDestroy()
        {
            Application.wantsToQuit -= OnWantsToQuit;
            Unhook();
            SetPaused(false);
            if (Instance == this) Instance = null;
        }

        private void OnLevelLoaded(string sceneName)
        {
            m_LastSceneEvent = Time.realtimeSinceStartup;
            // Màn mới sau khi chuyển màn: cập nhật Lobby để người vào lại tải đúng màn đang chơi.
            if (LobbySessionContext.IsHost) _ = PublishCurrentLevelAsync(sceneName);
        }

        private static async Task PublishCurrentLevelAsync(string sceneName)
        {
            string lobbyId = LobbySessionContext.CurrentLobbyId;
            if (string.IsNullOrEmpty(lobbyId)) return;
            try
            {
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, new UpdateLobbyOptions
                {
                    Data = new Dictionary<string, DataObject>
                    {
                        { "campaignScene", new DataObject(DataObject.VisibilityOptions.Member, sceneName) }
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CoopConnection] Không cập nhật được màn đang chơi lên Lobby: {ex.Message}");
            }
        }

        #endregion

        #region Network hooks

        private void Hook(NetworkManager net)
        {
            Unhook();
            if (net == null || net.CustomMessagingManager == null) return;
            m_Net = net;
            m_Messaging = net.CustomMessagingManager;
            m_Messaging.RegisterNamedMessageHandler(MsgPing, OnPingMessage);
            m_Messaging.RegisterNamedMessageHandler(MsgQuit, OnQuitMessage);
            m_Messaging.RegisterNamedMessageHandler(MsgPlaceNear, OnPlaceNearMessage);
            net.OnClientDisconnectCallback += OnClientDisconnect;
        }

        private void Unhook()
        {
            if (m_Messaging != null)
            {
                try
                {
                    m_Messaging.UnregisterNamedMessageHandler(MsgPing);
                    m_Messaging.UnregisterNamedMessageHandler(MsgQuit);
                    m_Messaging.UnregisterNamedMessageHandler(MsgPlaceNear);
                }
                catch { }
            }
            if (m_SceneManager != null) m_SceneManager.OnSceneEvent -= OnSceneEvent;
            if (m_Net != null) m_Net.OnClientDisconnectCallback -= OnClientDisconnect;
            m_Messaging = null;
            m_SceneManager = null;
            m_Net = null;
        }

        private void OnSceneEvent(SceneEvent sceneEvent) => m_LastSceneEvent = Time.realtimeSinceStartup;

        private void OnPingMessage(ulong senderClientId, FastBufferReader reader)
        {
            m_LastHeard = Time.realtimeSinceStartup;
            if (m_Net != null && m_Net.IsServer) m_PartnerClientId = senderClientId;
        }

        private void OnClientDisconnect(ulong clientId)
        {
            var net = m_Net;
            if (net == null || !net.IsServer || clientId == net.LocalClientId) return;
            if (m_Leaving || m_State == LinkState.Connecting) return;
            m_PartnerDropped = true;
            if (m_State == LinkState.Playing) EnterPartnerLost();
            // Giải phóng chỗ trong phòng (Lobby + Relay session) để người chơi cùng vào lại được, kể cả khi mở lại game.
            _ = ForgetDepartedPartnerAsync();
        }

        private void Send(string message, ulong target, NetworkDelivery delivery)
        {
            if (m_Messaging == null) return;
            using (var writer = new FastBufferWriter(sizeof(byte), Allocator.Temp))
            {
                writer.WriteValueSafe((byte)1);
                try { m_Messaging.SendNamedMessage(message, target, writer, delivery); }
                catch (Exception ex) { Debug.LogWarning($"[CoopConnection] Gửi {message} lỗi: {ex.Message}"); }
            }
        }

        private void SendToPartners(string message, NetworkDelivery delivery)
        {
            var net = m_Net;
            if (net == null || !net.IsListening) return;
            if (net.IsServer)
            {
                foreach (ulong id in net.ConnectedClientsIds.ToArray())
                    if (id != net.LocalClientId) Send(message, id, delivery);
            }
            else if (net.IsConnectedClient)
            {
                Send(message, NetworkManager.ServerClientId, delivery);
            }
        }

        #endregion

        #region State machine

        private void Update()
        {
            var menu = InGameEscapeMenuManager.Instance;
            if (m_Leaving || (menu != null && menu.IsLeaving))
            {
                m_Leaving = true;
                SetPaused(false);
                return;
            }

            var net = NetworkManager.Singleton;
            // Kết nối đã đóng hẳn: InGameEscapeMenuManager nhận OnClientDisconnect và đưa về sảnh kèm thông báo.
            if (net == null || !net.IsListening) return;
            if (m_Net != net || m_Messaging != net.CustomMessagingManager) Hook(net);
            if (m_SceneManager == null && net.SceneManager != null)
            {
                m_SceneManager = net.SceneManager;
                m_SceneManager.OnSceneEvent += OnSceneEvent;
            }

            float now = Time.realtimeSinceStartup;
            if (now >= m_NextPing)
            {
                m_NextPing = now + PingInterval;
                SendToPartners(MsgPing, NetworkDelivery.Unreliable);
            }

            if (net.IsServer) UpdateHost(net, now);
            else UpdateClient(net, now);
        }

        private bool InSceneGrace(float now) => now - m_LastSceneEvent < SceneEventGrace;

        private void Enter(LinkState state)
        {
            m_State = state;
            m_StateSince = Time.realtimeSinceStartup;
        }

        private void UpdateHost(NetworkManager net, float now)
        {
            bool partnerConnected = net.ConnectedClientsIds.Any(id => id != net.LocalClientId);
            switch (m_State)
            {
                case LinkState.Connecting:
                    if (partnerConnected && now - m_LastHeard < RecoveredWithin + PingInterval) Enter(LinkState.Playing);
                    break;
                case LinkState.Playing:
                    if (!partnerConnected || m_PartnerQuit || (now - m_LastHeard > LinkLostAfter && !InSceneGrace(now)))
                    {
                        if (!partnerConnected) m_PartnerDropped = true;
                        EnterPartnerLost();
                    }
                    break;
                case LinkState.PartnerLost:
                    if (partnerConnected && now - m_LastHeard < RecoveredWithin && PartnerSpawned(net)) RecoverHost();
                    else if (now - m_StateSince > HostWaitSeconds)
                        LeaveForLobby("Người chơi cùng không quay lại. Đang đưa bạn về sảnh...",
                            (m_PartnerQuit ? "Người chơi cùng đã thoát game" : "Người chơi cùng mất kết nối") +
                            " và không quay lại sau 2 phút. Tiến trình đã được lưu ở checkpoint gần nhất — " +
                            "khi đủ 2 người, bấm Chơi để tiếp tục.");
                    break;
            }
        }

        private bool PartnerSpawned(NetworkManager net) =>
            net.ConnectedClients.TryGetValue(m_PartnerClientId, out var client) && client.PlayerObject != null;

        private void EnterPartnerLost()
        {
            Enter(LinkState.PartnerLost);
            SetPaused(true);
            Debug.LogWarning("[CoopConnection] Người chơi cùng mất kết nối / thoát game. Tạm dừng và chờ vào lại.");
        }

        private void RecoverHost()
        {
            bool rejoined = m_PartnerDropped;
            m_PartnerDropped = false;
            m_PartnerQuit = false;
            Enter(LinkState.Playing);
            SetPaused(false);
            ShowBanner(rejoined ? "Người chơi cùng đã vào lại phiên chơi!" : "Kết nối đã ổn định trở lại.");
            if (rejoined) StartCoroutine(SyncRejoinedPartner(m_PartnerClientId));
        }

        private void UpdateClient(NetworkManager net, float now)
        {
            switch (m_State)
            {
                case LinkState.Connecting:
                    if (net.IsConnectedClient && now - m_LastHeard < RecoveredWithin + PingInterval)
                    {
                        Enter(LinkState.Playing);
                        LobbySessionContext.AutoJoinFailures = 0;
                        LobbySessionContext.AutoJoinSuppressed = false;
                        LobbySessionContext.RememberForRejoin();
                    }
                    break;
                case LinkState.Playing:
                    if (now - m_LastHeard > LinkLostAfter && !InSceneGrace(now))
                    {
                        Enter(LinkState.HostLost);
                        SetPaused(true);
                        Debug.LogWarning("[CoopConnection] Mất liên lạc với chủ phòng. Tạm dừng và thử kết nối lại.");
                    }
                    break;
                case LinkState.HostLost:
                    if (now - m_LastHeard < RecoveredWithin)
                    {
                        Enter(LinkState.Playing);
                        SetPaused(false);
                        ShowBanner("Kết nối đã ổn định trở lại.");
                    }
                    else if (now - m_StateSince > ClientGiveUpAfter)
                    {
                        DescribeConnectionClosed(out string status, out string notice);
                        LeaveForLobby(status, notice);
                    }
                    break;
            }
        }

        /// <summary>Nội dung thông báo khi kết nối của Client với Host bị đóng (dùng cả ở InGameEscapeMenuManager).</summary>
        public static void DescribeConnectionClosed(out string status, out string lobbyNotice)
        {
            var monitor = Instance;
            if (monitor != null && monitor.m_HostQuit)
            {
                LobbySessionContext.AutoJoinSuppressed = true;
                status = "Chủ phòng đã thoát game. Đang đưa bạn về sảnh...";
                lobbyNotice = "Chủ phòng đã thoát game. Tiến trình được lưu ở checkpoint gần nhất — " +
                              "khi chủ phòng quay lại và bấm Chơi, hai người sẽ tiếp tục từ đó.";
                return;
            }

            if (monitor == null || !monitor.HadPartner)
            {
                // Chưa từng gặp được Host trong lần kết nối này (vd. Host đã tắt game): đừng thử vào lại mãi.
                LobbySessionContext.AutoJoinFailures++;
                if (LobbySessionContext.AutoJoinFailures >= 2) LobbySessionContext.AutoJoinSuppressed = true;
                status = "Không kết nối được tới chủ phòng. Đang về sảnh...";
                lobbyNotice = LobbySessionContext.AutoJoinSuppressed
                    ? "Không vào lại được phiên đang chơi — chủ phòng có thể đã thoát game. Hãy chờ chủ phòng quay lại phòng."
                    : "Không kết nối được tới chủ phòng, đang thử vào lại phiên...";
                return;
            }

            status = OwnNetworkDown
                ? "Máy của bạn mất kết nối mạng. Đang đưa bạn về sảnh..."
                : "Mất kết nối với chủ phòng. Đang đưa bạn về sảnh...";
            lobbyNotice = "Bạn đã bị ngắt khỏi trận do sự cố mạng. Khi có mạng trở lại, game sẽ tự đưa bạn vào lại phiên đang chơi.";
        }

        private void LeaveForLobby(string status, string lobbyNotice)
        {
            if (m_Leaving) return;
            m_Leaving = true;
            SetPaused(false);
            var menu = InGameEscapeMenuManager.EnsureInstanceInScene();
            if (menu != null)
            {
                menu.ReturnToLobbyAfterConnectionLoss(status, lobbyNotice);
                return;
            }
            // Dự phòng khi không có menu ESC trong scene.
            PendingLobbyNotice = lobbyNotice;
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) NetworkManager.Singleton.Shutdown();
            SceneManager.LoadScene("Lobby");
        }

        #endregion

        #region Rejoin

        /// <summary>
        /// Host: người vừa vào lại. Ở các màn campaign, máy kia tự báo khi GameManager đặt nhân vật xong
        /// và CampaignCheckpointController / LevelThreeManager đặt lại CẢ ĐỘI tại checkpoint hiện tại.
        /// Chỉ khi scene không có các bộ điều khiển đó mới đưa người vào lại về cạnh Host.
        /// </summary>
        private IEnumerator SyncRejoinedPartner(ulong clientId)
        {
            var levelOneTwo = FindAnyObjectByType<CampaignCheckpointController>();
            var levelThree = FindAnyObjectByType<LevelThreeManager>();
            if ((levelOneTwo != null && levelOneTwo.IsSpawned) || (levelThree != null && levelThree.IsSpawned)) yield break;

            // Chờ GameManager của máy kia đặt nhân vật xong ở điểm spawn mặc định.
            yield return new WaitForSecondsRealtime(2f);
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || m_Leaving) yield break;

            var host = net.LocalClient?.PlayerObject;
            if (host == null || m_Messaging == null) yield break;
            Vector3 target = host.transform.position + host.transform.right * 1.5f + Vector3.up * 0.3f;
            using (var writer = new FastBufferWriter(sizeof(float) * 3, Allocator.Temp))
            {
                writer.WriteValueSafe(target);
                try { m_Messaging.SendNamedMessage(MsgPlaceNear, clientId, writer, NetworkDelivery.Reliable); }
                catch (Exception ex) { Debug.LogWarning($"[CoopConnection] Không gửi được vị trí vào lại: {ex.Message}"); }
            }
        }

        private void OnPlaceNearMessage(ulong senderClientId, FastBufferReader reader)
        {
            reader.ReadValueSafe(out Vector3 target);
            StartCoroutine(PlaceLocalPlayer(target));
        }

        private static IEnumerator PlaceLocalPlayer(Vector3 target)
        {
            float until = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < until)
            {
                var player = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClient?.PlayerObject : null;
                if (player != null && player.IsSpawned && player.TryGetComponent<CoreMovement>(out var movement))
                {
                    movement.ResetMovementForces();
                    movement.SetPosition(target);
                    movement.ResetMovementForces();
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>
        /// Host: xóa người đã rớt khỏi UGS Lobby và Relay session (MaxPlayers = 2) để họ vào lại được,
        /// kể cả khi mở lại game với ID ẩn danh mới. Giữ nguyên vai Ba/Con của chủ phòng.
        /// </summary>
        private static async Task ForgetDepartedPartnerAsync()
        {
            try
            {
                if (MultiplayerService.Instance?.Sessions != null)
                {
                    foreach (var session in MultiplayerService.Instance.Sessions.Values.ToList())
                    {
                        if (session == null || !session.IsHost) continue;
                        var hostSession = session.AsHost();
                        string self = session.CurrentPlayer?.Id;
                        foreach (var player in hostSession.Players.ToList())
                            if (player.Id != self) await hostSession.RemovePlayerAsync(player.Id);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CoopConnection] Không xóa được người chơi cũ khỏi Relay session: {ex.Message}");
            }

            string lobbyId = LobbySessionContext.CurrentLobbyId;
            if (string.IsNullOrEmpty(lobbyId) || !AuthenticationService.Instance.IsSignedIn) return;
            try
            {
                string me = AuthenticationService.Instance.PlayerId;
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(lobbyId);
                if (lobby.HostId != me) return;
                foreach (var player in lobby.Players.ToList())
                    if (player.Id != me) await LobbyService.Instance.RemovePlayerAsync(lobbyId, player.Id);

                bool hostIsDad = Lobby3DManager.AmIDad;
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, new UpdateLobbyOptions
                {
                    Data = new Dictionary<string, DataObject>
                    {
                        { "dadUserId", new DataObject(DataObject.VisibilityOptions.Public, hostIsDad ? me : "") },
                        { "childUserId", new DataObject(DataObject.VisibilityOptions.Public, hostIsDad ? "" : me) }
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CoopConnection] Không giải phóng được chỗ trong Lobby: {ex.Message}");
            }
        }

        #endregion

        #region Quit notification

        private void OnQuitMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Leaving) return;
            if (m_Net != null && m_Net.IsServer)
            {
                m_PartnerQuit = true;
                if (m_State == LinkState.Playing) EnterPartnerLost();
                return;
            }
            m_HostQuit = true;
            DescribeConnectionClosed(out string status, out string notice);
            LeaveForLobby(status, notice);
        }

        // Tắt game giữa trận: báo cho người kia trước khi thoát để họ biết ngay, không phải chờ timeout.
        private bool OnWantsToQuit()
        {
            if (m_QuitApproved || m_Leaving || m_State == LinkState.Connecting) return true;
            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening) return true;
            if (!m_QuitPending)
            {
                m_QuitPending = true;
                StartCoroutine(QuitAfterNotifying());
            }
            return false;
        }

        private IEnumerator QuitAfterNotifying()
        {
            SendToPartners(MsgQuit, NetworkDelivery.Reliable);
            yield return new WaitForSecondsRealtime(0.4f);
            m_QuitApproved = true;
            Application.Quit();
        }

        #endregion

        #region Pause & UI

        private void SetPaused(bool paused)
        {
            if (m_Paused == paused) return;
            m_Paused = paused;
            // Netcode chạy theo thời gian thực (unscaled) nên vẫn nhận kết nối/ping khi timeScale = 0.
            Time.timeScale = paused ? 0f : 1f;
            if (paused)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (!m_Leaving && (InGameEscapeMenuManager.Instance == null || !InGameEscapeMenuManager.Instance.IsOpen))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void ShowBanner(string text)
        {
            m_Banner = text;
            m_BannerUntil = Time.realtimeSinceStartup + 4f;
        }

        private void EnsureStyles()
        {
            if (m_TitleStyle != null) return;
            m_TitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true,
                normal = { textColor = new Color(1f, 0.78f, 0.35f) }
            };
            m_BodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18, alignment = TextAnchor.UpperCenter, wordWrap = true,
                normal = { textColor = Color.white }
            };
            m_ButtonStyle = new GUIStyle(GUI.skin.button) { fontSize = 18, fontStyle = FontStyle.Bold };
            m_BannerStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true,
                normal = { textColor = Color.white }
            };
        }

        private void OnGUI()
        {
            if (m_Leaving) return;
            GUI.depth = -1000;
            EnsureStyles();
            float now = Time.realtimeSinceStartup;

            if (m_State == LinkState.PartnerLost || m_State == LinkState.HostLost)
            {
                DrawLostPanel(now);
                return;
            }

            if (now < m_BannerUntil && !string.IsNullOrEmpty(m_Banner))
                GUI.Box(new Rect((Screen.width - 560) * 0.5f, 40, 560, 56), m_Banner, m_BannerStyle);
            else if (OwnNetworkDown && m_State == LinkState.Playing)
                GUI.Box(new Rect((Screen.width - 560) * 0.5f, 40, 560, 56), "Máy của bạn đang mất kết nối mạng!", m_BannerStyle);
        }

        private void DrawLostPanel(float now)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(0.05f, 0.07f, 0.1f, 0.95f);
            var panel = new Rect((Screen.width - 680) * 0.5f, (Screen.height - 300) * 0.5f, 680, 300);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = old;

            string title, body, button;
            if (m_State == LinkState.PartnerLost)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(HostWaitSeconds - (now - m_StateSince)));
                title = m_PartnerQuit ? "NGƯỜI CHƠI CÙNG ĐÃ THOÁT GAME" : "NGƯỜI CHƠI CÙNG MẤT KẾT NỐI";
                body = "Hold My Hand cần đủ 2 người để tiếp tục, trò chơi đã tạm dừng.\n" +
                       $"Đang chờ người chơi cùng vào lại phiên... còn {left / 60}:{left % 60:00}\n" +
                       "Người chơi cùng chỉ cần mở lại game và đăng nhập để tự vào lại phiên này.";
                button = "Về sảnh ngay";
            }
            else
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(ClientGiveUpAfter - (now - m_StateSince)));
                title = OwnNetworkDown ? "MÁY CỦA BẠN MẤT KẾT NỐI MẠNG" : "MẤT KẾT NỐI VỚI CHỦ PHÒNG";
                body = $"Trò chơi đã tạm dừng. Đang thử kết nối lại... ({left}s)\n" +
                       "Nếu không kết nối lại được, bạn sẽ về sảnh và game tự đưa bạn vào lại phiên khi có mạng.";
                button = "Về sảnh";
            }

            GUI.Label(new Rect(panel.x + 20, panel.y + 20, panel.width - 40, 44), title, m_TitleStyle);
            GUI.Label(new Rect(panel.x + 30, panel.y + 80, panel.width - 60, 140), body, m_BodyStyle);
            if (GUI.Button(new Rect(panel.x + (panel.width - 220) * 0.5f, panel.y + panel.height - 70, 220, 48), button, m_ButtonStyle))
            {
                if (m_State == LinkState.PartnerLost)
                    LeaveForLobby("Đang đưa bạn về sảnh...",
                        "Đã kết thúc trận vì người chơi cùng không còn trong phiên. Tiến trình đã được lưu ở checkpoint gần nhất.");
                else
                {
                    DescribeConnectionClosed(out string status, out string notice);
                    LeaveForLobby(status, notice);
                }
            }
        }

        #endregion
    }
}
