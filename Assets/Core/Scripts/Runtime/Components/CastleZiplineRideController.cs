using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Đu Dây Cáp Treo Từ Tháp Canh Sang Lâu Đài (DefenseTower to Castle Zipline).
    /// Cho phép Ba & Con trượt dây cáp băng qua hẻm núi vực sâu để đáp xuống Sân Cổng Lâu Đài.
    /// </summary>
    public class CastleZiplineRideController : NetworkBehaviour
    {
        public static CastleZiplineRideController Instance { get; private set; }

        [Header("Cable Endpoints")]
        [SerializeField] private Transform launchPoint;
        [SerializeField] private Transform landPoint;
        [SerializeField] private Transform trolleyHandle;

        [Header("Zipline Settings")]
        [SerializeField] private float rideDuration = 2.6f;
        [SerializeField] private float triggerRadius = 3.5f;
        [SerializeField] private float cableSag = 1.45f;
        [SerializeField] private float riderHangOffset = 2.15f;

        [Header("Audio & Effects")]
        [SerializeField] private AudioSource ziplineAudio;
        [SerializeField] private ParticleSystem windParticles;

        private Transform endCableAnchor;
        private ParticleSystem pulleySparks;
        private Light pulleySparkLight;
        private bool isLocalRiding = false;
        private Transform activeRider = null;
        private CoreMovement riderMovement = null;
        private bool movementWasEnabled = true;
        private Vector3 riderGrabOffset;
        private float rideProgress = 0f;
        private bool showPrompt = false;
        private CharacterController riderController;
        private Rigidbody riderBody;
        private bool controllerWasEnabled;
        private bool bodyWasKinematic;
        private Vector3 cableStartPos;
        private Vector3 cableEndPos;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            if (launchPoint == null)
            {
                var lp = transform.Find("LaunchPoint");
                if (lp != null) launchPoint = lp;
            }
            if (landPoint == null)
            {
                var lp = GameObject.Find("Castle_Zipline_LandingPad");
                if (lp != null) landPoint = lp.transform;
            }
            if (trolleyHandle == null)
            {
                var th = transform.Find("Zipline_Trolley") ?? (transform.parent != null ? transform.parent.Find("Zipline_Trolley") : null);
                if (th != null) trolleyHandle = th;
            }

            var endPost = GameObject.Find("Zipline_End_Post");
            if (endPost != null) endCableAnchor = endPost.transform;

            ComputeCableEndpoints();
            EnsurePulleySparks();
        }

        private void ComputeCableEndpoints()
        {
            cableStartPos = launchPoint != null ? launchPoint.position : transform.position + Vector3.up * 2.4f;
            if (endCableAnchor != null)
            {
                cableEndPos = endCableAnchor.position + Vector3.up * 1.15f;
            }
            else if (landPoint != null)
            {
                cableEndPos = landPoint.position + Vector3.up * 2.55f;
            }
            else
            {
                cableEndPos = cableStartPos + new Vector3(-5f, -7.5f, -14.5f);
            }
        }

        private void EnsurePulleySparks()
        {
            if (trolleyHandle == null || pulleySparks != null) return;
            var fxGo = new GameObject("Zipline_Pulley_Sparks");
            fxGo.transform.SetParent(trolleyHandle, false);
            fxGo.transform.localPosition = new Vector3(0f, 0.12f, 0f);

            pulleySparks = fxGo.AddComponent<ParticleSystem>();
            var main = pulleySparks.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.45f), new Color(1f, 0.55f, 0.15f));
            main.gravityModifier = 0.8f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = pulleySparks.emission;
            emission.rateOverTime = 55f;

            var shape = pulleySparks.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 28f;
            shape.radius = 0.08f;

            var rend = fxGo.GetComponent<ParticleSystemRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            var mat = new Material(shader);
            mat.color = new Color(1f, 0.85f, 0.3f, 1f);
            rend.material = mat;

            pulleySparkLight = fxGo.AddComponent<Light>();
            pulleySparkLight.type = LightType.Point;
            pulleySparkLight.color = new Color(1f, 0.78f, 0.3f);
            pulleySparkLight.range = 6f;
            pulleySparkLight.intensity = 0f;
        }

        private Vector3 EvaluateCablePoint(float t)
        {
            Vector3 p = Vector3.Lerp(cableStartPos, cableEndPos, t);
            // Độ võng tự nhiên của dây cáp thép (parabol)
            p.y -= cableSag * 4f * t * (1f - t);
            return p;
        }

        private void Update()
        {
            if (!isLocalRiding)
            {
                CheckNearbyPlayer();
            }
            else
            {
                UpdateRideMotion();
            }
        }

        private IEnumerator ShakeCamera(Transform cameraTransform)
        {
            Vector3 original = cameraTransform.localPosition;
            cameraTransform.localPosition = original + UnityEngine.Random.insideUnitSphere * 0.05f;
            yield return null;
            if (cameraTransform != null) cameraTransform.localPosition = original;
        }

        private void CheckNearbyPlayer()
        {
            Vector3 center = launchPoint != null ? launchPoint.position : transform.position;
            var cols = Physics.OverlapSphere(center, triggerRadius);
            Transform foundPlayer = null;

            foreach (var col in cols)
            {
                if (col.isTrigger) continue;
                Transform p = col.transform;
                while (p != null)
                {
                    string n = p.name.ToLower();
                    var net = p.GetComponent<NetworkObject>();
                    if ((n.Contains("dad") || n.Contains("son") || n.Contains("child") || n.Contains("player") || n.Contains("character")) && (net == null || !net.IsSpawned || net.IsOwner))
                    {
                        foundPlayer = p;
                        break;
                    }
                    p = p.parent;
                }
                if (foundPlayer != null) break;
            }

            if (foundPlayer != null)
            {
                showPrompt = true;
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Keyboard.current != null && (UnityEngine.InputSystem.Keyboard.current.eKey.wasPressedThisFrame || UnityEngine.InputSystem.Keyboard.current.fKey.wasPressedThisFrame))
#else
                if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.F))
#endif
                {
                    StartRide(foundPlayer);
                }
            }
            else
            {
                showPrompt = false;
            }
        }

        public void StartRide(Transform player)
        {
            if (isLocalRiding || player == null || launchPoint == null || landPoint == null) return;
            var net = player.GetComponentInParent<NetworkObject>();
            if (net != null && net.IsSpawned && !net.IsOwner) return;

            ComputeCableEndpoints();
            EnsurePulleySparks();

            activeRider = player;
            isLocalRiding = true;
            rideProgress = 0f;
            riderGrabOffset = activeRider.position - (EvaluateCablePoint(0f) - Vector3.up * riderHangOffset);

            // Tắt CoreMovement & CharacterController để không xung đột lực trọng trường khi đang trượt cáp
            riderMovement = activeRider.GetComponent<CoreMovement>();
            movementWasEnabled = riderMovement != null && riderMovement.enabled;
            if (riderMovement != null)
            {
                riderMovement.ResetMovementForces();
                riderMovement.enabled = false;
            }

            riderController = activeRider.GetComponent<CharacterController>();
            controllerWasEnabled = riderController != null && riderController.enabled;
            if (riderController != null) riderController.enabled = false;

            riderBody = activeRider.GetComponent<Rigidbody>();
            bodyWasKinematic = riderBody != null && riderBody.isKinematic;
            if (riderBody != null) riderBody.isKinematic = true;

            if (ziplineAudio != null) ziplineAudio.Play();
            if (windParticles != null) windParticles.Play();
            if (pulleySparks != null) pulleySparks.Play();
            if (pulleySparkLight != null) pulleySparkLight.intensity = 3.2f;
            UISoundManager.PlayConfirm();
            if (Camera.main != null) StartCoroutine(ShakeCamera(Camera.main.transform));

            Debug.Log("<color=cyan>🪢 [CastleZipline] BẮT ĐẦU ĐU DÂY TRƯỢT SANG LÂU ĐÀI!</color>");
        }

        private void UpdateRideMotion()
        {
            if (activeRider == null)
            {
                isLocalRiding = false;
                return;
            }

            rideProgress += Time.deltaTime / Mathf.Max(0.8f, rideDuration);
            float t = Mathf.Clamp01(rideProgress);

            // Gia tốc tự nhiên theo độ dốc: bắt đầu mượt -> tăng tốc mạnh ở giữa -> hãm êm khi gần đáp
            float accelT = t < 0.72f
                ? Mathf.Pow(t / 0.72f, 1.45f) * 0.78f
                : 0.78f + Mathf.SmoothStep(0f, 1f, (t - 0.72f) / 0.28f) * 0.22f;

            Vector3 cablePos = EvaluateCablePoint(accelT);
            Vector3 nextCablePos = EvaluateCablePoint(Mathf.Min(1f, accelT + 0.02f));
            Vector3 cableDir = (nextCablePos - cablePos).normalized;
            if (cableDir.sqrMagnitude < 0.001f) cableDir = (cableEndPos - cableStartPos).normalized;

            // 1. Ròng rọc trượt sát trên dây cáp và xoay đúng theo hướng dây
            if (trolleyHandle != null)
            {
                trolleyHandle.position = cablePos;
                trolleyHandle.rotation = Quaternion.LookRotation(cableDir, Vector3.up);
            }

            // 2. Nhân vật bám gọn dưới tay cầm ròng rọc, mặt hướng theo chiều trượt & đung đưa nhẹ tự nhiên
            float grabBlend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.14f));
            float sway = Mathf.Sin(t * Mathf.PI * 3.5f) * 0.18f * (1f - t);
            Vector3 targetRiderPos = cablePos - Vector3.up * riderHangOffset + Vector3.up * (sway * 0.25f) + riderGrabOffset * grabBlend;

            // Khi gần chạm sàn đáp (t > 0.88), hạ êm xuống mặt bệ đáp
            if (t > 0.88f && landPoint != null)
            {
                float landBlend = Mathf.SmoothStep(0f, 1f, (t - 0.88f) / 0.12f);
                Vector3 landingPos = landPoint.position + Vector3.up * 0.28f;
                targetRiderPos = Vector3.Lerp(targetRiderPos, landingPos, landBlend);
            }

            activeRider.position = targetRiderPos;

            Vector3 flatForward = new Vector3(cableDir.x, 0f, cableDir.z);
            if (flatForward.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
                activeRider.rotation = Quaternion.Slerp(activeRider.rotation, targetRot, Time.deltaTime * 8f);
            }

            if (pulleySparkLight != null)
            {
                pulleySparkLight.intensity = 2.2f + Mathf.PingPong(Time.time * 18f, 1.8f);
            }

            if (t >= 1f)
            {
                FinishRide();
            }
        }

        private void FinishRide()
        {
            isLocalRiding = false;
            if (pulleySparks != null) pulleySparks.Stop();
            if (pulleySparkLight != null) pulleySparkLight.intensity = 0f;

            Vector3 landP = landPoint != null ? landPoint.position + Vector3.up * 0.35f : (activeRider != null ? activeRider.position : transform.position);

            if (activeRider != null)
            {
                activeRider.position = landP;
                if (riderMovement != null)
                {
                    riderMovement.enabled = movementWasEnabled;
                    riderMovement.SetPosition(landP);
                    riderMovement.ResetMovementForces();
                }
                if (riderController != null) riderController.enabled = controllerWasEnabled;
                if (riderBody != null)
                {
                    riderBody.isKinematic = bodyWasKinematic;
                    if (!bodyWasKinematic && launchPoint != null && landPoint != null)
                        riderBody.AddForce((landPoint.position - launchPoint.position).normalized * 1.5f, ForceMode.Impulse);
                }

                // Chế độ Solo: đưa Child_Companion_Dummy đáp sang cùng Ba để không bị bỏ lại trên Tháp Canh
                var dummy = GameObject.Find("Child_Companion_Dummy");
                if (dummy != null && dummy.transform != activeRider)
                {
                    var dCc = dummy.GetComponent<CharacterController>();
                    if (dCc != null) dCc.enabled = false;
                    dummy.transform.position = landP + new Vector3(-1.35f, 0.1f, -0.5f);
                    if (dCc != null) dCc.enabled = true;
                }

                activeRider = null;
                riderMovement = null;
                riderController = null;
                riderBody = null;
            }

            UISoundManager.PlaySuccess();
            StartCoroutine(ResetTrolleyCoroutine());
            Debug.Log("<color=green>🏰 [CastleZipline] ĐÁP XUỐNG SÂN LÂU ĐÀI AN TOÀN!</color>");
        }

        private IEnumerator ResetTrolleyCoroutine()
        {
            yield return new WaitForSeconds(1.2f);
            if (trolleyHandle != null)
            {
                ComputeCableEndpoints();
                Vector3 dir = (cableEndPos - cableStartPos).normalized;
                float elapsed = 0f;
                Vector3 fromPos = trolleyHandle.position;
                while (elapsed < 0.7f)
                {
                    elapsed += Time.deltaTime;
                    trolleyHandle.position = Vector3.Lerp(fromPos, cableStartPos, Mathf.SmoothStep(0f, 1f, elapsed / 0.7f));
                    if (dir.sqrMagnitude > 0.001f) trolleyHandle.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    yield return null;
                }
                trolleyHandle.position = cableStartPos;
            }
        }

        private void OnGUI()
        {
            if (showPrompt && !isLocalRiding)
            {
                GUIStyle promptStyle = new GUIStyle(GUI.skin.box);
                promptStyle.fontSize = 18;
                promptStyle.fontStyle = FontStyle.Bold;
                promptStyle.normal.textColor = new Color(1f, 0.92f, 0.35f);
                promptStyle.alignment = TextAnchor.MiddleCenter;

                float w = 440f;
                float h = 48f;
                float x = (Screen.width - w) * 0.5f;
                float y = Screen.height - 175f;

                GUI.Box(new Rect(x, y, w, h), "🪢 Nhấn [E] để Đu Dây Cáp sang Lâu Đài", promptStyle);
            }
        }
    }
}
