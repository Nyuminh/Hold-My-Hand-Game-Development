using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hiển thị ping (RTT, ms) ở góc trên bên trái màn hình khi đang kết nối mạng.
    /// Tự khởi tạo khi game chạy, tồn tại xuyên scene, chỉ vẽ khi NetworkManager đang hoạt động.
    /// - Hỗ trợ cả UnityTransport (LAN/Relay) lẫn EOS P2P (đo RTT bằng gói Unreliable 8-byte ping-pong).
    /// </summary>
    public class PingDisplay : MonoBehaviour
    {
        private const float RefreshInterval = 0.5f;
        private const string MsgPing = "HMH_RttPing";
        private const string MsgPong = "HMH_RttPong";

        private static PingDisplay s_Instance;

        private float m_NextRefresh;
        private string m_Text;
        private Color m_Color = Color.white;
        private GUIStyle m_Style;
        private GUIStyle m_ShadowStyle;

        // App-level RTT probe cho các transport không có built-in GetCurrentRtt (như EOS P2P)
        private CustomMessagingManager m_RegisteredMessaging;
        private ulong m_AppRttMs;
        private double m_LastPongTime = -10.0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            if (s_Instance != null) return;
            var go = new GameObject("[PingDisplay]");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<PingDisplay>();
        }

        private void OnDestroy()
        {
            UnregisterRttHandlers();
        }

        private void EnsureRttHandlers(NetworkManager net)
        {
            var mgr = net != null && net.IsListening ? net.CustomMessagingManager : null;
            if (mgr == m_RegisteredMessaging) return;
            UnregisterRttHandlers();
            if (mgr == null) return;
            mgr.RegisterNamedMessageHandler(MsgPing, OnPingReceived);
            mgr.RegisterNamedMessageHandler(MsgPong, OnPongReceived);
            m_RegisteredMessaging = mgr;
            m_LastPongTime = -10.0;
        }

        private void UnregisterRttHandlers()
        {
            if (m_RegisteredMessaging != null)
            {
                try
                {
                    m_RegisteredMessaging.UnregisterNamedMessageHandler(MsgPing);
                    m_RegisteredMessaging.UnregisterNamedMessageHandler(MsgPong);
                }
                catch { }
                m_RegisteredMessaging = null;
            }
        }

        private void OnPingReceived(ulong senderClientId, FastBufferReader reader)
        {
            if (reader.Length < sizeof(double)) return;
            reader.ReadValueSafe(out double sentAt);
            var mgr = NetworkManager.Singleton?.CustomMessagingManager;
            if (mgr == null) return;
            using var writer = new FastBufferWriter(sizeof(double), Allocator.Temp);
            writer.WriteValueSafe(sentAt);
            mgr.SendNamedMessage(MsgPong, senderClientId, writer, NetworkDelivery.Unreliable);
        }

        private void OnPongReceived(ulong senderClientId, FastBufferReader reader)
        {
            if (reader.Length < sizeof(double)) return;
            reader.ReadValueSafe(out double sentAt);
            double now = Time.realtimeSinceStartupAsDouble;
            double rtt = (now - sentAt) * 1000.0;
            if (rtt >= 0.0 && rtt < 10000.0)
            {
                m_AppRttMs = (ulong)Mathf.Max(1, Mathf.RoundToInt((float)rtt));
                m_LastPongTime = now;
            }
        }

        private void SendRttProbe(NetworkManager net, ulong targetClientId)
        {
            var mgr = net?.CustomMessagingManager;
            if (mgr == null) return;
            using var writer = new FastBufferWriter(sizeof(double), Allocator.Temp);
            writer.WriteValueSafe(Time.realtimeSinceStartupAsDouble);
            mgr.SendNamedMessage(MsgPing, targetClientId, writer, NetworkDelivery.Unreliable);
        }

        private void Update()
        {
            if (Time.unscaledTime < m_NextRefresh) return;
            m_NextRefresh = Time.unscaledTime + RefreshInterval;

            var net = NetworkManager.Singleton;
            if (net == null || !net.IsListening || net.NetworkConfig?.NetworkTransport == null)
            {
                UnregisterRttHandlers();
                m_Text = null;
                return;
            }

            bool isEos = net.NetworkConfig.NetworkTransport is EosP2PTransport;
            if (isEos) EnsureRttHandlers(net);

            if (!TryGetRtt(net, isEos, out ulong rtt))
            {
                m_Text = net.IsHost ? "Ping: -- (chờ người chơi)" : "Ping: --";
                m_Color = Color.white;
                return;
            }

            string tag = isEos ? " (EOS P2P)" : "";
            m_Text = $"Ping: {rtt} ms{tag}";
            m_Color = rtt < 80 ? new Color(0.45f, 1f, 0.45f)
                    : rtt < 150 ? new Color(1f, 0.85f, 0.3f)
                    : new Color(1f, 0.4f, 0.4f);
        }

        private bool TryGetRtt(NetworkManager net, bool useAppProbe, out ulong rtt)
        {
            rtt = 0;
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

                if (useAppProbe)
                {
                    SendRttProbe(net, targetId);
                    if (Time.realtimeSinceStartupAsDouble - m_LastPongTime <= 5.0)
                    {
                        rtt = m_AppRttMs;
                        return true;
                    }
                    return false;
                }

                rtt = transport.GetCurrentRtt(targetId);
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
