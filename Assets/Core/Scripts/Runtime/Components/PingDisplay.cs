using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hiển thị ping (RTT, ms) ở góc trên bên trái màn hình khi đang kết nối mạng.
    /// Tự khởi tạo khi game chạy, tồn tại xuyên scene, chỉ vẽ khi NetworkManager đang hoạt động.
    /// - Hỗ trợ cả UnityTransport (LAN/Relay) lẫn EosP2PTransport (đo RTT trực tiếp tại channel 1 tầng P2PInterface
    ///   và hiển thị rõ đang đi EOS Direct hay EOS Relay).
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

            if (!TryGetRtt(net, out ulong rtt, out string tag))
            {
                m_Text = net.IsHost ? "Ping: -- (chờ người chơi)" : "Ping: --";
                m_Color = Color.white;
                return;
            }

            m_Text = $"Ping: {rtt} ms{tag}";
            m_Color = rtt < 80 ? new Color(0.45f, 1f, 0.45f)
                    : rtt < 150 ? new Color(1f, 0.85f, 0.3f)
                    : new Color(1f, 0.4f, 0.4f);
        }

        private static bool TryGetRtt(NetworkManager net, out ulong rtt, out string tag)
        {
            rtt = 0;
            tag = "";
            var transport = net.NetworkConfig.NetworkTransport;
            try
            {
                ulong targetId = ulong.MaxValue;
                if (net.IsServer)
                {
                    foreach (var clientId in net.ConnectedClientsIds)
                    {
                        if (clientId == net.LocalClientId) continue;
                        targetId = clientId;
                        break;
                    }
                    if (targetId == ulong.MaxValue) return false;
                }
                else
                {
                    if (!net.IsConnectedClient) return false;
                    targetId = NetworkManager.ServerClientId;
                }

                rtt = transport.GetCurrentRtt(targetId);

                if (transport is EosP2PTransport eosTransport)
                {
                    var connType = eosTransport.GetClientNetworkType(targetId);
                    tag = connType == Epic.OnlineServices.P2P.NetworkConnectionType.DirectConnection
                        ? " (EOS Direct)"
                        : connType == Epic.OnlineServices.P2P.NetworkConnectionType.RelayedConnection
                            ? " (EOS Relay)"
                            : " (EOS P2P)";
                    if (rtt == 0) return false;
                }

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
