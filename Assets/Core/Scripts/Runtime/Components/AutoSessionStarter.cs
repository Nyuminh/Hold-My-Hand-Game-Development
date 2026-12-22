using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Multiplayer;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Epic.OnlineServices;
using Blocks.Gameplay.Core;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

public class AutoSessionStarter : MonoBehaviour
{
    public const ushort DefaultLanPort = 7777;
    public const string NetModeKey = "netMode";
    public const string LanIpKey = "lanIp";
    public const string LanPortKey = "lanPort";
    public const string EosHostPuidKey = "eosHostPuid";

    private enum TransportMode { Relay, DirectLan, EosP2P }

    private bool m_IsHost;
    private string m_LobbyId;
    private TransportMode m_Mode = TransportMode.Relay;
    private string m_DirectIp;
    private ushort m_DirectPort = DefaultLanPort;
    private string m_EosHostPuid;
    private bool m_HasStarted = false;

    public void Setup(bool isHost, string lobbyId)
    {
        m_IsHost = isHost;
        m_LobbyId = lobbyId;
        m_Mode = TransportMode.Relay;
    }

    public void SetupDirectIp(bool isHost, string lobbyId, string directIp, ushort port = DefaultLanPort)
    {
        m_IsHost = isHost;
        m_LobbyId = lobbyId;
        m_Mode = TransportMode.DirectLan;
        m_DirectIp = string.IsNullOrWhiteSpace(directIp) ? DetectLocalLanIp() : directIp.Trim();
        m_DirectPort = port == 0 ? DefaultLanPort : port;
    }

    public void SetupEosP2P(bool isHost, string lobbyId, string hostPuid = null)
    {
        m_IsHost = isHost;
        m_LobbyId = lobbyId;
        m_Mode = TransportMode.EosP2P;
        m_EosHostPuid = string.IsNullOrWhiteSpace(hostPuid) ? null : hostPuid.Trim();
    }

    /// <summary>Khôi phục NetworkTransport mặc định về UnityTransport (dùng cho Relay, LAN, và Tutorial Solo).</summary>
    public static UnityTransport RestoreUnityTransport(NetworkManager net)
    {
        if (net == null) return null;
        var utp = net.GetComponent<UnityTransport>();
        if (utp != null && net.NetworkConfig != null)
        {
            net.NetworkConfig.NetworkTransport = utp;
        }
        // 30s: phải dài hơn thời gian CoopConnectionMonitor chờ tự nối lại trong màn (6s phát hiện + 20s chờ),
        // nếu không transport sẽ tự đóng kết nối khi mới mất mạng vài giây. Slot của người đã rớt hẳn
        // được Host giải phóng chủ động (DisconnectClient) nên không cần timeout ngắn.
        if (utp != null && !net.IsListening) utp.DisconnectTimeoutMS = 30000;
        return utp;
    }

    /// <summary>Tự động dò địa chỉ IPv4 mạng LAN nội bộ của máy (ưu tiên Wi-Fi/Ethernet 192.168.x.x / 10.x.x.x).</summary>
    public static string DetectLocalLanIp()
    {
        string fallback = "127.0.0.1";
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.")) continue; // APIPA
                    if (ip.StartsWith("192.168.") || ip.StartsWith("10.")) return ip;
                    fallback = ip;
                }
            }
        }
        catch (System.Exception)
        {
            // Fallback sang Dns nếu NetworkInterface bị hạn chế quyền
            try
            {
                foreach (var addr in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                {
                    if (addr.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr))
                        return addr.ToString();
                }
            }
            catch (System.Exception) { }
        }
        return fallback;
    }

    private async void Update()
    {
        if (m_HasStarted) return;
        
        // Đợi cho đến khi sang Game Scene và NetworkManager đã sẵn sàng
        if (m_Mode == TransportMode.Relay && MultiplayerService.Instance == null) return;
        if (NetworkManager.Singleton == null) return;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.Contains("Lobby")) return;

        m_HasStarted = true;
        
        // Direct IP & EOS P2P không cần đợi SDK Lobby cleanup quá lâu
        bool isDirectOrP2P = m_Mode != TransportMode.Relay;
        await Task.Delay(isDirectOrP2P ? 400 : 1500);

        if (NetworkManager.Singleton.IsListening)
        {
            Debug.LogWarning("[AutoSessionStarter] NetworkManager was already listening! Shutting down...");
            NetworkManager.Singleton.Shutdown();
            await Task.Delay(isDirectOrP2P ? 500 : 1500);
        }

        if (m_Mode == TransportMode.EosP2P)
        {
            if (m_IsHost) await StartEosHostRoutine();
            else await StartEosClientRoutine();
            return;
        }

        if (m_Mode == TransportMode.DirectLan)
        {
            if (m_IsHost) await StartDirectHostRoutine();
            else await StartDirectClientRoutine();
            return;
        }

        // Chế độ Unity Relay: đảm bảo transport là UnityTransport
        RestoreUnityTransport(NetworkManager.Singleton);

        if (m_IsHost)
        {
            await StartHostRoutine();
        }
        else
        {
            await StartClientRoutine();
        }
    }

    private async Task StartEosHostRoutine()
    {
        try
        {
            string puid = !string.IsNullOrEmpty(m_EosHostPuid)
                ? m_EosHostPuid
                : await EosBootstrap.EnsureLoggedInAsync();

            if (string.IsNullOrEmpty(puid))
            {
                Debug.LogWarning($"[AutoSessionStarter] EOS P2P chưa sẵn sàng ({EosBootstrap.LastError}). Tự động fallback sang Unity Relay...");
                RestoreUnityTransport(NetworkManager.Singleton);
                await StartHostRoutine();
                return;
            }

            var net = NetworkManager.Singleton;
            if (net == null) throw new System.InvalidOperationException("NetworkManager.Singleton is null.");

            if (net.GetComponent<RoleBasedSpawner>() == null)
                net.gameObject.AddComponent<RoleBasedSpawner>();

            var eosTransport = net.GetComponent<EosP2PTransport>();
            if (eosTransport == null) eosTransport = net.gameObject.AddComponent<EosP2PTransport>();
            net.NetworkConfig.NetworkTransport = eosTransport;

            GameManager.Instance?.AttachDirectLanSession();

            if (!net.StartHost())
                throw new System.InvalidOperationException("Không thể khởi động Host qua EOS P2P.");

            GameManager.Instance?.AttachDirectLanSession();
            Debug.Log($"[AutoSessionStarter] Host EOS P2P đã sẵn sàng! PUID={puid}");

            if (!string.IsNullOrEmpty(m_LobbyId) && LobbyService.Instance != null)
            {
                try
                {
                    var updateOptions = new UpdateLobbyOptions
                    {
                        Data = new Dictionary<string, DataObject>
                        {
                            { NetModeKey, new DataObject(DataObject.VisibilityOptions.Public, "eos") },
                            { EosHostPuidKey, new DataObject(DataObject.VisibilityOptions.Public, puid) },
                            { "status", new DataObject(DataObject.VisibilityOptions.Public, "InGame") }
                        }
                    };
                    await LobbyService.Instance.UpdateLobbyAsync(m_LobbyId, updateOptions);
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[AutoSessionStarter] Không cập nhật được Lobby EOS info: {ex.Message}");
                }
            }

            Destroy(gameObject);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AutoSessionStarter] EOS P2P Host Error: {e}. Fallback sang Unity Relay...");
            RestoreUnityTransport(NetworkManager.Singleton);
            await StartHostRoutine();
        }
    }

    private async Task StartEosClientRoutine()
    {
        try
        {
            LobbySessionContext.StopHeartbeat();

            string myPuid = await EosBootstrap.EnsureLoggedInAsync();
            if (string.IsNullOrEmpty(myPuid))
            {
                Debug.LogWarning($"[AutoSessionStarter] Client EOS chưa sẵn sàng ({EosBootstrap.LastError}). Fallback sang Unity Relay...");
                RestoreUnityTransport(NetworkManager.Singleton);
                await StartClientRoutine();
                return;
            }

            string hostPuid = m_EosHostPuid;
            if (string.IsNullOrEmpty(hostPuid) && !string.IsNullOrEmpty(m_LobbyId))
            {
                for (int attempt = 0; attempt < 15 && this != null; attempt++)
                {
                    try
                    {
                        var lobby = await LobbySessionContext.GetLobbyThrottledAsync(m_LobbyId);
                        if (lobby.Data.TryGetValue(NetModeKey, out var modeObj) &&
                            string.Equals(modeObj.Value, "relay", System.StringComparison.OrdinalIgnoreCase))
                        {
                            Debug.Log("[AutoSessionStarter] Host đã fallback sang Unity Relay, Client chuyển theo Relay...");
                            RestoreUnityTransport(NetworkManager.Singleton);
                            await StartClientRoutine();
                            return;
                        }
                        if (lobby.Data.TryGetValue(EosHostPuidKey, out var puidObj) && !string.IsNullOrEmpty(puidObj.Value))
                        {
                            hostPuid = puidObj.Value;
                            break;
                        }
                    }
                    catch (System.Exception ex)
                    {
                        Debug.LogWarning($"[AutoSessionStarter] Poll EOS PUID attempt {attempt + 1}: {ex.Message}");
                    }
                    await Task.Delay(1500);
                }
            }

            if (string.IsNullOrEmpty(hostPuid))
                throw new System.InvalidOperationException("Không nhận được EOS Host PUID từ Lobby.");

            // Chờ ngắn để Host kịp mở socket P2P
            await Task.Delay(800);

            var net = NetworkManager.Singleton;
            if (net == null) throw new System.InvalidOperationException("NetworkManager.Singleton is null.");

            var eosTransport = net.GetComponent<EosP2PTransport>();
            if (eosTransport == null) eosTransport = net.gameObject.AddComponent<EosP2PTransport>();
            eosTransport.ServerUserIdToConnectTo = ProductUserId.FromString(hostPuid);
            net.NetworkConfig.NetworkTransport = eosTransport;

            GameManager.Instance?.AttachDirectLanSession();

            Debug.Log($"[AutoSessionStarter] Client đang kết nối EOS P2P tới Host PUID={hostPuid}...");
            if (!net.StartClient())
                throw new System.InvalidOperationException($"Không thể kết nối Client EOS P2P tới {hostPuid}.");

            GameManager.Instance?.AttachDirectLanSession();

            // Đợi tối đa 15 giây để xác nhận đã bắt tay kết nối thành công với Host (tránh đứng màn hình mãi mãi!)
            float deadline = Time.realtimeSinceStartup + 15f;
            while (this != null && net != null && net.IsListening && !net.IsConnectedClient && Time.realtimeSinceStartup < deadline)
            {
                await Task.Delay(250);
            }

            if (this == null) return;
            if (net == null || !net.IsConnectedClient)
            {
                throw new System.TimeoutException($"Quá thời gian kết nối EOS P2P tới Host ({hostPuid}).");
            }

            Debug.Log("[AutoSessionStarter] Client đã kết nối EOS P2P thành công tới Host!");
            Destroy(gameObject);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AutoSessionStarter] EOS P2P Client Error: {e}");
            ReturnToLobbyOnStartupFailure("Không kết nối được EOS P2P tới chủ phòng. Đã đưa bạn về sảnh!");
        }
    }

    private void ReturnToLobbyOnStartupFailure(string reason)
    {
        Debug.LogWarning($"[AutoSessionStarter] Startup fallback -> Lobby: {reason}");
        foreach (var net in Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None))
        {
            if (net == null) continue;
            try { if (net.IsListening) net.Shutdown(); } catch { }
            Destroy(net.gameObject);
        }
        foreach (var gm in Object.FindObjectsByType<GameManager>(FindObjectsSortMode.None))
        {
            if (gm != null) Destroy(gm.gameObject);
        }
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        bool failedRejoin = LobbySessionContext.IsRejoiningMatch && !LobbySessionContext.IsHost;
        LobbySessionContext.AutoJoinSuppressed = true;
        LobbySessionContext.IsRejoiningMatch = false;
        if (failedRejoin && Application.internetReachability != NetworkReachability.NotReachable)
        {
            // Vào lại trận đang dở thất bại trong khi máy vẫn có mạng: Chủ phòng không còn trong trận (thoát / crash).
            // Rời luôn phòng cũ, không hỏi "Tiếp tục trận đấu" nữa (tránh kẹt trong phòng ma của Host đã chết).
            LobbySessionContext.ForgetRejoin();
            LobbySessionContext.LeaveLobbyOnReturn = true;
            reason = "Không vào lại được trận đấu — chủ phòng đã thoát hoặc bị văng khỏi trận.\n" +
                     "Tiến trình đã được lưu ở checkpoint gần nhất — hãy chờ chủ phòng tạo phòng mới để chơi tiếp!";
            LobbySessionContext.HostDisconnectedPopupMessage = reason;
        }
        CoopConnectionMonitor.PendingLobbyNotice = reason;
        Destroy(gameObject);
        UnityEngine.SceneManagement.SceneManager.LoadScene("Lobby");
    }

    private async Task StartDirectHostRoutine()
    {
        try
        {
            var net = NetworkManager.Singleton;
            var transport = RestoreUnityTransport(net);
            if (transport == null)
                throw new System.InvalidOperationException("Không tìm thấy UnityTransport trên NetworkManager.");

            if (net.GetComponent<RoleBasedSpawner>() == null)
            {
                net.gameObject.AddComponent<RoleBasedSpawner>();
            }

            // Gắn trực tiếp với GameManager để màn hình load (sessionUI) tắt đúng lúc khi Host kết nối
            Blocks.Gameplay.Core.GameManager.Instance?.AttachDirectLanSession();

            // Listen trên 0.0.0.0 để mọi máy trong LAN / Wi-Fi / Radmin VPN đều kết nối trực tiếp được
            transport.SetConnectionData("127.0.0.1", m_DirectPort, "0.0.0.0");
            if (!net.StartHost())
                throw new System.InvalidOperationException($"Không thể mở Host LAN tại cổng {m_DirectPort}.");

            Blocks.Gameplay.Core.GameManager.Instance?.AttachDirectLanSession();

            Debug.Log($"[AutoSessionStarter] Host LAN đã sẵn sàng tại {m_DirectIp}:{m_DirectPort} (ping ~1-5ms).");

            if (!string.IsNullOrEmpty(m_LobbyId) && LobbyService.Instance != null)
            {
                try
                {
                    var updateOptions = new UpdateLobbyOptions
                    {
                        Data = new Dictionary<string, DataObject>
                        {
                            { NetModeKey, new DataObject(DataObject.VisibilityOptions.Public, "lan") },
                            { LanIpKey, new DataObject(DataObject.VisibilityOptions.Public, m_DirectIp) },
                            { LanPortKey, new DataObject(DataObject.VisibilityOptions.Public, m_DirectPort.ToString()) },
                            { "status", new DataObject(DataObject.VisibilityOptions.Public, "InGame") }
                        }
                    };
                    await LobbyService.Instance.UpdateLobbyAsync(m_LobbyId, updateOptions);
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[AutoSessionStarter] Không cập nhật được Lobby LAN info: {ex.Message}");
                }
            }

            Destroy(gameObject);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AutoSessionStarter] Direct LAN Host Error: {e}");
            Destroy(gameObject);
        }
    }

    private async Task StartDirectClientRoutine()
    {
        try
        {
            Blocks.Gameplay.Core.LobbySessionContext.StopHeartbeat();

            // Chờ ngắn để Host kịp mở port LAN
            await Task.Delay(1000);

            var net = NetworkManager.Singleton;
            var transport = RestoreUnityTransport(net);
            if (transport == null)
                throw new System.InvalidOperationException("Không tìm thấy UnityTransport trên NetworkManager.");

            // Gắn trực tiếp với GameManager để màn hình load (sessionUI) tự ẩn khi Client kết nối thành công
            Blocks.Gameplay.Core.GameManager.Instance?.AttachDirectLanSession();

            string targetIp = string.IsNullOrWhiteSpace(m_DirectIp) ? "127.0.0.1" : m_DirectIp;
            Debug.Log($"[AutoSessionStarter] Client đang kết nối trực tiếp LAN tới {targetIp}:{m_DirectPort}...");
            transport.SetConnectionData(targetIp, m_DirectPort);
            if (!net.StartClient())
                throw new System.InvalidOperationException($"Không thể kết nối Client LAN tới {targetIp}:{m_DirectPort}.");

            Blocks.Gameplay.Core.GameManager.Instance?.AttachDirectLanSession();

            Debug.Log($"[AutoSessionStarter] Client LAN đã bắt đầu kết nối tới {targetIp}:{m_DirectPort}!");
            Destroy(gameObject);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AutoSessionStarter] Direct LAN Client Error: {e}");
            ReturnToLobbyOnStartupFailure("Không kết nối được mạng LAN tới chủ phòng. Hãy kiểm tra IP và thử lại!");
        }
    }

    private const string PreferredRelayRegion = "asia-southeast1";

    private async Task StartHostRoutine()
    {
        try 
        {
            Debug.Log($"[AutoSessionStarter] Host đang tạo Multiplayer Session (region ưu tiên: {PreferredRelayRegion}, UDP)...");
            ISession session;
            var relayNetOpts = new NetworkOptions { RelayProtocol = RelayProtocol.UDP };
            try
            {
                var options = new SessionOptions { 
                    MaxPlayers = 6, // Dư slot Relay để người chơi rớt mạng/đổi máy vào lại ngay không bị lỗi "maximum connected players limit reached" (Lobby vẫn khóa chặt 2 người!)
                    Name = $"Game_{Random.Range(1000,9999)}",
                    Type = "default-session"
                }.WithRelayNetwork(PreferredRelayRegion).WithNetworkOptions(relayNetOpts);
                session = await MultiplayerService.Instance.CreateSessionAsync(options);
            }
            catch (System.Exception regionEx)
            {
                Debug.LogWarning($"[AutoSessionStarter] Không tạo được Relay tại {PreferredRelayRegion} ({regionEx.Message}), fallback sang auto QoS...");
                var fallbackOptions = new SessionOptions { 
                    MaxPlayers = 6, 
                    Name = $"Game_{Random.Range(1000,9999)}",
                    Type = "default-session"
                }.WithRelayNetwork().WithNetworkOptions(relayNetOpts);
                session = await MultiplayerService.Instance.CreateSessionAsync(fallbackOptions);
            }
            
            // Đảm bảo RoleBasedSpawner luôn tồn tại trên NetworkManager
            if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.GetComponent<RoleBasedSpawner>() == null)
            {
                Debug.Log("[AutoSessionStarter] RoleBasedSpawner chưa có trên NetworkManager, đang thêm tự động...");
                Unity.Netcode.NetworkManager.Singleton.gameObject.AddComponent<RoleBasedSpawner>();
            }

            Debug.Log($"[AutoSessionStarter] Đã tạo Session: {session.Id}. Đang báo cho Client...");
            var updateOptions = new UpdateLobbyOptions {
                Data = new Dictionary<string, DataObject> {
                    { NetModeKey, new DataObject(DataObject.VisibilityOptions.Public, "relay") },
                    { "sessionId", new DataObject(DataObject.VisibilityOptions.Public, session.Id) },
                    { "status", new DataObject(DataObject.VisibilityOptions.Public, "InGame") }
                }
            };
            await LobbyService.Instance.UpdateLobbyAsync(m_LobbyId, updateOptions);
            
            Debug.Log("[AutoSessionStarter] Host hoàn tất tự động vào game!");
            Destroy(gameObject);
        }
        catch (System.Exception e) 
        { 
            Debug.LogError($"[AutoSessionStarter] Host Error: {e}"); 
            ReturnToLobbyOnStartupFailure("Khởi tạo phiên chơi thất bại do lỗi mạng. Đã đưa bạn về sảnh!");
        }
    }

    private async Task StartClientRoutine()
    {
        try 
        {
            Debug.Log("[AutoSessionStarter] Client đang chờ Host tạo Session...");
            
            // Dừng keep-alive trước khi poll để tránh 429
            Blocks.Gameplay.Core.LobbySessionContext.StopHeartbeat();
            
            string sessionId = null;
            
            // Liên tục kiểm tra sảnh matchmaking xem Host đã đẩy sessionId lên chưa
            int pollAttempts = 0;
            while (string.IsNullOrEmpty(sessionId) && this != null && pollAttempts < 30)
            {
                pollAttempts++;
                try
                {
                    var lobby = await Blocks.Gameplay.Core.LobbySessionContext.GetLobbyThrottledAsync(m_LobbyId);
                    if (lobby.Data.ContainsKey("sessionId") && !string.IsNullOrEmpty(lobby.Data["sessionId"].Value))
                    {
                        sessionId = lobby.Data["sessionId"].Value;
                        break;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[AutoSessionStarter] Poll Lobby attempt {pollAttempts} failed: {ex.Message}");
                }
                await Task.Delay(5000);
            }

            if (!string.IsNullOrEmpty(sessionId))
            {
                Debug.Log($"[AutoSessionStarter] Tìm thấy Session: {sessionId}. Chờ SDK cleanup rồi Join...");
                
                // Dọn sạch các MPS session cũ còn sót lại trước khi Join lại (tránh kẹt kết nối cũ)
                if (MultiplayerService.Instance?.Sessions != null)
                {
                    foreach (var oldSess in new List<ISession>(MultiplayerService.Instance.Sessions.Values))
                    {
                        if (oldSess == null) continue;
                        try { await oldSess.LeaveAsync(); } catch { }
                    }
                }

                // Đợi thêm để SDK nội bộ hoàn tất cleanup Lobby session cũ
                await Task.Delay(1200);

                var joinOptions = new JoinSessionOptions { Type = "default-session" }
                    .WithNetworkOptions(new NetworkOptions { RelayProtocol = RelayProtocol.UDP });
                
                // Thử join với retry
                int maxRetries = 3;
                for (int attempt = 1; attempt <= maxRetries; attempt++)
                {
                    try
                    {
                        Debug.Log($"[AutoSessionStarter] Join attempt {attempt}/{maxRetries}...");
                        await MultiplayerService.Instance.JoinSessionByIdAsync(sessionId, joinOptions);
                        Debug.Log("[AutoSessionStarter] Client hoàn tất tự động vào game!");
                        
                        // Giữ player trong lobby để khi quay về vẫn cùng phòng
                        break;
                    }
                    catch (System.Exception ex) when (attempt < maxRetries)
                    {
                        Debug.LogWarning($"[AutoSessionStarter] Join attempt {attempt} failed: {ex.Message}. Retrying in 4s...");
                        await Task.Delay(4000);
                    }
                }
            }
            else
            {
                Debug.LogError("[AutoSessionStarter] Không tìm thấy sessionId sau 30 lần thử!");
                ReturnToLobbyOnStartupFailure("Không nhận được phiên chơi từ chủ phòng (hết thời gian chờ). Đã đưa bạn về sảnh!");
                return;
            }
            Destroy(gameObject);
        }
        catch (System.Exception e) 
        { 
            Debug.LogError($"[AutoSessionStarter] Client Error: {e}"); 
            ReturnToLobbyOnStartupFailure("Kết nối tới phiên chơi thất bại do lỗi mạng. Đã đưa bạn về sảnh!");
        }
    }
}
