using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Vùng Chiến Thắng & Đại Kết Cục End Game trên Khinh Khí Cầu Zephyr (Zone 8 - PlayScene3).
    /// Khi hai cha con bước lên boong tàu khinh khí cầu:
    /// 1. Đồng bộ hoàn hảo qua Unity Netcode (NetworkVariable + ServerRpc/ClientRpc).
    /// 2. Cố định và chở 2 người chơi an toàn trên boong tàu.
    /// 3. Lò đốt bùng sáng, cánh quạt Zephyr quay tít, khinh khí cầu bay vút lên trời xanh xuyên qua biển mây.
    /// 4. Đại tiệc pháo hoa rực rỡ nhiều màu sắc (Vàng kim, Xanh ngọc, Đỏ thắm) nổ vang trời.
    /// 5. Chuyển đổi góc máy quay Cinematic điện ảnh từ xa chiêm ngưỡng cảnh tượng hùng vĩ.
    /// 6. Hiển thị Lời thoại phụ tử cảm động và Bảng Vinh Danh Chúc Mừng Chiến Thắng trang trọng.
    /// </summary>
    public class ZephyrVictoryClimaxManager : NetworkBehaviour
    {
        public static ZephyrVictoryClimaxManager Instance { get; private set; }

        private readonly NetworkVariable<bool> netIsVictoryTriggered = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Header("Celebration FX & Dialogue")]
        [SerializeField] private ParticleSystem[] victoryFireworks;
        [SerializeField] private AudioSource victoryMusicAudio;
        [SerializeField] private string dadSpeaker = "Ba";
        [SerializeField, TextArea] private string dadVictoryLine = "Mình làm được rồi con ơi! Lên khinh khí cầu rồi ba con mình về nhà thôi!";
        [SerializeField] private string childSpeaker = "Con";
        [SerializeField, TextArea] private string childVictoryLine = "Cảm ơn Ba! Ba con mình đã cùng nhau vượt qua tất cả rồi!";
        [SerializeField] private float dialogueDuration = 6.0f;

        [Header("Flight Parameters")]
        [SerializeField] private float ascentDuration = 18.0f;
        [SerializeField] private float targetLiftHeight = 65.0f;
        [SerializeField] private float targetForwardDistance = 90.0f;
        [SerializeField] private float maxPropellerSpeed = 720.0f;

        private Transform airshipFlightRoot;
        private List<Transform> zephyrParts = new List<Transform>();
        private List<Vector3> zephyrPartInitialLocalPositions = new List<Vector3>();
        private List<Quaternion> zephyrPartInitialLocalRotations = new List<Quaternion>();
        private List<Transform> propellerBlades = new List<Transform>();
        private Light balloonBurnerLight;
        private Vector3 initialAirshipPos;
        private Quaternion initialAirshipRot;

        private bool isLocalVictoryTriggered = false;
        private bool isCutsceneActive = false;
#pragma warning disable CS0414
        private float cutsceneTimer = 0f;
#pragma warning restore CS0414

        private Camera mainCam;
        private Vector3 originalCamPos;
        private Quaternion originalCamRot;
        private bool isCinematicCamActive = false;

        private List<CharacterController> attachedPlayers = new List<CharacterController>();
        private List<Vector3> playerOffsetsOnDeck = new List<Vector3>();

        // Procedural Fireworks
        private List<ParticleSystem> proceduralFireworks = new List<ParticleSystem>();

        // UI Banner State
        private bool showVictoryBanner = false;
        private float bannerAlpha = 0f;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            AutoSetupAirshipFlightRoot();
        }

        private void Start()
        {
            mainCam = Camera.main;
            FindAirshipPropellersAndLights();
            CreateProceduralFireworksLaunchers();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            netIsVictoryTriggered.OnValueChanged += OnNetVictoryTriggeredChanged;
            if (netIsVictoryTriggered.Value && !isCutsceneActive)
            {
                StartCoroutine(ZephyrEndgameCutsceneRoutine());
            }
        }

        public override void OnNetworkDespawn()
        {
            netIsVictoryTriggered.OnValueChanged -= OnNetVictoryTriggeredChanged;
            base.OnNetworkDespawn();
        }

        private void OnNetVictoryTriggeredChanged(bool previousValue, bool newValue)
        {
            if (newValue && !isCutsceneActive)
            {
                StartCoroutine(ZephyrEndgameCutsceneRoutine());
            }
        }

        private void AutoSetupAirshipFlightRoot()
        {
            if (airshipFlightRoot != null) return;

            var existingRoot = GameObject.Find("Zephyr_Airship_Flight_Root");
            if (existingRoot != null)
            {
                airshipFlightRoot = existingRoot.transform;
            }
            else
            {
                var rootGo = new GameObject("Zephyr_Airship_Flight_Root");
                rootGo.transform.position = transform.position;
                airshipFlightRoot = rootGo.transform;
            }

            initialAirshipPos = airshipFlightRoot.position;
            initialAirshipRot = airshipFlightRoot.rotation;

            // Tìm và ghi nhớ tất cả các bộ phận của khinh khí cầu Zephyr mà KHÔNG dùng SetParent
            // (tránh vi phạm Netcode re-parenting khi NetworkManager chưa listening hoặc trên client)
            zephyrParts.Clear();
            zephyrPartInitialLocalPositions.Clear();
            zephyrPartInitialLocalRotations.Clear();

            var allTransforms = FindObjectsByType<Transform>();
            foreach (var t in allTransforms)
            {
                if (t != null && t != airshipFlightRoot && t != transform && t.name.StartsWith("Zephyr_"))
                {
                    zephyrParts.Add(t);
                    zephyrPartInitialLocalPositions.Add(airshipFlightRoot.InverseTransformPoint(t.position));
                    zephyrPartInitialLocalRotations.Add(Quaternion.Inverse(airshipFlightRoot.rotation) * t.rotation);
                }
            }
        }

        private void FindAirshipPropellersAndLights()
        {
            propellerBlades.Clear();

            // Tìm trong danh sách các bộ phận Zephyr đã thu thập
            foreach (var t in zephyrParts)
            {
                if (t == null) continue;
                string n = t.name.ToLower();
                if (n.Contains("blade") || n.Contains("propeller") || n.Contains("tailrudder"))
                {
                    propellerBlades.Add(t);
                }
                if (balloonBurnerLight == null && (n.Contains("light") || n.Contains("warmlight") || n.Contains("burner")))
                {
                    balloonBurnerLight = t.GetComponent<Light>();
                }
            }

            if (balloonBurnerLight == null)
            {
                var lightGo = new GameObject("Zephyr_Burner_FireLight");
                lightGo.transform.SetParent(airshipFlightRoot, false);
                lightGo.transform.localPosition = new Vector3(0f, 6.0f, -2.0f);
                balloonBurnerLight = lightGo.AddComponent<Light>();
                balloonBurnerLight.type = LightType.Point;
                balloonBurnerLight.color = new Color(1f, 0.65f, 0.2f);
                balloonBurnerLight.range = 22f;
                balloonBurnerLight.intensity = 3.5f;
            }
        }

        private void CreateProceduralFireworksLaunchers()
        {
            proceduralFireworks.Clear();
            Color[] colors = new Color[]
            {
                new Color(1f, 0.88f, 0.2f),   // Golden Sun
                new Color(0.2f, 0.95f, 1f),   // Sky Cyan
                new Color(1f, 0.35f, 0.45f),  // Imperial Crimson
                new Color(0.4f, 1f, 0.5f),    // Emerald
                new Color(0.9f, 0.45f, 1f)    // Magenta Star
            };

            Vector3[] launcherOffsets = new Vector3[]
            {
                new Vector3(-5.5f, 4.0f, -2.0f),
                new Vector3(5.5f, 4.0f, -2.0f),
                new Vector3(0.0f, 5.0f, 7.0f),
                new Vector3(0.0f, 5.0f, -12.0f),
                new Vector3(-12.0f, -4.0f, 15.0f),
                new Vector3(12.0f, -4.0f, 15.0f)
            };

            for (int i = 0; i < launcherOffsets.Length; i++)
            {
                var psGo = new GameObject($"Procedural_Firework_Launcher_{i}");
                psGo.transform.SetParent(airshipFlightRoot, false);
                psGo.transform.localPosition = launcherOffsets[i];

                var ps = psGo.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.startLifetime = 2.2f;
                main.startSpeed = 24.0f;
                main.startSize = 0.55f;
                main.startColor = colors[i % colors.Length];
                main.gravityModifier = 0.35f;

                var emission = ps.emission;
                emission.enabled = true;
                emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0.0f, 45, 60) });

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Hemisphere;
                shape.radius = 0.6f;

                var colorOverLifetime = ps.colorOverLifetime;
                colorOverLifetime.enabled = true;
                Gradient grad = new Gradient();
                grad.SetKeys(
                    new GradientColorKey[] { new GradientColorKey(colors[i % colors.Length], 0f), new GradientColorKey(Color.white, 0.4f), new GradientColorKey(colors[(i + 1) % colors.Length], 1f) },
                    new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) }
                );
                colorOverLifetime.color = grad;

                var rend = psGo.GetComponent<ParticleSystemRenderer>();
                rend.material = CreateAdditiveParticleMaterial($"Mat_Firework_{i}", colors[i % colors.Length]);

                proceduralFireworks.Add(ps);
            }
        }

        private Material CreateAdditiveParticleMaterial(string name, Color tint)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Additive");
            var mat = new Material(shader);
            mat.name = name;
            mat.color = tint;
            return mat;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (isLocalVictoryTriggered || isCutsceneActive) return;

            var movement = other.GetComponent<CoreMovement>() ?? other.GetComponentInParent<CoreMovement>();
            if (movement != null)
            {
                TriggerVictoryCelebration();
            }
        }

        public void TriggerVictoryCelebration()
        {
            if (isLocalVictoryTriggered || isCutsceneActive) return;

            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                RequestVictoryServerRpc();
            }
            else
            {
                isLocalVictoryTriggered = true;
                StartCoroutine(ZephyrEndgameCutsceneRoutine());
            }
        }

        [Rpc(SendTo.Server)]
        private void RequestVictoryServerRpc()
        {
            if (netIsVictoryTriggered.Value) return;
            netIsVictoryTriggered.Value = true;
            BroadcastVictoryCutsceneRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void BroadcastVictoryCutsceneRpc()
        {
            if (!isCutsceneActive)
            {
                isLocalVictoryTriggered = true;
                StartCoroutine(ZephyrEndgameCutsceneRoutine());
            }
        }

        private IEnumerator ZephyrEndgameCutsceneRoutine()
        {
            isCutsceneActive = true;
            isLocalVictoryTriggered = true;
            Debug.Log("<color=gold>🎈🎉 [ZephyrVictoryClimaxManager] KÍCH HOẠT ĐẠI KẾT CỤC ENDGAME: KHINH KHÍ CẦU ZEPHYR CẤT CÁNH & BẮN PHÁO HOA!</color>");

            // 1. Cố định người chơi lên sàn tàu Zephyr
            AttachPlayersToDeck();

            // 2. Âm thanh chuông báo chiến thắng & còi tàu
            UISoundManager.PlaySuccess();
            if (victoryMusicAudio != null) victoryMusicAudio.Play();

            // 3. Hiện lời thoại người cha ấm áp
            if (PlayScene3ObjectiveDirector.Instance != null)
            {
                PlayScene3ObjectiveDirector.Instance.ShowDialog(dadSpeaker, dadVictoryLine, dialogueDuration);
            }

            // 4. Bật Camera điện ảnh
            SetupCinematicCamera();

            // 5. Tiến trình cất cánh, quay cánh quạt và bắn pháo hoa
            float elapsed = 0f;
            float fireworkTimer = 0f;
            int fireworkIndex = 0;
            bool childDialogueShown = false;

            while (elapsed < ascentDuration)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / ascentDuration);

                // Đường cong bay lên mượt mà (Ease-in-out)
                float t = Mathf.SmoothStep(0f, 1f, progress);

                // Khinh khí cầu bốc cao và lướt về phía chân trời mây
                float currentLift = Mathf.Lerp(0f, targetLiftHeight, t);
                float currentForward = Mathf.Lerp(0f, -targetForwardDistance, t);

                // Hiệu ứng bồng bềnh lơ lửng hữu cơ
                float bobbing = Mathf.Sin(elapsed * 1.5f) * 0.45f;
                float gentleRoll = Mathf.Sin(elapsed * 0.8f) * 2.5f;

                if (airshipFlightRoot != null)
                {
                    Vector3 targetPos = initialAirshipPos + new Vector3(0f, currentLift + bobbing, currentForward);
                    airshipFlightRoot.position = targetPos;
                    airshipFlightRoot.rotation = initialAirshipRot * Quaternion.Euler(0f, 0f, gentleRoll);

                    // Đồng bộ vị trí và góc quay của toàn bộ các bộ phận Zephyr theo airshipFlightRoot
                    for (int p = 0; p < zephyrParts.Count; p++)
                    {
                        var part = zephyrParts[p];
                        if (part != null && p < zephyrPartInitialLocalPositions.Count && p < zephyrPartInitialLocalRotations.Count)
                        {
                            part.position = airshipFlightRoot.TransformPoint(zephyrPartInitialLocalPositions[p]);
                            part.rotation = airshipFlightRoot.rotation * zephyrPartInitialLocalRotations[p];
                        }
                    }
                }

                // Cánh quạt quay tăng tốc
                float currentPropSpeed = Mathf.Lerp(60f, maxPropellerSpeed, Mathf.Clamp01(elapsed / 4.0f));
                foreach (var blade in propellerBlades)
                {
                    if (blade != null)
                    {
                        blade.Rotate(Vector3.forward, currentPropSpeed * Time.deltaTime, Space.Self);
                    }
                }

                // Lò nhiệt bùng sáng nhấp nháy ấm áp
                if (balloonBurnerLight != null)
                {
                    balloonBurnerLight.intensity = 3.5f + Mathf.PingPong(elapsed * 3f, 2.0f);
                }

                // Bắn pháo hoa liên hoàn theo từng đợt
                fireworkTimer += Time.deltaTime;
                if (fireworkTimer >= 0.75f && progress < 0.92f)
                {
                    fireworkTimer = 0f;
                    LaunchNextFirework(fireworkIndex);
                    fireworkIndex++;
                }

                // Cập nhật vị trí camera điện ảnh theo sau khinh khí cầu
                UpdateCinematicCamera(elapsed);

                // Lời thoại người con đáp lại sau 6 giây
                if (elapsed >= 6.5f && !childDialogueShown)
                {
                    childDialogueShown = true;
                    if (PlayScene3ObjectiveDirector.Instance != null)
                    {
                        PlayScene3ObjectiveDirector.Instance.ShowDialog(childSpeaker, childVictoryLine, dialogueDuration);
                    }
                }

                // Hiện bảng Chúc Mừng Chiến Thắng từ giây thứ 7 trở đi
                if (elapsed >= 7.0f)
                {
                    showVictoryBanner = true;
                    bannerAlpha = Mathf.MoveTowards(bannerAlpha, 1.0f, Time.deltaTime * 0.8f);
                }

                yield return null;
            }

            // Hoàn tất cutscene
            showVictoryBanner = true;
            bannerAlpha = 1.0f;
        }

        private void AttachPlayersToDeck()
        {
            attachedPlayers.Clear();
            playerOffsetsOnDeck.Clear();

            var allCharacters = FindObjectsByType<CharacterController>();
            Vector3 centerDeck = transform.position;

            foreach (var cc in allCharacters)
            {
                if (cc != null && Vector3.Distance(cc.transform.position, centerDeck) < 30.0f)
                {
                    // Vô hiệu hóa điều khiển và trọng lực rơi
                    var movement = cc.GetComponent<CoreMovement>();
                    if (movement != null)
                    {
                        movement.enabled = false;
                    }
                    cc.enabled = false;

                    attachedPlayers.Add(cc);
                    if (airshipFlightRoot != null)
                    {
                        Vector3 localOffset = airshipFlightRoot.InverseTransformPoint(cc.transform.position);
                        playerOffsetsOnDeck.Add(localOffset);
                    }

                    // Kích hoạt animation mừng rỡ nếu có
                    var anim = cc.GetComponentInChildren<Animator>();
                    if (anim != null)
                    {
                        anim.SetFloat("Speed", 0f);
                    }
                }
            }
        }

        private void LateUpdate()
        {
            // Cập nhật vị trí 2 nhân vật theo mặt sàn khinh khí cầu chính xác 100%
            if (isCutsceneActive && airshipFlightRoot != null)
            {
                for (int i = 0; i < attachedPlayers.Count; i++)
                {
                    if (attachedPlayers[i] != null && i < playerOffsetsOnDeck.Count)
                    {
                        attachedPlayers[i].transform.position = airshipFlightRoot.TransformPoint(playerOffsetsOnDeck[i]);
                    }
                }
            }
        }

        private void SetupCinematicCamera()
        {
            if (mainCam == null) mainCam = Camera.main;
            if (mainCam != null)
            {
                originalCamPos = mainCam.transform.position;
                originalCamRot = mainCam.transform.rotation;
                isCinematicCamActive = true;

                // Tắt script điều khiển camera thông thường để không bị giật lag
                var camCtrl = mainCam.GetComponent<CoreCameraController>();
                if (camCtrl != null) camCtrl.enabled = false;
            }
        }

        private void UpdateCinematicCamera(float elapsed)
        {
            if (!isCinematicCamActive || mainCam == null || airshipFlightRoot == null) return;

            // Góc quay điện ảnh: Lùi xa 30m, chếch góc 45 độ ngắm khinh khí cầu bay vào tầng mây
            Vector3 shipPos = airshipFlightRoot.position;
            Vector3 camTargetOffset = new Vector3(22.0f, 12.0f, 32.0f);
            Vector3 desiredCamPos = shipPos + camTargetOffset;

            mainCam.transform.position = Vector3.Lerp(mainCam.transform.position, desiredCamPos, Time.deltaTime * 2.0f);
            Vector3 lookTarget = shipPos + Vector3.up * 4.0f;
            Quaternion desiredCamRot = Quaternion.LookRotation(lookTarget - mainCam.transform.position, Vector3.up);
            mainCam.transform.rotation = Quaternion.Slerp(mainCam.transform.rotation, desiredCamRot, Time.deltaTime * 2.5f);
        }

        private void LaunchNextFirework(int index)
        {
            // 1. Particle Systems được cấu hình sẵn trong Inspector
            if (victoryFireworks != null && victoryFireworks.Length > 0)
            {
                var ps = victoryFireworks[index % victoryFireworks.Length];
                if (ps != null) ps.Play();
            }

            // 2. Procedural Fireworks đa màu sắc
            if (proceduralFireworks.Count > 0)
            {
                var pps = proceduralFireworks[index % proceduralFireworks.Count];
                if (pps != null)
                {
                    pps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    pps.Play();
                }
            }

            UISoundManager.PlayConfirm();
        }

        private void OnGUI()
        {
            if (!showVictoryBanner || bannerAlpha <= 0.01f) return;

            GUI.depth = -200;
            Color prevColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, bannerAlpha);

            float cardW = Mathf.Min(860f, Screen.width * 0.9f);
            float cardH = 260f;
            float startX = (Screen.width - cardW) * 0.5f;
            float startY = Screen.height * 0.12f;

            // Khung nền đen pha vàng kim huyền ảo
            var cardBoxStyle = new GUIStyle(GUI.skin.box);
            cardBoxStyle.normal.background = Texture2D.whiteTexture;

            GUI.backgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.94f * bannerAlpha);
            GUI.Box(new Rect(startX, startY, cardW, cardH), GUIContent.none, cardBoxStyle);

            // Viền vàng kim tinh tế
            GUI.backgroundColor = new Color(1f, 0.85f, 0.25f, 0.85f * bannerAlpha);
            GUI.Box(new Rect(startX, startY, cardW, 4f), GUIContent.none, cardBoxStyle);
            GUI.Box(new Rect(startX, startY + cardH - 4f, cardW, 4f), GUIContent.none, cardBoxStyle);

            // Tiêu đề lớn
            var titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.alignment = TextAnchor.MiddleCenter;
            titleStyle.fontSize = Mathf.RoundToInt(Screen.width > 1200 ? 32 : 24);
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.normal.textColor = new Color(1f, 0.88f, 0.25f, bannerAlpha);

            GUI.Label(new Rect(startX, startY + 18f, cardW, 42f), "✨ CHÚC MỪNG CHIẾN THẮNG! ✨", titleStyle);

            // Phụ đề cảm xúc
            var subStyle = new GUIStyle(GUI.skin.label);
            subStyle.alignment = TextAnchor.MiddleCenter;
            subStyle.fontSize = Mathf.RoundToInt(Screen.width > 1200 ? 17 : 14);
            subStyle.fontStyle = FontStyle.Normal;
            subStyle.normal.textColor = new Color(0.9f, 0.95f, 1f, bannerAlpha);

            GUI.Label(new Rect(startX + 20f, startY + 68f, cardW - 40f, 32f),
                "HAI CHA CON ĐÃ CÙNG NHAU VƯỢT QUA TẤT CẢ VỰC THẲM ĐỂ TRỞ VỀ NHÀ BÌNH AN!", subStyle);

            // Thống kê thành tích
            var statStyle = new GUIStyle(GUI.skin.label);
            statStyle.alignment = TextAnchor.MiddleCenter;
            statStyle.fontSize = 13;
            statStyle.fontStyle = FontStyle.Bold;
            statStyle.normal.textColor = new Color(0.4f, 0.9f, 0.6f, bannerAlpha);

            GUI.Label(new Rect(startX, startY + 105f, cardW, 26f),
                "🏆 3 MÀN CHƠI HOÀN THÀNH  ·  11 NHIỆM VỤ CO-OP VƯỢT QUA  ·  TÌNH PHỤ TỬ: VĨNH CỬU ❤️", statStyle);

            // Các nút lựa chọn
            float btnW = 220f;
            float btnH = 48f;
            float gap = 30f;
            float totalBtnW = btnW * 2 + gap;
            float btnStartX = startX + (cardW - totalBtnW) * 0.5f;
            float btnY = startY + 165f;

            var btnStyle = new GUIStyle(GUI.skin.button);
            btnStyle.fontSize = 14;
            btnStyle.fontStyle = FontStyle.Bold;
            btnStyle.alignment = TextAnchor.MiddleCenter;

            // Nút Về Sảnh
            GUI.backgroundColor = new Color(0.95f, 0.72f, 0.15f, bannerAlpha);
            btnStyle.normal.textColor = Color.black;
            if (GUI.Button(new Rect(btnStartX, btnY, btnW, btnH), "🏰 TRỞ VỀ SẢNH CHỜ", btnStyle))
            {
                ReturnToLobby();
            }

            // Nút Chơi Lại Màn 3
            GUI.backgroundColor = new Color(0.2f, 0.25f, 0.35f, bannerAlpha);
            btnStyle.normal.textColor = Color.white;
            if (GUI.Button(new Rect(btnStartX + btnW + gap, btnY, btnW, btnH), "🔄 CHƠI LẠI MÀN 3", btnStyle))
            {
                ReplayLevel();
            }

            GUI.color = prevColor;
        }

        private void ReturnToLobby()
        {
            UISoundManager.PlayConfirm();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                NetworkManager.Singleton.Shutdown();
            }
            SceneManager.LoadScene("LobbyScene");
        }

        private void ReplayLevel()
        {
            UISoundManager.PlayConfirm();
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
