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
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Cursor = UnityEngine.Cursor;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Giám sát kết nối của trận co-op 2 người trong các màn campaign (PlayScene1/2/4).
    /// - Host và Client gửi "ping" cho nhau mỗi giây qua Custom Message (chạy trên mọi transport: EOS, LAN, Relay),
    ///   nên phát hiện mất kết nối sau ~6 giây thay vì chờ transport timeout (~30 giây).
    /// - Mất mạng tạm thời: cả hai máy tạm dừng, hiện "đang kết nối lại" và chờ tối đa 20s ngay trong màn.
    ///   Có ping lại trong 20s -> chơi tiếp, không phải vào lại phòng. Host KHÔNG kick người chơi cùng trong 20s này.
    /// - Quá 20s (hoặc người chơi cùng thoát game / crash): Host giải phóng slot, được chọn chờ ngay trong màn tối đa 3 phút
    ///   hoặc về sảnh chờ (phòng vẫn được giữ). Client về sảnh và vào lại đúng phòng cũ.
    /// - Tắt game giữa trận (kể cả Alt+F4): báo cho người kia biết ngay ("đã thoát game").
    /// </summary>
    public sealed class CoopConnectionMonitor : MonoBehaviour
    {
        private const string MsgPing = "HMH_CoopPing";
        private const string MsgQuit = "HMH_CoopQuit";
        private const string MsgPlaceNear = "HMH_CoopPlaceNear";

        private const float PingInterval = 1f;
        private const float LinkLostAfter = 6f;        // không nhận ping trong 6s -> tạm dừng, hiện "đang kết nối lại"
        private const float RecoveredWithin = 2f;      // ping mới trong 2s -> kết nối đã ổn định lại
        private const float ReconnectWindow = 20f;     // chờ tự nối lại ngay trong màn tối đa 20s rồi mới coi là rớt hẳn
        private const float HostWaitSeconds = 180f;    // người chơi cùng rớt hẳn / thoát game: Host chờ trong màn tối đa 3 phút
        private const float SceneEventGrace = 15f;     // đang chuyển màn: máy kia có thể khựng vài giây khi load
        private const float SilenceProbeAfter = 2f;    // im lặng 2s -> bắt đầu kiểm tra mạng của chính máy mình
        private const float NetProbeInterval = 2f;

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
        private float m_PartnerGoneAt;                 // Host: lúc giải phóng slot (bắt đầu đếm 3 phút chờ vào lại)

        // Client: ghi nhận máy mình có mất mạng trong lúc sự cố hay không (thay vì chỉ nhìn trạng thái mạng ở thời điểm hiện tại).
        // Khởi tạo nhỏ hơn hẳn m_LastHeard (-100) để không bị hiểu nhầm là "đã mất mạng" khi chưa có sự cố nào.
        private float m_LastOwnNetDownAt = -1000f;
        private float m_LastProbeOkAt = -1000f, m_LastProbeFailAt = -1000f;
        private float m_NextNetProbeAt;
        private bool m_NetProbeBusy;
        private bool m_TransportClosed;                // Client: Netcode đã đóng kết nối tới Host, không thể nối lại trong màn
        private float m_TransportClosedAt = -100f;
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
            // Transport đã đóng hẳn kết nối của người chơi cùng: không thể nối lại trong màn nữa -> giải phóng slot để họ vào lại.
            if (m_State == LinkState.Playing) EnterPartnerLost();
            ReleasePartnerSlot();
        }

        /// <summary>
        /// Client: Netcode vừa đóng hẳn kết nối tới Host (InGameEscapeMenuManager gọi).
        /// Trả về true nếu monitor tiếp quản: giữ popup "đang kết nối lại", chờ có mạng trở lại rồi mới về sảnh vào lại phòng,
        /// thay vì về sảnh ngay lập tức với thông báo sai.
        /// </summary>
        public bool HandleConnectionClosed()
        {
            if (m_Leaving) return true;
            if (LobbySessionContext.IsHost || m_HostQuit || m_State == LinkState.Connecting) return false;
            m_TransportClosed = true;
            m_TransportClosedAt = Time.realtimeSinceStartup;
            if (m_State != LinkState.HostLost) EnterHostLost();
            Debug.LogWarning("[CoopConnection] Kết nối tới chủ phòng đã đóng. Chờ có mạng trở lại để vào lại phòng.");
            return true;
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

            float now = Time.realtimeSinceStartup;
            if (OwnNetworkDown) m_LastOwnNetDownAt = now;

            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening)
            {
                // Client đã bị đóng kết nối (HandleConnectionClosed): vẫn đếm giờ, chờ có mạng lại rồi về sảnh vào lại phòng.
                // Các trường hợp khác: InGameEscapeMenuManager nhận OnClientDisconnect và đưa về sảnh kèm thông báo.
                if (m_TransportClosed && m_State == LinkState.HostLost) UpdateClientOutage(now);
                return;
            }
            if (m_Net != net || m_Messaging != net.CustomMessagingManager) Hook(net);
            if (m_SceneManager == null && net.SceneManager != null)
            {
                m_SceneManager = net.SceneManager;
                m_SceneManager.OnSceneEvent += OnSceneEvent;
            }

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
                    if (!partnerConnected || m_PartnerQuit)
                    {
                        // Thoát game (Alt+F4) / kết nối đã đóng hẳn: không chờ nối lại, giải phóng slot ngay.
                        EnterPartnerLost();
                        ReleasePartnerSlot();
                    }
                    else if (now - m_LastHeard > LinkLostAfter && !InSceneGrace(now))
                    {
                        // Có thể chỉ là mất mạng tạm thời: tạm dừng và chờ tự nối lại, CHƯA kick người chơi cùng.
                        EnterPartnerLost();
                    }
                    break;
                case LinkState.PartnerLost:
                    if (partnerConnected && now - m_LastHeard < RecoveredWithin && PartnerSpawned(net))
                    {
                        RecoverHost();
                        break;
                    }
                    if (!m_PartnerDropped)
                    {
                        // Hết 20s chờ nối lại (hoặc người chơi cùng thoát game / transport đóng) -> coi là rớt hẳn.
                        if (m_PartnerQuit || !partnerConnected || now - m_StateSince > ReconnectWindow) ReleasePartnerSlot();
                        break;
                    }
                    if (!m_PartnerDeclinedRejoin && now >= m_NextDeclinePollAt && !m_DeclinePollBusy)
                    {
                        m_NextDeclinePollAt = now + 3.5f;
                        _ = CheckPartnerDeclinedRejoinAsync();
                    }
                    if (now - m_PartnerGoneAt > HostWaitSeconds)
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
            SetPaused(true);
            Debug.LogWarning($"[CoopConnection] Mất liên lạc với người chơi cùng (room={LobbySessionContext.CurrentLobbyCode}, session={MatchTracker.CurrentSessionId}). Tạm dừng, chờ tự nối lại tối đa {ReconnectWindow:0}s.");
            ClientEventLog.Session("PartnerConnectionLost", "reason", m_PartnerQuit ? "Quit" : "Silence");
        }

        /// <summary>
        /// Host: người chơi cùng đã rớt hẳn (hết 20s chờ nối lại / thoát game / transport đóng).
        /// Giải phóng slot Netcode + Relay + Lobby để họ vào lại đúng mã phòng cũ, và bắt đầu đếm 3 phút chờ trong màn.
        /// </summary>
        private void ReleasePartnerSlot()
        {
            if (m_PartnerDropped) return;
            m_PartnerDropped = true;
            m_PartnerGoneAt = Time.realtimeSinceStartup;
            m_NextDeclinePollAt = m_PartnerGoneAt + 3f;
            Debug.LogWarning($"[CoopConnection] Người chơi cùng rớt hẳn / thoát game (room={LobbySessionContext.CurrentLobbyCode}). Giải phóng slot để vào lại cùng phòng.");
            ClientEventLog.Session("PartnerDisconnected", "reason", m_PartnerQuit ? "Quit" : "Dropped");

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
                    if (!InSceneGrace(now))
                    {
                        // Host im lặng 2s: kiểm tra luôn mạng của máy mình để biết ai mới là người mất mạng.
                        if (now - m_LastHeard > SilenceProbeAfter) ProbeNetworkIfDue(now);
                        if (now - m_LastHeard > LinkLostAfter) EnterHostLost();
                    }
                    break;
                case LinkState.HostLost:
                    UpdateClientOutage(now);
                    break;
            }
        }

        private void EnterHostLost()
        {
            Enter(LinkState.HostLost);
            SetPaused(true);
            Debug.LogWarning($"[CoopConnection] Mất liên lạc với chủ phòng. Tạm dừng và tự kết nối lại tối đa {ReconnectWindow:0}s.");
            ClientEventLog.Session("HostConnectionLost", "ownNetworkDown", OwnNetworkLostThisOutage ? "true" : "false");
        }

        /// <summary>Client: đang mất liên lạc với Host — chờ tự nối lại trong màn tối đa 20s rồi mới về sảnh.</summary>
        private void UpdateClientOutage(float now)
        {
            if (!m_TransportClosed && now - m_LastHeard < RecoveredWithin)
            {
                Enter(LinkState.Playing);
                SetPaused(false);
                ClientEventLog.Session("ConnectionRecovered");
                ShowBanner("Kết nối đã ổn định trở lại.");
                return;
            }

            ProbeNetworkIfDue(now);
            bool giveUp = now - m_StateSince > ReconnectWindow;
            // Netcode đã đóng kết nối thì không thể nối lại ngay trong màn: có mạng trở lại là về sảnh vào lại phòng luôn.
            if (!giveUp && m_TransportClosed && !OwnNetworkDown && m_LastProbeOkAt > m_TransportClosedAt) giveUp = true;
            if (giveUp)
            {
                DescribeConnectionClosed(out string status, out string notice);
                LeaveForLobby(status, notice);
            }
        }

        private void ProbeNetworkIfDue(float now)
        {
            if (m_NetProbeBusy || now < m_NextNetProbeAt || !isActiveAndEnabled) return;
            m_NextNetProbeAt = now + NetProbeInterval;
            StartCoroutine(ProbeNetwork());
        }

        /// <summary>Gửi 1 request nhỏ tới backend: có phản hồi HTTP bất kỳ (kể cả 404) nghĩa là máy mình vẫn ra được Internet.</summary>
        private IEnumerator ProbeNetwork()
        {
            m_NetProbeBusy = true;
            float sentAt = Time.realtimeSinceStartup;
            using (var req = UnityWebRequest.Head(ApiClient.CurrentBaseUrl))
            {
                req.timeout = 3;
                yield return req.SendWebRequest();
                // Ghi theo thời điểm GỬI: request gửi sau ping cuối mà có phản hồi -> lúc Host im lặng máy mình vẫn có mạng.
                if (req.responseCode > 0) m_LastProbeOkAt = sentAt;
                else m_LastProbeFailAt = sentAt;
            }
            m_NetProbeBusy = false;
        }

        /// <summary>Máy mình có bị mất mạng lúc nào đó kể từ khi Host im lặng hay không.</summary>
        private bool OwnNetworkLostThisOutage
        {
            get
            {
                float outageStart = m_LastHeard - 0.5f;
                return OwnNetworkDown || m_LastOwnNetDownAt >= outageStart || m_LastProbeFailAt >= outageStart;
            }
        }

        /// <summary>
        /// Chỉ kết luận Host văng khi có bằng chứng: máy mình KHÔNG hề mất mạng trong suốt sự cố
        /// và vẫn ra được Internet trong lúc Host im lặng.
        /// </summary>
        // Host crash -> EOS đóng kết nối gần như ngay, nên chỉ cần 1 lần kiểm tra mạng thành công sau ping cuối.
        private bool HostSilentWhileWeWereOnline =>
            !OwnNetworkLostThisOutage && m_LastProbeOkAt > m_LastHeard;

        /// <summary>Nội dung thông báo khi kết nối của Client với Host bị đóng (dùng cả ở InGameEscapeMenuManager).</summary>
        public static void DescribeConnectionClosed(out string status, out string lobbyNotice)
        {
            var monitor = Instance;
            bool hostGone;
            if (monitor == null || monitor.m_State == LinkState.Connecting)
                hostGone = (monitor != null && monitor.m_HostQuit) || !OwnNetworkDown; // chưa vào trận: giữ cách xử lý cũ
            else
                hostGone = monitor.m_HostQuit || monitor.HostSilentWhileWeWereOnline;

            // Trường hợp 1: Chủ phòng thoát game, hoặc bị văng trong khi máy mình vẫn có mạng suốt sự cố.
            if (hostGone)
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

            // Trường hợp 2: Máy mình mất mạng (hoặc chưa rõ nguyên nhân) -> giữ phòng + mã rejoin để vào lại cạnh Chủ phòng.
            if (monitor == null || monitor.OwnNetworkLostThisOutage)
            {
                status = "Máy của bạn bị mất kết nối mạng. Đang đưa bạn về sảnh...";
                lobbyNotice = "Máy của bạn bị mất kết nối mạng. Khi có mạng trở lại, bấm Tiếp tục trận đấu để vào lại cạnh Chủ phòng!";
                return;
            }
            status = "Không kết nối lại được với Chủ phòng. Đang đưa bạn về sảnh...";
            lobbyNotice = "Kết nối với Chủ phòng bị gián đoạn quá lâu. Bấm Tiếp tục trận đấu để vào lại cạnh Chủ phòng!";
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

            // Đặt ngay dưới bảng NHIỆM VỤ (GuidanceHudOverlay) để không đè lên nó.
            float bannerY = Mathf.Max(40f, GuidanceHudOverlay.ObjectiveBannerBottomScreenPx + 12f);
            var bannerRect = new Rect((Screen.width - 560) * 0.5f, bannerY, 560, 56);
            if (now < m_BannerUntil && !string.IsNullOrEmpty(m_Banner))
                GUI.Box(bannerRect, GameLocalization.Tr(m_Banner), m_BannerStyle);
            else if (OwnNetworkDown && m_State == LinkState.Playing)
                GUI.Box(bannerRect, GameLocalization.Tr("Máy của bạn đang mất kết nối mạng!"), m_BannerStyle);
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

            string roomCode = LobbySessionContext.CurrentLobbyCode;

            string title, body, button;
            if (m_State == LinkState.PartnerLost)
            {
                if (m_PartnerDeclinedRejoin)
                {
                    title = "ĐỒNG ĐỘI KHÔNG TIẾP TỤC TRẬN ĐẤU";
                    body = "Người chơi cùng đã chọn KHÔNG tiếp tục trận đấu này.\n" +
                           "Tiến trình đã được lưu ở checkpoint gần nhất — bạn có thể quay về sảnh ngay!";
                    button = "Về sảnh ngay";
                }
                else if (!m_PartnerDropped)
                {
                    // Giai đoạn 1 (tối đa 20s): có thể chỉ là mất mạng tạm thời -> chờ tự nối lại, chưa kick.
                    int left = Mathf.Max(0, Mathf.CeilToInt(ReconnectWindow - (now - m_StateSince)));
                    title = "NGƯỜI CHƠI CÙNG MẤT KẾT NỐI";
                    body = "Hold My Hand cần đủ 2 người để tiếp tục, trò chơi đã tạm dừng.\n" +
                           $"Đang chờ người chơi cùng tự kết nối lại... ({left}s)";
                    button = "Về sảnh ngay";
                }
                else
                {
                    // Giai đoạn 2: rớt hẳn / thoát game (kể cả Alt+F4) -> Host chọn chờ ngay trong màn (3 phút) hoặc về sảnh chờ.
                    int left = Mathf.Max(0, Mathf.CeilToInt(HostWaitSeconds - (now - m_PartnerGoneAt)));
                    title = m_PartnerQuit ? "NGƯỜI CHƠI CÙNG ĐÃ THOÁT GAME" : "NGƯỜI CHƠI CÙNG KHÔNG KẾT NỐI LẠI ĐƯỢC";
                    body = "Bạn có thể chờ ngay tại đây, hoặc về sảnh chờ — phòng vẫn được giữ.\n" +
                           $"Đang chờ người chơi cùng vào lại đúng phòng này... còn {left / 60}:{left % 60:00}";
                    // Mã phòng là thông tin duy nhất người chơi cần để đồng đội vào lại.
                    if (!string.IsNullOrEmpty(roomCode))
                        body += $"\nMã phòng: {roomCode}";
                    button = "Về sảnh chờ";
                }
            }
            else
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(ReconnectWindow - (now - m_StateSince)));
                title = OwnNetworkLostThisOutage ? "MÁY CỦA BẠN MẤT KẾT NỐI MẠNG" : "MẤT KẾT NỐI VỚI CHỦ PHÒNG";
                body = (m_TransportClosed
                           ? $"Trò chơi đã tạm dừng. Đang chờ có mạng trở lại... ({left}s)\n"
                           : $"Trò chơi đã tạm dừng. Đang thử kết nối lại... ({left}s)\n") +
                       "Nếu không nối lại được, bạn sẽ về sảnh và có thể vào lại đúng phòng cũ.";
                button = "Về sảnh";
            }

            GUI.Label(new Rect(panel.x + 20, panel.y + 18, panel.width - 40, 44), GameLocalization.Tr(title), m_TitleStyle);

            float btnY = panel.y + panel.height - 68;
            if (m_ReportFormOpen)
            {
                DrawModReportForm(panel, btnY);
                return;
            }

            GUI.Label(new Rect(panel.x + 28, panel.y + 72, panel.width - 56, 195), GameLocalization.Tr(body), m_BodyStyle);

            if (GUI.Button(new Rect(panel.x + 110, btnY, 220, 46), GameLocalization.Tr(button), m_ButtonStyle))
            {
                if (m_State == LinkState.PartnerLost)
                    LeaveForLobby("Đang đưa bạn về sảnh...",
                        "Phòng vẫn được giữ. Tiến trình đã được lưu ở checkpoint gần nhất — khi người chơi cùng vào lại phòng, bấm Chơi để tiếp tục.");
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
        private void DrawModReportForm(Rect panel, float btnY)
        {
            float x = panel.x + 28, w = panel.width - 56;
            GUI.Label(new Rect(x, panel.y + 66, w, 24),
                GameLocalization.Tr("Mô tả lỗi bạn gặp phải:"),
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
            ShowBanner("Đã gửi báo cáo sự cố cho Moderator!");
            return true;
        }

        #endregion
    }
}
