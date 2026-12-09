using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Multiplayer;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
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

    private bool m_IsHost;
    private string m_LobbyId;
    private bool m_UseDirectIp;
    private string m_DirectIp;
    private ushort m_DirectPort = DefaultLanPort;
    private bool m_HasStarted = false;

    public void Setup(bool isHost, string lobbyId)
    {
        m_IsHost = isHost;
        m_LobbyId = lobbyId;
        m_UseDirectIp = false;
    }

    public void SetupDirectIp(bool isHost, string lobbyId, string directIp, ushort port = DefaultLanPort)
    {
        m_IsHost = isHost;
        m_LobbyId = lobbyId;
        m_UseDirectIp = true;
        m_DirectIp = string.IsNullOrWhiteSpace(directIp) ? DetectLocalLanIp() : directIp.Trim();
        m_DirectPort = port == 0 ? DefaultLanPort : port;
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
        if (!m_UseDirectIp && MultiplayerService.Instance == null) return;
        if (NetworkManager.Singleton == null) return;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.Contains("Lobby")) return;

        m_HasStarted = true;
        
        // Direct IP không cần đợi SDK Lobby cleanup quá lâu
        await Task.Delay(m_UseDirectIp ? 400 : 1500);

        if (NetworkManager.Singleton.IsListening)
        {
            Debug.LogWarning("[AutoSessionStarter] NetworkManager was already listening! Shutting down...");
            NetworkManager.Singleton.Shutdown();
            await Task.Delay(m_UseDirectIp ? 500 : 1500);
        }

        if (m_UseDirectIp)
        {
            if (m_IsHost) await StartDirectHostRoutine();
            else await StartDirectClientRoutine();
            return;
        }

        if (m_IsHost)
        {
            await StartHostRoutine();
        }
        else
        {
            await StartClientRoutine();
        }
    }

    private async Task StartDirectHostRoutine()
    {
        try
        {
            var net = NetworkManager.Singleton;
            var transport = net != null ? net.GetComponent<UnityTransport>() : null;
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
            var transport = net != null ? net.GetComponent<UnityTransport>() : null;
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
            Destroy(gameObject);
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
                    MaxPlayers = 2, 
                    Name = $"Game_{Random.Range(1000,9999)}",
                    Type = "default-session"
                }.WithRelayNetwork(PreferredRelayRegion).WithNetworkOptions(relayNetOpts);
                session = await MultiplayerService.Instance.CreateSessionAsync(options);
            }
            catch (System.Exception regionEx)
            {
                Debug.LogWarning($"[AutoSessionStarter] Không tạo được Relay tại {PreferredRelayRegion} ({regionEx.Message}), fallback sang auto QoS...");
                var fallbackOptions = new SessionOptions { 
                    MaxPlayers = 2, 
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
            Destroy(gameObject);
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
                
                // Đợi thêm để SDK nội bộ hoàn tất cleanup Lobby session cũ
                await Task.Delay(2000);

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
            }
            Destroy(gameObject);
        }
        catch (System.Exception e) 
        { 
            Debug.LogError($"[AutoSessionStarter] Client Error: {e}"); 
            Destroy(gameObject);
        }
    }
}
