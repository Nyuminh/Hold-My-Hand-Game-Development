using System.Collections;
using Unity.Netcode;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Bập bênh phóng Con lên ban công trong Sân Lâu Đài (Castle_SeesawCatapult):
    /// - Ban đầu nằm thăng bằng (0°).
    /// - Bên nào có người đứng nặng hơn thì thanh bập bênh nghiêng mượt về bên đó.
    /// - Khi Con đứng ở đầu Xanh (+Z) và Ba bước/nhảy lên đầu Vàng (-Z):
    ///   Ba nặng hơn -> đầu Vàng xẹp mạnh xuống (-24°) và TỰ ĐỘNG bắn Con bay vút lên ban công!
    /// - Hỗ trợ cả 2 người Co-op (Netcode) lẫn Solo Mode (bấm [E] hoặc bước lên đầu Vàng).
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class CastleSeesawCatapult : NetworkBehaviour
    {
        [Header("Catapult")]
        [SerializeField] private Transform childSeatPoint;
        [SerializeField] private Transform dadSlamPoint;
        [SerializeField] private Transform seesawBeam;
        [SerializeField] private Transform launchTargetLanding;
        [SerializeField, Min(0.1f)] private float childSeatRadius = 2.4f;
        [SerializeField, Min(0.1f)] private float dadSlamRadius = 2.6f;
        [SerializeField, Min(0.1f)] private float flightDuration = 1.15f;

        [Header("Feedback")]
        [SerializeField] private AudioSource slamAudio;
        [SerializeField] private ParticleSystem slamParticles;
        [SerializeField] private string dialogueSpeaker = "Ba";
        [SerializeField, TextArea] private string dialogueLine = "Bám chắc vào nha con yêu! Lên nào!";
        [SerializeField, Min(0f)] private float dialogueDuration = 3.2f;

        private readonly NetworkVariable<bool> m_Launched = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Quaternion m_BeamBaseRotation;
        private float m_CurrentTiltAngle = 0f;
        private float m_LaunchCooldown = 0f;
        private bool m_IsLaunchingArc = false;
        private bool m_ShowPrompt = false;
        private string m_PromptText = "";

        public bool IsLaunched => m_IsLaunchingArc || m_LaunchCooldown > 0f;

        private void Awake()
        {
            if (seesawBeam == null) seesawBeam = transform.Find("Seesaw_Beam");
            if (launchTargetLanding == null) launchTargetLanding = transform.Find("Child_Landing");
            if (seesawBeam != null)
            {
                // Luôn bắt đầu ở vị trí thăng bằng (0°)
                seesawBeam.localRotation = Quaternion.identity;
                m_BeamBaseRotation = Quaternion.identity;
            }
            var dust = transform.Find("DustStorm");
            if (dust != null) dust.gameObject.SetActive(false);
        }

        private Vector3 GetChildPadWorldPos() => transform.TransformPoint(new Vector3(0f, 0.72f, 1.95f));
        private Vector3 GetDadPadWorldPos() => transform.TransformPoint(new Vector3(0f, 0.72f, -1.95f));

        private static bool NearXZ(Vector3 a, Vector3 b, float radius)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return (dx * dx + dz * dz) <= radius * radius && Mathf.Abs(a.y - b.y) <= 2.8f;
        }

        private void Update()
        {
            if (m_LaunchCooldown > 0f) m_LaunchCooldown -= Time.deltaTime;

            Vector3 childPad = GetChildPadWorldPos();
            Vector3 dadPad = GetDadPadWorldPos();

            CharacterController dadOnPad = null;
            CharacterController childOnPad = null;
            CharacterController anyPlayerNear = null;
            CharacterController anyChildInScene = null;

            foreach (var cc in FindObjectsByType<CharacterController>())
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                var vis = cc.GetComponentInParent<PlayerRoleVisuals>();
                bool isDad = vis != null ? vis.IsDad : cc.gameObject.name.ToLower().Contains("dad");

                if (!isDad && anyChildInScene == null) anyChildInScene = cc;
                if (NearXZ(cc.transform.position, transform.position, 5.5f)) anyPlayerNear = cc;

                if (isDad && NearXZ(cc.transform.position, dadPad, dadSlamRadius))
                    dadOnPad = cc;
                else if (!isDad && NearXZ(cc.transform.position, childPad, childSeatRadius))
                    childOnPad = cc;
            }

            // 1. Tính góc nghiêng thực tế theo trọng lượng người đứng trên 2 đầu:
            //    - Không có ai: 0° (cân bằng)
            //    - Chỉ có Con (+Z): nghiêng nhẹ xuống phía Con (+14°)
            //    - Chỉ có Ba (-Z): nghiêng xuống phía Ba (-16°)
            //    - Đang phóng / Ba giậm mạnh: xẹp mạnh xuống phía Ba (-24°)
            float targetTilt = 0f;
            float tiltSpeed = 5.5f;
            if (m_IsLaunchingArc || m_LaunchCooldown > 1.2f)
            {
                targetTilt = -24f;
                tiltSpeed = 16f;
            }
            else if (dadOnPad != null && childOnPad != null)
            {
                targetTilt = -24f;
                tiltSpeed = 16f;
            }
            else if (dadOnPad != null)
            {
                targetTilt = -16f;
                tiltSpeed = 6.5f;
            }
            else if (childOnPad != null)
            {
                targetTilt = 14f;
                tiltSpeed = 6.5f;
            }

            m_CurrentTiltAngle = Mathf.Lerp(m_CurrentTiltAngle, targetTilt, Time.deltaTime * tiltSpeed);
            if (seesawBeam != null)
            {
                seesawBeam.localRotation = m_BeamBaseRotation * Quaternion.Euler(m_CurrentTiltAngle, 0f, 0f);
            }

            // 2. Hướng dẫn rõ ràng khi đứng gần bập bênh (ẩn nếu Con đã lên ban công hoặc đã gạt cần xong)
            m_ShowPrompt = false;
            var courtyard = FindFirstObjectByType<CastleCourtyardCoopController>();
            bool balconyDone = courtyard != null && courtyard.IsBalconyUnlocked;
            bool childAlreadyOnBalcony = anyChildInScene != null && anyChildInScene.transform.position.y > 27.5f;
            if (!balconyDone && !childAlreadyOnBalcony && anyPlayerNear != null && !m_IsLaunchingArc && m_LaunchCooldown <= 0f)
            {
                m_ShowPrompt = true;
                if (dadOnPad != null && childOnPad == null)
                    m_PromptText = "⚖️ Chờ Con đứng lên đầu XANH (hoặc bấm [E] để gọi Con & phóng lên Ban Công)!";
                else if (childOnPad != null && dadOnPad == null)
                    m_PromptText = "⚖️ Con đã sẵn sàng! Ba bước lên đầu VÀNG để bập bênh tự phóng Con lên Ban Công!";
                else
                    m_PromptText = "⚖️ BẬP BÊNH: Con đứng đầu XANH, Ba bước lên đầu VÀNG → bập bênh sẽ tự động bắn Con lên Ban Công!";
            }

            if (m_IsLaunchingArc || m_LaunchCooldown > 0f) return;

            bool pressedE = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame) pressedE = true;
#else
            if (Input.GetKeyDown(KeyCode.E)) pressedE = true;
#endif

            // 3. TỰ ĐỘNG PHÓNG khi cả 2 cùng đứng đúng 2 đầu (hoặc khi Ba bấm [E] trong Solo Mode)
            bool autoLaunch = (dadOnPad != null && childOnPad != null);
            bool soloELaunch = (dadOnPad != null && pressedE && anyChildInScene != null);

            if (autoLaunch || soloELaunch)
            {
                Transform targetChild = childOnPad != null ? childOnPad.transform : anyChildInScene.transform;
                TriggerCatapultLaunch(targetChild);
            }
        }

        private void TriggerCatapultLaunch(Transform childTf)
        {
            if (childTf == null || m_IsLaunchingArc) return;
            m_LaunchCooldown = 2.6f;

            bool isMultiplayer = IsSpawned && NetworkManager.Singleton != null &&
                                 NetworkManager.Singleton.IsListening &&
                                 NetworkManager.Singleton.ConnectedClientsList.Count > 1;

            if (isMultiplayer)
            {
                RequestMultiLaunchServerRpc();
            }
            else
            {
                PlayFeedback();
                StartCoroutine(ArcLaunchChildRoutine(childTf));
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestMultiLaunchServerRpc()
        {
            m_Launched.Value = true;
            BroadcastArcLaunchClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void BroadcastArcLaunchClientRpc()
        {
            if (m_IsLaunchingArc) return;
            m_LaunchCooldown = 2.6f;
            PlayFeedback();

            foreach (var cc in FindObjectsByType<CharacterController>())
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                var vis = cc.GetComponentInParent<PlayerRoleVisuals>();
                bool isDad = vis != null ? vis.IsDad : cc.gameObject.name.ToLower().Contains("dad");
                if (!isDad)
                {
                    StartCoroutine(ArcLaunchChildRoutine(cc.transform));
                    break;
                }
            }
        }

        private IEnumerator ArcLaunchChildRoutine(Transform childTf)
        {
            m_IsLaunchingArc = true;
            UISoundManager.PlaySuccess();

            Vector3 startPos = GetChildPadWorldPos() + Vector3.up * 0.35f;
            Vector3 endPos = launchTargetLanding != null
                ? launchTargetLanding.position + Vector3.up * 0.25f
                : new Vector3(8.50f, 29.25f, -118.50f);

            // Chỉ điều khiển trực tiếp transform của Child nếu là chủ sở hữu (hoặc Solo Dummy)
            var netObj = childTf.GetComponentInParent<NetworkObject>();
            bool canMoveLocally = (netObj == null || !netObj.IsSpawned || netObj.IsOwner);

            if (canMoveLocally)
            {
                var cc = childTf.GetComponent<CharacterController>();
                bool ccWas = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                var mv = childTf.GetComponent<CoreMovement>();
                bool mvWas = mv != null && mv.enabled;
                if (mv != null) { mv.ResetMovementForces(); mv.enabled = false; }

                // Nhịp chờ cực ngắn 0.12s để thấy ván xẹp xuống phía Ba trước khi bật vút lên
                yield return new WaitForSeconds(0.12f);

                float dur = Mathf.Clamp(flightDuration, 0.7f, 1.5f);
                float elapsed = 0f;
                while (elapsed < dur && childTf != null)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / dur);
                    Vector3 p = Vector3.Lerp(startPos, endPos, t);
                    p.y += Mathf.Sin(t * Mathf.PI) * 4.2f;
                    childTf.position = p;
                    yield return null;
                }

                if (childTf != null)
                {
                    childTf.position = endPos;
                    if (mv != null) { mv.enabled = mvWas; mv.SetPosition(endPos); mv.ResetMovementForces(); }
                    if (cc != null) cc.enabled = ccWas;
                }
            }
            else
            {
                yield return new WaitForSeconds(flightDuration + 0.15f);
            }

            m_IsLaunchingArc = false;
            if (IsServer && IsSpawned) m_Launched.Value = false;
        }

        private void PlayFeedback()
        {
            if (slamAudio != null) slamAudio.Play();
            if (slamParticles != null) slamParticles.Play();
            if (!string.IsNullOrEmpty(dialogueLine))
                PlayScene3ObjectiveDirector.Instance?.ShowDialog(dialogueSpeaker, dialogueLine, dialogueDuration);
        }

        private void OnGUI()
        {
            if (!m_ShowPrompt || string.IsNullOrEmpty(m_PromptText)) return;
            if (PlayScene3IntroCutscene.IsPlaying) return;
            var style = new GUIStyle(GUI.skin.box)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.93f, 0.4f) }
            };
            float w = 680f;
            float h = 42f;
            GUI.Box(new Rect((Screen.width - w) * 0.5f, Screen.height - 172f, w, h), m_PromptText, style);
        }
    }
}
