using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Lobby-time voice transport: a dedicated Unity Transport driver over UGS Relay (UDP/DTLS).
    /// It is independent from the gameplay NetworkManager, so voice works in the Lobby before the
    /// game session exists and survives the AutoSessionStarter shutdown/restart on scene change.
    /// The host allocates and publishes a join code; the client joins with that code.
    /// </summary>
    internal sealed class VoiceRelayChannel : IDisposable
    {
        private const string ConnectionType = "dtls";
        private const string PreferredRelayRegion = "asia-southeast1";
        private const float RetryDelay = 5f;
        // Relay drops a player after 10 s without traffic; UTP pings every 3 s but only while the driver is
        // updated. If Update stalled longer than this (Editor importing scripts, window in background,
        // breakpoint, pause...), the allocation is about to be / already is dead.
        private const float StallThreshold = 6f;
        private float m_LastTickRealtime;

        private NetworkDriver m_Driver;
        private readonly List<NetworkConnection> m_Peers = new List<NetworkConnection>();
        private bool m_Active;
        private bool m_IsHost;
        private bool m_Busy;
        private int m_Generation;
        private float m_NextAttempt;
        private string m_TargetCode;   // client: code published by the host
        private string m_JoinedCode;   // client: code the current driver joined

        public string HostJoinCode { get; private set; }
        public event Action<string> HostJoinCodeChanged;

        public bool IsReady
        {
            get
            {
                if (!m_Driver.IsCreated) return false;
                if (m_IsHost) return m_Driver.Listening;
                return HasPeer;
            }
        }

        public bool HasPeer
        {
            get
            {
                if (!m_Driver.IsCreated) return false;
                foreach (var peer in m_Peers)
                    if (m_Driver.GetConnectionState(peer) == NetworkConnection.State.Connected) return true;
                return false;
            }
        }

        public void StartHost()
        {
            Stop();
            m_Active = true;
            m_IsHost = true;
            m_NextAttempt = 0f;
        }

        public void StartClient()
        {
            Stop();
            m_Active = true;
            m_IsHost = false;
        }

        /// <summary>Client: the join code currently published in the lobby (null/empty = none yet).</summary>
        public void SetJoinCode(string code)
        {
            if (!m_Active || m_IsHost || code == m_TargetCode) return;
            m_TargetCode = code;
            // Host re-allocated: drop the stale connection and join the new code right away.
            if (m_JoinedCode != null && m_JoinedCode != code) DisposeDriver();
            m_NextAttempt = 0f;
        }

        public void Stop()
        {
            m_Active = false;
            m_Generation++;
            m_Busy = false;
            m_TargetCode = null;
            HostJoinCode = null;
            DisposeDriver();
        }

        public void Dispose() => Stop();

        public void Tick(Action<byte[], int> onFrame, byte[] scratch)
        {
            if (!m_Active) return;
            if (!m_Driver.IsCreated)
            {
                if (!m_Busy && Time.unscaledTime >= m_NextAttempt)
                {
                    if (m_IsHost) CreateHostAsync(m_Generation);
                    else if (!string.IsNullOrEmpty(m_TargetCode)) JoinAsync(m_TargetCode, m_Generation);
                }
                return;
            }

            // Recreate the channel BEFORE updating the driver: updating it would process Relay's
            // "player timed out due to inactivity" message, which Unity Transport logs as an Error from a
            // Burst job (cannot be filtered) and triggers the Console's Error Pause.
            float now = Time.realtimeSinceStartup;
            float gap = m_LastTickRealtime > 0f ? now - m_LastTickRealtime : 0f;
            m_LastTickRealtime = now;
            if (gap > StallThreshold)
            {
                Debug.LogWarning($"[VoiceRelay] Voice không được cập nhật {gap:0.0}s (Relay sẽ timeout). Đang kết nối lại voice...");
                DisposeDriver();
                m_NextAttempt = 0f;
                return;
            }

            m_Driver.ScheduleUpdate().Complete();
            if (m_Driver.GetRelayConnectionStatus() == RelayConnectionStatus.AllocationInvalid)
            {
                Debug.LogWarning("[VoiceRelay] Relay allocation expired. Reconnecting voice...");
                Fail();
                return;
            }

            if (m_IsHost)
            {
                for (int i = m_Peers.Count - 1; i >= 0; i--)
                    if (!m_Peers[i].IsCreated) m_Peers.RemoveAt(i);
                NetworkConnection incoming;
                while ((incoming = m_Driver.Accept()) != default) m_Peers.Add(incoming);
            }

            NetworkEvent.Type type;
            while ((type = m_Driver.PopEvent(out var connection, out var reader)) != NetworkEvent.Type.Empty)
            {
                if (type == NetworkEvent.Type.Data)
                {
                    int length = Mathf.Min(reader.Length, scratch.Length);
                    for (int i = 0; i < length; i++) scratch[i] = reader.ReadByte();
                    onFrame(scratch, length);
                }
                else if (type == NetworkEvent.Type.Disconnect)
                {
                    m_Peers.Remove(connection);
                    if (!m_IsHost) { Fail(); return; }
                }
            }
        }

        public void Send(byte[] frame, int length)
        {
            if (!m_Driver.IsCreated) return;
            foreach (var peer in m_Peers)
            {
                if (m_Driver.GetConnectionState(peer) != NetworkConnection.State.Connected) continue;
                if (m_Driver.BeginSend(NetworkPipeline.Null, peer, out var writer) != 0) continue;
                for (int i = 0; i < length; i++) writer.WriteByte(frame[i]);
                if (writer.HasFailedWrites) m_Driver.AbortSend(writer);
                else m_Driver.EndSend(writer);
            }
        }

        private async void CreateHostAsync(int generation)
        {
            m_Busy = true;
            try
            {
                Allocation allocation;
                try
                {
                    allocation = await RelayService.Instance.CreateAllocationAsync(1, PreferredRelayRegion);
                }
                catch (Exception regionEx)
                {
                    Debug.LogWarning($"[VoiceRelay] Region {PreferredRelayRegion} unavailable ({regionEx.Message}), falling back to auto QoS.");
                    allocation = await RelayService.Instance.CreateAllocationAsync(1);
                }
                string code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                if (generation != m_Generation) return;
                var data = allocation.ToRelayServerData(ConnectionType);
                m_Driver = CreateRelayDriver(ref data);
                if (m_Driver.Bind(NetworkEndpoint.AnyIpv4) != 0 || m_Driver.Listen() != 0)
                    throw new InvalidOperationException("Không bind/listen được Relay voice.");
                HostJoinCode = code;
                Debug.Log("[VoiceRelay] Host voice channel ready.");
                HostJoinCodeChanged?.Invoke(code);
            }
            catch (Exception ex)
            {
                if (generation == m_Generation) { Debug.LogWarning($"[VoiceRelay] Host allocation failed: {ex.Message}"); Fail(); }
            }
            finally { if (generation == m_Generation) m_Busy = false; }
        }

        private async void JoinAsync(string code, int generation)
        {
            m_Busy = true;
            try
            {
                var join = await RelayService.Instance.JoinAllocationAsync(code);
                if (generation != m_Generation || code != m_TargetCode) return;
                var data = join.ToRelayServerData(ConnectionType);
                m_Driver = CreateRelayDriver(ref data);
                if (m_Driver.Bind(NetworkEndpoint.AnyIpv4) != 0)
                    throw new InvalidOperationException("Không bind được Relay voice.");
                m_Peers.Add(m_Driver.Connect(data.Endpoint));
                m_JoinedCode = code;
                Debug.Log("[VoiceRelay] Client joining host voice channel.");
            }
            catch (Exception ex)
            {
                if (generation == m_Generation) { Debug.LogWarning($"[VoiceRelay] Join failed: {ex.Message}"); Fail(); }
            }
            finally { if (generation == m_Generation) m_Busy = false; }
        }

        /// <summary>
        /// Code này chạy sau <c>await</c> (ngoài phạm vi frame), nên không được dùng Allocator.Temp:
        /// bộ nhớ Temp cấp phát ở đây không được giải phóng và Unity báo "ALLOC_TEMP_TLS has unfreed allocations".
        /// Dùng Persistent và tự Dispose sau khi driver đã copy cấu hình.
        /// </summary>
        private static NetworkDriver CreateRelayDriver(ref RelayServerData data)
        {
            var settings = new NetworkSettings(Allocator.Persistent);
            try
            {
                settings.WithRelayParameters(ref data);
                return NetworkDriver.Create(settings);
            }
            finally
            {
                settings.Dispose();
            }
        }

        private void Fail()
        {
            DisposeDriver();
            m_NextAttempt = Time.unscaledTime + RetryDelay;
        }

        private void DisposeDriver()
        {
            m_Peers.Clear();
            m_JoinedCode = null;
            m_LastTickRealtime = 0f;
            if (m_Driver.IsCreated) m_Driver.Dispose();
            m_Driver = default;
        }
    }
}
