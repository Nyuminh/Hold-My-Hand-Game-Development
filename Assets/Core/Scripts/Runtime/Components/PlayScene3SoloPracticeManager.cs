using System.Collections;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using Unity.Netcode;
using Cursor = UnityEngine.Cursor;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Chế độ Phòng Luyện / Solo Test dành riêng cho PlayScene3:
    /// - Khi mở trực tiếp PlayScene3 và bấm Play (không qua Lobby / không có mã phòng / không có người chơi 2):
    ///   + Tự động khởi chạy Host cục bộ trên cổng UDP trống để toàn bộ NetworkVariable & RPC hoạt động chuẩn như bản Multiplayer.
    ///   + Tự động spawn cả 2 nhân vật: Ba (Dad) và Con (Child).
    ///   + Nhấn [T]: Đổi điều khiển giữa Ba <-> Con mà GIỮ NGUYÊN vị trí đứng của cả 2 (test thoải mái mọi cơ chế 2 người: bệ dẫm, đè đối trọng, leo cột buồm, cầu rút, cổng thành, khinh khí cầu...).
    ///   + Nhấn [G]: Gọi đồng đội dịch chuyển tới đứng cạnh mình (tiện sau khi qua cầu / trượt zipline).
    /// - Khi vào PlayScene3 từ Lobby có phòng 2 người (hoặc có Client thứ 2 kết nối):
    ///   + Tự động tắt hoàn toàn, KHÔNG can thiệp vào luồng đồng bộ Netcode 2 người.
    /// </summary>
    public class PlayScene3SoloPracticeManager : MonoBehaviour
    {
        public static PlayScene3SoloPracticeManager Instance { get; private set; }

        public bool IsSoloPracticeActive { get; private set; }

        private RoleBasedSpawner m_Spawner;
        private GameObject m_CompanionInstance;
        private bool m_IsSwitching;
        private bool m_Initialized;

        private GUIStyle m_BoxStyle;
        private GUIStyle m_TitleStyle;
        private GUIStyle m_TextStyle;
        private Texture2D m_BgTex;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            StartCoroutine(InitSoloPracticeRoutine());
        }

        private void OnDestroy()
        {
            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
            }
            CleanupCompanion();
            if (m_BgTex != null) Destroy(m_BgTex);
            if (Instance == this) Instance = null;
        }

        private IEnumerator InitSoloPracticeRoutine()
        {
            yield return null;

            // Kiểm tra chặt chẽ: nếu đang là phiên chơi 2 người từ Lobby / Relay thì KHÔNG bật Solo Practice
            if (IsRealMultiplayerSession())
            {
                IsSoloPracticeActive = false;
                Debug.Log("[PlayScene3SoloPractice] Phát hiện phiên chơi Multiplayer 2 người. Tắt chế độ Solo Test để giữ nguyên đồng bộ Netcode!");
                enabled = false;
                yield break;
            }

            // Chưa có mạng chạy -> Khởi động Host cục bộ trên cổng UDP trống (giống TutorialManager)
            if (NetworkManager.Singleton != null)
            {
                if (!NetworkManager.Singleton.IsListening)
                {
                    RoleBasedSpawner.ClearSpawnedClients();

                    bool hostStarted = false;
                    var utp = NetworkManager.Singleton.NetworkConfig.NetworkTransport as Unity.Netcode.Transports.UTP.UnityTransport;

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        ushort port = 0;
                        if (utp != null)
                        {
                            if (!TryGetSoloPort(out port)) yield break;
                            utp.SetConnectionData("127.0.0.1", port, "127.0.0.1");
                        }

                        if (NetworkManager.Singleton.StartHost())
                        {
                            hostStarted = true;
                            Debug.Log($"<color=cyan>[PlayScene3SoloPractice] Khởi động Host Solo Test cục bộ thành công (port {port})!</color>");
                            break;
                        }

                        if (NetworkManager.Singleton.IsListening)
                        {
                            NetworkManager.Singleton.Shutdown();
                        }
                        while (NetworkManager.Singleton.ShutdownInProgress) yield return null;
                        yield return null;
                    }

                    if (!hostStarted)
                    {
                        Debug.LogError("[PlayScene3SoloPractice] Không thể khởi động Host cục bộ!");
                        yield break;
                    }
                }
            }
            else
            {
                Debug.LogWarning("[PlayScene3SoloPractice] Không tìm thấy NetworkManager trong PlayScene3.");
                yield break;
            }

            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;

            yield return new WaitForSecondsRealtime(0.25f);

            // Kiểm tra lại lần nữa đề phòng Client 2 vừa kịp kết nối
            if (IsRealMultiplayerSession())
            {
                IsSoloPracticeActive = false;
                enabled = false;
                yield break;
            }

            m_Spawner = RoleBasedSpawner.Instance != null ? RoleBasedSpawner.Instance : FindAnyObjectByType<RoleBasedSpawner>();
            if (m_Spawner != null && NetworkManager.Singleton.IsServer)
            {
                var localClient = NetworkManager.Singleton.LocalClient;
                if (localClient == null || localClient.PlayerObject == null)
                {
                    m_Spawner.SpawnForClient(NetworkManager.Singleton.LocalClientId);
                }
            }

            float deadline = Time.realtimeSinceStartup + 15f;
            while (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClient?.PlayerObject == null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            var localPlayer = NetworkManager.Singleton?.LocalClient?.PlayerObject;
            if (localPlayer == null)
            {
                Debug.LogWarning("[PlayScene3SoloPractice] PlayerObject chưa sẵn sàng.");
                yield break;
            }

            // Spawn Bạn Đồng Hành (vai còn lại) đứng cạnh ngay lúc bắt đầu
            Vector3 startCompPos = localPlayer.transform.position + localPlayer.transform.rotation * (Vector3.right * 1.8f);
            SpawnCompanionAt(!Lobby3DManager.AmIDad, startCompPos, localPlayer.transform.rotation);

            // Bỏ qua phòng chờ WaitRoom & mở khóa hoàn toàn di chuyển/input cho chế độ Solo Test
            UnlockLocalPlayerForSolo(localPlayer.gameObject);

            IsSoloPracticeActive = true;
            m_Initialized = true;
            Debug.Log("<color=green>[PlayScene3SoloPractice] 🧪 Đã bật chế độ Solo Test! Nhấn [T] để đổi vai Ba <-> Con (giữ nguyên vị trí), nhấn [G] để gọi đồng đội lại gần.</color>");
        }

        private void Update()
        {
            if (!m_Initialized || !IsSoloPracticeActive || m_IsSwitching) return;

            // Nếu đột ngột có người chơi thứ 2 kết nối -> tắt ngay Solo Test
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.ConnectedClients.Count > 1)
            {
                DisableSoloModeForMultiplayer();
                return;
            }

            // Nếu WaitRoomManager vẫn đang bật chờ 2/2 -> tự động bỏ qua để người chơi di chuyển ngay
            var waitRoom = FindAnyObjectByType<WaitRoomManager>();
            if (waitRoom != null && waitRoom.IsWaiting)
            {
                waitRoom.ResumeGameplay();
                var lp = NetworkManager.Singleton?.LocalClient?.PlayerObject;
                if (lp != null) UnlockLocalPlayerForSolo(lp.gameObject);
            }

            if (PlayScene3IntroCutscene.IsPlaying) return;

            if (WasSwitchRolePressed())
            {
                StartCoroutine(SwitchRoleKeepPositionsRoutine());
            }
            else if (WasSummonPartnerPressed())
            {
                SummonCompanionNearPlayer();
            }
        }

        private bool IsRealMultiplayerSession()
        {
            if (!string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyId) ||
                !string.IsNullOrEmpty(LobbySessionContext.CurrentLobbyCode))
            {
                return true;
            }

            if (FindAnyObjectByType<AutoSessionStarter>() != null)
            {
                return true;
            }

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                if (!NetworkManager.Singleton.IsServer || NetworkManager.Singleton.ConnectedClients.Count > 1)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnClientConnected(ulong clientId)
        {
            if (NetworkManager.Singleton != null && clientId != NetworkManager.Singleton.LocalClientId)
            {
                Debug.Log($"[PlayScene3SoloPractice] 🎮 Người chơi thật thứ 2 (Client {clientId}) đã vào phòng! Tự động tắt Solo Test & dọn dẹp Dummy.");
                DisableSoloModeForMultiplayer();
            }
        }

        private void DisableSoloModeForMultiplayer()
        {
            IsSoloPracticeActive = false;
            CleanupCompanion();
            enabled = false;
        }

        /// <summary>
        /// Đổi vai điều khiển giữa Ba <-> Con mà GIỮ NGUYÊN vị trí đứng của cả 2 nhân vật
        /// để test được mọi cơ chế cần 2 người đứng ở 2 chỗ khác nhau.
        /// </summary>
        private IEnumerator SwitchRoleKeepPositionsRoutine()
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) yield break;
            var currentPlayerObj = NetworkManager.Singleton.LocalClient?.PlayerObject;
            if (currentPlayerObj == null) yield break;

            m_IsSwitching = true;
            UISoundManager.PlaySwapRole();

            if (m_Spawner == null)
            {
                m_Spawner = RoleBasedSpawner.Instance != null ? RoleBasedSpawner.Instance : FindAnyObjectByType<RoleBasedSpawner>();
            }

            bool oldIsDad = Lobby3DManager.AmIDad;
            bool newIsDad = !oldIsDad;

            // 1. Lưu chính xác vị trí hiện tại của nhân vật đang điều khiển & bạn đồng hành
            Vector3 oldPlayerPos = currentPlayerObj.transform.position;
            Quaternion oldPlayerRot = currentPlayerObj.transform.rotation;

            Vector3 targetNewPlayerPos = m_CompanionInstance != null
                ? m_CompanionInstance.transform.position
                : oldPlayerPos + oldPlayerRot * (Vector3.right * 1.5f);
            Quaternion targetNewPlayerRot = m_CompanionInstance != null
                ? m_CompanionInstance.transform.rotation
                : oldPlayerRot;

            // 2. Xóa companion cũ trước khi respawn player mới vào đúng chỗ companion cũ
            CleanupCompanion();

            // 3. Đặt tạm player cũ sang vị trí companion cũ để RespawnForClient spawn đúng tại vị trí đó
            TeleportObject(currentPlayerObj.gameObject, targetNewPlayerPos, targetNewPlayerRot);

            if (m_Spawner != null)
            {
                m_Spawner.RespawnForClient(NetworkManager.Singleton.LocalClientId, newIsDad);
            }
            else
            {
                Lobby3DManager.AmIDad = newIsDad;
            }

            // Đợi 1 frame để PlayerObject mới hoàn tất spawn & kích hoạt camera
            yield return null;

            var newPlayerObj = NetworkManager.Singleton.LocalClient?.PlayerObject;
            if (newPlayerObj != null)
            {
                TeleportObject(newPlayerObj.gameObject, targetNewPlayerPos, targetNewPlayerRot);
                UnlockLocalPlayerForSolo(newPlayerObj.gameObject);
                var playerCam = newPlayerObj.GetComponent<CoreCameraController>();
                if (playerCam != null)
                {
                    playerCam.SwitchCameraMode("FreeLook");
                }
            }

            // 4. Spawn lại nhân vật cũ làm Companion đứng nguyên tại vị trí cũ (ví dụ đang đứng trên bệ dẫm / bệ đối trọng)
            SpawnCompanionAt(oldIsDad, oldPlayerPos, oldPlayerRot);

            yield return new WaitForSecondsRealtime(0.2f);
            m_IsSwitching = false;
        }

        /// <summary>
        /// Gọi bạn đồng hành dịch chuyển tới ngay cạnh nhân vật đang điều khiển.
        /// </summary>
        private void SummonCompanionNearPlayer()
        {
            var localPlayer = NetworkManager.Singleton?.LocalClient?.PlayerObject;
            if (localPlayer == null) return;

            Vector3 targetPos = localPlayer.transform.position + localPlayer.transform.rotation * (Vector3.right * 1.8f) + Vector3.up * 0.15f;
            Quaternion targetRot = localPlayer.transform.rotation;

            if (m_CompanionInstance == null)
            {
                SpawnCompanionAt(!Lobby3DManager.AmIDad, targetPos, targetRot);
            }
            else
            {
                TeleportObject(m_CompanionInstance, targetPos, targetRot);
            }

            UISoundManager.PlayConfirm();
            Debug.Log("[PlayScene3SoloPractice] 📣 Đã gọi đồng đội tới đứng cạnh bạn!");
        }

        private void SpawnCompanionAt(bool companionIsDad, Vector3 pos, Quaternion rot)
        {
            if (m_Spawner == null || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
            if (NetworkManager.Singleton.ConnectedClients.Count > 1) return;

            CleanupCompanion();

            GameObject companionPrefab = m_Spawner.ResolvePrefab(companionIsDad);
            if (companionPrefab == null) return;

            m_CompanionInstance = Instantiate(companionPrefab, pos, rot);
            m_CompanionInstance.name = companionIsDad ? "Dad_Companion_Dummy" : "Child_Companion_Dummy";

            CharacterStatsService.ApplyStatsToCharacter(m_CompanionInstance, companionIsDad);

            if (m_CompanionInstance.TryGetComponent<CoreCameraController>(out var dummyCam))
            {
                dummyCam.enabled = false;
            }
            if (m_CompanionInstance.TryGetComponent<AudioListener>(out var dummyListener))
            {
                dummyListener.enabled = false;
            }
            if (m_CompanionInstance.TryGetComponent<CoreHUD>(out var dummyHud))
            {
                dummyHud.enabled = false;
            }

            var dummy = m_CompanionInstance.GetComponent<SoloCompanionDummy>() ?? m_CompanionInstance.AddComponent<SoloCompanionDummy>();
            dummy.DisconnectInputs();

            if (m_CompanionInstance.GetComponent<CoopHoldHandAbility>() == null)
            {
                m_CompanionInstance.AddComponent<CoopHoldHandAbility>();
            }
            var boostAbility = m_CompanionInstance.GetComponent<CoopBoostThrowAbility>() ?? m_CompanionInstance.AddComponent<CoopBoostThrowAbility>();
            boostAbility.SetRole(companionIsDad);

            var netObj = m_CompanionInstance.GetComponent<NetworkObject>();
            if (netObj != null && !netObj.IsSpawned)
            {
                netObj.Spawn(true);
            }

            dummy.DisconnectInputs();
            TeleportObject(m_CompanionInstance, pos, rot);
        }

        private void CleanupCompanion()
        {
            if (m_CompanionInstance != null)
            {
                var netObj = m_CompanionInstance.GetComponent<NetworkObject>();
                if (netObj != null && netObj.IsSpawned)
                {
                    netObj.Despawn(true);
                }
                else
                {
                    Destroy(m_CompanionInstance);
                }
                m_CompanionInstance = null;
            }
        }

        private static void UnlockLocalPlayerForSolo(GameObject playerGo)
        {
            var waitRoom = FindAnyObjectByType<WaitRoomManager>();
            if (waitRoom != null)
            {
                waitRoom.ResumeGameplay();
            }

            if (playerGo != null)
            {
                if (playerGo.TryGetComponent<CoreMovement>(out var movement))
                {
                    movement.enabled = true;
                    movement.IsMovementEnabled = true;
                }
                if (playerGo.TryGetComponent<CoreInputHandler>(out var inputHandler))
                {
                    inputHandler.enabled = true;
                }
                if (playerGo.TryGetComponent<CorePlayerManager>(out var playerMgr))
                {
                    playerMgr.enabled = true;
                    playerMgr.SetMovementInputEnabled(true);
                }
                if (playerGo.TryGetComponent<CoreCameraController>(out var cam))
                {
                    cam.enabled = true;
                }
                var playerInput = playerGo.GetComponent("PlayerInput") as MonoBehaviour;
                if (playerInput != null)
                {
                    playerInput.enabled = true;
                }
            }

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private static void TeleportObject(GameObject target, Vector3 pos, Quaternion rot)
        {
            if (target == null) return;
            var cc = target.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            target.transform.SetPositionAndRotation(pos, rot);
            if (cc != null) cc.enabled = true;
        }

        private static bool TryGetSoloPort(out ushort port)
        {
            port = 0;
            try
            {
                using (var probe = new UdpClient(AddressFamily.InterNetwork))
                {
                    probe.ExclusiveAddressUse = true;
                    probe.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                    port = (ushort)((IPEndPoint)probe.Client.LocalEndPoint).Port;
                }
                return true;
            }
            catch (SocketException ex)
            {
                Debug.LogError($"[PlayScene3SoloPractice] Không thể chọn cổng UDP cho Solo Test: {ex.Message}");
                return false;
            }
        }

        private static bool WasSwitchRolePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.T);
#endif
        }

        private static bool WasSummonPartnerPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.G);
#endif
        }

        private void OnGUI()
        {
            if (!IsSoloPracticeActive || PlayScene3IntroCutscene.IsPlaying) return;

            if (m_BoxStyle == null)
            {
                m_BgTex = new Texture2D(1, 1);
                m_BgTex.SetPixel(0, 0, new Color(0.06f, 0.09f, 0.14f, 0.82f));
                m_BgTex.Apply();

                m_BoxStyle = new GUIStyle(GUI.skin.box);
                m_BoxStyle.normal.background = m_BgTex;

                m_TitleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.4f, 0.95f, 1f) }
                };

                m_TextStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    normal = { textColor = Color.white }
                };
            }

            Rect panelRect = new Rect(14f, 14f, 300f, 88f);
            GUI.Box(panelRect, GUIContent.none, m_BoxStyle);

            bool isDad = Lobby3DManager.AmIDad;
            string roleText = isDad ? "Đang điều khiển: 🧔 BA (DAD)" : "Đang điều khiển: 👶 CON (CHILD)";

            GUI.Label(new Rect(24f, 20f, 280f, 20f), "🧪 PHÒNG LUYỆN / SOLO TEST (PLAYSCENE 3)", m_TitleStyle);
            GUI.Label(new Rect(24f, 40f, 280f, 20f), roleText, m_TextStyle);
            GUI.Label(new Rect(24f, 60f, 280f, 20f), "[T] Đổi vai Ba ↔ Con (giữ vị trí) | [G] Gọi đồng đội", m_TextStyle);
        }
    }
}
