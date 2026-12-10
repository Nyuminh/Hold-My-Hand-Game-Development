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
        private float cinematicElapsed = 0f;
        private readonly List<Behaviour> disabledCamBehaviours = new List<Behaviour>();

        private List<CharacterController> attachedPlayers = new List<CharacterController>();
        private List<Vector3> playerOffsetsOnDeck = new List<Vector3>();
        private List<Quaternion> playerLocalRotsOnDeck = new List<Quaternion>();
        private List<Animator> attachedAnimators = new List<Animator>();

        private Transform redPlate0;
        private Transform redPlate1;
        private float bothOnRedPlatesTimer = 0f;
        private string boardingStatusPrompt = "";

        // Procedural Fireworks, Sky Lanterns, Burner Flame & Golden-Hour Cinema
        private List<ParticleSystem> proceduralFireworks = new List<ParticleSystem>();
        private List<Light> fireworkFlashLights = new List<Light>();
        private List<Vector3> fireworkBaseOffsets = new List<Vector3>();
        private ParticleSystem burnerFlamePs;
        private ParticleSystem slipstreamTrailPs;
        private List<Transform> skyLanterns = new List<Transform>();
        private List<float> lanternSeeds = new List<float>();
        private Texture2D cachedGlowTexture;
        private bool originalFogEnabled;
        private float originalFogStart;
        private float originalFogEnd;
        private float originalFogDensity;
        private bool fogSaved;
        private Light mainDirectionalLight;
        private Color originalSunColor;
        private float originalSunIntensity;
        private Color originalAmbientColor;
        private bool lightingSaved;

        // UI Banner & Cinema Letterbox State
        private bool showVictoryBanner = false;
        private float bannerAlpha = 0f;
        private float letterboxAlpha = 0f;
        private string activeMovieCaption = "";
        private float activeCaptionAlpha = 0f;
        private float ignitionShake = 0f;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            AutoSetupAirshipFlightRoot();
        }

        private void Start()
        {
            mainCam = Camera.main;
            var p0 = GameObject.Find("Zephyr_Plate_0");
            var p1 = GameObject.Find("Zephyr_Plate_1");
            if (p0 != null) redPlate0 = p0.transform;
            if (p1 != null) redPlate1 = p1.transform;
            FindAirshipPropellersAndLights();
            CreateProceduralFireworksLaunchers();
            CreateAirshipTakeoffVFX();
        }

        private void CreateAirshipTakeoffVFX()
        {
            if (airshipFlightRoot == null) return;

            // 1. Ngọn lửa lò đốt khinh khí cầu bùng cháy ấm áp dưới quả cầu
            var burnerGo = new GameObject("Zephyr_Burner_Flame");
            burnerGo.transform.SetParent(airshipFlightRoot, false);
            burnerGo.transform.localPosition = new Vector3(0f, 4.6f, -0.5f);
            burnerGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            burnerFlamePs = burnerGo.AddComponent<ParticleSystem>();
            burnerFlamePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var bMain = burnerFlamePs.main;
            bMain.loop = true;
            bMain.playOnAwake = false;
            bMain.duration = 2.0f;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 8.5f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            bMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.45f), new Color(1f, 0.42f, 0.08f));
            var bEmit = burnerFlamePs.emission;
            bEmit.rateOverTime = 45f;
            var bShape = burnerFlamePs.shape;
            bShape.shapeType = ParticleSystemShapeType.Cone;
            bShape.angle = 14f;
            bShape.radius = 0.45f;
            var bRend = burnerGo.GetComponent<ParticleSystemRenderer>();
            bRend.material = CreateAdditiveParticleMaterial("Mat_Zephyr_BurnerFlame", new Color(1f, 0.65f, 0.18f));

            // 2. Dải bụi sao vàng lấp lánh kéo theo sau đuôi khinh khí cầu khi bay vút lên trời
            var trailGo = new GameObject("Zephyr_Flight_SparkleTrail");
            trailGo.transform.SetParent(airshipFlightRoot, false);
            trailGo.transform.localPosition = new Vector3(0f, 3.2f, 6.5f);
            slipstreamTrailPs = trailGo.AddComponent<ParticleSystem>();
            slipstreamTrailPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var tMain = slipstreamTrailPs.main;
            tMain.loop = true;
            tMain.playOnAwake = false;
            tMain.duration = 4.0f;
            tMain.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
            tMain.startSpeed = new ParticleSystem.MinMaxCurve(1.0f, 3.0f);
            tMain.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            tMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.88f, 0.35f), new Color(0.55f, 0.92f, 1f));
            tMain.simulationSpace = ParticleSystemSimulationSpace.World;
            var tEmit = slipstreamTrailPs.emission;
            tEmit.rateOverTime = 42f;
            var tShape = slipstreamTrailPs.shape;
            tShape.shapeType = ParticleSystemShapeType.Box;
            tShape.scale = new Vector3(7.5f, 4.5f, 2.0f);
            var tRend = trailGo.GetComponent<ParticleSystemRenderer>();
            tRend.material = CreateAdditiveParticleMaterial("Mat_Zephyr_Slipstream", new Color(1f, 0.88f, 0.45f));
        }

        private void SpawnSkyLanterns()
        {
            if (skyLanterns.Count > 0 || airshipFlightRoot == null) return;

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var lanternMat = new Material(shader) { name = "Mat_SkyLantern_Glow", color = new Color(1f, 0.72f, 0.25f) };
            lanternMat.EnableKeyword("_EMISSION");
            lanternMat.SetColor("_EmissionColor", new Color(1f, 0.62f, 0.16f) * 3.8f);

            Vector3 origin = airshipFlightRoot.position;
            for (int i = 0; i < 36; i++)
            {
                var lantern = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                lantern.name = $"Zephyr_SkyLantern_{i}";
                Destroy(lantern.GetComponent<Collider>());
                lantern.GetComponent<MeshRenderer>().sharedMaterial = lanternMat;

                float ang = (i / 36f) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.25f, 0.25f);
                float dist = UnityEngine.Random.Range(10f, 48f);
                float yOff = UnityEngine.Random.Range(-8f, 22f);
                lantern.transform.position = origin + new Vector3(Mathf.Cos(ang) * dist, yOff, Mathf.Sin(ang) * dist - UnityEngine.Random.Range(0f, 35f));
                float s = UnityEngine.Random.Range(0.45f, 0.95f);
                lantern.transform.localScale = new Vector3(s * 0.72f, s * 0.95f, s * 0.72f);

                // Gắn thêm đèn PointLight ấm cho vài đèn trời gần nhất
                if (i % 6 == 0)
                {
                    var pl = lantern.AddComponent<Light>();
                    pl.type = LightType.Point;
                    pl.color = new Color(1f, 0.68f, 0.22f);
                    pl.range = 14f;
                    pl.intensity = 2.4f;
                }

                skyLanterns.Add(lantern.transform);
                lanternSeeds.Add(UnityEngine.Random.Range(0f, 100f));
            }
        }

        private void UpdateSkyLanterns(float dt)
        {
            for (int i = 0; i < skyLanterns.Count; i++)
            {
                var t = skyLanterns[i];
                if (t == null) continue;
                float seed = lanternSeeds[i];
                float riseSpeed = 2.8f + (i % 5) * 0.55f;
                float swayX = Mathf.Sin(Time.time * 1.1f + seed) * 1.4f;
                float swayZ = Mathf.Cos(Time.time * 0.9f + seed) * 1.4f;
                t.position += new Vector3(swayX * dt, riseSpeed * dt, (-2.8f + swayZ) * dt);
                t.Rotate(Vector3.up, 22f * dt, Space.World);
            }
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

            // Tìm và ghi nhớ tất cả các bộ phận của khinh khí cầu Zephyr (BAO GỒM CẢ Zephyr_Deck là transform này!)
            // Chỉ lấy các node top-level để tránh nhân đôi biến đổi parent + child.
            zephyrParts.Clear();
            zephyrPartInitialLocalPositions.Clear();
            zephyrPartInitialLocalRotations.Clear();

            var candidateSet = new HashSet<Transform>();
            var allTransforms = FindObjectsByType<Transform>();
            Vector3 deckCenter = transform.position;

            foreach (var t in allTransforms)
            {
                if (t == null || t == airshipFlightRoot) continue;
                // Không kéo theo cầu dẫn cố định ở bến tàu
                if (t.name.Contains("ChasmBridge") || t.name.Contains("Boarding_Gangway") || t.name.Contains("Approach_Beacon"))
                    continue;
                bool isZephyrPart = (t == transform) || t.name.StartsWith("Zephyr_");
                // Bao gồm cả các rương/thảm/đạo cụ đặt trực tiếp trên sàn Zephyr_Deck (không bị rớt lại trên không)
                bool isDeckProp = !isZephyrPart &&
                    (t.name.Contains("Chest") || t.name.Contains("Carpet") || t.name.Contains("Rug")) &&
                    Mathf.Abs(t.position.y - deckCenter.y) < 3.5f &&
                    Vector2.Distance(new Vector2(t.position.x, t.position.z), new Vector2(deckCenter.x, deckCenter.z)) < 9.5f;

                if (isZephyrPart || isDeckProp)
                {
                    candidateSet.Add(t);
                }
            }

            foreach (var t in candidateSet)
            {
                // Bỏ qua nếu cha của nó đã nằm trong candidateSet (tránh move 2 lần)
                bool ancestorIncluded = false;
                Transform p = t.parent;
                while (p != null)
                {
                    if (candidateSet.Contains(p))
                    {
                        ancestorIncluded = true;
                        break;
                    }
                    p = p.parent;
                }
                if (ancestorIncluded) continue;

                zephyrParts.Add(t);
                zephyrPartInitialLocalPositions.Add(airshipFlightRoot.InverseTransformPoint(t.position));
                zephyrPartInitialLocalRotations.Add(Quaternion.Inverse(airshipFlightRoot.rotation) * t.rotation);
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

        private Texture2D GetOrCreateGlowTexture()
        {
            if (cachedGlowTexture != null) return cachedGlowTexture;
            const int size = 64;
            cachedGlowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            cachedGlowTexture.wrapMode = TextureWrapMode.Clamp;
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    cachedGlowTexture.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            cachedGlowTexture.Apply();
            return cachedGlowTexture;
        }

        private void CreateProceduralFireworksLaunchers()
        {
            proceduralFireworks.Clear();
            fireworkFlashLights.Clear();
            fireworkBaseOffsets.Clear();

            Color[] colors = new Color[]
            {
                new Color(1f, 0.85f, 0.15f),   // Golden Sun
                new Color(1f, 0.22f, 0.35f),   // Festival Crimson
                new Color(0.15f, 0.92f, 1f),   // Electric Cyan
                new Color(0.35f, 1f, 0.45f),   // Emerald Spark
                new Color(1f, 0.35f, 0.95f),   // Royal Magenta
                new Color(1f, 0.55f, 0.12f)    // Tangerine Flame
            };

            // 12 điểm nổ pháo hoa hoành tráng bao quanh khinh khí cầu và trên nền trời rộng
            Vector3[] launcherOffsets = new Vector3[]
            {
                new Vector3(-11f, 10f, -6f),
                new Vector3(11f, 10f, -6f),
                new Vector3(-16f, 16f, 8f),
                new Vector3(16f, 16f, 8f),
                new Vector3(0f, 20f, -18f),
                new Vector3(-22f, 14f, -14f),
                new Vector3(22f, 14f, -14f),
                new Vector3(-10f, 24f, 16f),
                new Vector3(10f, 24f, 16f),
                new Vector3(-26f, 8f, 4f),
                new Vector3(26f, 8f, 4f),
                new Vector3(0f, 26f, 4f)
            };

            for (int i = 0; i < launcherOffsets.Length; i++)
            {
                Color primary = colors[i % colors.Length];
                Color secondary = colors[(i + 2) % colors.Length];

                var psGo = new GameObject($"Procedural_Firework_Launcher_{i}");
                psGo.transform.SetParent(airshipFlightRoot, false);
                psGo.transform.localPosition = launcherOffsets[i];

                var ps = psGo.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.duration = 2.6f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(14.0f, 28.0f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
                main.startColor = primary;
                main.gravityModifier = 0.42f;
                main.maxParticles = 300;
                main.simulationSpace = ParticleSystemSimulationSpace.World;

                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.SetBursts(new ParticleSystem.Burst[]
                {
                    new ParticleSystem.Burst(0.0f, 110, 150),
                    new ParticleSystem.Burst(0.22f, 45, 65)
                });

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.85f;

                // Giảm tốc nhanh tạo hình tán pháo hoa nở bung rực rỡ
                var limitVel = ps.limitVelocityOverLifetime;
                limitVel.enabled = true;
                limitVel.dampen = 0.08f;
                limitVel.limit = 10f;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                AnimationCurve sizeCurve = new AnimationCurve(
                    new Keyframe(0f, 0.5f),
                    new Keyframe(0.15f, 1.25f),
                    new Keyframe(0.75f, 0.8f),
                    new Keyframe(1f, 0.0f)
                );
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

                var colorOverLifetime = ps.colorOverLifetime;
                colorOverLifetime.enabled = true;
                Gradient grad = new Gradient();
                grad.SetKeys(
                    new GradientColorKey[]
                    {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(primary, 0.2f),
                        new GradientColorKey(secondary, 0.72f),
                        new GradientColorKey(Color.white, 1f)
                    },
                    new GradientAlphaKey[]
                    {
                        new GradientAlphaKey(1f, 0f),
                        new GradientAlphaKey(1f, 0.65f),
                        new GradientAlphaKey(0f, 1f)
                    }
                );
                colorOverLifetime.color = grad;

                // Đuôi sao băng kéo dài sau từng tia pháo hoa
                var trails = ps.trails;
                trails.enabled = true;
                trails.ratio = 0.65f;
                trails.lifetime = 0.32f;
                trails.minVertexDistance = 0.25f;
                trails.dieWithParticles = true;
                trails.inheritParticleColor = true;
                AnimationCurve trailWidth = new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(1f, 0f));
                trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, trailWidth);

                var mat = CreateAdditiveParticleMaterial($"Mat_Firework_{i}", primary);
                var rend = psGo.GetComponent<ParticleSystemRenderer>();
                rend.material = mat;
                rend.trailMaterial = mat;

                // Ánh chớp PointLight mỗi khi pháo hoa nổ
                var flash = psGo.AddComponent<Light>();
                flash.type = LightType.Point;
                flash.color = primary;
                flash.range = 42f;
                flash.intensity = 0f;

                proceduralFireworks.Add(ps);
                fireworkFlashLights.Add(flash);
                fireworkBaseOffsets.Add(launcherOffsets[i]);
            }
        }

        private Material CreateAdditiveParticleMaterial(string name, Color tint)
        {
            // Dùng Sprites/Default để LUÔN hỗ trợ alpha tròn mềm trong URP (không bao giờ bị ô vuông trắng đục!)
            var shader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = new Material(shader);
            mat.name = name;
            Texture2D glowTex = GetOrCreateGlowTexture();
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", glowTex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", glowTex);
            Color c = new Color(Mathf.Clamp01(tint.r), Mathf.Clamp01(tint.g), Mathf.Clamp01(tint.b), 0.95f);
            mat.color = c;
            mat.renderQueue = 3000;
            return mat;
        }

        private bool IsCharacterOnRedPad(Transform t)
        {
            if (t == null) return false;
            Vector3 p = t.position;
            const float padRadius = 1.65f;
            const float maxDy = 2.4f;

            if (redPlate0 != null)
            {
                if (Mathf.Abs(p.y - redPlate0.position.y) <= maxDy &&
                    Vector2.Distance(new Vector2(p.x, p.z), new Vector2(redPlate0.position.x, redPlate0.position.z)) <= padRadius)
                    return true;
            }
            if (redPlate1 != null)
            {
                if (Mathf.Abs(p.y - redPlate1.position.y) <= maxDy &&
                    Vector2.Distance(new Vector2(p.x, p.z), new Vector2(redPlate1.position.x, redPlate1.position.z)) <= padRadius)
                    return true;
            }
            // Fallback nếu chưa tìm thấy 2 tấm đỏ
            if (redPlate0 == null && redPlate1 == null)
            {
                return Mathf.Abs(p.y - transform.position.y) <= 2.5f &&
                       Vector2.Distance(new Vector2(p.x, p.z), new Vector2(transform.position.x, transform.position.z)) <= 2.8f;
            }
            return false;
        }

        private void Update()
        {
            if (isLocalVictoryTriggered || isCutsceneActive)
            {
                boardingStatusPrompt = "";
                return;
            }

            // Chỉ kiểm tra khi có ít nhất 1 nhân vật ở gần boong phi thuyền
            Vector3 deckCenter = transform.position;
            var allCharacters = FindObjectsByType<CharacterController>();
            bool dadOnRed = false;
            bool childOnRed = false;
            bool anyNearDeck = false;

            for (int i = 0; i < allCharacters.Length; i++)
            {
                var cc = allCharacters[i];
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;

                float distToDeck = Vector3.Distance(cc.transform.position, deckCenter);
                if (distToDeck < 14f) anyNearDeck = true;
                if (distToDeck > 10f) continue;

                string n = cc.gameObject.name.ToLowerInvariant();
                bool isChild = n.Contains("child") || n.Contains("son") || n.Contains("con");
                bool isDad = n.Contains("dad") || n.Contains("father") || n.Contains("cha") || !isChild;

                if (IsCharacterOnRedPad(cc.transform))
                {
                    if (isChild) childOnRed = true;
                    else if (isDad) dadOnRed = true;
                }
            }

            if (dadOnRed && childOnRed)
            {
                bothOnRedPlatesTimer += Time.deltaTime;
                boardingStatusPrompt = "🎈 CẢ HAI CHA CON ĐÃ SẴN SÀNG! KHINH KHÍ CẦU ĐANG CẤT CÁNH...";
                if (bothOnRedPlatesTimer >= 0.35f)
                {
                    boardingStatusPrompt = "";
                    TriggerVictoryCelebration();
                }
            }
            else
            {
                bothOnRedPlatesTimer = 0f;
                if (dadOnRed && !childOnRed)
                    boardingStatusPrompt = "🎈 👨 Ba đã lên bục đỏ! Đang chờ 👦 Con cùng bước lên bục đỏ để cất cánh!";
                else if (childOnRed && !dadOnRed)
                    boardingStatusPrompt = "🎈 👦 Con đã lên bục đỏ! Đang chờ 👨 Ba cùng bước lên bục đỏ để cất cánh!";
                else if (anyNearDeck)
                    boardingStatusPrompt = "🎈 Cả 👨 Ba và 👦 Con cùng bước lên 2 BỤC ĐỎ trên boong để khinh khí cầu cất cánh!";
                else
                    boardingStatusPrompt = "";
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            // Điều kiện cất cánh được kiểm soát chặt trong Update(): bắt buộc CẢ Cha và Con đều đứng lên 2 bục đỏ!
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

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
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

            // 1. Cố định người chơi lên sàn tàu Zephyr & mở khóa con trỏ khi xong
            AttachPlayersToDeck();

            // 2. Âm thanh chiến thắng + Bật lửa lò đốt + Bụi sao bay + 36 Đèn Trời (Sky Lanterns) bay lên trời!
            UISoundManager.PlaySuccess();
            if (victoryMusicAudio != null) victoryMusicAudio.Play();
            if (burnerFlamePs != null) burnerFlamePs.Play();
            if (slipstreamTrailPs != null) slipstreamTrailPs.Play();
            SpawnSkyLanterns();
            ignitionShake = 0.45f;

            // 3. Bật Camera điện ảnh, TẮT HẲN sương mù & chuyển ánh sáng hoàng hôn để nhìn rõ khinh khí cầu + pháo hoa
            SetupCinematicCamera();
            if (!fogSaved)
            {
                originalFogEnabled = RenderSettings.fog;
                originalFogStart = RenderSettings.fogStartDistance;
                originalFogEnd = RenderSettings.fogEndDistance;
                originalFogDensity = RenderSettings.fogDensity;
                fogSaved = true;
            }
            RenderSettings.fog = false;

            // Ẩn các cục khói/mù tĩnh Zephyr_Smoke_* nếu có quanh khinh khí cầu
            for (int p = 0; p < zephyrParts.Count; p++)
            {
                if (zephyrParts[p] != null && zephyrParts[p].name.StartsWith("Zephyr_Smoke_"))
                {
                    zephyrParts[p].gameObject.SetActive(false);
                }
            }
            if (!lightingSaved)
            {
                foreach (var l in FindObjectsByType<Light>())
                {
                    if (l.type == LightType.Directional && l.enabled)
                    {
                        mainDirectionalLight = l;
                        originalSunColor = l.color;
                        originalSunIntensity = l.intensity;
                        break;
                    }
                }
                originalAmbientColor = RenderSettings.ambientLight;
                lightingSaved = true;
            }

            // Bắn loạt pháo hoa mở màn rực rỡ (tên lửa vút lên rồi nổ bung!)
            StartCoroutine(LaunchFireworkRocketCoroutine(0));
            StartCoroutine(LaunchFireworkRocketCoroutine(1));
            StartCoroutine(LaunchFireworkRocketCoroutine(4));

            // 4. Tiến trình cất cánh điện ảnh (18 giây + vòng lặp lơ lửng bất tận phía sau)
            float elapsed = 0f;
            float fireworkTimer = 0f;
            int fireworkIndex = 0;

            while (true)
            {
                elapsed += Time.deltaTime;
                cutsceneTimer = elapsed;
                float progress = Mathf.Clamp01(elapsed / ascentDuration);

                // Đường cong bay lên mượt mà — Mũi tàu hướng +Z (đuôi Zephyr_SternBulwark_LowBack ở -Z) nên tiến về +Z!
                float t = Mathf.SmoothStep(0f, 1f, progress);
                float extraGlide = elapsed > ascentDuration ? (elapsed - ascentDuration) * 1.2f : 0f;

                float currentLift = Mathf.Lerp(0f, targetLiftHeight, t) + Mathf.Sin(elapsed * 0.7f) * 0.6f;
                float currentForward = Mathf.Lerp(0f, targetForwardDistance, t) + extraGlide;
                cinematicElapsed = elapsed;

                float bobbing = Mathf.Sin(elapsed * 1.4f) * 0.42f;
                float gentleRoll = Mathf.Sin(elapsed * 0.75f) * 2.2f;
                float gentlePitch = Mathf.Sin(elapsed * 0.55f) * 1.5f;

                if (airshipFlightRoot != null)
                {
                    Vector3 targetPos = initialAirshipPos + new Vector3(0f, currentLift + bobbing, currentForward);
                    airshipFlightRoot.position = targetPos;
                    airshipFlightRoot.rotation = initialAirshipRot * Quaternion.Euler(gentlePitch, 0f, gentleRoll);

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
                float currentPropSpeed = Mathf.Lerp(90f, maxPropellerSpeed, Mathf.Clamp01(elapsed / 3.0f));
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
                    balloonBurnerLight.intensity = 5.5f + Mathf.PingPong(elapsed * 5f, 3.2f);
                }

                // Đèn trời bay bổng lên trời cao
                UpdateSkyLanterns(Time.deltaTime);

                // Đẩy lùi sương mù & chuyển ánh sáng sang Hoàng Hôn Vàng Kim (Golden Hour) để pháo hoa và đèn trời nổi bần bật!
                float sunsetT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 6.0f));
                if (RenderSettings.fog)
                {
                    RenderSettings.fogStartDistance = Mathf.Lerp(originalFogStart, 460f, sunsetT);
                    RenderSettings.fogEndDistance = Mathf.Lerp(originalFogEnd, 1500f, sunsetT);
                    RenderSettings.fogDensity = Mathf.Lerp(originalFogDensity, 0.0009f, sunsetT);
                }
                if (mainDirectionalLight != null)
                {
                    mainDirectionalLight.color = Color.Lerp(originalSunColor, new Color(1f, 0.68f, 0.36f), sunsetT);
                    mainDirectionalLight.intensity = Mathf.Lerp(originalSunIntensity, Mathf.Max(0.75f, originalSunIntensity * 0.72f), sunsetT);
                }
                RenderSettings.ambientLight = Color.Lerp(originalAmbientColor, new Color(0.24f, 0.22f, 0.34f), sunsetT * 0.7f);

                // Bắn pháo hoa tên lửa liên hoàn (đỉnh cao Grand Finale Barrage từ giây 9 -> 15!)
                float interval = (elapsed >= 9.0f && elapsed <= 15.5f) ? 0.32f : (elapsed > ascentDuration ? 0.95f : 0.48f);
                fireworkTimer += Time.deltaTime;
                if (fireworkTimer >= interval)
                {
                    fireworkTimer = 0f;
                    StartCoroutine(LaunchFireworkRocketCoroutine(fireworkIndex));
                    if (elapsed <= 16.0f) StartCoroutine(LaunchFireworkRocketCoroutine(fireworkIndex + 5));
                    if (elapsed >= 9.0f && elapsed <= 15.5f) StartCoroutine(LaunchFireworkRocketCoroutine(fireworkIndex + 9));
                    fireworkIndex++;
                }

                // Tắt dần ánh chớp đèn pháo hoa & rung máy khi khởi động
                for (int fl = 0; fl < fireworkFlashLights.Count; fl++)
                {
                    if (fireworkFlashLights[fl] != null && fireworkFlashLights[fl].intensity > 0.01f)
                    {
                        fireworkFlashLights[fl].intensity = Mathf.MoveTowards(fireworkFlashLights[fl].intensity, 0f, Time.deltaTime * 15f);
                    }
                }
                if (ignitionShake > 0f) ignitionShake = Mathf.MoveTowards(ignitionShake, 0f, Time.deltaTime * 0.35f);

                // Dải Letterbox điện ảnh + Phụ đề phim cảm xúc
                letterboxAlpha = Mathf.MoveTowards(letterboxAlpha, 1f, Time.deltaTime * 1.4f);
                if (elapsed >= 0.6f && elapsed < 4.8f)
                {
                    activeMovieCaption = $"👨 {dadSpeaker}: \"{dadVictoryLine}\"";
                    activeCaptionAlpha = Mathf.MoveTowards(activeCaptionAlpha, 1f, Time.deltaTime * 2.5f);
                }
                else if (elapsed >= 5.2f && elapsed < 9.5f)
                {
                    activeMovieCaption = $"👦 {childSpeaker}: \"{childVictoryLine}\"";
                    activeCaptionAlpha = Mathf.MoveTowards(activeCaptionAlpha, 1f, Time.deltaTime * 2.5f);
                }
                else if (elapsed >= 9.8f && elapsed < 12.6f)
                {
                    activeMovieCaption = "✨  H O L D   M Y   H A N D  ·  H À N H   T R Ì N H   T R Ọ N   V Ẹ N  ✨";
                    activeCaptionAlpha = Mathf.MoveTowards(activeCaptionAlpha, 1f, Time.deltaTime * 2.2f);
                }
                else
                {
                    activeCaptionAlpha = Mathf.MoveTowards(activeCaptionAlpha, 0f, Time.deltaTime * 2.5f);
                }

                // Cập nhật camera được thực hiện trong LateUpdate() để không bị script khác ghi đè

                // Hiện bảng Chúc Mừng Chiến Thắng thanh lịch sau khi đã thưởng thức trọn cảnh đẹp (từ giây 12.5)
                if (elapsed >= 12.5f)
                {
                    showVictoryBanner = true;
                    bannerAlpha = Mathf.MoveTowards(bannerAlpha, 1.0f, Time.deltaTime * 0.75f);
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }

                yield return null;
            }
        }

        private IEnumerator LaunchFireworkRocketCoroutine(int index)
        {
            if (proceduralFireworks.Count == 0 || airshipFlightRoot == null) yield break;

            int idx = index % proceduralFireworks.Count;
            var pps = proceduralFireworks[idx];
            if (pps == null) yield break;

            Vector3 baseOff = idx < fireworkBaseOffsets.Count ? fireworkBaseOffsets[idx] : new Vector3(12f, 14f, 0f);
            Vector3 targetLocal = baseOff + new Vector3(
                UnityEngine.Random.Range(-5.5f, 5.5f),
                UnityEngine.Random.Range(-2.0f, 6.0f),
                UnityEngine.Random.Range(-5.5f, 5.5f)
            );
            Vector3 startWorld = airshipFlightRoot.TransformPoint(targetLocal + Vector3.down * 22f);

            // Tạo quả tên lửa pháo hoa sáng rực bay vút lên trời trước khi nổ bung!
            var rocket = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            rocket.name = "Firework_Rocket_Streak";
            Destroy(rocket.GetComponent<Collider>());
            rocket.transform.localScale = Vector3.one * 0.42f;
            rocket.transform.position = startWorld;

            var tr = rocket.AddComponent<TrailRenderer>();
            tr.time = 0.35f;
            tr.startWidth = 0.32f;
            tr.endWidth = 0.02f;
            tr.material = CreateAdditiveParticleMaterial("Mat_RocketTrail", new Color(1f, 0.85f, 0.35f));
            rocket.GetComponent<MeshRenderer>().sharedMaterial = tr.material;

            float flyDur = UnityEngine.Random.Range(0.42f, 0.62f);
            float t = 0f;
            while (t < flyDur)
            {
                t += Time.deltaTime;
                if (airshipFlightRoot == null) break;
                Vector3 endWorld = airshipFlightRoot.TransformPoint(targetLocal);
                float ease = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / flyDur), 2f);
                rocket.transform.position = Vector3.Lerp(startWorld, endWorld, ease);
                yield return null;
            }

            if (rocket != null) Destroy(rocket, 0.25f);
            LaunchNextFireworkAt(idx, targetLocal);
        }

        private void LaunchNextFireworkAt(int idx, Vector3 targetLocal)
        {
            if (victoryFireworks != null && victoryFireworks.Length > 0)
            {
                var ps = victoryFireworks[idx % victoryFireworks.Length];
                if (ps != null) ps.Play();
            }

            if (idx >= 0 && idx < proceduralFireworks.Count && proceduralFireworks[idx] != null)
            {
                var pps = proceduralFireworks[idx];
                pps.transform.localPosition = targetLocal;
                pps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                pps.Play();
            }
            if (idx >= 0 && idx < fireworkFlashLights.Count && fireworkFlashLights[idx] != null)
            {
                fireworkFlashLights[idx].intensity = 12f;
            }
            UISoundManager.PlayConfirm();
        }

        private static void ForceAnimatorIdle(Animator anim)
        {
            if (anim == null || !anim.isActiveAndEnabled) return;
            foreach (var p in anim.parameters)
            {
                switch (p.type)
                {
                    case AnimatorControllerParameterType.Float:
                        if (p.name.Contains("Speed") || p.name.Contains("Velocity") || p.name.Contains("Move") || p.name.Contains("Input"))
                            anim.SetFloat(p.name, 0f);
                        break;
                    case AnimatorControllerParameterType.Bool:
                        if (p.name.Contains("Grounded"))
                            anim.SetBool(p.name, true);
                        else if (p.name.Contains("Jump") || p.name.Contains("Fall") || p.name.Contains("Run") || p.name.Contains("Sprint") || p.name.Contains("Move") || p.name.Contains("Walk"))
                            anim.SetBool(p.name, false);
                        break;
                }
            }
        }

        private void AttachPlayersToDeck()
        {
            attachedPlayers.Clear();
            playerOffsetsOnDeck.Clear();
            playerLocalRotsOnDeck.Clear();
            attachedAnimators.Clear();

            var allCharacters = FindObjectsByType<CharacterController>();
            Vector3 centerDeck = transform.position;

            foreach (var cc in allCharacters)
            {
                if (cc != null && cc.gameObject.activeInHierarchy && Vector3.Distance(cc.transform.position, centerDeck) < 30.0f)
                {
                    // Vô hiệu hóa toàn bộ di chuyển, input và trọng lực để 2 cha con đứng yên trang trọng trên boong
                    var movement = cc.GetComponent<CoreMovement>();
                    if (movement != null) movement.enabled = false;

                    var rb = cc.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.isKinematic = true;
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }

#if ENABLE_INPUT_SYSTEM
                    var pi = cc.GetComponent<PlayerInput>();
                    if (pi != null) pi.enabled = false;
#endif
                    cc.enabled = false;

                    // Quay mặt 2 cha con hướng về mũi phi thuyền (+Z) đứng ngay ngắn
                    cc.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

                    attachedPlayers.Add(cc);
                    if (airshipFlightRoot != null)
                    {
                        playerOffsetsOnDeck.Add(airshipFlightRoot.InverseTransformPoint(cc.transform.position));
                        playerLocalRotsOnDeck.Add(Quaternion.Inverse(airshipFlightRoot.rotation) * cc.transform.rotation);
                    }

                    // Đưa nhân vật về trạng thái đứng yên (Idle) hoàn toàn
                    var anim = cc.GetComponentInChildren<Animator>();
                    if (anim != null)
                    {
                        ForceAnimatorIdle(anim);
                        attachedAnimators.Add(anim);
                    }
                }
            }
        }

        private void LateUpdate()
        {
            // Cập nhật vị trí, hướng & giữ trạng thái Idle cho 2 nhân vật bám sát boong khinh khí cầu 100%
            if (isCutsceneActive && airshipFlightRoot != null)
            {
                for (int i = 0; i < attachedPlayers.Count; i++)
                {
                    if (attachedPlayers[i] != null && i < playerOffsetsOnDeck.Count)
                    {
                        attachedPlayers[i].transform.position = airshipFlightRoot.TransformPoint(playerOffsetsOnDeck[i]);
                        if (i < playerLocalRotsOnDeck.Count)
                            attachedPlayers[i].transform.rotation = airshipFlightRoot.rotation * playerLocalRotsOnDeck[i];
                    }
                }

                for (int a = 0; a < attachedAnimators.Count; a++)
                {
                    ForceAnimatorIdle(attachedAnimators[a]);
                }

                // Cập nhật góc máy điện ảnh trong LateUpdate để thắng hoàn toàn mọi script camera nhân vật
                UpdateCinematicCamera(cinematicElapsed);
            }
        }

        private void SetupCinematicCamera()
        {
            if (mainCam == null) mainCam = Camera.main;
            if (mainCam == null) return;

            originalCamPos = mainCam.transform.position;
            originalCamRot = mainCam.transform.rotation;
            isCinematicCamActive = true;
            disabledCamBehaviours.Clear();

            // Tắt CinemachineBrain & mọi script điều khiển camera trên mainCam để không kéo ngược về góc nhân vật!
            foreach (var b in mainCam.GetComponents<Behaviour>())
            {
                if (b == null || !b.enabled) continue;
                string tn = b.GetType().Name;
                if (tn.Contains("Cinemachine") || tn.Contains("CameraController") || tn.Contains("Follow") || tn.Contains("Orbit"))
                {
                    b.enabled = false;
                    disabledCamBehaviours.Add(b);
                }
            }

            // Tắt toàn bộ CoreCameraController đang hoạt động trong scene
            foreach (var ctrl in FindObjectsByType<CoreCameraController>())
            {
                if (ctrl != null && ctrl.enabled)
                {
                    ctrl.enabled = false;
                    disabledCamBehaviours.Add(ctrl);
                }
            }

            // Đặt ngay khung hình mở màn mượt tại góc 3/4 nhìn toàn thân khinh khí cầu
            if (airshipFlightRoot != null)
            {
                Vector3 shipPos = airshipFlightRoot.position;
                float rad = 32f * Mathf.Deg2Rad;
                mainCam.transform.position = shipPos + new Vector3(Mathf.Sin(rad) * 16f, 4.0f, Mathf.Cos(rad) * 16f);
                mainCam.transform.LookAt(shipPos + Vector3.up * 3.5f);
            }
        }

        private void UpdateCinematicCamera(float elapsed)
        {
            if (!isCinematicCamActive || mainCam == null || airshipFlightRoot == null) return;

            Vector3 shipPos = airshipFlightRoot.position;

            // MỘT góc máy điện ảnh duy nhất kéo mượt từ GẦN -> XA (góc chéo 3/4 nhìn trọn toàn thân khinh khí cầu & bầu trời pháo hoa)
            float zoomT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 15.0f));
            // Sau giây 15 vẫn bồng bềnh cực nhẹ để khung hình luôn sống động, không đứng đơ
            float gentleBreath = elapsed > 15.0f ? Mathf.Sin((elapsed - 15.0f) * 0.45f) * 2.2f : 0f;

            float angleDeg = Mathf.Lerp(32f, 44f, zoomT);
            float angleRad = angleDeg * Mathf.Deg2Rad;
            float distance = Mathf.Lerp(15.5f, 58.0f, zoomT) + gentleBreath;
            float height = Mathf.Lerp(3.2f, 20.5f, zoomT) + gentleBreath * 0.35f;

            Vector3 desiredCamPos = shipPos + new Vector3(
                Mathf.Sin(angleRad) * distance,
                height,
                Mathf.Cos(angleRad) * distance
            );

            // Luôn giữ toàn bộ con thuyền khinh khí cầu làm tâm khung hình, nhích nhẹ lên quả cầu & nền pháo hoa phía trên
            Vector3 lookTarget = shipPos + new Vector3(0f, Mathf.Lerp(2.8f, 7.2f, zoomT), -1.5f);
            float targetFov = Mathf.Lerp(58f, 68f, zoomT);

            if (ignitionShake > 0.001f)
            {
                desiredCamPos += UnityEngine.Random.insideUnitSphere * ignitionShake;
            }

            mainCam.transform.position = Vector3.Lerp(mainCam.transform.position, desiredCamPos, Time.deltaTime * 2.4f);
            Quaternion desiredCamRot = Quaternion.LookRotation(lookTarget - mainCam.transform.position, Vector3.up);
            mainCam.transform.rotation = Quaternion.Slerp(mainCam.transform.rotation, desiredCamRot, Time.deltaTime * 2.8f);
            mainCam.fieldOfView = Mathf.Lerp(mainCam.fieldOfView, targetFov, Time.deltaTime * 2.0f);
        }

        private void LaunchNextFirework(int index)
        {
            // 1. Particle Systems được cấu hình sẵn trong Inspector
            if (victoryFireworks != null && victoryFireworks.Length > 0)
            {
                var ps = victoryFireworks[index % victoryFireworks.Length];
                if (ps != null) ps.Play();
            }

            // 2. Procedural Fireworks đa màu sắc kèm ánh chớp sáng
            if (proceduralFireworks.Count > 0)
            {
                int idx = index % proceduralFireworks.Count;
                var pps = proceduralFireworks[idx];
                if (pps != null)
                {
                    // Tạo biến thiên vị trí ngẫu nhiên quanh điểm gốc để pháo hoa nổ khắp bầu trời tự nhiên (không bị trôi)
                    Vector3 baseOff = idx < fireworkBaseOffsets.Count ? fireworkBaseOffsets[idx] : pps.transform.localPosition;
                    pps.transform.localPosition = baseOff + new Vector3(
                        UnityEngine.Random.Range(-3.5f, 3.5f),
                        UnityEngine.Random.Range(-2.0f, 3.5f),
                        UnityEngine.Random.Range(-3.5f, 3.5f)
                    );
                    pps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    pps.Play();
                }
                if (idx < fireworkFlashLights.Count && fireworkFlashLights[idx] != null)
                {
                    fireworkFlashLights[idx].intensity = 10f;
                }
            }

            UISoundManager.PlayConfirm();
        }

        private void OnGUI()
        {
            if (!isCutsceneActive && !string.IsNullOrEmpty(boardingStatusPrompt))
            {
                GUI.depth = -150;
                float pw = Mathf.Min(720f, Screen.width * 0.84f);
                float ph = 46f;
                Rect boxRect = new Rect((Screen.width - pw) * 0.5f, Screen.height - 115f, pw, ph);
                Color oldC = GUI.color;
                GUI.color = new Color(0.08f, 0.10f, 0.15f, 0.88f);
                GUI.DrawTexture(boxRect, Texture2D.whiteTexture);
                GUI.color = new Color(1f, 0.84f, 0.30f, 0.85f);
                GUI.DrawTexture(new Rect(boxRect.x, boxRect.y, boxRect.width, 2f), Texture2D.whiteTexture);
                GUI.color = Color.white;
                var st = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(1f, 0.94f, 0.65f) }
                };
                GUI.Label(boxRect, boardingStatusPrompt, st);
                GUI.color = oldC;
            }

            if (!isCutsceneActive && (!showVictoryBanner || bannerAlpha <= 0.01f)) return;

            GUI.depth = -200;
            Color prevColor = GUI.color;

            // 1. Hai dải Letterbox đen điện ảnh trên & dưới
            if (letterboxAlpha > 0.01f)
            {
                float barH = Mathf.Round(Screen.height * 0.088f * letterboxAlpha);
                GUI.color = new Color(0.02f, 0.02f, 0.04f, 0.94f * letterboxAlpha);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, barH), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, Screen.height - barH, Screen.width, barH), Texture2D.whiteTexture);

                // Viền vàng mỏng tinh tế
                GUI.color = new Color(1f, 0.82f, 0.30f, 0.35f * letterboxAlpha);
                GUI.DrawTexture(new Rect(0, barH, Screen.width, 1.5f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, Screen.height - barH - 1.5f, Screen.width, 1.5f), Texture2D.whiteTexture);

                // Phụ đề điện ảnh nằm gọn trong dải dưới
                if (activeCaptionAlpha > 0.02f && !string.IsNullOrEmpty(activeMovieCaption))
                {
                    var capStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontSize = Mathf.RoundToInt(Screen.width > 1200 ? 20 : 16),
                        fontStyle = FontStyle.Bold,
                        wordWrap = true,
                        normal = { textColor = new Color(1f, 0.96f, 0.84f, activeCaptionAlpha) }
                    };
                    GUI.color = Color.white;
                    GUI.Label(new Rect(40f, Screen.height - barH, Screen.width - 80f, barH), activeMovieCaption, capStyle);
                }
            }

            if (!showVictoryBanner || bannerAlpha <= 0.01f)
            {
                GUI.color = prevColor;
                return;
            }

            GUI.color = new Color(1f, 1f, 1f, bannerAlpha);

            float cardW = Mathf.Min(780f, Screen.width * 0.86f);
            float cardH = 232f;
            float startX = (Screen.width - cardW) * 0.5f;
            float startY = Screen.height * 0.12f;

            // Khung nền bán trong suốt thanh lịch để vẫn ngắm trọn pháo hoa & đèn trời phía sau
            var cardBoxStyle = new GUIStyle(GUI.skin.box);
            cardBoxStyle.normal.background = Texture2D.whiteTexture;

            GUI.backgroundColor = new Color(0.04f, 0.05f, 0.09f, 0.78f * bannerAlpha);
            GUI.Box(new Rect(startX, startY, cardW, cardH), GUIContent.none, cardBoxStyle);

            // Viền vàng kim tinh tế
            GUI.backgroundColor = new Color(1f, 0.85f, 0.25f, 0.90f * bannerAlpha);
            GUI.Box(new Rect(startX, startY, cardW, 3f), GUIContent.none, cardBoxStyle);
            GUI.Box(new Rect(startX, startY + cardH - 3f, cardW, 3f), GUIContent.none, cardBoxStyle);

            // Tiêu đề lớn
            var titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.alignment = TextAnchor.MiddleCenter;
            titleStyle.fontSize = Mathf.RoundToInt(Screen.width > 1200 ? 30 : 22);
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.normal.textColor = new Color(1f, 0.88f, 0.28f, bannerAlpha);

            GUI.Label(new Rect(startX, startY + 14f, cardW, 40f), "✨ CHÚC MỪNG CHIẾN THẮNG! ✨", titleStyle);

            // Phụ đề cảm xúc
            var subStyle = new GUIStyle(GUI.skin.label);
            subStyle.alignment = TextAnchor.MiddleCenter;
            subStyle.fontSize = Mathf.RoundToInt(Screen.width > 1200 ? 16 : 13);
            subStyle.fontStyle = FontStyle.Normal;
            subStyle.normal.textColor = new Color(0.92f, 0.96f, 1f, bannerAlpha);

            GUI.Label(new Rect(startX + 20f, startY + 58f, cardW - 40f, 30f),
                "HAI CHA CON ĐÃ CÙNG NHAU VƯỢT QUA MỌI THỬ THÁCH ĐỂ TRỞ VỀ NHÀ BÌNH AN!", subStyle);

            // Thống kê thành tích
            var statStyle = new GUIStyle(GUI.skin.label);
            statStyle.alignment = TextAnchor.MiddleCenter;
            statStyle.fontSize = 13;
            statStyle.fontStyle = FontStyle.Bold;
            statStyle.normal.textColor = new Color(0.45f, 0.95f, 0.65f, bannerAlpha);

            GUI.Label(new Rect(startX, startY + 92f, cardW, 24f),
                "🏆 3 MÀN CHƠI HOÀN THÀNH  ·  11 NHIỆM VỤ CO-OP  ·  TÌNH PHỤ TỬ: VĨNH CỬU ❤️", statStyle);

            // Các nút lựa chọn
            float btnW = 215f;
            float btnH = 44f;
            float gap = 28f;
            float totalBtnW = btnW * 2 + gap;
            float btnStartX = startX + (cardW - totalBtnW) * 0.5f;
            float btnY = startY + 148f;

            var btnStyle = new GUIStyle(GUI.skin.button);
            btnStyle.fontSize = 14;
            btnStyle.fontStyle = FontStyle.Bold;
            btnStyle.alignment = TextAnchor.MiddleCenter;

            GUI.backgroundColor = new Color(0.95f, 0.72f, 0.15f, bannerAlpha);
            btnStyle.normal.textColor = Color.black;
            if (GUI.Button(new Rect(btnStartX, btnY, btnW, btnH), "🏰 TRỞ VỀ SẢNH CHỜ", btnStyle))
            {
                ReturnToLobby();
            }

            GUI.backgroundColor = new Color(0.18f, 0.24f, 0.34f, bannerAlpha);
            btnStyle.normal.textColor = Color.white;
            if (GUI.Button(new Rect(btnStartX + btnW + gap, btnY, btnW, btnH), "🔄 CHƠI LẠI MÀN 3", btnStyle))
            {
                ReplayLevel();
            }

            GUI.color = prevColor;
        }

        private void ReturnToLobby()
        {
            if (fogSaved) RenderSettings.fog = originalFogEnabled;
            UISoundManager.PlayConfirm();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                NetworkManager.Singleton.Shutdown();
            }
            SceneManager.LoadScene("LobbyScene");
        }

        private void ReplayLevel()
        {
            if (fogSaved) RenderSettings.fog = originalFogEnabled;
            UISoundManager.PlayConfirm();
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
