using System;
using System.Buffers;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Netcode;
using Unity.Collections;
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
        [Range(0.005f, 0.2f)] [SerializeField] private float voiceThreshold = 0.025f;
        [Range(0f, 1f)] [SerializeField] private float playbackVolume = 1f;

        private string m_LobbyId;
        private bool m_HandlerRegistered;
        private NetworkManager m_RegisteredNetworkManager;
        private readonly object m_JitterLock = new object();
        private readonly float[] m_Jitter = new float[JitterCapacity];
        private readonly float[] m_Capture = new float[SamplesPerFrame];
        private VoiceDSPProcessor m_Dsp;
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

        public static VoiceChatManager Instance => s_Instance;
        public bool IsConnected => !string.IsNullOrEmpty(m_LobbyId) && NetworkManager.Singleton != null &&
                                   NetworkManager.Singleton.IsListening &&
                                   (NetworkManager.Singleton.IsConnectedClient || NetworkManager.Singleton.IsHost);
        public bool IsMuted => muted;
        public bool PushToTalk { get => pushToTalk; set => pushToTalk = value; }
        public float VoiceThreshold { get => voiceThreshold; set => voiceThreshold = Mathf.Clamp(value, 0.005f, 0.2f); }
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
            m_Dsp = new VoiceDSPProcessor(SampleRate);
            m_Playback = gameObject.AddComponent<AudioSource>();
            m_Playback.spatialBlend = 0f;
            m_Playback.loop = true;
            m_Playback.volume = playbackVolume;
            m_Playback.clip = AudioClip.Create("RemoteVoice", SampleRate, 1, SampleRate, true, OnAudioRead);
            m_Playback.Play();
        }

        public Task JoinLobbyAsync(string lobbyId, string lobbyCode)
        {
            if (string.IsNullOrEmpty(lobbyId)) return Task.CompletedTask;
            if (m_LobbyId == lobbyId) return Task.CompletedTask;
            LeaveLobby();
            m_LobbyId = lobbyId;
            RefreshNetworkHandler();
            return Task.CompletedTask;
        }

        public void LeaveLobby()
        {
            m_LobbyId = null;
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
                StartMicrophone();
                if (m_MicrophoneClip == null) muted = true;
            }
        }

        public bool SuppressPushToTalk { get; set; }

        private void RefreshNetworkHandler()
        {
            var network = NetworkManager.Singleton;
            if (network == m_RegisteredNetworkManager && m_HandlerRegistered) return;
            UnregisterNetworkHandler();
            if (network == null || !network.IsListening || string.IsNullOrEmpty(m_LobbyId)) return;
            network.CustomMessagingManager.RegisterNamedMessageHandler(VoiceMessageName, OnVoiceMessage);
            m_RegisteredNetworkManager = network;
            m_HandlerRegistered = true;
            m_HasReceivedSequence = false;
        }

        private void UnregisterNetworkHandler()
        {
            if (m_HandlerRegistered && m_RegisteredNetworkManager != null && m_RegisteredNetworkManager.CustomMessagingManager != null)
                m_RegisteredNetworkManager.CustomMessagingManager.UnregisterNamedMessageHandler(VoiceMessageName);
            m_HandlerRegistered = false;
            m_RegisteredNetworkManager = null;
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
            var network = NetworkManager.Singleton;
            if (network == null || !network.IsListening || !m_HandlerRegistered || network != m_RegisteredNetworkManager) return;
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
            if (m_HasReceivedSequence && unchecked((int)(sequence - m_LastReceivedSequence)) <= 0) return;
            m_LastReceivedSequence = sequence;
            m_HasReceivedSequence = true;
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
            if (muted || !IsConnected || !m_HandlerRegistered || m_MicrophoneClip == null) { m_LocalSpeaking = false; return; }
            if (!Microphone.IsRecording(null)) { StopMicrophone(); return; }
            int position = Microphone.GetPosition(null);
            if (position < 0) { StopMicrophone(); return; }
            int available = (position - m_LastMicrophonePosition + m_MicrophoneClip.samples) % m_MicrophoneClip.samples;
            int processed = 0;
            while (available >= SamplesPerFrame && processed++ < 8)
            {
                m_MicrophoneClip.GetData(m_Capture, m_LastMicrophonePosition);
                m_LastMicrophonePosition = (m_LastMicrophonePosition + SamplesPerFrame) % m_MicrophoneClip.samples;
                available -= SamplesPerFrame;
                float squareSum = 0f;
                for (int i = 0; i < SamplesPerFrame; i++) squareSum += m_Capture[i] * m_Capture[i];
                bool talking = pushToTalk ? IsPushToTalkPressed() : squareSum / SamplesPerFrame >= voiceThreshold * voiceThreshold;
                m_LocalSpeaking = talking;
                if (!talking) continue;
                m_Dsp.SetRole(Lobby3DManager.AmIDad);
                m_Dsp.Process(m_Capture, SamplesPerFrame);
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
            if (Microphone.devices.Length == 0) { Debug.LogWarning("[VoiceChat] No microphone found."); return; }
            m_MicrophoneClip = Microphone.Start(null, true, 1, SampleRate);
            if (m_MicrophoneClip == null) { Debug.LogWarning("[VoiceChat] Microphone could not start."); return; }
            m_LastMicrophonePosition = 0;
            m_Dsp.Reset();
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
            s_Instance = null;
        }
    }
}
