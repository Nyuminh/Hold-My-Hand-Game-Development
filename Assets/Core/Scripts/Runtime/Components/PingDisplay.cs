using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hiển thị ping (RTT, ms) ở góc trên bên trái màn hình khi đang kết nối mạng.
    /// Tự khởi tạo khi game chạy, tồn tại xuyên scene, chỉ vẽ khi NetworkManager đang hoạt động.
    /// - Client: RTT tới server/host.
    /// - Host: RTT tới client còn lại (ping của host tới chính nó luôn là 0).
    /// </summary>
    public class PingDisplay : MonoBehaviour
    {
        private const float RefreshInterval = 0.5f;

        private static PingDisplay s_Instance;

        private float m_NextRefresh;
        private string m_Text;
        private Color m_Color = Color.white;
        private GUIStyle m_Style;
        private GUIStyle m_ShadowStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            if (s_Instance != null) return;
            var go = new GameObject("[PingDisplay]");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<PingDisplay>();
        }

        private void Update()
        {
            if (Time.unscaledTime < m_NextRefresh) return;
            m_NextRefresh = Time.unscaledTime + RefreshInterval;

            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening || net.NetworkConfig?.NetworkTransport == null)
            {
                m_Text = null;
                return;
            }

            if (!TryGetRtt(net, out ulong rtt))
            {
                m_Text = net.IsHost ? "Ping: -- (chờ người chơi)" : "Ping: --";
                m_Color = Color.white;
                return;
            }

            m_Text = $"Ping: {rtt} ms";
            m_Color = rtt < 80 ? new Color(0.45f, 1f, 0.45f)
                    : rtt < 150 ? new Color(1f, 0.85f, 0.3f)
                    : new Color(1f, 0.4f, 0.4f);
        }

        private static bool TryGetRtt(NetworkManager net, out ulong rtt)
        {
            rtt = 0;
            var transport = net.NetworkConfig.NetworkTransport;
            try
            {
                if (net.IsServer)
                {
                    // Host/Server: lấy RTT tới client remote đầu tiên.
                    foreach (var clientId in net.ConnectedClientsIds)
                    {
                        if (clientId == net.LocalClientId) continue;
                        rtt = transport.GetCurrentRtt(clientId);
                        return true;
                    }
                    return false;
                }

                if (!net.IsConnectedClient) return false;
                rtt = transport.GetCurrentRtt(NetworkManager.ServerClientId);
                return true;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(m_Text)) return;

            if (m_Style == null)
            {
                m_Style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.UpperLeft
                };
                m_ShadowStyle = new GUIStyle(m_Style);
                m_ShadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
            }

            m_Style.normal.textColor = m_Color;
            GUI.depth = -100; // vẽ trên các OnGUI khác

            // Nằm gọn trong dải y = 2..20 để không đè lên các HUD khác bắt đầu từ (20, 20).
            var rect = new Rect(12f, 2f, 320f, 18f);
            string shown = GameLocalization.Tr(m_Text);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), shown, m_ShadowStyle);
            GUI.Label(rect, shown, m_Style);
        }
    }
}
