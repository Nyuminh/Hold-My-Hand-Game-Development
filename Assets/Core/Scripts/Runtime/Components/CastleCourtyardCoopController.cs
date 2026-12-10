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
        private LineRenderer sunSealBeamCore;
        private LineRenderer moonSealBeam;
        private LineRenderer moonSealBeamCore;
        private LineRenderer leverToSunConduit;
        private LineRenderer leverToMoonConduit;
        private TMPro.TextMeshPro leverSignLabel;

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
                ShowPrompt("⚡ 👦 [E] Gạt Cần Cấp Năng Lượng cho 2 Bàn Mặt Trời (Vàng) & Mặt Trăng (Xanh) bên dưới!", new Color(1f, 0.90f, 0.25f), 0.25f);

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
            if (leverSignLabel != null)
            {
                leverSignLabel.text = "POWER ON!\nACTIVATE SUN & MOON ALTARS BELOW";
                leverSignLabel.color = new Color(0.45f, 1f, 0.62f);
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
                sunSealBeam = CreateSealBeam(sunSealPillar, "Sun_Seal_EnergyBeam", new Color(1f, 0.78f, 0.18f, 0.55f), 0.24f, 0.18f);
                sunSealBeamCore = CreateSealBeam(sunSealPillar, "Sun_Seal_EnergyBeam_Core", new Color(1f, 0.96f, 0.78f, 0.92f), 0.08f, 0.06f);
            }
            if (moonSealPillar != null && moonSealBeam == null)
            {
                moonSealBeam = CreateSealBeam(moonSealPillar, "Moon_Seal_EnergyBeam", new Color(0.20f, 0.88f, 1f, 0.55f), 0.24f, 0.18f);
                moonSealBeamCore = CreateSealBeam(moonSealPillar, "Moon_Seal_EnergyBeam_Core", new Color(0.82f, 0.98f, 1f, 0.92f), 0.08f, 0.06f);
            }
            if (balconyLever != null)
            {
                if (leverSignLabel == null)
                {
                    var signT = balconyLever.Find("Lever_Sign_Label");
                    if (signT != null) leverSignLabel = signT.GetComponent<TMPro.TextMeshPro>();
                }
                if (leverToSunConduit == null)
                {
                    leverToSunConduit = CreateSealBeam(balconyLever, "Lever_To_Sun_Conduit", new Color(1f, 0.35f, 0.22f, 0.38f), 0.10f, 0.08f);
                }
                if (leverToMoonConduit == null)
                {
                    leverToMoonConduit = CreateSealBeam(balconyLever, "Lever_To_Moon_Conduit", new Color(1f, 0.35f, 0.22f, 0.38f), 0.10f, 0.08f);
                }
            }
        }

        private LineRenderer CreateSealBeam(Transform pillar, string beamName, Color col, float startW, float endW)
        {
            var go = new GameObject(beamName);
            go.transform.SetParent(pillar, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 14;
            lr.startWidth = startW;
            lr.endWidth = endW;
            lr.useWorldSpace = true;
            lr.numCapVertices = 4;
            lr.numCornerVertices = 4;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                      ?? Shader.Find("Particles/Standard Unlit")
                      ?? Shader.Find("Sprites/Default")
                      ?? Shader.Find("Universal Render Pipeline/Unlit");
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Transparent
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);     // Additive
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;

            lr.material = mat;
            lr.startColor = col;
            lr.endColor = Color.Lerp(col, Color.white, 0.25f);
            lr.enabled = false;
            return lr;
        }

        private static void UpdateArcBeam(LineRenderer outer, LineRenderer core, Vector3 startPos, Vector3 endPos, bool active, float phaseOffset)
        {
            if (outer != null) outer.enabled = active;
            if (core != null) core.enabled = active;
            if (!active) return;

            const int count = 14;
            Vector3 mid = (startPos + endPos) * 0.5f + Vector3.up * 0.65f;
            float tNow = Time.time * 3.8f + phaseOffset;
            float pulse = 1f + Mathf.Sin(tNow * 1.4f) * 0.14f;

            if (outer != null)
            {
                outer.widthMultiplier = pulse;
                if (outer.positionCount != count) outer.positionCount = count;
            }
            if (core != null)
            {
                core.widthMultiplier = 0.9f + Mathf.Sin(tNow * 2.1f) * 0.18f;
                if (core.positionCount != count) core.positionCount = count;
            }

            for (int i = 0; i < count; i++)
            {
                float u = i / (float)(count - 1);
                float inv = 1f - u;
                // Quadratic Bezier arc từ tâm quả cầu pha lê xuống đúng tâm bệ đá
                Vector3 p = inv * inv * startPos + 2f * inv * u * mid + u * u * endPos;
                float env = Mathf.Sin(u * Mathf.PI); // 0 ở 2 đầu để bám khít quả cầu & bệ đá
                p.y += Mathf.Sin(u * 10f - tNow) * 0.045f * env;

                if (outer != null) outer.SetPosition(i, p);
                if (core != null) core.SetPosition(i, p);
            }
        }

        private void AnimateSealPillars()
        {
            Vector3 sunTarget = fatherPlate != null
                ? fatherPlate.position + Vector3.up * 0.14f
                : (centerDais != null ? centerDais.position + new Vector3(-2.2f, 0.22f, 0f) : new Vector3(-2.2f, 24.5f, -118.5f));
            Vector3 moonTarget = childPlate != null
                ? childPlate.position + Vector3.up * 0.14f
                : (centerDais != null ? centerDais.position + new Vector3(2.2f, 0.22f, 0f) : new Vector3(2.2f, 24.5f, -118.5f));

            if (sunSealPillar != null)
            {
                float speed = IsSunSealLit ? 160f : (IsBalconyUnlocked ? 55f : 12f);
                var core = sunSealPillar.Find("Rune_Core");
                if (core != null) core.Rotate(Vector3.up, speed * Time.deltaTime, Space.World);
                var ring = sunSealPillar.Find("Rune_Ring");
                if (ring != null) ring.Rotate(Vector3.up, -speed * 0.7f * Time.deltaTime, Space.World);

                Vector3 sunOrigin = core != null ? core.position : sunSealPillar.position + Vector3.up * 1.32f;
                UpdateArcBeam(sunSealBeam, sunSealBeamCore, sunOrigin, sunTarget, IsSunSealLit, 0f);
            }

            if (moonSealPillar != null)
            {
                float speed = IsMoonSealLit ? 160f : (IsBalconyUnlocked ? 55f : 12f);
                var core = moonSealPillar.Find("Rune_Core");
                if (core != null) core.Rotate(Vector3.up, speed * Time.deltaTime, Space.World);
                var ring = moonSealPillar.Find("Rune_Ring");
                if (ring != null) ring.Rotate(Vector3.up, -speed * 0.7f * Time.deltaTime, Space.World);

                Vector3 moonOrigin = core != null ? core.position : moonSealPillar.position + Vector3.up * 1.32f;
                UpdateArcBeam(moonSealBeam, moonSealBeamCore, moonOrigin, moonTarget, IsMoonSealLit, 2.1f);
            }

            // Dây dẫn năng lượng nối từ Cần Gạt Ban Công xuống 2 Bàn Tế Mặt Trời & Mặt Trăng
            if (balconyLever != null)
            {
                bool powered = IsBalconyUnlocked;
                Color sunCol = powered ? new Color(1f, 0.82f, 0.22f, 0.65f) : new Color(0.95f, 0.25f, 0.18f, 0.32f);
                Color moonCol = powered ? new Color(0.22f, 0.90f, 1f, 0.65f) : new Color(0.95f, 0.25f, 0.18f, 0.32f);

                if (leverToSunConduit != null && sunSealPillar != null)
                {
                    var sunCry = balconyLever.Find("Lever_Sun_Crystal");
                    Vector3 fromPos = sunCry != null ? sunCry.position : balconyLever.position + new Vector3(-0.45f, 0.62f, 0f);
                    var sunCore = sunSealPillar.Find("Rune_Core");
                    Vector3 toPos = sunCore != null ? sunCore.position : sunSealPillar.position + Vector3.up * 1.32f;

                    leverToSunConduit.startColor = sunCol;
                    leverToSunConduit.endColor = sunCol;
                    if (leverToSunConduit.material != null)
                    {
                        if (leverToSunConduit.material.HasProperty("_BaseColor")) leverToSunConduit.material.SetColor("_BaseColor", sunCol);
                        if (leverToSunConduit.material.HasProperty("_Color")) leverToSunConduit.material.SetColor("_Color", sunCol);
                    }
                    UpdateArcBeam(leverToSunConduit, null, fromPos, toPos, true, 0.7f);
                }

                if (leverToMoonConduit != null && moonSealPillar != null)
                {
                    var moonCry = balconyLever.Find("Lever_Moon_Crystal");
                    Vector3 fromPos = moonCry != null ? moonCry.position : balconyLever.position + new Vector3(0.45f, 0.62f, 0f);
                    var moonCore = moonSealPillar.Find("Rune_Core");
                    Vector3 toPos = moonCore != null ? moonCore.position : moonSealPillar.position + Vector3.up * 1.32f;

                    leverToMoonConduit.startColor = moonCol;
                    leverToMoonConduit.endColor = moonCol;
                    if (leverToMoonConduit.material != null)
                    {
                        if (leverToMoonConduit.material.HasProperty("_BaseColor")) leverToMoonConduit.material.SetColor("_BaseColor", moonCol);
                        if (leverToMoonConduit.material.HasProperty("_Color")) leverToMoonConduit.material.SetColor("_Color", moonCol);
                    }
                    UpdateArcBeam(leverToMoonConduit, null, fromPos, toPos, true, 1.5f);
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
