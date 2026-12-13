using System;
using System.Buffers;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Netcode;
using Unity.Collections;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
#if UNITY_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>Persistent voice connection for the active Unity Lobby.</summary>
    public sealed class VoiceChatManager : MonoBehaviour
    {
        private const int SampleRate = 16000;
        private const int SamplesPerFrame = 320;
        private const int FrameBytes = 4 + SamplesPerFrame * 2;
        private const int JitterCapacity = 8192;
        private static VoiceChatManager s_Instance;

        private const string VoiceMessageName = "HMH_VoiceFrame";
        [SerializeField] private bool muted = true;
        [SerializeField] private bool pushToTalk = true;
        // Minimum mic loudness (RMS) that counts as speech in auto mode. Normal speech is ~0.01-0.06 RMS,
        // so the usable range is small and logarithmic: the UI edits it through Sensitivity instead.
        [Range(MinThreshold, MaxThreshold)] [SerializeField] private float voiceThreshold = 0.012f;
        [Tooltip("Giữ mic mở thêm bao lâu (giây) sau khi giọng nhỏ xuống, để không cắt cụt giữa các từ.")]
        [SerializeField] private float voiceHangover = 0.35f;
        private const float MinThreshold = 0.002f;
        private const float MaxThreshold = 0.1f;
        private float m_VoiceHoldUntil;
        [Range(0f, 1f)] [SerializeField] private float playbackVolume = 1f;

        private string m_LobbyId;
        private bool m_HandlerRegistered;
        private NetworkManager m_RegisteredNetworkManager;
        private CustomMessagingManager m_RegisteredMessaging;
        private readonly object m_JitterLock = new object();
        private readonly float[] m_Jitter = new float[JitterCapacity];
        private readonly float[] m_Capture = new float[SamplesPerFrame];
        private AudioClip m_MicrophoneClip;
        private AudioSource m_Playback;
        private int m_LastMicrophonePosition;
        private int m_JitterRead;
        private int m_JitterWrite;
        private int m_JitterCount;
        private uint m_NextSequence;
        private uint m_LastReceivedSequence;
        private bool m_HasReceivedSequence;
        private bool m_Primed;
        private bool m_LocalSpeaking;
        private float m_RemoteSpeakingUntil;

        private const string RelayLobbyKey = "voiceRelay";
        private readonly VoiceRelayChannel m_Relay = new VoiceRelayChannel();
        private readonly byte[] m_RelayReceive = new byte[FrameBytes];
        private bool m_IsLobbyHost;
        private float m_NextMicRetry;
        private int m_MicFailures;
        private float m_NextDiagLog;
        private float m_DiagMicLevel;
        private int m_DiagSent;
        private int m_DiagReceived;

        /// <summary>Why the microphone is unavailable (null when fine). Shown by the Lobby UI.</summary>
        public string MicError { get; private set; }

        public static VoiceChatManager Instance => s_Instance;
        /// <summary>In-game Netcode session is up and our voice handler is registered on it.</summary>
        private bool NetcodeReady => !string.IsNullOrEmpty(m_LobbyId) && NetworkManager.Singleton != null &&
                                     NetworkManager.Singleton.IsListening && m_HandlerRegistered &&
                                     (NetworkManager.Singleton.IsConnectedClient || NetworkManager.Singleton.IsHost);
        /// <summary>Voice can be sent: Netcode in game, or the lobby Relay voice channel.</summary>
        public bool IsConnected => NetcodeReady || (!string.IsNullOrEmpty(m_LobbyId) && m_Relay.IsReady);
        public bool IsMuted => muted;
        public bool PushToTalk { get => pushToTalk; set => pushToTalk = value; }
        public float VoiceThreshold { get => voiceThreshold; set => voiceThreshold = Mathf.Clamp(value, MinThreshold, MaxThreshold); }
        /// <summary>
        /// Mic sensitivity 0..1 for the UI: 1 = picks up quiet speech, 0 = only loud speech.
        /// Mapped logarithmically so every part of the slider changes something audible.
        /// </summary>
        public float Sensitivity
        {
            get => Mathf.Clamp01(Mathf.Log(voiceThreshold / MaxThreshold) / Mathf.Log(MinThreshold / MaxThreshold));
            set => VoiceThreshold = MaxThreshold * Mathf.Pow(MinThreshold / MaxThreshold, Mathf.Clamp01(value));
        }
        public float PlaybackVolume { get => playbackVolume; set { playbackVolume = Mathf.Clamp01(value); if (m_Playback != null) m_Playback.volume = playbackVolume; } }
        public bool IsLocalSpeaking => m_LocalSpeaking;
        public bool IsRemoteSpeaking => Time.unscaledTime < m_RemoteSpeakingUntil;

        public static VoiceChatManager EnsureInstance()
        {
            if (s_Instance != null) return s_Instance;
            var gameObject = new GameObject("VoiceChatManager");
            DontDestroyOnLoad(gameObject);
            return gameObject.AddComponent<VoiceChatManager>();
        }

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this) { Destroy(gameObject); return; }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);
            m_Playback = gameObject.AddComponent<AudioSource>();
            m_Playback.spatialBlend = 0f;
            m_Playback.loop = true;
            m_Playback.volume = playbackVolume;
            m_Playback.clip = AudioClip.Create("RemoteVoice", SampleRate, 1, SampleRate, true, OnAudioRead);
            m_Playback.Play();
            m_Relay.HostJoinCodeChanged += PublishRelayCode;
        }

        public Task JoinLobbyAsync(string lobbyId, string lobbyCode, bool isHost = false)
        {
            if (string.IsNullOrEmpty(lobbyId)) return Task.CompletedTask;
            if (m_LobbyId == lobbyId && m_IsLobbyHost == isHost) return Task.CompletedTask;
            LeaveLobby();
            m_LobbyId = lobbyId;
            m_IsLobbyHost = isHost;
            if (isHost) m_Relay.StartHost();
            else m_Relay.StartClient();
            RefreshNetworkHandler();
            return Task.CompletedTask;
        }

        /// <summary>Client: feed the host's voice Relay join code read from lobby data.</summary>
        public void ApplyLobbyData(System.Collections.Generic.IDictionary<string, DataObject> data)
        {
            if (m_IsLobbyHost || data == null) return;
            m_Relay.SetJoinCode(data.TryGetValue(RelayLobbyKey, out var code) ? code.Value : null);
        }

        private async void PublishRelayCode(string code)
        {
            string lobbyId = m_LobbyId;
            if (!m_IsLobbyHost || string.IsNullOrEmpty(lobbyId)) return;
            try
            {
                var options = new UpdateLobbyOptions
                {
                    Data = new System.Collections.Generic.Dictionary<string, DataObject>
                    {
                        { RelayLobbyKey, new DataObject(DataObject.VisibilityOptions.Member, code) }
                    }
                };
                await LobbyService.Instance.UpdateLobbyAsync(lobbyId, options);
            }
            catch (Exception ex) { Debug.LogWarning($"[VoiceChat] Could not publish voice relay code: {ex.Message}"); }
        }

        public void LeaveLobby()
        {
            m_LobbyId = null;
            m_IsLobbyHost = false;
            m_Relay.Stop();
            UnregisterNetworkHandler();
            m_LocalSpeaking = false;
            m_RemoteSpeakingUntil = 0f;
            m_HasReceivedSequence = false;
            m_NextSequence = 0;
            StopMicrophone();
            lock (m_JitterLock) { m_JitterRead = m_JitterWrite = m_JitterCount = 0; m_Primed = false; }
        }

        public void SetMuted(bool value)
        {
            muted = value;
            if (muted) StopMicrophone();
            else
            {
                m_MicFailures = 0;
                MicError = null;
                StartMicrophone();
                if (m_MicrophoneClip == null) muted = true;
            }
        }

        public bool SuppressPushToTalk { get; set; }

        private void RefreshNetworkHandler()
        {
            var network = NetworkManager.Singleton;
            bool listening = network != null && network.IsListening && network.CustomMessagingManager != null;
            // NGO recreates CustomMessagingManager on every StartHost/StartClient, so a
            // Shutdown + restart (AutoSessionStarter does this) silently drops our handler.
            if (m_HandlerRegistered && listening && network == m_RegisteredNetworkManager &&
                network.CustomMessagingManager == m_RegisteredMessaging) return;
            UnregisterNetworkHandler();
            if (!listening || string.IsNullOrEmpty(m_LobbyId)) return;
            network.CustomMessagingManager.RegisterNamedMessageHandler(VoiceMessageName, OnVoiceMessage);
            m_RegisteredNetworkManager = network;
            m_RegisteredMessaging = network.CustomMessagingManager;
            m_HandlerRegistered = true;
            m_HasReceivedSequence = false;
        }

        private void UnregisterNetworkHandler()
        {
            if (m_HandlerRegistered && m_RegisteredNetworkManager != null && m_RegisteredMessaging != null &&
                m_RegisteredNetworkManager.CustomMessagingManager == m_RegisteredMessaging)
                m_RegisteredMessaging.UnregisterNamedMessageHandler(VoiceMessageName);
            m_HandlerRegistered = false;
            m_RegisteredNetworkManager = null;
            m_RegisteredMessaging = null;
        }

        private void OnVoiceMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (reader.Length != FrameBytes) return;
            byte[] frame = ArrayPool<byte>.Shared.Rent(FrameBytes);
            try
            {
                var network = m_RegisteredNetworkManager;
                reader.ReadBytesSafe(ref frame, FrameBytes);
                if (senderClientId != network.LocalClientId) ReceiveAudioFrame(frame, FrameBytes);
                if (network != null && network.IsServer)
                {
                    foreach (ulong clientId in network.ConnectedClientsIds)
                        if (clientId != senderClientId && clientId != network.LocalClientId) SendFrameToClient(network, clientId, frame);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(frame); }
        }

        private static void SendFrameToClient(NetworkManager network, ulong clientId, byte[] frame)
        {
            using (var writer = new FastBufferWriter(FrameBytes, Allocator.Temp))
            {
                writer.WriteBytesSafe(frame, FrameBytes);
                network.CustomMessagingManager.SendNamedMessage(VoiceMessageName, clientId, writer, NetworkDelivery.Unreliable);
            }
        }

        private void SendFrame(byte[] frame)
        {
            m_DiagSent++;
            // Tách voice sang kênh Relay riêng để không làm nghẽn băng thông và tăng ping của Netcode gameplay.
            // Chỉ fallback sang CustomMessagingManager nếu kênh VoiceRelay chưa có peer kết nối.
            if (m_Relay.IsReady && m_Relay.HasPeer)
            {
                m_Relay.Send(frame, FrameBytes);
                return;
            }
            if (m_Relay.IsReady)
            {
                m_Relay.Send(frame, FrameBytes);
            }
            var network = NetworkManager.Singleton;
            if (!NetcodeReady || network != m_RegisteredNetworkManager) return;
            using (var writer = new FastBufferWriter(FrameBytes, Allocator.Temp))
            {
                writer.WriteBytesSafe(frame, FrameBytes);
                if (!network.IsServer)
                    network.CustomMessagingManager.SendNamedMessage(VoiceMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.Unreliable);
            }
            if (network.IsServer)
            {
                foreach (ulong clientId in network.ConnectedClientsIds)
                    if (clientId != network.LocalClientId) SendFrameToClient(network, clientId, frame);
            }
        }

        private void ReceiveAudioFrame(byte[] receive, int length)
        {
            if (length < 6 || (length - 4) % 2 != 0) return;
            uint sequence = (uint)(receive[0] | receive[1] << 8 | receive[2] << 16 | receive[3] << 24);
            int delta = unchecked((int)(sequence - m_LastReceivedSequence));
            // Drop late/duplicate frames, but accept a large backwards jump: the sender restarted its counter.
            if (m_HasReceivedSequence && delta <= 0 && delta > -500) return;
            m_LastReceivedSequence = sequence;
            m_HasReceivedSequence = true;
            m_DiagReceived++;
            float squareSum = 0f;
            lock (m_JitterLock)
            {
                for (int offset = 4; offset < length; offset += 2)
                {
                    short sample = (short)(receive[offset] | receive[offset + 1] << 8);
                    float pcm = sample / 32768f;
                    squareSum += pcm * pcm;
                    if (m_JitterCount == JitterCapacity) { m_JitterRead = (m_JitterRead + 1) % JitterCapacity; m_JitterCount--; }
                    m_Jitter[m_JitterWrite] = pcm;
                    m_JitterWrite = (m_JitterWrite + 1) % JitterCapacity;
                    m_JitterCount++;
                }
            }
            if (squareSum / ((length - 4) / 2) > 0.0001f) m_RemoteSpeakingUntil = Time.unscaledTime + 0.18f;
        }

        private void OnAudioRead(float[] data)
        {
            lock (m_JitterLock)
            {
                if (!m_Primed && m_JitterCount >= 960) m_Primed = true;
                for (int i = 0; i < data.Length; i++)
                {
                    if (m_Primed && m_JitterCount > 0)
                    {
                        data[i] = m_Jitter[m_JitterRead];
                        m_JitterRead = (m_JitterRead + 1) % JitterCapacity;
                        m_JitterCount--;
                    }
                    else { data[i] = 0f; m_Primed = false; }
                }
            }
        }

        private void Update()
        {
            RefreshNetworkHandler();
            m_Relay.Tick(ReceiveAudioFrame, m_RelayReceive);
            if (!muted && m_MicrophoneClip == null && Time.unscaledTime >= m_NextMicRetry) RetryMicrophone();
            LogDiagnostics();
            if (muted || !IsConnected || m_MicrophoneClip == null)
            {
                m_LocalSpeaking = false;
                // Skip audio captured while offline so we never flush a stale second of voice on connect.
                if (m_MicrophoneClip != null && Microphone.IsRecording(null))
                    m_LastMicrophonePosition = Mathf.Max(0, Microphone.GetPosition(null));
                return;
            }
            int position = Microphone.IsRecording(null) ? Microphone.GetPosition(null) : -1;
            if (position < 0)
            {
                // The device stopped (taken by another app/instance, unplugged, blocked).
                // Never leave the UI saying "MIC: BẬT" while nothing records: retry, then report.
                Debug.LogWarning("[VoiceChat] Microphone stopped recording. Restarting...");
                StopMicrophone();
                m_NextMicRetry = Time.unscaledTime + 1f;
                return;
            }
            int available = (position - m_LastMicrophonePosition + m_MicrophoneClip.samples) % m_MicrophoneClip.samples;
            int processed = 0;
            while (available >= SamplesPerFrame && processed++ < 8)
            {
                m_MicrophoneClip.GetData(m_Capture, m_LastMicrophonePosition);
                m_LastMicrophonePosition = (m_LastMicrophonePosition + SamplesPerFrame) % m_MicrophoneClip.samples;
                available -= SamplesPerFrame;
                float squareSum = 0f;
                for (int i = 0; i < SamplesPerFrame; i++) squareSum += m_Capture[i] * m_Capture[i];
                m_DiagMicLevel = Mathf.Max(m_DiagMicLevel, Mathf.Sqrt(squareSum / SamplesPerFrame));
                bool talking;
                if (pushToTalk) talking = IsPushToTalkPressed();
                else
                {
                    if (squareSum / SamplesPerFrame >= voiceThreshold * voiceThreshold)
                        m_VoiceHoldUntil = Time.unscaledTime + voiceHangover;
                    talking = Time.unscaledTime < m_VoiceHoldUntil;
                }
                m_LocalSpeaking = talking;
                if (!talking) continue;
                byte[] frame = ArrayPool<byte>.Shared.Rent(FrameBytes);
                uint sequence = m_NextSequence++;
                frame[0] = (byte)sequence; frame[1] = (byte)(sequence >> 8);
                frame[2] = (byte)(sequence >> 16); frame[3] = (byte)(sequence >> 24);
                for (int i = 0; i < SamplesPerFrame; i++)
                {
                    short value = (short)Mathf.RoundToInt(Mathf.Clamp(m_Capture[i], -1f, 1f) * 32767f);
                    frame[4 + i * 2] = (byte)value;
                    frame[5 + i * 2] = (byte)(value >> 8);
                }
                try { SendFrame(frame); }
                finally { ArrayPool<byte>.Shared.Return(frame); }
            }
        }

        private static bool IsPushToTalkPressed()
        {
#if UNITY_INPUT_SYSTEM
            return s_Instance != null && !s_Instance.SuppressPushToTalk && Keyboard.current?.vKey.isPressed == true;
#else
            return s_Instance != null && !s_Instance.SuppressPushToTalk && Input.GetKey(KeyCode.V);
#endif
        }

        private void StartMicrophone()
        {
            if (m_MicrophoneClip != null) return;
            if (Microphone.devices.Length == 0) { MicError = "Không tìm thấy micro."; Debug.LogWarning("[VoiceChat] No microphone found."); return; }
            m_MicrophoneClip = Microphone.Start(null, true, 1, SampleRate);
            if (m_MicrophoneClip == null) { MicError = "Không mở được micro."; Debug.LogWarning("[VoiceChat] Microphone could not start."); return; }
            Debug.Log($"[VoiceChat] Microphone started: '{Microphone.devices[0]}'.");
            MicError = null;
            m_MicFailures = 0;
            m_LastMicrophonePosition = 0;
        }

        private void RetryMicrophone()
        {
            StartMicrophone();
            if (m_MicrophoneClip != null) return;
            m_NextMicRetry = Time.unscaledTime + 2f;
            if (++m_MicFailures < 3) return;
            // Give up and show the real state instead of a fake "MIC: BẬT".
            muted = true;
            if (MicError == null) MicError = "Micro bị ứng dụng khác chiếm hoặc bị chặn quyền.";
            Debug.LogWarning("[VoiceChat] Microphone unavailable after retries: " + MicError);
        }

        /// <summary>Every 5 s while the mic is on: one log line to tell which leg of the voice path breaks.</summary>
        private void LogDiagnostics()
        {
            if (Time.unscaledTime < m_NextDiagLog) return;
            m_NextDiagLog = Time.unscaledTime + 5f;
            if (string.IsNullOrEmpty(m_LobbyId)) return;
            Debug.Log($"[VoiceChat] host={m_IsLobbyHost} muted={muted} mic={(m_MicrophoneClip != null ? "on" : "off")} " +
                      $"micLevel={m_DiagMicLevel:F4} ptt={pushToTalk} netcode={NetcodeReady} relayReady={m_Relay.IsReady} " +
                      $"relayPeer={m_Relay.HasPeer} sent={m_DiagSent} recv={m_DiagReceived}");
            if (!muted && m_MicrophoneClip != null && m_DiagSent > 0 && m_DiagMicLevel < 0.0005f)
                Debug.LogWarning("[VoiceChat] Micro chỉ thu được im lặng. Kiểm tra Windows Settings > Privacy > Microphone (cho phép ứng dụng desktop) và thiết bị micro mặc định.");
            m_DiagMicLevel = 0f;
            m_DiagSent = m_DiagReceived = 0;
        }

        private void StopMicrophone()
        {
            if (m_MicrophoneClip == null) return;
            Microphone.End(null);
            m_MicrophoneClip = null;
            m_LocalSpeaking = false;
        }

        private void OnDestroy()
        {
            if (s_Instance != this) return;
            LeaveLobby();
            m_Relay.HostJoinCodeChanged -= PublishRelayCode;
            m_Relay.Dispose();
            s_Instance = null;
        }
    }
}
