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
        private const float ClientGiveUpAfter = 12f;   // Client chờ Host tối đa 12s rồi về sảnh để vào lại nhanh
        private const float HostWaitSeconds = 180f;    // Host chờ người chơi cùng vào lại tối đa 3 phút (đủ cho mất mạng 2 phút + vào lại)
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
        private bool m_HasLastPartnerPos;
        private Vector3 m_LastPartnerPos;
        private Quaternion m_LastPartnerRot = Quaternion.identity;
        private bool m_PartnerDropped, m_PartnerQuit, m_PartnerDeclinedRejoin, m_HostQuit;
        private float m_NextDeclinePollAt;
        private bool m_DeclinePollBusy;
        private bool m_Leaving, m_Paused, m_QuitPending, m_QuitApproved, m_ModReportSent;
        private string m_Banner;
        private float m_BannerUntil;

        // Form "Báo lỗi cho Mod": người chơi tự mô tả sự cố trước khi gửi.
        private const int MaxModReportLength = 500;
        private const string ModReportControlName = "CoopModReportText";
        private bool m_ReportFormOpen, m_ReportFocusPending, m_ReportEmptyHint;
        private string m_ReportText = string.Empty;

        private NetworkManager m_Net;
        private CustomMessagingManager m_Messaging;
        private NetworkSceneManager m_SceneManager;

        private GUIStyle m_TitleStyle, m_BodyStyle, m_ButtonStyle, m_BannerStyle, m_TextAreaStyle, m_HintStyle;

        /// <summary>Đã từng chơi cùng người kia trong lần kết nối này (đã qua phòng chờ).</summary>
        public bool HadPartner => m_State != LinkState.Connecting;

        /// <summary>Đã lưu tọa độ chính xác lúc người chơi cùng mất kết nối để đưa họ về đúng chỗ cũ thay vì reset checkpoint.</summary>
        public bool HasSavedPartnerPosition => m_HasLastPartnerPos;

        /// <summary>Đang hiển thị popup mất kết nối (dùng để chặn mở chồng menu ESC).</summary>
        public bool IsShowingLostPanel => !m_Leaving && (m_State == LinkState.PartnerLost || m_State == LinkState.HostLost);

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
                int lvl = CampaignProgress.Level(sceneName);
                int cp = lvl > 0 ? CampaignProgress.SavedCheckpoint(lvl) : 0;
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, new UpdateLobbyOptions
                {
                    Data = new Dictionary<string, DataObject>
                    {
                        { "campaignScene", new DataObject(DataObject.VisibilityOptions.Member, sceneName) },
                        { "campaignCheckpoint", new DataObject(DataObject.VisibilityOptions.Member, cp.ToString()) }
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
            // Popup sắp đóng (nối lại được / đổi trạng thái) mà form đang có mô tả: gửi luôn, không làm mất nội dung đã gõ.
            if (m_ReportFormOpen) SubmitModReport();

            m_State = state;
            m_StateSince = Time.realtimeSinceStartup;

            // Mỗi lần popup mất kết nối mở ra là một sự cố mới: đóng form và cho phép báo lỗi lại.
            m_ReportFormOpen = false;
            m_ReportFocusPending = false;
            m_ReportEmptyHint = false;
            m_ReportText = string.Empty;
            if (state == LinkState.HostLost || state == LinkState.PartnerLost)
                m_ModReportSent = false;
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
                    // Liên tục lưu vị trí AN TOÀN (trên mặt đất / sàn thuyền, không lưu lúc đang rơi vực) để mất mạng 2 phút vào lại đúng chỗ cũ!
                    if (partnerConnected && m_PartnerClientId != ulong.MaxValue &&
                        net.ConnectedClients.TryGetValue(m_PartnerClientId, out var partnerClient) &&
                        partnerClient?.PlayerObject != null)
                    {
                        Vector3 pPos = partnerClient.PlayerObject.transform.position;
                        bool safeGround = pPos.y > -10f && Physics.Raycast(pPos + Vector3.up * 0.5f, Vector3.down, 2.8f);
                        if (safeGround)
                        {
                            m_LastPartnerPos = pPos;
                            m_LastPartnerRot = partnerClient.PlayerObject.transform.rotation;
                            m_HasLastPartnerPos = true;
                        }
                    }
                    if (!partnerConnected || m_PartnerQuit || (now - m_LastHeard > LinkLostAfter && !InSceneGrace(now)))
                    {
                        if (!partnerConnected) m_PartnerDropped = true;
                        EnterPartnerLost();
                    }
                    break;
                case LinkState.PartnerLost:
                    if (partnerConnected && now - m_LastHeard < RecoveredWithin && PartnerSpawned(net)) RecoverHost();
                    else if (!m_PartnerDeclinedRejoin && now >= m_NextDeclinePollAt && !m_DeclinePollBusy)
                    {
                        m_NextDeclinePollAt = now + 3.5f;
                        _ = CheckPartnerDeclinedRejoinAsync();
                    }
                    if (now - m_StateSince > HostWaitSeconds)
                        LeaveForLobby("Người chơi cùng không quay lại. Đang đưa bạn về sảnh...",
                            (m_PartnerDeclinedRejoin ? "Người chơi cùng đã chọn không tiếp tục trận đấu" :
                             m_PartnerQuit ? "Người chơi cùng đã thoát game" : "Người chơi cùng mất kết nối") +
                            ". Tiến trình đã được lưu ở checkpoint gần nhất — " +
                            "khi đủ 2 người, bấm Chơi để tiếp tục.");
                    break;
            }
        }

        private bool PartnerSpawned(NetworkManager net) =>
            net.ConnectedClients.TryGetValue(m_PartnerClientId, out var client) && client.PlayerObject != null;

        private void EnterPartnerLost()
        {
            Enter(LinkState.PartnerLost);
            m_PartnerDeclinedRejoin = false;
            m_NextDeclinePollAt = Time.realtimeSinceStartup + 3f;
            SetPaused(true);
            Debug.LogWarning($"[CoopConnection] Người chơi cùng mất kết nối / thoát game (room={LobbySessionContext.CurrentLobbyCode}, session={MatchTracker.CurrentSessionId}). Giải phóng slot ngay để vào lại cùng phòng.");
            ClientEventLog.Session("PartnerDisconnected",
                "reason", m_PartnerQuit ? "Quit" : m_PartnerDropped ? "Dropped" : "Timeout");

            // Giải phóng slot Netcode + Lobby + Relay NGAY LẬP TỨC (không đợi transport timeout 10-30s)
            // để Client mở lại game có thể vào đúng mã phòng cũ mà không bị lỗi LobbyFull!
            if (m_Net != null && m_Net.IsServer && m_PartnerClientId != ulong.MaxValue && m_PartnerClientId != m_Net.LocalClientId)
            {
                if (m_Net.ConnectedClients.ContainsKey(m_PartnerClientId))
                {
                    try { m_Net.DisconnectClient(m_PartnerClientId); } catch { }
                }
            }
            _ = ForgetDepartedPartnerAsync();
        }

        private void RecoverHost()
        {
            bool rejoined = m_PartnerDropped;
            ClientEventLog.Session(rejoined ? "PartnerRejoined" : "ConnectionRecovered");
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
                        ClientEventLog.Session("HostConnectionLost", "ownNetworkDown", OwnNetworkDown ? "true" : "false");
                    }
                    break;
                case LinkState.HostLost:
                    if (now - m_LastHeard < RecoveredWithin)
                    {
                        Enter(LinkState.Playing);
                        SetPaused(false);
                        ClientEventLog.Session("ConnectionRecovered");
                        ShowBanner("Kết nối đã ổn định trở lại.");
                    }
                    else
                    {
                        // Nếu máy Client vẫn có mạng mà Host im lặng -> Host đã bị văng! Đưa Client về sảnh nhanh (5s) thay vì chờ 12s.
                        float giveUp = OwnNetworkDown ? ClientGiveUpAfter : 5f;
                        if (now - m_StateSince > giveUp)
                        {
                            DescribeConnectionClosed(out string status, out string notice);
                            LeaveForLobby(status, notice);
                        }
                    }
                    break;
            }
        }

        /// <summary>Nội dung thông báo khi kết nối của Client với Host bị đóng (dùng cả ở InGameEscapeMenuManager).</summary>
        public static void DescribeConnectionClosed(out string status, out string lobbyNotice)
        {
            var monitor = Instance;
            // Trường hợp 1: Chủ phòng thoát game hoặc bị văng (Client vẫn có mạng bình thường -> lỗi phía Host!)
            if ((monitor != null && monitor.m_HostQuit) || !OwnNetworkDown)
            {
                LobbySessionContext.AutoJoinSuppressed = true;
                LobbySessionContext.IsRejoiningMatch = false;
                LobbySessionContext.ForgetRejoin(); // KHÔNG hiện popup "Tiếp tục trận đấu" vì Host đã văng!
                LobbySessionContext.LeaveLobbyOnReturn = true;

                bool hostQuit = monitor != null && monitor.m_HostQuit;
                status = hostQuit
                    ? "Chủ phòng đã thoát game. Đang đưa bạn về sảnh..."
                    : "Chủ phòng đã bị văng / mất kết nối. Đang đưa bạn về sảnh...";
                lobbyNotice = hostQuit
                    ? "Chủ phòng đã thoát khỏi trận đấu.\nTiến trình đã được lưu ở checkpoint gần nhất — hãy chờ chủ phòng tạo phòng mới để chơi tiếp!"
                    : "Chủ phòng đã bị văng hoặc mất kết nối khỏi trận đấu.\nTiến trình đã được lưu ở checkpoint gần nhất — hãy chờ chủ phòng tạo phòng mới để chơi tiếp!";
                LobbySessionContext.HostDisconnectedPopupMessage = lobbyNotice;
                return;
            }

            // Trường hợp 2: Chính máy Client bị rớt mạng (OwnNetworkDown == true) -> giữ mã rejoin để có mạng lại vào tiếp ngay!
            status = "Máy của bạn bị mất kết nối mạng. Đang đưa bạn về sảnh...";
            lobbyNotice = "Máy của bạn bị mất kết nối mạng. Khi có mạng trở lại, bấm Tiếp tục trận đấu để vào lại cạnh Chủ phòng!";
        }

        private void LeaveForLobby(string status, string lobbyNotice)
        {
            if (m_Leaving) return;
            // Hết giờ chờ / về sảnh khi form báo lỗi còn mở: gửi phần mô tả đã gõ trước khi rời trận.
            if (m_ReportFormOpen) SubmitModReport();
            m_ReportFormOpen = false;
            m_Leaving = true;
            SetPaused(false);
            ClientEventLog.Session("DisconnectedToLobby", "state", m_State.ToString(), "reason", status);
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
        /// Host: đặt người vừa vào lại NGAY KẾ BÊN CHỦ PHÒNG (an toàn, tối ưu, không cần tính tọa độ cũ dễ lệch)
        /// và gửi 2 nhịp để thắng mọi race condition với GameManager spawn mặc định!
        /// </summary>
        private IEnumerator SyncRejoinedPartner(ulong clientId)
        {
            var net = NetworkManager.Singleton;
            float waitUntil = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < waitUntil)
            {
                if (net == null || !net.IsServer || m_Leaving) yield break;
                if (net.ConnectedClients.TryGetValue(clientId, out var c) && c?.PlayerObject != null && c.PlayerObject.IsSpawned)
                    break;
                yield return null;
            }

            // Nhịp 1 (0.4s) & Nhịp 2 (1.2s) để chắc chắn đặt đè lên vị trí spawn mặc định của GameManager!
            float[] delays = { 0.4f, 0.8f };
            foreach (float d in delays)
            {
                yield return new WaitForSecondsRealtime(d);
                if (net == null || !net.IsServer || m_Leaving) yield break;

                var host = net.LocalClient?.PlayerObject;
                if (host == null) yield break;

                Vector3 target = ComputeSafeSpotNextToHost(host.transform, out float targetYaw);

                // Đặt trên Server
                if (net.ConnectedClients.TryGetValue(clientId, out var joinedClient) && joinedClient?.PlayerObject != null)
                {
                    if (joinedClient.PlayerObject.TryGetComponent<CoreMovement>(out var srvMove))
                    {
                        srvMove.ResetMovementForces();
                        srvMove.SetPosition(target);
                        srvMove.ResetMovementForces();
                    }
                    else
                    {
                        joinedClient.PlayerObject.transform.SetPositionAndRotation(target, Quaternion.Euler(0f, targetYaw, 0f));
                    }
                }

                // Gửi tọa độ kế bên Host xuống Client
                if (m_Messaging == null) yield break;
                using (var writer = new FastBufferWriter(sizeof(float) * 4, Allocator.Temp))
                {
                    writer.WriteValueSafe(target);
                    writer.WriteValueSafe(targetYaw);
                    try
                    {
                        m_Messaging.SendNamedMessage(MsgPlaceNear, clientId, writer, NetworkDelivery.Reliable);
                        Debug.Log($"[CoopConnection] Đã đưa Client {clientId} hồi sinh ngay kế bên Host: {target}");
                    }
                    catch (Exception ex) { Debug.LogWarning($"[CoopConnection] Không gửi được vị trí kế bên Host: {ex.Message}"); }
                }
            }
        }

        private static Vector3 ComputeSafeSpotNextToHost(Transform host, out float yaw)
        {
            yaw = host.eulerAngles.y;
            var boat = FindAnyObjectByType<CoopWoodenBoat>();
            if (boat != null && Vector3.Distance(host.position, boat.transform.position) < 4.5f)
            {
                yaw = boat.transform.eulerAngles.y;
                return boat.transform.position + Vector3.up * 0.65f - boat.transform.forward * 0.45f;
            }

            // Thử các vị trí kế bên Host (phải -> trái -> sau) có mặt đất vững chắc bên dưới
            Vector3[] offsets =
            {
                host.right * 1.4f,
                -host.right * 1.4f,
                -host.forward * 1.3f,
                host.forward * 1.3f
            };
            foreach (var off in offsets)
            {
                Vector3 candidate = host.position + off;
                if (Physics.Raycast(candidate + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 3.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    return hit.point + Vector3.up * 0.12f;
                }
            }
            return host.position + Vector3.up * 0.25f;
        }

        private void OnPlaceNearMessage(ulong senderClientId, FastBufferReader reader)
        {
            reader.ReadValueSafe(out Vector3 target);
            float yaw = 0f;
            if (reader.Length - reader.Position >= sizeof(float))
                reader.ReadValueSafe(out yaw);

            // Vào lại giữa trận: bỏ qua màn chờ & cutscene mở màn để chơi tiếp ngay tại vị trí cũ!
            Time.timeScale = 1f;
            var wr = FindAnyObjectByType<WaitRoomManager>();
            if (wr != null) wr.ResumeGameplay();
            var cutscene = FindAnyObjectByType<CampaignStoryCutscene>();
            if (cutscene != null) Destroy(cutscene.gameObject);

            StartCoroutine(PlaceLocalPlayer(target, yaw));
        }

        private static IEnumerator PlaceLocalPlayer(Vector3 target, float yaw)
        {
            float until = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < until)
            {
                var player = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClient?.PlayerObject : null;
                if (player != null && player.IsSpawned && player.TryGetComponent<CoreMovement>(out var movement))
                {
                    movement.ResetMovementForces();
                    movement.SetPosition(target);
                    player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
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
        /// <summary>Host kiểm tra xem đồng đội có bấm "KHÔNG TIẾP TỤC" ở màn Lobby hay không để báo ngay.</summary>
        private async Task CheckPartnerDeclinedRejoinAsync()
        {
            string lobbyId = LobbySessionContext.CurrentLobbyId;
            if (string.IsNullOrEmpty(lobbyId) || !AuthenticationService.Instance.IsSignedIn) return;
            m_DeclinePollBusy = true;
            try
            {
                string me = AuthenticationService.Instance.PlayerId;
                var lobby = await LobbySessionContext.GetLobbyThrottledAsync(lobbyId);
                if (lobby?.Players == null) return;
                foreach (var p in lobby.Players)
                {
                    if (p.Id == me || p.Data == null) continue;
                    if (p.Data.TryGetValue("rejoinDeclined", out var decl) && !string.IsNullOrEmpty(decl.Value))
                    {
                        m_PartnerDeclinedRejoin = true;
                        m_PartnerQuit = true;
                        UISoundManager.PlayError();
                        ShowBanner("Đồng đội đã chọn KHÔNG tiếp tục trận đấu — bạn có thể quay về sảnh ngay!");
                        break;
                    }
                }
            }
            catch { }
            finally { m_DeclinePollBusy = false; }
        }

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
            m_TextAreaStyle = new GUIStyle(GUI.skin.textArea) { fontSize = 17, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
            m_HintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15, alignment = TextAnchor.MiddleLeft, wordWrap = true,
                normal = { textColor = new Color(0.8f, 0.84f, 0.9f) }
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
                GUI.Box(new Rect((Screen.width - 560) * 0.5f, 40, 560, 56), GameLocalization.Tr(m_Banner), m_BannerStyle);
            else if (OwnNetworkDown && m_State == LinkState.Playing)
                GUI.Box(new Rect((Screen.width - 560) * 0.5f, 40, 560, 56), GameLocalization.Tr("Máy của bạn đang mất kết nối mạng!"), m_BannerStyle);
        }

        private void DrawLostPanel(float now)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(0.05f, 0.07f, 0.1f, 0.95f);
            var panel = new Rect((Screen.width - 700) * 0.5f, (Screen.height - 360) * 0.5f, 700, 360);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            // Viền vàng đồng bộ phong cách Navy-Gold
            GUI.color = new Color(0.95f, 0.78f, 0.25f, 0.92f);
            GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(panel.x, panel.yMax - 2f, panel.width, 2f), Texture2D.whiteTexture);
            GUI.color = old;

            string roomCode = string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode) ? "N/A" : LobbySessionContext.CurrentLobbyCode;
            string sessionId = string.IsNullOrEmpty(MatchTracker.CurrentSessionId) ? "local" : MatchTracker.CurrentSessionId;
            string modSupportLine = $"\nMã phòng: {roomCode}  |  Mã phiên: {sessionId}\n" +
                                    "[MOD] Log sự cố đã tự động đồng bộ về hệ thống Moderator để hỗ trợ kiểm tra.";

            string title, body, button;
            if (m_State == LinkState.PartnerLost)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(HostWaitSeconds - (now - m_StateSince)));
                if (m_PartnerDeclinedRejoin)
                {
                    title = "ĐỒNG ĐỘI KHÔNG TIẾP TỤC TRẬN ĐẤU";
                    body = "Người chơi cùng đã chọn KHÔNG tiếp tục trận đấu này.\n" +
                           "Tiến trình đã được lưu ở checkpoint gần nhất — bạn có thể quay về sảnh ngay!" + modSupportLine;
                }
                else
                {
                    title = m_PartnerQuit ? "NGƯỜI CHƠI CÙNG ĐÃ THOÁT GAME" : "NGƯỜI CHƠI CÙNG MẤT KẾT NỐI";
                    body = "Hold My Hand cần đủ 2 người để tiếp tục, trò chơi đã tạm dừng.\n" +
                           $"Đang chờ người chơi cùng vào lại đúng phòng này... còn {left / 60}:{left % 60:00}\n" +
                           "Slot phòng đã được mở sẵn — người chơi cùng chỉ cần vào lại mã phòng." + modSupportLine;
                }
                button = "Về sảnh ngay";
            }
            else
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(ClientGiveUpAfter - (now - m_StateSince)));
                title = OwnNetworkDown ? "MÁY CỦA BẠN MẤT KẾT NỐI MẠNG" : "MẤT KẾT NỐI VỚI CHỦ PHÒNG";
                body = $"Trò chơi đã tạm dừng. Đang thử kết nối lại... ({left}s)\n" +
                       "Nếu không nối lại được, bạn sẽ về sảnh và có thể vào lại đúng phòng cũ." + modSupportLine;
                button = "Về sảnh";
            }

            GUI.Label(new Rect(panel.x + 20, panel.y + 18, panel.width - 40, 44), GameLocalization.Tr(title), m_TitleStyle);

            float btnY = panel.y + panel.height - 68;
            if (m_ReportFormOpen)
            {
                DrawModReportForm(panel, btnY, roomCode);
                return;
            }

            GUI.Label(new Rect(panel.x + 28, panel.y + 72, panel.width - 56, 195), GameLocalization.Tr(body), m_BodyStyle);

            if (GUI.Button(new Rect(panel.x + 110, btnY, 220, 46), GameLocalization.Tr(button), m_ButtonStyle))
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

            string reportLabel = m_ModReportSent ? "Đã gửi báo cáo Mod" : "Báo lỗi cho Mod";
            GUI.enabled = !m_ModReportSent;
            if (GUI.Button(new Rect(panel.x + 360, btnY, 230, 46), GameLocalization.Tr(reportLabel), m_ButtonStyle))
            {
                m_ReportFormOpen = true;
                m_ReportFocusPending = true;
                m_ReportEmptyHint = false;
            }
            GUI.enabled = true;
        }

        /// <summary>
        /// Form mô tả sự cố thay cho phần nội dung popup. Bấm "Gửi báo cáo" sẽ ghi một dòng
        /// [MOD_SUPPORT_REPORT] mức Error; ClientLogUploader đẩy dòng đó lên POST /api/game/logs.
        /// </summary>
        private void DrawModReportForm(Rect panel, float btnY, string roomCode)
        {
            float x = panel.x + 28, w = panel.width - 56;
            GUI.Label(new Rect(x, panel.y + 66, w, 24),
                GameLocalization.Tr($"Mô tả lỗi bạn gặp phải (phòng {roomCode} và mã phiên sẽ được đính kèm tự động):"),
                m_HintStyle);

            GUI.SetNextControlName(ModReportControlName);
            string typed = GUI.TextArea(new Rect(x, panel.y + 96, w, 150), m_ReportText ?? string.Empty, MaxModReportLength, m_TextAreaStyle);
            if (typed != m_ReportText)
            {
                m_ReportText = typed;
                m_ReportEmptyHint = false;
            }
            if (m_ReportFocusPending)
            {
                GUI.FocusControl(ModReportControlName);
                m_ReportFocusPending = false;
            }

            string hint = m_ReportEmptyHint
                ? "Vui lòng nhập mô tả sự cố trước khi gửi."
                : $"{m_ReportText.Length}/{MaxModReportLength}";
            GUI.Label(new Rect(x, panel.y + 250, w, 24), GameLocalization.Tr(hint), m_HintStyle);

            if (GUI.Button(new Rect(panel.x + 110, btnY, 220, 46), GameLocalization.Tr("Gửi báo cáo"), m_ButtonStyle))
            {
                if (SubmitModReport()) GUI.FocusControl(null);
                else m_ReportEmptyHint = true;
            }

            if (GUI.Button(new Rect(panel.x + 360, btnY, 230, 46), GameLocalization.Tr("Hủy"), m_ButtonStyle))
            {
                m_ReportFormOpen = false;
                m_ReportEmptyHint = false;
                GUI.FocusControl(null);
            }
        }

        /// <summary>Gửi báo cáo nếu đã có mô tả. Trả về false khi mô tả trống.</summary>
        private bool SubmitModReport()
        {
            // Gộp về một dòng: Web Portal tách message theo " | " và "key=value".
            string description = (m_ReportText ?? string.Empty)
                .Replace("\r", " ").Replace("\n", " ").Replace("|", "/").Trim();
            if (description.Length == 0) return false;

            string roomCode = string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode) ? "N/A" : LobbySessionContext.CurrentLobbyCode;
            string sessionId = string.IsNullOrEmpty(MatchTracker.CurrentSessionId) ? "local" : MatchTracker.CurrentSessionId;

            m_ModReportSent = true;
            m_ReportFormOpen = false;
            m_ReportText = string.Empty;
            Debug.LogError($"[MOD_SUPPORT_REPORT] user={ApiClient.Username} ({ApiClient.UserId}) | room={roomCode} | session={sessionId} | scene={SceneManager.GetActiveScene().name} | state={m_State} | ownNetDown={OwnNetworkDown} | description={description}");
            ShowBanner("Đã gửi báo cáo sự cố kèm mã phiên lên hệ thống Moderator!");
            return true;
        }

        #endregion
    }
}
