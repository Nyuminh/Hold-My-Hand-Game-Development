using System;
using System.Collections;
using UnityEngine;
using Unity.Netcode;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Cơ chế Câu Đố Phối Hợp Sân Lâu Đài Hoàng Gia (Grand Castle Courtyard Coop Puzzle):
    /// 1. Giai đoạn 1 (Bập bênh phóng Con lên ban công cao):
    ///    - Ba dậm bập bênh CastleSeesawCatapult để phóng Con bay lên ban công tháp đông (y = 29.2).
    /// 2. Giai đoạn 2 (Con gạt cần mở chốt xích hoàng gia & thả thang dây):
    ///    - Con chạy trên ban công gạt cần Castle_Balcony_Lever để giải phóng cùm xích trên cao.
    ///    - Thang dây rủ xuống sân để Ba leo lên hoặc Con chạy xuống. Năng lượng truyền xuống 2 bệ đá.
    /// 3. Giai đoạn 3 (Kích hoạt 2 Bệ Cổ Ngữ Thái Dương & Nguyệt Quang):
    ///    - Ba đứng lên Bệ Thái Dương (Vàng), Con đứng lên Bệ Nguyệt Quang (Lam).
    ///    - Khi cả 2 bệ được kích hoạt sau khi đã mở xích ban công: Cổng Sập Hoàng Gia mở toang dẫn ra Vực Mây Zephyr!
    /// Hỗ trợ Netcode for GameObjects đồng bộ hoàn toàn giữa Host và Client.
    /// </summary>
    public class CastleCourtyardCoopController : NetworkBehaviour
    {
        private static CastleCourtyardCoopController instance;
        public static CastleCourtyardCoopController Instance => instance;

        private readonly NetworkVariable<bool> netIsBalconyUnlocked = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private readonly NetworkVariable<bool> netIsFatherOnPlate = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private readonly NetworkVariable<bool> netIsChildOnPlate = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private readonly NetworkVariable<bool> netIsGateUnlocked = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private readonly NetworkVariable<bool> netIsSunSealLit = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private readonly NetworkVariable<bool> netIsMoonSealLit = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Header("Balcony Mechanism (High-Low Co-op)")]
        [Tooltip("Cần gạt mở khóa cùm xích trên ban công")]
        [SerializeField] private Transform balconyLever;
        [SerializeField] private Transform balconyLeverHandle;
        [SerializeField] private Transform balconyChain;
        [SerializeField] private CoopRopeLadderDrop balconyRopeLadder;
        [SerializeField] private Light balconyRuneLight;
        [SerializeField] private Vector3 balconyLeverPos = new Vector3(8.50f, 29.20f, -119.50f);

        [Header("Rune Pressure Plates")]
        [SerializeField] private Transform fatherPlate;
        [SerializeField] private Transform childPlate;
        [SerializeField] private Transform centerDais;
        [SerializeField] private Light fatherLight;
        [SerializeField] private Light childLight;
        [SerializeField] private Light daisAuraLight;

        [Header("Portcullis Gate")]
        [SerializeField] private Transform portcullisGate;
        [SerializeField] private float openHeight = 5.2f;
        [SerializeField] private float openSpeed = 2.0f;

        [Header("Puzzle State")]
        [SerializeField] private bool isLocalBalconyUnlocked = false;
        [SerializeField] private bool isLocalSunSealLit = false;
        [SerializeField] private bool isLocalMoonSealLit = false;
        [SerializeField] private bool isLocalFatherOnPlate = false;
        [SerializeField] private bool isLocalChildOnPlate = false;
        [SerializeField] private bool isLocalGateUnlocked = false;

        private Transform sunSealPillar;
        private Transform moonSealPillar;
        private LineRenderer sunSealBeam;
        private LineRenderer moonSealBeam;

        private Vector3 gateInitialPos;
        private Vector3 gateTargetPos;
        private Quaternion leverHandleInitialRot;
        private bool isLeverAnimating = false;

        // UI Prompt State
        private string currentPrompt = "";
        private Color promptColor = Color.yellow;
        private float promptTimer = 0f;

        public bool IsBalconyUnlocked => (IsSpawned ? netIsBalconyUnlocked.Value : isLocalBalconyUnlocked);
        public bool IsSunSealLit => (IsSpawned ? netIsSunSealLit.Value : isLocalSunSealLit);
        public bool IsMoonSealLit => (IsSpawned ? netIsMoonSealLit.Value : isLocalMoonSealLit);
        public bool AreBothSealsLit => IsSunSealLit && IsMoonSealLit;
        public bool IsGateUnlocked => (IsSpawned ? netIsGateUnlocked.Value : isLocalGateUnlocked);
        public bool IsFatherOnPlate => (IsSpawned ? netIsFatherOnPlate.Value : isLocalFatherOnPlate);
        public bool IsChildOnPlate => (IsSpawned ? netIsChildOnPlate.Value : isLocalChildOnPlate);

        private void Awake()
        {
            if (instance == null) instance = this;
        }

        private void Start()
        {
            FindReferencesIfNull();
            BuildProceduralBalconyProps();

            if (portcullisGate != null)
            {
                gateInitialPos = portcullisGate.position;
                gateTargetPos = gateInitialPos + Vector3.up * openHeight;
            }

            if (fatherLight != null) fatherLight.intensity = 0f;
            if (childLight != null) childLight.intensity = 0f;
            if (daisAuraLight != null) daisAuraLight.intensity = 0f;
            if (balconyRuneLight != null) balconyRuneLight.intensity = IsBalconyUnlocked ? 3.0f : 1.2f;

            if (balconyLeverHandle != null)
            {
                leverHandleInitialRot = balconyLeverHandle.localRotation;
                if (IsBalconyUnlocked)
                {
                    balconyLeverHandle.localRotation = leverHandleInitialRot * Quaternion.Euler(55f, 0f, 0f);
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            netIsBalconyUnlocked.OnValueChanged += OnNetBalconyUnlockedChanged;
            netIsGateUnlocked.OnValueChanged += OnNetGateUnlockedChanged;

            if (netIsBalconyUnlocked.Value)
            {
                ApplyBalconyUnlockedVisuals();
            }
            if (netIsGateUnlocked.Value)
            {
                ApplyGateInstantlyOpen();
            }
        }

        public override void OnNetworkDespawn()
        {
            netIsBalconyUnlocked.OnValueChanged -= OnNetBalconyUnlockedChanged;
            netIsGateUnlocked.OnValueChanged -= OnNetGateUnlockedChanged;
            base.OnNetworkDespawn();
        }

        private void OnNetBalconyUnlockedChanged(bool previousValue, bool newValue)
        {
            if (newValue && !isLocalBalconyUnlocked)
            {
                StartCoroutine(PullBalconyLeverRoutine());
            }
        }

        private void OnNetGateUnlockedChanged(bool previousValue, bool newValue)
        {
            if (newValue && !isLocalGateUnlocked)
            {
                ExecuteUnlockGateVisuals();
            }
        }

        private void FindReferencesIfNull()
        {
            if (fatherPlate == null)
            {
                var go = GameObject.Find("Castle_Coop_Plate_Father");
                if (go != null) fatherPlate = go.transform;
            }

            if (childPlate == null)
            {
                var go = GameObject.Find("Castle_Coop_Plate_Child");
                if (go != null) childPlate = go.transform;
            }

            if (centerDais == null)
            {
                var go = GameObject.Find("Castle_Coop_CenterDais");
                if (go != null) centerDais = go.transform;
            }

            if (portcullisGate == null)
            {
                var go = GameObject.Find("Castle_RearGate_Portcullis");
                if (go != null) portcullisGate = go.transform;
            }

            if (fatherLight == null && fatherPlate != null)
            {
                fatherLight = fatherPlate.GetComponentInChildren<Light>();
            }

            if (childLight == null && childPlate != null)
            {
                childLight = childPlate.GetComponentInChildren<Light>();
            }

            if (daisAuraLight == null && centerDais != null)
            {
                daisAuraLight = centerDais.GetComponentInChildren<Light>();
            }
        }

        private void BuildProceduralBalconyProps()
        {
            // 1. Balcony Lever
            if (balconyLever == null)
            {
                var existing = GameObject.Find("Castle_Balcony_Lever");
                if (existing != null)
                {
                    balconyLever = existing.transform;
                }
                else
                {
                    var leverRoot = new GameObject("Castle_Balcony_Lever");
                    leverRoot.transform.position = balconyLeverPos;

                    var baseGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    baseGo.name = "Lever_Base";
                    baseGo.transform.SetParent(leverRoot.transform, false);
                    baseGo.transform.localScale = new Vector3(0.5f, 0.3f, 0.5f);
                    var rend = baseGo.GetComponent<Renderer>();
                    if (rend != null) rend.material.color = new Color(0.25f, 0.22f, 0.20f);

                    var handlePivot = new GameObject("Lever_Handle_Pivot");
                    handlePivot.transform.SetParent(leverRoot.transform, false);
                    handlePivot.transform.localPosition = new Vector3(0f, 0.15f, 0f);

                    var handleGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    handleGo.name = "Lever_Handle";
                    handleGo.transform.SetParent(handlePivot.transform, false);
                    handleGo.transform.localPosition = new Vector3(0f, 0.35f, 0f);
                    handleGo.transform.localScale = new Vector3(0.08f, 0.35f, 0.08f);
                    var hRend = handleGo.GetComponent<Renderer>();
                    if (hRend != null) hRend.material.color = new Color(0.85f, 0.65f, 0.25f);

                    var knobGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    knobGo.name = "Lever_Knob";
                    knobGo.transform.SetParent(handlePivot.transform, false);
                    knobGo.transform.localPosition = new Vector3(0f, 0.72f, 0f);
                    knobGo.transform.localScale = new Vector3(0.2f, 0.2f, 0.2f);
                    var kRend = knobGo.GetComponent<Renderer>();
                    if (kRend != null) kRend.material.color = new Color(1f, 0.85f, 0.2f);

                    balconyLever = leverRoot.transform;
                    balconyLeverHandle = handlePivot.transform;

                    var lightGo = new GameObject("Balcony_Rune_Light");
                    lightGo.transform.SetParent(leverRoot.transform, false);
                    lightGo.transform.localPosition = new Vector3(0f, 1.2f, 0f);
                    var l = lightGo.AddComponent<Light>();
                    l.type = LightType.Point;
                    l.range = 6.0f;
                    l.intensity = 2.0f;
                    l.color = new Color(1f, 0.82f, 0.3f);
                    balconyRuneLight = l;
                }
            }

            // 2. Balcony Chain visual
            if (balconyChain == null)
            {
                var existingChain = GameObject.Find("Castle_Balcony_Chain_Lock");
                if (existingChain != null)
                {
                    balconyChain = existingChain.transform;
                }
                else
                {
                    var chainGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    chainGo.name = "Castle_Balcony_Chain_Lock";
                    chainGo.transform.position = new Vector3(4.25f, 27.5f, -126.0f);
                    chainGo.transform.localScale = new Vector3(0.12f, 7.5f, 0.12f);
                    chainGo.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
                    var r = chainGo.GetComponent<Renderer>();
                    if (r != null) r.material.color = new Color(0.3f, 0.3f, 0.35f);
                    var col = chainGo.GetComponent<Collider>();
                    if (col != null) col.enabled = false;
                    balconyChain = chainGo.transform;
                }
            }
        }

        private void Update()
        {
            if (promptTimer > 0f)
            {
                promptTimer -= Time.deltaTime;
                if (promptTimer <= 0f) currentPrompt = "";
            }

            if (!IsGateUnlocked)
            {
                EnsureSealPillarsFound();
                AnimateSealPillars();
                bool nearLever = UpdateBalconyLeverInteraction();
                bool nearSeal = UpdateSealPillarsInteraction();
                CheckPlateTriggers(nearLever || nearSeal);

                if (IsServer || !IsSpawned)
                {
                    if (IsBalconyUnlocked && AreBothSealsLit && IsFatherOnPlate && IsChildOnPlate)
                    {
                        UnlockGate();
                    }
                }
            }
            else
            {
                // Smoothly raise the portcullis gate
                if (portcullisGate != null && Vector3.Distance(portcullisGate.position, gateTargetPos) > 0.02f)
                {
                    portcullisGate.position = Vector3.MoveTowards(portcullisGate.position, gateTargetPos, openSpeed * Time.deltaTime);
                }
            }
        }

        private bool UpdateBalconyLeverInteraction()
        {
            if (IsBalconyUnlocked || isLeverAnimating) return false;

            Vector3 checkPos = balconyLever != null ? balconyLever.position : balconyLeverPos;
            bool playerNear = false;

            foreach (var cc in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                Vector3 d = cc.transform.position - checkPos;
                float horiz = new Vector2(d.x, d.z).magnitude;
                if (horiz <= 2.8f && Mathf.Abs(d.y) <= 2.5f)
                {
                    playerNear = true;
                    break;
                }
            }

            if (playerNear)
            {
                ShowPrompt("👦 [E] Gạt Cần Khóa Xích Hoàng Gia để mở khóa 2 Bệ Cổ Ngữ!", new Color(1f, 0.88f, 0.2f), 0.25f);

                if (IsInteractPressed())
                {
                    RequestPullBalconyLever();
                }
            }
            return playerNear;
        }

        private void RequestPullBalconyLever()
        {
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                PullBalconyLeverServerRpc();
            }
            else
            {
                StartCoroutine(PullBalconyLeverRoutine());
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void PullBalconyLeverServerRpc()
        {
            if (netIsBalconyUnlocked.Value) return;
            netIsBalconyUnlocked.Value = true;
            PullBalconyLeverClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void PullBalconyLeverClientRpc()
        {
            if (!isLocalBalconyUnlocked && !isLeverAnimating)
            {
                StartCoroutine(PullBalconyLeverRoutine());
            }
        }

        private IEnumerator PullBalconyLeverRoutine()
        {
            isLeverAnimating = true;
            UISoundManager.PlayConfirm();

            if (balconyLeverHandle != null)
            {
                Quaternion start = balconyLeverHandle.localRotation;
                Quaternion target = start * Quaternion.Euler(55f, 0f, 0f);
                float dur = 0.6f;
                float elapsed = 0f;
                while (elapsed < dur)
                {
                    elapsed += Time.deltaTime;
                    balconyLeverHandle.localRotation = Quaternion.Slerp(start, target, elapsed / dur);
                    yield return null;
                }
            }

            isLocalBalconyUnlocked = true;
            isLeverAnimating = false;

            // Retract / hide chain
            if (balconyChain != null)
            {
                balconyChain.gameObject.SetActive(false);
            }

            if (balconyRuneLight != null)
            {
                balconyRuneLight.color = new Color(0.3f, 1f, 0.5f);
                balconyRuneLight.intensity = 4.0f;
            }

            // Drop rope ladder if exists
            var rope = FindAnyObjectByType<CoopRopeLadderDrop>();
            if (rope != null && !rope.IsLadderDropped)
            {
                rope.DropLadder();
            }

            UISoundManager.PlaySuccess();
            ShowPrompt("✨ XÍCH HOÀNG GIA ĐÃ MỞ! 2 BỆ CỔ NGỮ ĐÃ ĐƯỢC KÍCH HOẠT!", new Color(0.4f, 1f, 0.5f), 4.5f);
            Debug.Log("<color=green>[CastleCourtyard] Cần gạt ban công đã mở xích! Năng lượng kích hoạt 2 bệ đá!</color>");
        }

        private void ApplyBalconyUnlockedVisuals()
        {
            isLocalBalconyUnlocked = true;
            if (balconyLeverHandle != null)
            {
                balconyLeverHandle.localRotation = leverHandleInitialRot * Quaternion.Euler(55f, 0f, 0f);
            }
            if (balconyChain != null) balconyChain.gameObject.SetActive(false);
            if (balconyRuneLight != null)
            {
                balconyRuneLight.color = new Color(0.3f, 1f, 0.5f);
                balconyRuneLight.intensity = 4.0f;
            }
        }

        private void EnsureSealPillarsFound()
        {
            if (sunSealPillar == null)
            {
                var go = GameObject.Find("Castle_Sun_Seal_Pillar");
                if (go != null) sunSealPillar = go.transform;
            }
            if (moonSealPillar == null)
            {
                var go = GameObject.Find("Castle_Moon_Seal_Pillar");
                if (go != null) moonSealPillar = go.transform;
            }
            if (sunSealPillar != null && sunSealBeam == null)
            {
                sunSealBeam = CreateSealBeam(sunSealPillar, "Sun_Seal_EnergyBeam", new Color(1f, 0.84f, 0.22f));
            }
            if (moonSealPillar != null && moonSealBeam == null)
            {
                moonSealBeam = CreateSealBeam(moonSealPillar, "Moon_Seal_EnergyBeam", new Color(0.25f, 0.92f, 1f));
            }
        }

        private LineRenderer CreateSealBeam(Transform pillar, string beamName, Color col)
        {
            var go = new GameObject(beamName);
            go.transform.SetParent(pillar, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.startWidth = 0.20f;
            lr.endWidth = 0.34f;
            lr.useWorldSpace = true;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { color = col };
            lr.material = mat;
            lr.startColor = col;
            lr.endColor = Color.Lerp(col, Color.white, 0.45f);
            lr.enabled = false;
            return lr;
        }

        private void AnimateSealPillars()
        {
            Vector3 daisTarget = centerDais != null ? centerDais.position + Vector3.up * 0.65f : new Vector3(0f, 25.0f, -118.5f);

            if (sunSealPillar != null)
            {
                float speed = IsSunSealLit ? 160f : (IsBalconyUnlocked ? 55f : 12f);
                var core = sunSealPillar.Find("Rune_Core");
                if (core != null) core.Rotate(Vector3.up, speed * Time.deltaTime, Space.World);
                var ring = sunSealPillar.Find("Rune_Ring");
                if (ring != null) ring.Rotate(Vector3.up, -speed * 0.7f * Time.deltaTime, Space.World);
                if (sunSealBeam != null)
                {
                    sunSealBeam.enabled = IsSunSealLit;
                    if (IsSunSealLit)
                    {
                        sunSealBeam.SetPosition(0, sunSealPillar.position + Vector3.up * 2.25f);
                        sunSealBeam.SetPosition(1, daisTarget);
                    }
                }
            }

            if (moonSealPillar != null)
            {
                float speed = IsMoonSealLit ? 160f : (IsBalconyUnlocked ? 55f : 12f);
                var core = moonSealPillar.Find("Rune_Core");
                if (core != null) core.Rotate(Vector3.up, speed * Time.deltaTime, Space.World);
                var ring = moonSealPillar.Find("Rune_Ring");
                if (ring != null) ring.Rotate(Vector3.up, -speed * 0.7f * Time.deltaTime, Space.World);
                if (moonSealBeam != null)
                {
                    moonSealBeam.enabled = IsMoonSealLit;
                    if (IsMoonSealLit)
                    {
                        moonSealBeam.SetPosition(0, moonSealPillar.position + Vector3.up * 2.25f);
                        moonSealBeam.SetPosition(1, daisTarget);
                    }
                }
            }
        }

        private bool UpdateSealPillarsInteraction()
        {
            if (!IsBalconyUnlocked || AreBothSealsLit) return false;

            if (!IsSunSealLit && sunSealPillar != null)
            {
                if (CheckPlayerNear(sunSealPillar.position, 2.8f, true))
                {
                    ShowPrompt("☀️ 👨 [E] Kích Hoạt Trụ Ấn Ký MẶT TRỜI (Vàng)!", new Color(1f, 0.88f, 0.25f), 0.25f);
                    if (IsInteractPressed())
                    {
                        if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                            ActivateSealServerRpc(true);
                        else
                        {
                            isLocalSunSealLit = true;
                            UISoundManager.PlaySuccess();
                            ShowPrompt("☀️ ĐÃ THẮP SÁNG ẤN KÝ MẶT TRỜI! Chờ Con thắp Ấn Ký Mặt Trăng (Xanh)!", new Color(1f, 0.88f, 0.25f), 3.0f);
                        }
                    }
                    return true;
                }
            }

            if (!IsMoonSealLit && moonSealPillar != null)
            {
                if (CheckPlayerNear(moonSealPillar.position, 2.8f, false))
                {
                    ShowPrompt("🌙 👦 [E] Kích Hoạt Trụ Ấn Ký MẶT TRĂNG (Xanh Lam)!", new Color(0.35f, 0.95f, 1f), 0.25f);
                    if (IsInteractPressed())
                    {
                        if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                            ActivateSealServerRpc(false);
                        else
                        {
                            isLocalMoonSealLit = true;
                            UISoundManager.PlaySuccess();
                            ShowPrompt("🌙 ĐÃ THẮP SÁNG ẤN KÝ MẶT TRĂNG! Hai tia sáng đang hội tụ!", new Color(0.35f, 0.95f, 1f), 3.0f);
                        }
                    }
                    return true;
                }
            }

            return false;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ActivateSealServerRpc(bool isSun)
        {
            if (isSun) netIsSunSealLit.Value = true;
            else netIsMoonSealLit.Value = true;
            ActivateSealClientRpc(isSun);
        }

        [Rpc(SendTo.Everyone)]
        private void ActivateSealClientRpc(bool isSun)
        {
            if (isSun) isLocalSunSealLit = true;
            else isLocalMoonSealLit = true;
            UISoundManager.PlaySuccess();
            if (AreBothSealsLit)
                ShowPrompt("✨ CẢ 2 ẤN KÝ MẶT TRỜI & MẶT TRĂNG ĐÃ HỘI TỤ! Bước lên 2 Phiến Đá giữa sân mở cổng!", new Color(0.4f, 1f, 0.6f), 4.0f);
            else
                ShowPrompt(isSun ? "☀️ Đã kích hoạt Trụ Mặt Trời! Chờ 👦 Con kích hoạt Trụ Mặt Trăng bên phải!" : "🌙 Đã kích hoạt Trụ Mặt Trăng! Chờ 👨 Ba kích hoạt Trụ Mặt Trời bên trái!", new Color(1f, 0.9f, 0.35f), 3.5f);
        }

        private void CheckPlateTriggers(bool nearLever)
        {
            float checkRadius = 1.85f;

            bool localDad = false;
            bool localChild = false;

            if (fatherPlate != null)
            {
                localDad = CheckPlayerNear(fatherPlate.position, checkRadius, true);
                if (fatherLight != null)
                {
                    float targetInt = localDad ? (IsBalconyUnlocked ? 2.5f : 0.8f) : 0f;
                    fatherLight.intensity = Mathf.MoveTowards(fatherLight.intensity, targetInt, Time.deltaTime * 3f);
                    fatherLight.color = IsBalconyUnlocked ? new Color(1f, 0.85f, 0.2f) : new Color(0.8f, 0.4f, 0.4f);
                }
            }

            if (childPlate != null)
            {
                localChild = CheckPlayerNear(childPlate.position, checkRadius, false);
                if (childLight != null)
                {
                    float targetInt = localChild ? (IsBalconyUnlocked ? 2.5f : 0.8f) : 0f;
                    childLight.intensity = Mathf.MoveTowards(childLight.intensity, targetInt, Time.deltaTime * 3f);
                    childLight.color = IsBalconyUnlocked ? new Color(0.3f, 0.85f, 1f) : new Color(0.8f, 0.4f, 0.4f);
                }
            }

            isLocalFatherOnPlate = localDad;
            isLocalChildOnPlate = localChild;

            if (IsServer && IsSpawned)
            {
                netIsFatherOnPlate.Value = localDad;
                netIsChildOnPlate.Value = localChild;
            }

            if (nearLever || promptTimer > 0.3f) return;

            bool inCourtyard = IsAnyPlayerInCourtyard();
            if (!inCourtyard) return;

            // Hướng dẫn rõ ràng từng bước (3 Giai Đoạn Sân Lâu Đài)
            if (!IsBalconyUnlocked)
            {
                if (IsFatherOnPlate || IsChildOnPlate)
                {
                    ShowPrompt("⚠️ Cổng sau đang bị cùm xích trên ban công khóa chặt!\nCần Ba giậm/bấm [E] trên Bập Bênh bên phải phóng Con lên ban công gạt cần [E]!", new Color(1f, 0.45f, 0.35f), 0.25f);
                }
                else
                {
                    ShowPrompt("🏰 Bước 1/3: Ra Bập Bênh bên phải — 👦 Con đứng đầu Xanh, 👨 Ba giậm hoặc bấm [E] đầu Vàng phóng Con lên ban công gạt cần!", new Color(1f, 0.88f, 0.35f), 0.25f);
                }
            }
            else if (!AreBothSealsLit)
            {
                string missing = (!IsSunSealLit && !IsMoonSealLit)
                    ? "👨 Ba bấm [E] Trụ Mặt Trời (Vàng - trái) & 👦 Con bấm [E] Trụ Mặt Trăng (Xanh - phải)!"
                    : (!IsSunSealLit ? "👨 Ba lại Trụ Mặt Trời (Vàng - bên trái sân) nhấn [E]!" : "👦 Con lại Trụ Mặt Trăng (Xanh - bên phải sân) nhấn [E]!");
                ShowPrompt($"✨ Bước 2/3 (Thắp 2 Trụ Ấn Ký): {missing}", new Color(0.45f, 0.95f, 1f), 0.25f);
            }
            else if (IsFatherOnPlate ^ IsChildOnPlate)
            {
                string waitRole = IsFatherOnPlate ? "👦 Con (Phiến Đá Lam)" : "👨 Ba (Phiến Đá Vàng)";
                ShowPrompt($"⏳ Bước 3/3: Đang chờ {waitRole} bước lên phiến đá giữa sân cùng lúc!", new Color(1f, 0.88f, 0.35f), 0.25f);
            }
            else if (!IsFatherOnPlate && !IsChildOnPlate)
            {
                ShowPrompt("🔥 Bước 3/3: 2 Tia Ấn Ký đã hội tụ! 👨 Ba đứng Phiến Đá Vàng & 👦 Con đứng Phiến Đá Lam giữa thảm đỏ để mở Cổng Lâu Đài!", new Color(0.4f, 1f, 0.6f), 0.25f);
            }
        }

        private bool IsAnyPlayerInCourtyard()
        {
            foreach (var cc in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                Vector3 p = cc.transform.position;
                if (p.z <= -104f && p.z >= -134f && p.y >= 22f && p.y <= 34f && Mathf.Abs(p.x) <= 15f)
                {
                    return true;
                }
            }
            return false;
        }

        private bool CheckPlayerNear(Vector3 center, float radius, bool isFatherCheck)
        {
            foreach (var cc in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                Vector3 d = cc.transform.position - center;
                float horiz = new Vector2(d.x, d.z).magnitude;
                if (horiz > radius || Mathf.Abs(d.y) > 2.2f) continue;

                var visuals = cc.GetComponentInParent<PlayerRoleVisuals>() ?? cc.GetComponentInChildren<PlayerRoleVisuals>();
                if (visuals != null)
                {
                    if (visuals.IsDad == isFatherCheck) return true;
                    continue;
                }

                string n = cc.gameObject.name.ToLower();
                if (isFatherCheck && (n.Contains("dad") || n.Contains("father"))) return true;
                if (!isFatherCheck && (n.Contains("child") || n.Contains("son"))) return true;
            }
            return false;
        }

        private void UnlockGate()
        {
            if (IsGateUnlocked) return;

            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                UnlockGateServerRpc();
            }
            else
            {
                ExecuteUnlockGateVisuals();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UnlockGateServerRpc()
        {
            if (netIsGateUnlocked.Value) return;
            netIsGateUnlocked.Value = true;
            UnlockGateClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void UnlockGateClientRpc()
        {
            ExecuteUnlockGateVisuals();
        }

        private void ExecuteUnlockGateVisuals()
        {
            if (isLocalGateUnlocked) return;
            isLocalGateUnlocked = true;

            Debug.Log("<color=cyan>[CastleCourtyard] ✨ CẢ HAI CHA CON ĐÃ KÍCH HOẠT ĐỒNG THỜI 2 BIA ĐÁ HOÀNG GIA! CỔNG SẬP ĐANG MỞ (SYNCHRONIZED)!</color>");

            UISoundManager.PlaySuccess();
            ShowPrompt("🎉 CỔNG HOÀNG GIA ĐÃ MỞ! TIẾN LÊN KHINH KHÍ CẦU ZEPHYR!", new Color(0.4f, 1f, 0.6f), 5.0f);

            if (daisAuraLight != null)
            {
                daisAuraLight.intensity = 5.0f;
                daisAuraLight.color = new Color(0.4f, 1f, 0.6f);
            }

            if (PlayScene3ObjectiveDirector.Instance != null)
            {
                PlayScene3ObjectiveDirector.Instance.SetCastleCourtyardCompleted();
            }
        }

        private void ApplyGateInstantlyOpen()
        {
            isLocalGateUnlocked = true;
            if (portcullisGate != null)
            {
                portcullisGate.position = gateTargetPos;
            }
        }

        private bool IsInteractPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && (Gamepad.current.buttonSouth.wasPressedThisFrame || Gamepad.current.buttonWest.wasPressedThisFrame)) return true;
            return false;
#else
            return Input.GetKeyDown(KeyCode.E);
#endif
        }

        private void ShowPrompt(string text, Color col, float duration)
        {
            currentPrompt = text;
            promptColor = col;
            promptTimer = duration;
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(currentPrompt) || promptTimer <= 0f) return;

            GUI.depth = -100;
            var boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.alignment = TextAnchor.MiddleCenter;
            boxStyle.fontSize = 18;
            boxStyle.fontStyle = FontStyle.Bold;
            boxStyle.normal.textColor = promptColor;

            float width = 820f;
            float height = 58f;
            float x = (Screen.width - width) * 0.5f;
            float y = Screen.height - 110f;

            GUI.backgroundColor = new Color(0.06f, 0.08f, 0.12f, 0.92f);
            GUI.Box(new Rect(x, y, width, height), currentPrompt, boxStyle);
        }
    }
}
