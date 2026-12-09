using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Điều khiển Chuỗi Cơ Chế Nhiệm Vụ Co-op "Tàu Hoa Tiêu Sao Bắc Đẩu & Ngọn Hải Đăng Mặt Trời" (Stage 3 Shipwreck):
    /// 1. Cốt truyện: Con tàu hoa tiêu huyền thoại của Người Đi Trước bị mắc cạn trong Vịnh Cove.
    ///    Lối lên Tháp Canh bị phong ấn bởi sương mù và viên ngọc cổ trên vách đá.
    /// 2. Giai đoạn 1 (Sự tin tưởng & Đối trọng buồm):
    ///    - Ba đứng ghì bệ đối trọng chân buồm để kéo căng thang dây.
    ///    - Con trèo lên Đài Quan Sát (Crow's Nest), thu thập Thấu Kính Mặt Trời và gạt chốt thả cầu nối 2 sàn tàu.
    /// 3. Giai đoạn 2 (Bệ gương quang học & Tia sáng mặt trời):
    ///    - Con mang thấu kính xuống sàn sau lắp vào Bệ Gương Quang Học (Solar Pedestal).
    ///    - Ba dùng sức xoay Bánh Lái Tàu điều chỉnh góc chùm tia sáng mặt trời quét qua vịnh biển.
    ///    - Khi tia sáng chiếu thẳng vào Viên Ngọc Phong Ấn trên vách đá Tháp Canh: Phong ấn vỡ tung, tháp bừng sáng!
    /// 4. Giai đoạn 3 (Mở rương kho báu & Hạ cầu ván sang Tháp Canh):
    ///    - Rương Thuyền Trưởng bật mở, giải phóng Chìa Khóa Cổ Thành (Castle Sun Key).
    ///    - Cầu ván từ đuôi tàu hạ phẳng nối thẳng sang thềm đá Tháp Canh, dãy đuốc vách đá thắp sáng chỉ đường.
    /// </summary>
    [SelectionBase]
    public class ShipwreckCoopController : NetworkBehaviour
    {
        private static ShipwreckCoopController instance;
        public static ShipwreckCoopController Instance => instance;

        #region Serialized Fields

        [Header("Phase 1: Bridge & Mast Climb")]
        [Tooltip("Cầu gỗ gập nối 2 sàn tàu")]
        [SerializeField] private Transform deckBridge;

        [Tooltip("Cần gạt / bệ đối trọng chân buồm")]
        [SerializeField] private Transform mastBaseLever;

        [Tooltip("Vị trí tương tác trên đài quan sát (Crow's Nest)")]
        [SerializeField] private Vector3 crowsNestInteractPos = new Vector3(42.68f, 16.82f, -55.08f);

        [Header("Phase 2: Steering Wheel & Solar Beacon")]
        [Tooltip("Bánh lái tàu cổ (Ship_SteeringWheel)")]
        [SerializeField] private Transform steeringWheel;

        [Tooltip("Bệ đài gương quang học hội tụ ánh sáng trên sàn sau")]
        [SerializeField] private Transform solarPedestal;

        [Tooltip("Thấu kính pha lê mặt trời")]
        [SerializeField] private Transform solarLens;

        [Tooltip("Rương kho báu thuyền trưởng (HMH_West_Chest)")]
        [SerializeField] private Transform treasureChest;

        [Tooltip("Nắp rương kho báu (HMH_West_ChestLid)")]
        [SerializeField] private Transform chestLid;

        [Tooltip("Vàng trong rương (HMH_West_ChestGold)")]
        [SerializeField] private Transform chestGold;

        [Tooltip("Chìa khóa vàng thuyền trưởng")]
        [SerializeField] private Transform captainKey;

        [Tooltip("Cầu thang đá cổ ẩn phía sau đuôi tàu")]
        [SerializeField] private Transform hiddenStaircase;

        [Header("Phase 3: Exit Gangplank")]
        [Tooltip("Cầu tàu dẫn xuống bến cảng (Cove_Gangplank_Ship)")]
        [SerializeField] private Transform exitGangplank;

        [Header("Quest State Progress")]
#pragma warning disable CS0414
        [SerializeField] private bool isMastUnlocked = false;
#pragma warning restore CS0414
        [SerializeField] private bool isBridgeLowered = false;
        [SerializeField] private bool hasSolarLens = false;
        [SerializeField] private bool isLensInstalled = false;
        [SerializeField] private float wheelTurnProgress = 0f;
        [SerializeField] private bool isWheelCompleted = false;
        [SerializeField] private bool isBeaconAligned = false;
        [SerializeField] private bool hasKey = false;
        [SerializeField] private bool isChestOpened = false;
        [SerializeField] private bool isGangplankLowered = false;

        private readonly NetworkVariable<bool> netIsBridgeLowered = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netHasSolarLens = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netIsLensInstalled = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<float> netWheelTurnProgress = new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netIsWheelCompleted = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netIsBeaconAligned = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netIsChestOpened = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<bool> netIsGangplankLowered = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        /// <summary>Cầu nối 2 sàn tàu đã hạ phẳng.</summary>
        public bool IsBridgeLowered => (IsSpawned ? netIsBridgeLowered.Value : isBridgeLowered);
        /// <summary>Con đã nhặt Thấu Kính Mặt Trời trên đài quan sát.</summary>
        public bool HasSolarLens => (IsSpawned ? netHasSolarLens.Value : hasSolarLens);
        /// <summary>Thấu kính đã được lắp vào bệ gương trên sàn sau.</summary>
        public bool IsLensInstalled => (IsSpawned ? netIsLensInstalled.Value : isLensInstalled);
        /// <summary>Tiến độ xoay bánh lái 0..1.</summary>
        public float WheelTurnProgress => (IsSpawned ? netWheelTurnProgress.Value : wheelTurnProgress);
        /// <summary>Cha đã xoay bánh lái đủ 100%.</summary>
        public bool IsWheelCompleted => (IsSpawned ? netIsWheelCompleted.Value : isWheelCompleted);
        /// <summary>Tia sáng mặt trời đã kích hoạt phong ấn Tháp Canh.</summary>
        public bool IsBeaconAligned => (IsSpawned ? netIsBeaconAligned.Value : isBeaconAligned);
        /// <summary>Rương kho báu thuyền trưởng đã mở → đã có Chìa khóa vàng.</summary>
        public bool IsChestOpened => (IsSpawned ? netIsChestOpened.Value : isChestOpened);
        /// <summary>Cầu tàu (gangplank) đã hạ xuống bến cảng chưa.</summary>
        public bool IsGangplankLowered => (IsSpawned ? netIsGangplankLowered.Value : isGangplankLowered);
        /// <summary>Đã nhận chìa khóa vàng của thuyền trưởng.</summary>
        public bool HasCaptainKey => hasKey;

        #endregion

        #region Private Fields

        private Camera mainCamera;
        private string currentPrompt = "";
        private float promptTimer = 0f;
        private Color promptColor = Color.yellow;

        private CharacterController[] cachedControllers;
        private float lastUpdateTime = 0f;

        private Vector3 ladderBottomPos = new Vector3(42.05f, 5.40f, -54.50f);
        private Vector3 mastPrismPedestalPos = new Vector3(44.15f, 16.32f, -56.20f);
        private Vector3 pedestalPos = new Vector3(49.89f, 7.96f, -55.82f);
        private Vector3 wheelPos = new Vector3(49.89f, 7.34f, -55.82f);
        private Vector3 chestPos = new Vector3(40.55f, 5.42f, -51.25f);
        private Vector3 cliffRunePos = new Vector3(19.30f, 14.25f, -73.40f);

        private bool isClimbing = false;
        private Vector3 hiddenStaircaseRaisedPos;
#pragma warning disable CS0414
        private bool hasRecordedStairsPos = false;
#pragma warning restore CS0414
        private Quaternion m_WheelInitialRot;
        private bool m_WheelInitRecorded;
        private float m_WheelTurnedTotal;
        private float m_PendingWheelRpcStep;
        private float m_NextWheelRpcTime;
        private ParticleSystem m_GoldSparkles;
        private Light m_GoldLight;

        [Header("Co-op Tuning (Stage 3 Redesign)")]
        [Tooltip("Bán kính Cha phải đứng giữ chân thang để Con leo được")]
        [SerializeField] private float dadAnchorRadius = 4.2f;
        [Tooltip("Bánh lái tự trôi ngược khi Cha thả tay (độ/giây)")]
        [SerializeField] private float wheelSlipback = 20f;
        private float m_AmbientT;

        // Visual Props Procedural
        private GameObject m_CounterweightPlateGo;
        private GameObject m_SolarLensPickupGo;
        private GameObject m_ChildHeldPrismGo;
        private GameObject m_SolarPedestalGo;
        private LineRenderer m_SolarBeamLine;
        private LineRenderer m_ReflectedBeamLine;
        private Light m_SolarBeamLight;
        private GameObject m_CliffRuneGo;
        private Light m_CliffRuneLight;
        private GameObject m_TreasureChestCoverGo;
        private List<GameObject> m_AscentTorches = new List<GameObject>();

        private bool m_HasPlayedIntroDialogue = false;

        #endregion

        #region Unity Lifecycle

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }
            instance = this;

            AutoSetupShipwreckProps();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            netIsBridgeLowered.OnValueChanged += (prev, curr) => { if (curr && !isBridgeLowered) ApplyBridgeLoweredImmediate(); };
            netIsLensInstalled.OnValueChanged += (prev, curr) => { if (curr && !isLensInstalled) ApplyLensInstalledImmediate(); };
            netWheelTurnProgress.OnValueChanged += (prev, curr) => { wheelTurnProgress = curr; };
            netIsBeaconAligned.OnValueChanged += (prev, curr) => { if (curr && !isBeaconAligned) TriggerSolarBeaconClimaxVisuals(); };

            if (netIsBridgeLowered.Value) ApplyBridgeLoweredImmediate();
            if (netIsLensInstalled.Value) ApplyLensInstalledImmediate();
            if (netIsBeaconAligned.Value) TriggerSolarBeaconClimaxVisuals();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
        }

        private void RequestCollectSolarLens()
        {
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                CollectSolarLensServerRpc();
            }
            else
            {
                CollectSolarLensAndLowerBridge();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void CollectSolarLensServerRpc()
        {
            netHasSolarLens.Value = true;
            netIsBridgeLowered.Value = true;
            CollectSolarLensClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void CollectSolarLensClientRpc()
        {
            CollectSolarLensAndLowerBridge();
        }

        private void RequestInstallSolarLens()
        {
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                InstallSolarLensServerRpc();
            }
            else
            {
                InstallSolarLens();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void InstallSolarLensServerRpc()
        {
            netIsLensInstalled.Value = true;
            InstallSolarLensClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void InstallSolarLensClientRpc()
        {
            InstallSolarLens();
        }

        private void RequestWheelTurn()
        {
            float step = 110f * Time.deltaTime;
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                // Gom góc xoay và gửi RPC ở tần suất ~15Hz thay vì mỗi frame để tránh nghẽn mạng khi 2 người chơi
                m_PendingWheelRpcStep += step;
                if (Time.time >= m_NextWheelRpcTime)
                {
                    m_NextWheelRpcTime = Time.time + 0.066f;
                    float toSend = m_PendingWheelRpcStep;
                    m_PendingWheelRpcStep = 0f;
                    TurnWheelServerRpc(toSend);
                }
            }
            else
            {
                PerformWheelTurning();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TurnWheelServerRpc(float step)
        {
            if (netIsBeaconAligned.Value) return;
            m_WheelTurnedTotal += step;
            float prog = Mathf.Clamp01(m_WheelTurnedTotal / 360f);
            netWheelTurnProgress.Value = prog;
            SyncWheelVisualClientRpc(step, prog);

            if (m_WheelTurnedTotal >= 360f && prog >= 1f)
            {
                netWheelTurnProgress.Value = 1f;
                netIsWheelCompleted.Value = true;
                netIsBeaconAligned.Value = true;
                netIsChestOpened.Value = true;
                netIsGangplankLowered.Value = true;
                TriggerSolarBeaconClimaxClientRpc();
            }
        }

        [Rpc(SendTo.Everyone)]
        private void SyncWheelVisualClientRpc(float step, float progress)
        {
            wheelTurnProgress = progress;
            if (steeringWheel != null)
            {
                steeringWheel.localRotation = steeringWheel.localRotation * Quaternion.Euler(0f, 0f, step);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void TriggerSolarBeaconClimaxClientRpc()
        {
            isWheelCompleted = true;
            isBeaconAligned = true;
            TriggerSolarBeaconClimax();
        }

        private void ApplyBridgeLoweredImmediate()
        {
            isBridgeLowered = true;
            hasSolarLens = true;
            if (deckBridge != null)
            {
                deckBridge.position = new Vector3(42.85f, 5.68f, -52.79f);
                deckBridge.rotation = Quaternion.Euler(0f, 0f, 8f);
            }
            if (m_SolarLensPickupGo != null)
            {
                Destroy(m_SolarLensPickupGo);
                m_SolarLensPickupGo = null;
            }
        }

        private void ApplyLensInstalledImmediate()
        {
            isLensInstalled = true;
            if (m_SolarPedestalGo != null)
            {
                var socket = m_SolarPedestalGo.transform.Find("Mounted_Lens");
                if (socket == null)
                {
                    var dish = m_SolarPedestalGo.transform.Find("Reflector_Dish");
                    if (dish != null) socket = dish.Find("Mounted_Lens");
                }
                if (socket != null) socket.gameObject.SetActive(true);
                if (m_SolarBeamLine != null) m_SolarBeamLine.enabled = true;
                if (m_SolarBeamLight != null)
                {
                    m_SolarBeamLight.enabled = true;
                    m_SolarBeamLight.intensity = 5.0f;
                }
            }
        }

        private void TriggerSolarBeaconClimaxVisuals()
        {
            isWheelCompleted = true;
            isBeaconAligned = true;
            isChestOpened = true;
            isGangplankLowered = true;
            if (m_CliffRuneLight != null)
            {
                m_CliffRuneLight.color = new Color(1f, 0.9f, 0.35f);
                m_CliffRuneLight.range = 25f;
                m_CliffRuneLight.intensity = 8.0f;
            }
            if (m_ReflectedBeamLine != null)
            {
                m_ReflectedBeamLine.enabled = true;
                m_ReflectedBeamLine.SetPosition(0, cliffRunePos);
                m_ReflectedBeamLine.SetPosition(1, chestPos + Vector3.up * 0.45f);
            }
            if (m_TreasureChestCoverGo != null)
            {
                m_TreasureChestCoverGo.transform.localRotation = Quaternion.Euler(-75f, 0f, 0f);
            }
            if (chestLid != null) chestLid.localRotation = Quaternion.Euler(-75f, 0f, 0f);
        }

        private void Start()
        {
            mainCamera = Camera.main;
            CachePlayers();

            // Khởi tạo cầu gỗ gập: đặt đúng tọa độ bản lề Shipwreck_Deck_Bridge, không đẩy sang Z=-55
            if (deckBridge == null) EnsureDeckBridgeExists();
            if (deckBridge != null)
            {
                deckBridge.position = new Vector3(42.85f, 5.68f, -52.79f);
                deckBridge.rotation = isBridgeLowered ? Quaternion.Euler(0f, 0f, 8f) : Quaternion.Euler(0f, 0f, -52f);
                var plankCol = deckBridge.GetComponentInChildren<BoxCollider>();
                if (plankCol != null) plankCol.isTrigger = false;
            }

            // Dựng các đạo cụ trực quan phong phú
            BuildProceduralProps();

            if (hiddenStaircase != null)
            {
                hiddenStaircaseRaisedPos = hiddenStaircase.position;
                hasRecordedStairsPos = true;
                if (!isChestOpened)
                {
                    hiddenStaircase.position = hiddenStaircaseRaisedPos - Vector3.up * 4.2f;
                    var lights = hiddenStaircase.GetComponentsInChildren<Light>();
                    foreach (var l in lights) l.enabled = false;
                }
            }
        }

        private void Update()
        {
            if (mainCamera == null) mainCamera = Camera.main;

            if (promptTimer > 0f)
            {
                promptTimer -= Time.deltaTime;
                if (promptTimer <= 0f) currentPrompt = "";
            }

            if (Time.time - lastUpdateTime > 1.0f)
            {
                CachePlayers();
                lastUpdateTime = Time.time;
            }

            HandleShipwreckGameplay();
            TickAmbientLife();
            TickWheelSlipback();
            UpdateSolarBeamVisuals();
        }

        #endregion

        #region Setup & Props Construction

        public void AutoSetupShipwreckProps()
        {
            var functionalWheel = GameObject.Find("Ship_SteeringWheel_Functional_Pivot") ?? GameObject.Find("Ship_SteeringWheel");
            if (functionalWheel != null) steeringWheel = functionalWheel.transform;

            // Thay thế rương cũ HMH_West_Chest bằng Treasure_Chest_Cove đẹp hơn
            var oldChest = GameObject.Find("HMH_West_Chest");
            if (oldChest != null) oldChest.SetActive(false);
            var oldLid = GameObject.Find("HMH_West_ChestLid");
            if (oldLid != null) oldLid.SetActive(false);
            var oldGold = GameObject.Find("HMH_West_ChestGold");
            if (oldGold != null) oldGold.SetActive(false);

            var coveChest = GameObject.Find("Treasure_Chest_Cove");
            if (coveChest != null)
            {
                treasureChest = coveChest.transform;
                var chestRend = coveChest.GetComponentInChildren<Renderer>(true);
                if (chestRend != null)
                {
                    chestPos = chestRend.bounds.center;
                }
            }

            var gp = GameObject.Find("Cove_Gangplank_Ship");
            if (gp != null) exitGangplank = gp.transform;

            var db = GameObject.Find("Shipwreck_Deck_Bridge");
            if (db != null) deckBridge = db.transform;

            var hs = GameObject.Find("Shipwreck_Hidden_Staircase");
            if (hs != null) hiddenStaircase = hs.transform;

            // Dọn sạch Ship_Cliff_Torch nếu có sẵn trong scene
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (go != null && go.name.StartsWith("Ship_Cliff_Torch"))
                {
                    go.SetActive(false);
                }
            }
        }

        private void EnsureDeckBridgeExists()
        {
            var bridgeGo = GameObject.Find("Shipwreck_Deck_Bridge");
            if (bridgeGo != null)
            {
                deckBridge = bridgeGo.transform;
                return;
            }

            bridgeGo = new GameObject("Shipwreck_Deck_Bridge");
            bridgeGo.transform.position = new Vector3(43.70f, 5.85f, -55.00f);
            bridgeGo.transform.rotation = isBridgeLowered ? Quaternion.Euler(0f, 0f, 0f) : Quaternion.Euler(0f, 15f, -65f);
            deckBridge = bridgeGo.transform;

            var plank = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plank.name = "Bridge_Plank_Surface";
            plank.transform.SetParent(deckBridge, false);
            plank.transform.localPosition = new Vector3(2.10f, 0.08f, 0f);
            plank.transform.localScale = new Vector3(4.20f, 0.16f, 1.80f);
        }

        private void BuildProceduralProps()
        {
            Material matGold = CreateGlowMaterial("Mat_Ship_GoldSun", new Color(1f, 0.84f, 0.25f), 2.4f);
            Material matIron = CreateStandardMaterial("Mat_Ship_DarkIron", new Color(0.22f, 0.24f, 0.28f), 0.7f);
            Material matWood = CreateStandardMaterial("Mat_Ship_SturdyTimber", new Color(0.42f, 0.28f, 0.16f), 0.1f);
            Material matCyan = CreateGlowMaterial("Mat_Ship_CyanCrystal", new Color(0.25f, 0.88f, 1f), 2.5f);
            Material matDiamond = CreateGlowMaterial("Mat_Ship_WhiteCyanDiamond", new Color(0.75f, 0.95f, 1f), 1.15f);
            matDiamond.SetFloat("_Smoothness", 0.95f);

            // 0. Sàn đứng vững chắc trên Đài Quan Sát (Crow's Nest) để Con trèo lên đứng thoải mái & nhìn thấy ngay Lăng Kính
            if (GameObject.Find("Ship_CrowsNest_WalkDeck") == null)
            {
                var deckGo = new GameObject("Ship_CrowsNest_WalkDeck");
                deckGo.transform.position = new Vector3(crowsNestInteractPos.x, crowsNestInteractPos.y - 0.16f, crowsNestInteractPos.z);

                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "CrowsNest_Floor";
                floor.transform.SetParent(deckGo.transform, false);
                floor.transform.localScale = new Vector3(2.2f, 0.18f, 2.2f);
                floor.GetComponent<MeshRenderer>().sharedMaterial = matWood;

                // Lan can thấp xung quanh chừa hướng thang dây
                for (int s = 0; s < 3; s++)
                {
                    var rail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    rail.name = $"CrowsNest_Rail_{s}";
                    rail.transform.SetParent(deckGo.transform, false);
                    rail.GetComponent<MeshRenderer>().sharedMaterial = matWood;
                    if (s == 0) { rail.transform.localPosition = new Vector3(0f, 0.48f, -1.02f); rail.transform.localScale = new Vector3(2.15f, 0.12f, 0.12f); }
                    else if (s == 1) { rail.transform.localPosition = new Vector3(1.02f, 0.48f, 0f); rail.transform.localScale = new Vector3(0.12f, 0.12f, 2.15f); }
                    else { rail.transform.localPosition = new Vector3(0f, 0.48f, 1.02f); rail.transform.localScale = new Vector3(2.15f, 0.12f, 0.12f); }
                }
            }

            // 1. Điểm đứng ghì đối trọng chân cột buồm (Mast Counterweight Stand)
            if (m_CounterweightPlateGo == null)
            {
                m_CounterweightPlateGo = GameObject.Find("Mast_Counterweight_Plate");
                if (m_CounterweightPlateGo == null)
                {
                    m_CounterweightPlateGo = new GameObject("Mast_Counterweight_Plate");
                    m_CounterweightPlateGo.transform.position = ladderBottomPos;

                    var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    ring.name = "Center_Gold_Rune";
                    ring.transform.SetParent(m_CounterweightPlateGo.transform, false);
                    ring.transform.localPosition = new Vector3(0f, 0.02f, 0f);
                    ring.transform.localScale = new Vector3(1.2f, 0.02f, 1.2f);
                    ring.GetComponent<MeshRenderer>().sharedMaterial = matGold;
                    DestroyImmediate(ring.GetComponent<Collider>());
                }
            }

            // Ẩn thấu kính tĩnh cũ bị trùng lặp ở giữa đài quan sát
            var oldLens = GameObject.Find("Lens_Crystal");
            if (oldLens != null) oldLens.SetActive(false);
            var oldLensFrame = GameObject.Find("Lens_Frame_Ring");
            if (oldLensFrame != null) oldLensFrame.SetActive(false);

            // 2. Bệ đồng & Viên Kim Cương Lăng Kính đặt nổi bật ở góc đài quan sát (Con trèo lên phải nhìn thấy và đi lại gần mới bấm [E] nhặt)
            if (GameObject.Find("Ship_Mast_Prism_Pedestal") == null)
            {
                Material matBrassPed = CreateStandardMaterial("Mat_Mast_PedestalBrass", new Color(0.84f, 0.66f, 0.24f), 0.28f);
                matBrassPed.SetFloat("_Metallic", 0.85f);
                var pedGo = new GameObject("Ship_Mast_Prism_Pedestal");
                pedGo.transform.position = mastPrismPedestalPos;

                var baseCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                baseCyl.name = "Pedestal_Base";
                baseCyl.transform.SetParent(pedGo.transform, false);
                baseCyl.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                baseCyl.transform.localScale = new Vector3(0.85f, 0.12f, 0.85f);
                baseCyl.GetComponent<MeshRenderer>().sharedMaterial = matIron;
                DestroyImmediate(baseCyl.GetComponent<Collider>());

                var colCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                colCyl.name = "Pedestal_Column";
                colCyl.transform.SetParent(pedGo.transform, false);
                colCyl.transform.localPosition = new Vector3(0f, 0.48f, 0f);
                colCyl.transform.localScale = new Vector3(0.42f, 0.34f, 0.42f);
                colCyl.GetComponent<MeshRenderer>().sharedMaterial = matBrassPed;
                DestroyImmediate(colCyl.GetComponent<Collider>());

                var crownCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                crownCyl.name = "Pedestal_Crown";
                crownCyl.transform.SetParent(pedGo.transform, false);
                crownCyl.transform.localPosition = new Vector3(0f, 0.82f, 0f);
                crownCyl.transform.localScale = new Vector3(0.66f, 0.08f, 0.66f);
                crownCyl.GetComponent<MeshRenderer>().sharedMaterial = matBrassPed;
                DestroyImmediate(crownCyl.GetComponent<Collider>());
            }

            if (m_SolarLensPickupGo == null && !hasSolarLens)
            {
                m_SolarLensPickupGo = GameObject.Find("Ship_Solar_Lens_Pickup");
                if (m_SolarLensPickupGo == null)
                {
                    m_SolarLensPickupGo = CreateDiamondCrystalObject("Ship_Solar_Lens_Pickup", matDiamond, 0.62f);
                    m_SolarLensPickupGo.transform.position = mastPrismPedestalPos + new Vector3(0f, 1.32f, 0f);

                    var l = m_SolarLensPickupGo.AddComponent<Light>();
                    l.type = LightType.Point;
                    l.color = new Color(0.55f, 0.96f, 1f);
                    l.range = 9.0f;
                    l.intensity = 4.2f;
                }
            }

            // 3. Khung Gắn Lăng Kính bằng đồng vàng ngay TRỤC GIỮA Bánh Lái Tàu (Bước 1: Khung rỗng -> Bước 2: Gắn lăng kính -> Bước 3: Phát sáng)
            if (m_SolarPedestalGo == null)
            {
                Material matBrass = CreateStandardMaterial("Mat_Helm_OrnateBrass", new Color(0.84f, 0.68f, 0.28f), 0.25f);
                matBrass.SetFloat("_Metallic", 0.85f);
                Material matDarkInner = CreateStandardMaterial("Mat_Helm_DarkSocket", new Color(0.10f, 0.08f, 0.06f), 0.6f);

                m_SolarPedestalGo = GameObject.Find("Helm_Prism_Socket");
                if (m_SolarPedestalGo == null)
                {
                    m_SolarPedestalGo = new GameObject("Helm_Prism_Socket");
                    if (steeringWheel != null)
                    {
                        m_SolarPedestalGo.transform.SetParent(steeringWheel, false);
                        // Nhô ra mặt trước (-X) của trục bánh lái, thoáng hẳn khỏi nan hoa để nhìn rõ toàn bộ khung đồng & kim cương
                        m_SolarPedestalGo.transform.localPosition = new Vector3(-0.34f, 0f, 0f);
                        m_SolarPedestalGo.transform.localRotation = Quaternion.identity;
                    }
                    else
                    {
                        m_SolarPedestalGo.transform.position = wheelPos;
                    }

                    // Vành đồng vàng chạm trổ bọc quanh trục bánh lái (mặt phẳng Y-Z, trục xoay X)
                    var outerBezel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    outerBezel.name = "Brass_Bezel_Outer";
                    outerBezel.transform.SetParent(m_SolarPedestalGo.transform, false);
                    outerBezel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    outerBezel.transform.localScale = new Vector3(0.48f, 0.08f, 0.48f);
                    outerBezel.GetComponent<MeshRenderer>().sharedMaterial = matBrass;
                    DestroyImmediate(outerBezel.GetComponent<Collider>());

                    // Lõi hốc rỗng tối màu ở giữa (nhìn rõ trạng thái Bước 1: Khung rỗng trước khi gắn lăng kính)
                    var innerWell = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    innerWell.name = "Hollow_Center_Well";
                    innerWell.transform.SetParent(m_SolarPedestalGo.transform, false);
                    innerWell.transform.localPosition = new Vector3(-0.02f, 0f, 0f);
                    innerWell.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    innerWell.transform.localScale = new Vector3(0.28f, 0.09f, 0.28f);
                    innerWell.GetComponent<MeshRenderer>().sharedMaterial = matDarkInner;
                    DestroyImmediate(innerWell.GetComponent<Collider>());

                    // 6 chấu ngàm đồng giữ viên kim cương hướng ra mặt trước (-X)
                    for (int k = 0; k < 6; k++)
                    {
                        float ang = k * 60f * Mathf.Deg2Rad;
                        var prong = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        prong.name = $"Brass_Claw_{k}";
                        prong.transform.SetParent(m_SolarPedestalGo.transform, false);
                        prong.transform.localPosition = new Vector3(-0.06f, Mathf.Cos(ang) * 0.16f, Mathf.Sin(ang) * 0.16f);
                        prong.transform.localRotation = Quaternion.Euler(k * 60f, 0f, 0f);
                        prong.transform.localScale = new Vector3(0.18f, 0.045f, 0.032f);
                        prong.GetComponent<MeshRenderer>().sharedMaterial = matBrass;
                        DestroyImmediate(prong.GetComponent<Collider>());
                    }
                }

                // Viên kim cương lăng kính gắn lọt lòng vào khung đồng mặt trước bánh lái (Bước 2)
                var socket = m_SolarPedestalGo.transform.Find("Mounted_Lens");
                GameObject socketGo = socket != null ? socket.gameObject : null;
                if (socketGo == null)
                {
                    socketGo = CreateDiamondCrystalObject("Mounted_Lens", matDiamond, 0.28f);
                    socketGo.transform.SetParent(m_SolarPedestalGo.transform, false);
                    socketGo.transform.localPosition = new Vector3(-0.08f, 0f, 0f);
                }
                socketGo.SetActive(isLensInstalled);

                // Tia sáng chính bắn THẲNG từ tâm lăng kính trên bánh lái -> Watchtower_Cliff_Sun_Rune (Bước 3)
                m_SolarBeamLine = m_SolarPedestalGo.GetComponent<LineRenderer>();
                if (m_SolarBeamLine == null) m_SolarBeamLine = m_SolarPedestalGo.AddComponent<LineRenderer>();
                m_SolarBeamLine.positionCount = 2;
                m_SolarBeamLine.startWidth = 0.20f;
                m_SolarBeamLine.endWidth = 0.44f;
                m_SolarBeamLine.material = matDiamond;
                m_SolarBeamLine.startColor = new Color(0.88f, 0.97f, 1f, 0.98f);
                m_SolarBeamLine.endColor = new Color(0.65f, 0.90f, 1f, 0.85f);
                m_SolarBeamLine.enabled = isLensInstalled;

                // Tia sáng phản xạ từ Watchtower_Cliff_Sun_Rune -> Treasure_Chest_Cove
                var reflectedGo = GameObject.Find("SunRune_Reflected_Beam");
                if (reflectedGo == null)
                {
                    reflectedGo = new GameObject("SunRune_Reflected_Beam");
                }
                m_ReflectedBeamLine = reflectedGo.GetComponent<LineRenderer>();
                if (m_ReflectedBeamLine == null) m_ReflectedBeamLine = reflectedGo.AddComponent<LineRenderer>();
                m_ReflectedBeamLine.positionCount = 2;
                m_ReflectedBeamLine.startWidth = 0.28f;
                m_ReflectedBeamLine.endWidth = 0.48f;
                m_ReflectedBeamLine.material = matGold;
                m_ReflectedBeamLine.startColor = new Color(1f, 0.95f, 0.55f, 0.96f);
                m_ReflectedBeamLine.endColor = new Color(1f, 0.82f, 0.2f, 0.90f);
                m_ReflectedBeamLine.enabled = isBeaconAligned;

                // Tạo đèn SpotLight trên GameObject riêng (KHÔNG gắn trực tiếp lên Helm_Prism_Socket
                // để tránh UpdateSolarBeamVisuals ghi đè góc xoay của lõi đồng tách khỏi bánh lái gỗ!)
                var oldLightOnSocket = m_SolarPedestalGo.GetComponent<Light>();
                if (oldLightOnSocket != null) Destroy(oldLightOnSocket);

                var beamLightGo = GameObject.Find("Helm_SolarBeam_SpotLight");
                if (beamLightGo == null)
                {
                    beamLightGo = new GameObject("Helm_SolarBeam_SpotLight");
                    if (steeringWheel != null && steeringWheel.parent != null)
                        beamLightGo.transform.SetParent(steeringWheel.parent, false);
                }
                m_SolarBeamLight = beamLightGo.GetComponent<Light>();
                if (m_SolarBeamLight == null) m_SolarBeamLight = beamLightGo.AddComponent<Light>();
                m_SolarBeamLight.type = LightType.Spot;
                m_SolarBeamLight.color = new Color(0.82f, 0.95f, 1f);
                m_SolarBeamLight.range = 55f;
                m_SolarBeamLight.spotAngle = 24f;
                m_SolarBeamLight.intensity = isLensInstalled ? 5.5f : 0f;
                m_SolarBeamLight.enabled = isLensInstalled;
            }

            // 4. Viên Ngọc Mặt Trời trên vách núi (Watchtower_Cliff_Sun_Rune)
            if (m_CliffRuneGo == null)
            {
                m_CliffRuneGo = GameObject.Find("Watchtower_Cliff_Sun_Rune");
                if (m_CliffRuneGo == null)
                {
                    m_CliffRuneGo = new GameObject("Watchtower_Cliff_Sun_Rune");
                    m_CliffRuneGo.transform.position = cliffRunePos;
                }
                m_CliffRuneLight = m_CliffRuneGo.GetComponent<Light>();
                if (m_CliffRuneLight == null) m_CliffRuneLight = m_CliffRuneGo.AddComponent<Light>();
                m_CliffRuneLight.type = LightType.Point;
                m_CliffRuneLight.color = isBeaconAligned ? new Color(1f, 0.88f, 0.35f) : new Color(0.35f, 0.9f, 1f);
                m_CliffRuneLight.range = isBeaconAligned ? 20f : 8f;
                m_CliffRuneLight.intensity = isBeaconAligned ? 6.0f : 1.5f;
            }

            // 5. Chuẩn bị ánh sáng & nắp mở cho Treasure_Chest_Cove
            if (treasureChest != null && m_TreasureChestCoverGo == null)
            {
                m_TreasureChestCoverGo = GameObject.Find("Treasure_Chest_Cove_OpenGlow");
                if (m_TreasureChestCoverGo == null)
                {
                    m_TreasureChestCoverGo = new GameObject("Treasure_Chest_Cove_OpenGlow");
                    m_TreasureChestCoverGo.transform.position = chestPos + new Vector3(0f, 0.32f, 0f);
                    var glowOrb = CreateDiamondCrystalObject("Chest_Reward_Core", matGold, 0.28f);
                    glowOrb.transform.SetParent(m_TreasureChestCoverGo.transform, false);
                    glowOrb.transform.localPosition = new Vector3(0f, 0.38f, 0f);
                    m_TreasureChestCoverGo.SetActive(isChestOpened);
                }
            }

            // 6. Giữ nguyên Cove_Gangplank_Ship ở vị trí chuẩn trong Scene
            EnsureExitGangplankSetup(matWood, matIron);
        }

        private GameObject CreateDiamondCrystalObject(string name, Material mat, float scale)
        {
            var root = new GameObject(name);
            var top = GameObject.CreatePrimitive(PrimitiveType.Cube);
            top.name = "Diamond_Upper";
            top.transform.SetParent(root.transform, false);
            top.transform.localScale = new Vector3(scale * 0.72f, scale * 1.15f, scale * 0.72f);
            top.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
            top.GetComponent<MeshRenderer>().sharedMaterial = mat;
            DestroyImmediate(top.GetComponent<Collider>());

            var inner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            inner.name = "Diamond_Core";
            inner.transform.SetParent(root.transform, false);
            inner.transform.localScale = new Vector3(scale * 0.65f, scale * 0.65f, scale * 0.65f);
            inner.transform.localRotation = Quaternion.Euler(0f, 45f, 45f);
            inner.GetComponent<MeshRenderer>().sharedMaterial = mat;
            DestroyImmediate(inner.GetComponent<Collider>());
            return root;
        }

        private void EnsureExitGangplankSetup(Material matWood, Material matIron)
        {
            var gp = GameObject.Find("Cove_Gangplank_Ship");
            if (gp != null)
            {
                // Giữ nguyên transform & mesh đã đặt chuẩn trong Scene (không ghi đè làm biến mất khi Play!)
                gp.SetActive(true);
                foreach (var rend in gp.GetComponentsInChildren<Renderer>(true)) rend.enabled = true;
                foreach (var col in gp.GetComponentsInChildren<Collider>(true)) col.enabled = true;
                exitGangplank = gp.transform;
                return;
            }
        }

        private Material CreateStandardMaterial(string name, Color col, float roughness)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            mat.name = name;
            mat.color = col;
            mat.SetFloat("_Smoothness", 1f - roughness);
            return mat;
        }

        private Material CreateGlowMaterial(string name, Color emissiveCol, float boost)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            mat.name = name;
            mat.color = emissiveCol;
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissiveCol * boost);
            return mat;
        }

        private void CachePlayers()
        {
#if UNITY_2023_1_OR_NEWER
            cachedControllers = Object.FindObjectsByType<CharacterController>();
#else
            cachedControllers = Object.FindObjectsByType<CharacterController>();
#endif
        }

        #endregion

        #region Gameplay Interactions

        private void HandleShipwreckGameplay()
        {
            // Lời thoại mở đầu khi hai cha con bước vào khu vực tàu đắm
            if (!m_HasPlayedIntroDialogue && IsAnyPlayerInShipwreckZone())
            {
                m_HasPlayedIntroDialogue = true;
                ShowPrompt("👨 Ba: 'Con nhìn kìa! Tàu Hoa Tiêu Sao Bắc Đẩu năm xưa! Lối lên tháp canh bị phong ấn rồi, ta phải kích hoạt Ngọn Hải Đăng Mặt Trời!'", Color.cyan, 6.0f);
            }

            // -------------------------------------------------------------
            // GIAI ĐOẠN 1: BA ĐÈ BỆ ĐỐI TRỌNG — CON LEO LẤY THẤU KÍNH & HẠ CẦU
            // -------------------------------------------------------------
            if (!IsBridgeLowered)
            {
                bool dadAnchoring = IsDadNear(ladderBottomPos, dadAnchorRadius);
                var childNearLadder = GetPlayerByRoleInRange(ladderBottomPos, 3.8f, wantDad: false);
                var dadNearLadder = GetPlayerByRoleInRange(ladderBottomPos, 3.8f, wantDad: true);

                // Hiệu ứng bệ đối trọng lún xuống khi Ba đứng lên
                if (m_CounterweightPlateGo != null)
                {
                    Vector3 targetPlatePos = ladderBottomPos + (dadAnchoring ? Vector3.down * 0.08f : Vector3.zero);
                    m_CounterweightPlateGo.transform.position = Vector3.Lerp(m_CounterweightPlateGo.transform.position, targetPlatePos, Time.deltaTime * 6f);
                }

                if (childNearLadder != null && !isClimbing)
                {
                    if (!dadAnchoring)
                    {
                        ShowPrompt("👶 Gọi 👨 Ba ra đứng đè bệ đối trọng chân buồm mới leo được!", Color.yellow);
                    }
                    else
                    {
                        ShowPrompt("👶 [E] Bám Thang Dây Leo Lên Đài Quan Sát (Ba đang ghì chặt chân buồm!)", Color.cyan);
                        if (IsInteractPressed())
                        {
                            StartCoroutine(ClimbLadderRoutine(childNearLadder, true));
                        }
                    }
                }
                else if (dadNearLadder != null && !isClimbing)
                {
                    ShowPrompt("👨 Ba đứng đè bệ đối trọng giữ chân thang — Con mau lại gần thang nhấn [E] leo lên!", Color.green);
                }
                else if (!isClimbing && !dadAnchoring)
                {
                    PlayerRoleVisuals tmpV;
                    var anyNear = GetNearestPlayer(ladderBottomPos, 9f, out tmpV);
                    if (anyNear != null)
                        ShowPrompt("👨 Ba ra đè bệ đối trọng chân buồm + 👶 Con leo lên Đài Quan Sát!", Color.yellow);
                }

                // Con trên đài quan sát (Crow's Nest): phải đi lại gần bệ Lăng Kính Kim Cương phát sáng rồi mới bấm [E] nhặt
                PlayerRoleVisuals visualsNest;
                var playerInNest = GetNearestPlayer(crowsNestInteractPos, 4.8f, out visualsNest);
                if (playerInNest != null && !isClimbing)
                {
                    bool isDad = visualsNest != null ? visualsNest.IsDad : playerInNest.name.ToLower().Contains("dad");
                    if (!isDad)
                    {
                        float distToPrism = Vector3.Distance(playerInNest.transform.position, mastPrismPedestalPos);
                        if (distToPrism <= 2.15f)
                        {
                            ShowPrompt("💎 👶 [E] Nhặt Lăng Kính Kim Cương & Tháo Chốt Hạ Cầu | [F] Tuột Thang Xuống", Color.cyan);
                            if (IsInteractPressed())
                            {
                                RequestCollectSolarLens();
                            }
                            else if (IsFPressed())
                            {
                                StartCoroutine(ClimbLadderRoutine(playerInNest, false));
                            }
                        }
                        else
                        {
                            ShowPrompt("👀 👶 Con nhìn sang góc đài quan sát — đi lại gần bệ Lăng Kính Kim Cương phát sáng để nhặt! | [F] Tuột Thang", Color.yellow);
                            if (IsFPressed())
                            {
                                StartCoroutine(ClimbLadderRoutine(playerInNest, false));
                            }
                        }
                    }
                }
                return;
            }

            // Khi cầu đã hạ, Con ở trên đài quan sát vẫn có thể tuột xuống boong
            PlayerRoleVisuals visualsNestDescent;
            var playerInNestDescent = GetNearestPlayer(crowsNestInteractPos, 3.5f, out visualsNestDescent);
            if (playerInNestDescent != null && !isClimbing)
            {
                bool isDad = visualsNestDescent != null ? visualsNestDescent.IsDad : playerInNestDescent.name.ToLower().Contains("dad");
                if (!isDad)
                {
                    ShowPrompt("👶 [E / F] Bám Thang Dây Tuột Xuống Boong Tàu Gặp Ba", Color.cyan);
                    if (IsInteractPressed() || IsFPressed())
                    {
                        StartCoroutine(ClimbLadderRoutine(playerInNestDescent, false));
                        return;
                    }
                }
            }

            // -------------------------------------------------------------
            // GIAI ĐOẠN 2: LẮP THẤU KÍNH & XOAY BÁNH LÁI QUANG HỌC
            // -------------------------------------------------------------
            Vector3 actualPedestalPos = m_SolarPedestalGo != null ? m_SolarPedestalGo.transform.position : pedestalPos;
            Vector3 actualWheelPos = steeringWheel != null ? steeringWheel.position : wheelPos;

            if (!IsLensInstalled)
            {
                // Tìm riêng Con trong vùng Bệ Đài Gương (không bị Ba đứng cạnh bánh lái chặn mất tương tác)
                var childNearPedestal = GetPlayerByRoleInRange(actualPedestalPos, 4.2f, wantDad: false);
                if (childNearPedestal != null)
                {
                    if (HasSolarLens)
                    {
                        ShowPrompt("👶 [E] Lắp Thấu Kính Pha Lê Mặt Trời vào Bệ Gương Quang Học!", Color.yellow);
                        if (IsInteractPressed())
                        {
                            RequestInstallSolarLens();
                        }
                    }
                    else
                    {
                        ShowPrompt("⚠️ Cần Thấu Kính Mặt Trời từ đỉnh Cột Buồm để lắp vào bệ gương!", Color.red);
                    }
                }
                else
                {
                    var dadNearPedestal = GetPlayerByRoleInRange(actualPedestalPos, 3.8f, wantDad: true);
                    if (dadNearPedestal != null)
                    {
                        ShowPrompt("👨 Nhường 👦 Con đem Thấu Kính Mặt Trời lại lắp vào bệ gương!", Color.yellow);
                    }
                    else
                    {
                        PlayerRoleVisuals vAft;
                        var anyAft = GetNearestPlayer(actualWheelPos, 8f, out vAft);
                        if (anyAft != null)
                            ShowPrompt("👦 Con đem Thấu Kính Mặt Trời lại bệ gương quang học [E] để kích hoạt tia sáng!", Color.yellow);
                    }
                }
                return;
            }

            // Sau khi thấu kính đã lắp: Ba xoay Bánh Lái Tàu điều chỉnh Tia Sáng Mặt Trời
            if (!IsBeaconAligned)
            {
                var dadNearWheel = GetPlayerByRoleInRange(actualWheelPos, 4.2f, wantDad: true);
                if (dadNearWheel != null)
                {
                    ShowPrompt($"👨 [Giữ SPACE / E] Xoay Bánh Lái Tàu điều chỉnh Tia Sáng Mặt Trời ({Mathf.RoundToInt(WheelTurnProgress * 100)}%)", Color.green);
                    if (IsInteractHeld())
                    {
                        RequestWheelTurn();
                    }
                }
                else
                {
                    var childNearWheel = GetPlayerByRoleInRange(actualWheelPos, 3.8f, wantDad: false);
                    if (childNearWheel != null)
                    {
                        ShowPrompt("👦 Ba ơi! Bánh lái rất nặng, ba mau dùng sức xoay bánh lái hướng tia sáng vào vách núi đi ba!", Color.yellow);
                    }
                    else
                    {
                        PlayerRoleVisuals vPrompt;
                        var anyPlayer = GetNearestPlayer(actualWheelPos, 10f, out vPrompt);
                        if (anyPlayer != null)
                            ShowPrompt("👨 Ba mau lên bục thuyền trưởng xoay Bánh Lái Tàu hướng tia sáng vào Viên Ngọc Phong Ấn!", Color.green);
                    }
                }
                return;
            }

            // -------------------------------------------------------------
            // GIAI ĐOẠN 3: NHẶT CHÌA KHÓA & TIẾN LÊN THÁP CANH
            // -------------------------------------------------------------
            if (isChestOpened && !hasKey)
            {
                PlayerRoleVisuals vChest;
                var pNearChest = GetNearestPlayer(chestPos, 3.5f, out vChest);
                if (pNearChest != null)
                {
                    ShowPrompt("🔑 [E] Thu Thập Chìa Khóa Cổ Thành để mở Cổng Lâu Đài!", Color.yellow);
                    if (IsInteractPressed())
                    {
                        CastleKeyPickup.MarkKeyCollected();
                        hasKey = true;

                        // Ẩn ngay chìa khóa & lõi sáng trên rương sau khi bấm [E] nhặt
                        if (m_TreasureChestCoverGo != null) m_TreasureChestCoverGo.SetActive(false);
                        if (m_GoldSparkles != null) m_GoldSparkles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        if (m_GoldLight != null) m_GoldLight.enabled = false;
                        foreach (var root in gameObject.scene.GetRootGameObjects())
                        {
                            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                            {
                                if (t.name == "Castle_Sun_Key")
                                {
                                    t.gameObject.SetActive(false);
                                    break;
                                }
                            }
                        }

                        ShowPrompt("✨ ĐÃ NHẬN CHÌA KHÓA CỔ THÀNH! Mang lên mở Cổng Lâu Đài!", Color.green, 6.0f);
                    }
                }
            }
        }

        private void CollectSolarLensAndLowerBridge()
        {
            hasSolarLens = true;
            if (IsServer)
            {
                netHasSolarLens.Value = true;
                netIsBridgeLowered.Value = true;
            }

            if (m_SolarLensPickupGo != null)
            {
                Destroy(m_SolarLensPickupGo);
                m_SolarLensPickupGo = null;
            }

            // Gắn viên kim cương trắng-xanh lên tay/vai Con để nhìn thấy rõ Con đang cầm lăng kính mang xuống
            AttachHeldPrismToChild();

            UISoundManager.PlayConfirm();
            ShowPrompt("✨ 👦 Con: 'Con lấy được Lăng Kính Kim Cương rồi! Đem xuống lắp vào khung trên bánh lái thôi ba ơi!'", Color.cyan, 4.5f);

            StartCoroutine(LowerDeckBridgeRoutine());
        }

        private void AttachHeldPrismToChild()
        {
            if (m_ChildHeldPrismGo != null) return;
            var childCc = GetPlayerByRoleInRange(crowsNestInteractPos, 8f, wantDad: false)
                          ?? GetPlayerByRoleInRange(ladderBottomPos, 40f, wantDad: false);
            if (childCc == null) return;

            Material matDiamond = CreateGlowMaterial("Mat_Ship_HeldDiamond", new Color(0.75f, 0.96f, 1f), 3.4f);
            m_ChildHeldPrismGo = CreateDiamondCrystalObject("Child_Held_Prism", matDiamond, 0.34f);
            m_ChildHeldPrismGo.transform.SetParent(childCc.transform, false);
            m_ChildHeldPrismGo.transform.localPosition = new Vector3(0.32f, 0.96f, 0.42f);
        }

        private IEnumerator LowerDeckBridgeRoutine()
        {
            UISoundManager.PlayConfirm();

            if (deckBridge != null)
            {
                Vector3 startPos = deckBridge.position;
                Vector3 endPos = new Vector3(42.85f, 5.68f, -52.79f);
                Quaternion startRot = deckBridge.rotation;
                Quaternion endRot = Quaternion.Euler(0f, 0f, 8f);
                float dur = 1.6f;
                float elapsed = 0f;

                while (elapsed < dur)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.SmoothStep(0f, 1f, elapsed / dur);
                    deckBridge.position = Vector3.Lerp(startPos, endPos, t);
                    deckBridge.rotation = Quaternion.Slerp(startRot, endRot, t);
                    yield return null;
                }
                deckBridge.position = endPos;
                deckBridge.rotation = endRot;
            }

            isBridgeLowered = true;
            if (IsServer)
            {
                netIsBridgeLowered.Value = true;
            }
            UISoundManager.PlaySuccess();
            ShowPrompt("⚓ CẦU NỐI ĐÃ HẠ HOÀN TẤT! Con mau tuột thang xuống đem Thấu Kính sang bệ gương buồng lái!", Color.green, 5.0f);
            Debug.Log("[ShipwreckCoop] Cầu gỗ nối hai sàn tàu đã hạ thành công!");
        }

        private void InstallSolarLens()
        {
            isLensInstalled = true;
            if (IsServer)
            {
                netIsLensInstalled.Value = true;
            }
            UISoundManager.PlayConfirm();

            if (m_ChildHeldPrismGo != null)
            {
                Destroy(m_ChildHeldPrismGo);
                m_ChildHeldPrismGo = null;
            }

            // Hiển thị lăng kính kim cương ngay trên khung bánh lái
            if (m_SolarPedestalGo != null)
            {
                var socket = m_SolarPedestalGo.transform.Find("Mounted_Lens");
                if (socket != null) socket.gameObject.SetActive(true);

                if (m_SolarBeamLine != null) m_SolarBeamLine.enabled = true;
                if (m_SolarBeamLight != null)
                {
                    m_SolarBeamLight.enabled = true;
                    m_SolarBeamLight.intensity = 5.5f;
                }
            }

            ShowPrompt("✨ 👦 Con: 'Đã lắp lăng kính vào khung trên bánh lái! Ba xoay bánh lái chiếu tia sáng tới bia đá đi ba!'", Color.green, 6.0f);
        }

        private void PerformWheelTurning()
        {
            if (isBeaconAligned) return;

            if (steeringWheel != null)
            {
                if (!m_WheelInitRecorded) { m_WheelInitialRot = steeringWheel.localRotation; m_WheelInitRecorded = true; }
                float step = 110f * Time.deltaTime;
                steeringWheel.localRotation = steeringWheel.localRotation * Quaternion.Euler(0f, 0f, step);
                m_WheelTurnedTotal += step;
            }

            wheelTurnProgress = Mathf.Clamp01(m_WheelTurnedTotal / 360f);

            if (m_WheelTurnedTotal >= 360f && wheelTurnProgress >= 1f)
            {
                wheelTurnProgress = 1f;
                isWheelCompleted = true;
                isBeaconAligned = true;

                TriggerSolarBeaconClimax();
            }
        }

        private void TriggerSolarBeaconClimax()
        {
            if (IsServer)
            {
                netIsWheelCompleted.Value = true;
                netIsBeaconAligned.Value = true;
                netIsChestOpened.Value = true;
                netIsGangplankLowered.Value = true;
            }

            UISoundManager.PlaySuccess();

            // 1. Kích hoạt Viên Ngọc Phong Ấn trên vách đá Tháp Canh
            if (m_CliffRuneGo != null)
            {
                var core = m_CliffRuneGo.transform.Find("Rune_Core_Gem");
                if (core != null)
                {
                    var rend = core.GetComponent<MeshRenderer>();
                    if (rend != null) rend.sharedMaterial = CreateGlowMaterial("Mat_CliffRune_Active", new Color(1f, 0.9f, 0.3f), 4.5f);
                }
                if (m_CliffRuneLight != null)
                {
                    m_CliffRuneLight.color = new Color(1f, 0.9f, 0.35f);
                    m_CliffRuneLight.range = 25f;
                    m_CliffRuneLight.intensity = 8.0f;
                }
            }

            ShowPrompt("☀️ TIA SÁNG MẶT TRỜI ĐÃ PHÁ VỠ PHONG ẤN VÁCH ĐÁ! RƯƠNG THUYỀN TRƯỞNG ĐANG MỞ!", Color.green, 6.0f);
            Debug.Log("[ShipwreckCoop] Tia sáng mặt trời đã kết nối thành công với viên ngọc vách đá Tháp Canh!");

            // 2. Mở Rương Thuyền Trưởng
            StartCoroutine(OpenCaptainChestRoutine());

            // 3. Hạ Cầu Ván Gangplank nối sang bờ đá Tháp Canh
            StartCoroutine(LowerExitGangplankRoutine());
        }

        private void UpdateSolarBeamVisuals()
        {
            if (!isLensInstalled || m_SolarBeamLine == null || m_SolarPedestalGo == null) return;

            // Tia sáng bắn thẳng từ tâm viên kim cương Mounted_Lens gắn giữa khung đồng bánh lái
            var mounted = m_SolarPedestalGo.transform.Find("Mounted_Lens");
            Vector3 origin = mounted != null ? mounted.position : m_SolarPedestalGo.transform.position;

            // Góc quét từ lăng kính trên bánh lái hướng về Watchtower_Cliff_Sun_Rune
            float t = isBeaconAligned ? 1.0f : wheelTurnProgress;
            Vector3 sweepTarget = Vector3.Lerp(cliffRunePos + new Vector3(15f, -4f, 10f), cliffRunePos, Mathf.SmoothStep(0f, 1f, t));

            m_SolarBeamLine.SetPosition(0, origin);
            m_SolarBeamLine.SetPosition(1, sweepTarget);

            if (m_ReflectedBeamLine != null)
            {
                m_ReflectedBeamLine.enabled = isBeaconAligned;
                if (isBeaconAligned)
                {
                    m_ReflectedBeamLine.SetPosition(0, cliffRunePos);
                    m_ReflectedBeamLine.SetPosition(1, chestPos + Vector3.up * 0.45f);
                }
            }

            if (m_SolarBeamLight != null)
            {
                m_SolarBeamLight.transform.position = origin;
                m_SolarBeamLight.transform.rotation = Quaternion.LookRotation((sweepTarget - origin).normalized);
            }
        }

        private IEnumerator LowerExitGangplankRoutine()
        {
            isGangplankLowered = true;
            if (IsServer)
            {
                netIsGangplankLowered.Value = true;
            }
            yield break;
        }

        private IEnumerator OpenCaptainChestRoutine()
        {
            UISoundManager.PlayConfirm();

            if (m_ReflectedBeamLine != null)
            {
                m_ReflectedBeamLine.enabled = true;
                m_ReflectedBeamLine.SetPosition(0, cliffRunePos);
                m_ReflectedBeamLine.SetPosition(1, chestPos + Vector3.up * 0.45f);
            }

            // Mở sáng Treasure_Chest_Cove + nhấc nhẹ tạo hiệu ứng bật mở kho báu
            if (m_TreasureChestCoverGo != null)
            {
                m_TreasureChestCoverGo.SetActive(true);
            }
            if (treasureChest != null)
            {
                SpawnGoldSparkles(treasureChest);
                Vector3 basePos = treasureChest.position;
                float dur = 0.9f;
                float elapsed = 0f;
                while (elapsed < dur)
                {
                    elapsed += Time.deltaTime;
                    float pulse = Mathf.Sin((elapsed / dur) * Mathf.PI) * 0.14f;
                    treasureChest.position = basePos + Vector3.up * pulse;
                    yield return null;
                }
                treasureChest.position = basePos;
            }

            isChestOpened = true;
            if (IsServer)
            {
                netIsChestOpened.Value = true;
            }
            ActivateCaptainGoldKey();
            UISoundManager.PlaySuccess();
            ShowPrompt("✨ TIA SÁNG ĐÃ PHẢN XẠ VÀO TREASURE_CHEST_COVE! Rương kho báu đã mở!", Color.green, 6.0f);
            Debug.Log("[ShipwreckCoop] Tia sáng phản xạ từ Watchtower_Cliff_Sun_Rune vào Treasure_Chest_Cove đã mở rương!");
        }

        private IEnumerator ClimbLadderRoutine(CharacterController player, bool climbUp)
        {
            if (player == null || isClimbing) yield break;
            isClimbing = true;

            var coreMove = player.GetComponent<CoreMovement>();
            if (coreMove != null) coreMove.enabled = false;
            player.enabled = false;

            Vector3 startPos = climbUp ? ladderBottomPos : crowsNestInteractPos;
            Vector3 endPos = climbUp ? crowsNestInteractPos : ladderBottomPos;
            float dur = 2.2f;
            float elapsed = 0f;

            UISoundManager.PlayClick();

            while (elapsed < dur)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / dur;
                float sway = Mathf.Sin(t * 14f) * 0.04f;
                Vector3 currentPos = Vector3.Lerp(startPos, endPos, t) + new Vector3(0f, 0f, sway);
                player.transform.position = currentPos;
                yield return null;
            }

            player.transform.position = endPos;
            player.enabled = true;
            if (coreMove != null) coreMove.enabled = true;

            isClimbing = false;
            UISoundManager.PlayConfirm();
        }

        private void ActivateCaptainGoldKey()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name != "Castle_Sun_Key") continue;
                    child.gameObject.SetActive(true);
                    child.position = chestPos + new Vector3(0f, 0.95f, 0f);
                    return;
                }
            }
        }

        private void SpawnGoldSparkles(Transform goldAnchor)
        {
            if (m_GoldSparkles != null) { m_GoldSparkles.Play(); return; }
            var fx = new GameObject("HMH_West_ChestGold_Sparkles");
            fx.transform.SetParent(goldAnchor, false);
            fx.transform.localPosition = Vector3.up * 0.4f;
            var ps = fx.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 1.2f;
            main.startSpeed = 1.2f;
            main.startSize = 0.08f;
            main.maxParticles = 60;
            main.startColor = new Color(1f, 0.85f, 0.2f, 1f);
            var emission = ps.emission;
            emission.rateOverTime = 24f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.5f;
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            var goldMat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default"));
            goldMat.color = new Color(1f, 0.8f, 0.1f, 0.9f);
            rend.material = goldMat;
            ps.Play();
            m_GoldSparkles = ps;

            if (m_GoldLight == null)
            {
                var lightGo = new GameObject("HMH_West_ChestGold_Light");
                lightGo.transform.SetParent(goldAnchor, false);
                lightGo.transform.localPosition = Vector3.up * 1.0f;
                m_GoldLight = lightGo.AddComponent<Light>();
                m_GoldLight.type = LightType.Point;
                m_GoldLight.color = new Color(1f, 0.8f, 0.35f);
                m_GoldLight.intensity = 2.8f;
                m_GoldLight.range = 6f;
            }
            else m_GoldLight.enabled = true;
        }

        #endregion

        #region Helpers & Input

        private CharacterController GetNearestPlayer(Vector3 targetPos, float maxDist, out PlayerRoleVisuals roleVisuals)
        {
            roleVisuals = null;
            if (cachedControllers == null) return null;

            CharacterController nearest = null;
            float minDistSq = maxDist * maxDist;

            for (int i = 0; i < cachedControllers.Length; i++)
            {
                var cc = cachedControllers[i];
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;

                float distSq = (cc.transform.position - targetPos).sqrMagnitude;
                if (distSq < minDistSq)
                {
                    minDistSq = distSq;
                    nearest = cc;
                    roleVisuals = cc.GetComponentInParent<PlayerRoleVisuals>();
                }
            }

            return nearest;
        }

        private CharacterController GetPlayerByRoleInRange(Vector3 targetPos, float maxDist, bool wantDad)
        {
            if (cachedControllers == null) return null;

            CharacterController best = null;
            float minDistSq = maxDist * maxDist;

            for (int i = 0; i < cachedControllers.Length; i++)
            {
                var cc = cachedControllers[i];
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;

                var v = cc.GetComponentInParent<PlayerRoleVisuals>();
                bool isDad = v != null ? v.IsDad : cc.name.ToLower().Contains("dad");
                if (isDad != wantDad) continue;

                // Ưu tiên bỏ qua Dummy khi chọn người chơi đang điều khiển cục bộ để bấm tương tác
                float distSq = (cc.transform.position - targetPos).sqrMagnitude;
                if (distSq < minDistSq)
                {
                    minDistSq = distSq;
                    best = cc;
                }
            }

            return best;
        }

        private bool IsDadNear(Vector3 targetPos, float maxDist)
        {
            if (cachedControllers == null) return false;
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < cachedControllers.Length; i++)
            {
                var cc = cachedControllers[i];
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                bool isDad;
                var vis = cc.GetComponentInParent<PlayerRoleVisuals>();
                if (vis != null) isDad = vis.IsDad;
                else if (cc.GetComponent<CoopBoostThrowAbility>() != null) isDad = cc.GetComponent<CoopBoostThrowAbility>().IsDad;
                else isDad = cc.gameObject.name.ToLower().Contains("dad");
                if (!isDad) continue;
                if ((cc.transform.position - targetPos).sqrMagnitude <= maxSq) return true;
            }
            return false;
        }

        private void TickWheelSlipback()
        {
            if (isBeaconAligned || isChestOpened) return;
            if (m_WheelTurnedTotal <= 0f) return;
            if (IsInteractHeld()) return;
            if (!isLensInstalled) return;

            float slip = wheelSlipback * Time.deltaTime;
            m_WheelTurnedTotal = Mathf.Max(0f, m_WheelTurnedTotal - slip);
            wheelTurnProgress = Mathf.Clamp01(m_WheelTurnedTotal / 360f);
            if (steeringWheel != null && slip > 0f)
                steeringWheel.localRotation = steeringWheel.localRotation * Quaternion.Euler(0f, 0f, -slip);
        }

        private void TickAmbientLife()
        {
            m_AmbientT += Time.deltaTime;
            if (m_SolarLensPickupGo != null)
            {
                m_SolarLensPickupGo.transform.Rotate(Vector3.up, 75f * Time.deltaTime, Space.World);
                Vector3 p = mastPrismPedestalPos + new Vector3(0f, 1.32f + Mathf.Sin(m_AmbientT * 2.6f) * 0.14f, 0f);
                m_SolarLensPickupGo.transform.position = p;
            }
        }

        private bool IsInteractPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.eKey.wasPressedThisFrame ||
                    Keyboard.current.spaceKey.wasPressedThisFrame ||
                    Keyboard.current.fKey.wasPressedThisFrame ||
                    Keyboard.current.enterKey.wasPressedThisFrame)
                    return true;
            }
            if (Gamepad.current != null)
            {
                if (Gamepad.current.buttonSouth.wasPressedThisFrame ||
                    Gamepad.current.buttonWest.wasPressedThisFrame)
                    return true;
            }
            return false;
#else
            return Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.F);
#endif
        }

        private bool IsFPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && Gamepad.current.buttonWest.wasPressedThisFrame) return true;
            return false;
#else
            return Input.GetKeyDown(KeyCode.F);
#endif
        }

        private bool IsInteractHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.eKey.isPressed ||
                    Keyboard.current.spaceKey.isPressed ||
                    Keyboard.current.fKey.isPressed ||
                    Keyboard.current.enterKey.isPressed)
                    return true;
            }
            if (Gamepad.current != null)
            {
                if (Gamepad.current.buttonSouth.isPressed ||
                    Gamepad.current.buttonWest.isPressed)
                    return true;
            }
            return false;
#else
            return Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.F);
#endif
        }

        private void ShowPrompt(string text, Color col, float duration = 0.25f)
        {
            currentPrompt = text;
            promptColor = col;
            promptTimer = duration;
        }

        #endregion

        #region GUI Rendering

        private void OnGUI()
        {
            DrawObjectivePanel();

            if (string.IsNullOrEmpty(currentPrompt) || promptTimer <= 0f) return;

            GUI.depth = -100;
            var boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.alignment = TextAnchor.MiddleCenter;
            boxStyle.fontSize = 20;
            boxStyle.fontStyle = FontStyle.Bold;
            boxStyle.normal.textColor = promptColor;

            float width = 920f;
            float height = 64f;
            float x = (Screen.width - width) * 0.5f;
            float y = Screen.height - 110f;

            GUI.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 0.90f);
            GUI.Box(new Rect(x, y, width, height), currentPrompt, boxStyle);
        }

        private bool IsAnyPlayerInShipwreckZone()
        {
            if (cachedControllers == null || cachedControllers.Length == 0) return true;
            for (int i = 0; i < cachedControllers.Length; i++)
            {
                var cc = cachedControllers[i];
                if (cc != null && cc.gameObject.activeInHierarchy && cc.transform.position.x >= 24f)
                    return true;
            }
            return false;
        }

        private void DrawObjectivePanel()
        {
            if (!IsAnyPlayerInShipwreckZone()) return;
            GUI.depth = -100;
            var titleStyle = new GUIStyle(GUI.skin.box);
            titleStyle.fontSize = 16;
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.alignment = TextAnchor.MiddleLeft;
            titleStyle.normal.textColor = new Color(1f, 0.85f, 0.35f);

            var itemStyle = new GUIStyle(GUI.skin.label);
            itemStyle.fontSize = 15;
            itemStyle.alignment = TextAnchor.MiddleLeft;

            float w = 360f, h = 126f;
            float x = 18f, y = 18f;
            GUI.Box(new Rect(x, y, w, h), "🎯 HẢI ĐĂNG TÀU HOA TIÊU SAO BẮC ĐẨU", titleStyle);

            bool p1 = isBridgeLowered;
            bool p2 = isLensInstalled;
            bool p3 = isBeaconAligned;
            bool p4 = isChestOpened;

            DrawObjectiveLine(itemStyle, x, y + 28f, p1, "1. Ba ghì đối trọng → Con leo lấy Thấu Kính");
            DrawObjectiveLine(itemStyle, x, y + 52f, p2, "2. Con lắp Thấu Kính vào bệ gương quang học");
            DrawObjectiveLine(itemStyle, x, y + 76f, p3, "3. Ba xoay bánh lái chiếu tia sáng mở tháp");
            DrawObjectiveLine(itemStyle, x, y + 100f, p4, "4. Nhặt Chìa Khóa Cổ Thành → Lên Tháp Canh");
        }

        private void DrawObjectiveLine(GUIStyle style, float x, float y, bool done, string text)
        {
            style.normal.textColor = done ? new Color(0.45f, 0.95f, 0.5f) : new Color(0.85f, 0.87f, 0.92f);
            GUI.Label(new Rect(x + 12f, y, 340f, 22f), (done ? "✔ " : "○ ") + text, style);
        }

        #endregion
    }
}
