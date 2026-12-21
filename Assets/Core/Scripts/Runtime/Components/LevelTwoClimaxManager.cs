using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    [RequireComponent(typeof(NetworkObject), typeof(LevelTwoFeedback))]
    public sealed class LevelTwoClimaxManager : NetworkBehaviour
    {
        public CoopWoodenBoat boat;
        public GiantWatermillObstacle watermill;
        public MarshBeaconTrigger west, east;
        public Transform altar;
        public BoxCollider harbor;
        public string nextLevelScene = "PlayScene4";
        private readonly NetworkVariable<bool> docked = new NetworkVariable<bool>();
        private readonly NetworkVariable<bool> completed = new NetworkVariable<bool>();
        private bool presented, transitioning;
        private string transitionError;
        private bool originalFog;
        private float originalDensity;
        private FogMode originalMode;
        private Color originalColor;
        private Camera cachedCamera;
        private float originalFarClip = -1f;
        private CameraClearFlags originalClearFlags;
        private Color originalBgColor;
        private bool cameraDefaultsCaptured;
        private bool usingFogBackdrop;
        private const float PrewarmFogDensity = 0.0001f;
        private static readonly Color MarshFogColor = new Color(0.65f, 0.7f, 0.73f);
        public bool Completed => completed.Value;
        public bool Docked => docked.Value;
        public void RestoreCheckpoint(bool arrived, bool finished)
        {
            if (!IsServer) return;
            docked.Value = arrived;
            completed.Value = finished;
            if (!finished) { presented = transitioning = false; transitionError = null; }
        }
        public override void OnNetworkSpawn()
        { completed.OnValueChanged += CompletionChanged; }
        public override void OnNetworkDespawn()
        { completed.OnValueChanged -= CompletionChanged; }
        private void CompletionChanged(bool before, bool after)
        { if (!after) { presented = transitioning = false; transitionError = null; } }
        private void Awake()
        {
            originalFog = RenderSettings.fog; originalDensity = RenderSettings.fogDensity;
            originalMode = RenderSettings.fogMode; originalColor = RenderSettings.fogColor;

            // Tắt mây ngay từ đầu Màn 2 cho tới khi sương mù đầm lầy đã tan hẳn (tránh mây bị cháy màu đỏ-vàng-đen).
            SkyDomeCameraFollow.ForceHideClouds = true;

            // Bật sẵn FOG_EXP2 từ lúc load scene ở mật độ gần bằng 0 để GPU nạp/compile sẵn shader variant,
            // giúp lúc chèo vào vùng sương mù không bị khựng khung hình (và không làm giảm FPS).
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = MarshFogColor;
            RenderSettings.fogDensity = originalFog ? originalDensity : PrewarmFogDensity;
        }
        private void Start()
        {
            // Chạy sau Day-Night-Manager.Initialize() để không bị ghi đè lại FogMode.Linear.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = MarshFogColor;
            RenderSettings.fogDensity = originalFog ? originalDensity : PrewarmFogDensity;
        }
        private void Update()
        {
            if (!IsSpawned) return;
            bool inMarsh = boat != null && boat.transform.position.z > 150 && boat.transform.position.z < 216;
            bool fogCleared = (west != null && east != null && west.Lit && east.Lit) ||
                              (watermill != null && watermill.Passed) ||
                              (boat != null && boat.transform.position.z >= 216f);

            // Giữ chế độ FOG_EXP2 và màu sương chuẩn (tránh EnvironmentLightingModule của Day-Night-Manager ghi đè màu hoàng hôn/Linear).
            if (RenderSettings.fogMode != FogMode.ExponentialSquared) RenderSettings.fogMode = FogMode.ExponentialSquared;
            if (!RenderSettings.fog) RenderSettings.fog = true;
            if (inMarsh) RenderSettings.fogColor = MarshFogColor;

            float idleDensity = originalFog ? originalDensity : PrewarmFogDensity;
            float density = inMarsh
                ? Mathf.Lerp(0.065f, 0.005f, ((west.Lit ? 1 : 0) + (east.Lit ? 1 : 0)) / 2f)
                : idleDensity;

            // Tăng sương mượt nhưng nhanh (0.06/s) khi vào sương hoặc mất cảm biến; tan sương êm (0.018/s) khi thắp hải đăng.
            float rate = (inMarsh && !watermill.Passed && (!west.Lit || !east.Lit)) ? 0.06f : 0.018f;
            float nextDensity = Mathf.MoveTowards(RenderSettings.fogDensity, density, Time.deltaTime * rate);
            if (!Mathf.Approximately(RenderSettings.fogDensity, nextDensity))
            {
                RenderSettings.fogDensity = nextDensity;
            }

            // Chỉ bật lại mây khi sương mù đã thực sự hết (đã thắp đủ 2 hải đăng hoặc vượt khỏi vùng đầm lầy và mật độ sương đã hạ).
            SkyDomeCameraFollow.ForceHideClouds = !(fogCleared && nextDensity <= 0.012f);

            UpdateMarshCameraClipPlane(inMarsh, nextDensity);
            if (IsServer)
            {
                if (watermill.Passed && boat.HasCoopCrew && harbor.bounds.Contains(boat.transform.position)) docked.Value = true;
                TryComplete();
            }
            if (Completed && !presented)
            {
                presented = true;
                PlayerPrefs.SetInt("HMH.Level2.Completed", 1);
                PlayerPrefs.SetInt("HMH.Level2.Checkpoint", 3);
                CampaignProgress.Save(2, 6);
                MatchTracker.ChapterCompleted(2);
                GetComponent<LevelTwoFeedback>().Play();
            }
        }
        public bool TryComplete()
        {
            if (!IsServer || Completed || !watermill.Passed || !west.Lit || !east.Lit || boat.IsDadMounted || boat.IsChildMounted) return false;
            CorePlayerManager dad = null, child = null;
            foreach (var actor in LevelTwoActors.All)
                if (LevelTwoActors.Near(actor, altar, 3f)) { if (LevelOnePlayer.IsDad(actor)) dad = actor; else child = actor; }
            if (dad == null || child == null || Vector3.Distance(dad.transform.position, child.transform.position) > 2.2f) return false;
            // The dock allows disembarking before the hull enters the arrival box.
            // Both living roles reaching the altar also proves they arrived at Haven.
            docked.Value = true;
            if (!dad.TryGetComponent<CoopHoldHandAbility>(out var dadHand) || !child.TryGetComponent<CoopHoldHandAbility>(out var childHand) ||
                !dadHand.IsHoldingHands || !childHand.IsHoldingHands) return false;
            completed.Value = true; return true;
        }
        public async void ContinueToNextLevel()
        {
            if (!IsServer || !Completed || transitioning) return;
            transitioning = true;
            try { await CampaignProgress.RefreshCatalog(); }
            catch (System.Exception ex) { transitioning = false; transitionError = ex.Message; return; }
            if (!this || !IsSpawned || !IsServer) return;
            int next = CampaignProgress.NextAvailable(2);
            transitioning = false;
            if (next == 0) { transitionError = "Đã hoàn thành các màn đang mở."; return; }
            nextLevelScene = CampaignProgress.Scene(next);
            if (!Application.CanStreamedLevelBeLoaded(nextLevelScene)) { transitionError = "Chưa có màn tiếp theo trong Build Settings."; return; }
            transitioning = true; PrepareNextLevelRpc(nextLevelScene);
            var status = NetworkManager.SceneManager.LoadScene(nextLevelScene, LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started) { transitioning = false; transitionError = "Chưa chuyển được màn: " + status; }
        }
        [Rpc(SendTo.Everyone)]
        private void PrepareNextLevelRpc(string destination)
        {
            CampaignProgress.Select(CampaignProgress.Level(destination), 0);
            NetworkManager.gameObject.AddComponent<LevelOneSceneTransition>().Begin(NetworkManager, destination);
        }
        private void UpdateMarshCameraClipPlane(bool inMarsh, float currentDensity)
        {
            if (cachedCamera == null)
            {
                cachedCamera = Camera.main;
                if (cachedCamera != null && !cameraDefaultsCaptured)
                {
                    cameraDefaultsCaptured = true;
                    originalFarClip = cachedCamera.farClipPlane;
                    originalClearFlags = cachedCamera.clearFlags;
                    originalBgColor = cachedCamera.backgroundColor;
                }
            }
            if (cachedCamera == null || !cameraDefaultsCaptured) return;

            bool denseFog = inMarsh && currentDensity > 0.015f;

            // Khi sương mù dày, dùng nền SolidColor trùng màu sương để hòa liền mạch và tắt mây (tránh viền cắt trời xanh).
            if (denseFog && !usingFogBackdrop)
            {
                usingFogBackdrop = true;
                cachedCamera.clearFlags = CameraClearFlags.SolidColor;
                cachedCamera.backgroundColor = MarshFogColor;
            }
            else if (!denseFog && usingFogBackdrop)
            {
                usingFogBackdrop = false;
                cachedCamera.clearFlags = originalClearFlags;
                cachedCamera.backgroundColor = originalBgColor;
            }

            // Khi sương mù dày, rút ngắn farClipPlane để GPU không vẽ Terrain/cây cối xa bị sương che khuất.
            float targetFar = denseFog
                ? Mathf.Min(originalFarClip, Mathf.Lerp(220f, 115f, Mathf.InverseLerp(0.015f, 0.065f, currentDensity)))
                : originalFarClip;
            if (Mathf.Abs(cachedCamera.farClipPlane - targetFar) > 0.5f)
            {
                cachedCamera.farClipPlane = Mathf.MoveTowards(cachedCamera.farClipPlane, targetFar, Time.deltaTime * 350f);
            }
        }

        public override void OnDestroy()
        {
            SkyDomeCameraFollow.ForceHideClouds = false;
            RenderSettings.fog = originalFog; RenderSettings.fogDensity = originalDensity;
            RenderSettings.fogMode = originalMode; RenderSettings.fogColor = originalColor;
            if (cachedCamera != null && cameraDefaultsCaptured)
            {
                cachedCamera.farClipPlane = originalFarClip;
                cachedCamera.clearFlags = originalClearFlags;
                cachedCamera.backgroundColor = originalBgColor;
            }
            base.OnDestroy();
        }
        private GUIStyle m_WinTitleStyle;
        private GUIStyle m_WinSubStyle;
        private GUIStyle m_WinBtnStyle;
        private GUIStyle m_WinGoldBtnStyle;
        private Texture2D m_WinBtnTex;
        private Texture2D m_WinGoldTex;

        private void EnsureVictoryStyles()
        {
            if (m_WinTitleStyle != null) return;
            m_WinBtnTex = new Texture2D(1, 1); m_WinBtnTex.SetPixel(0, 0, new Color(0.12f, 0.16f, 0.25f, 0.96f)); m_WinBtnTex.Apply();
            m_WinGoldTex = new Texture2D(1, 1); m_WinGoldTex.SetPixel(0, 0, new Color(0.90f, 0.68f, 0.16f, 0.98f)); m_WinGoldTex.Apply();
            m_WinTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true, normal = { textColor = new Color(1f, 0.86f, 0.34f) } };
            m_WinSubStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, wordWrap = true, normal = { textColor = new Color(0.85f, 0.90f, 0.96f) } };
            m_WinBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { background = m_WinBtnTex, textColor = Color.white } };
            m_WinGoldBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { background = m_WinGoldTex, textColor = new Color(0.08f, 0.06f, 0.02f) } };
        }

        private void OnGUI()
        {
            if (!IsSpawned) return;
            if (!Completed)
            {
                var local = LevelTwoActors.Local;
                if (Docked || (local != null && Vector3.Distance(local.transform.position, altar.position) < 14f))
                {
                    string msg = !west.Lit || !east.Lit ? "Hãy thắp sáng đủ hai hải đăng trước khi hoàn thành màn." :
                        !watermill.Passed ? "Chưa ghi nhận vượt cối xay. Cả hai cùng chèo thuyền qua lúc cửa mở." :
                        "Haven Harbor: cả hai bấm [E] lên bờ.\nCùng tới Bàn Thờ Ký Ức, đứng sát và giữ [H] nắm tay để hoàn thành.";
                    GameplayHudRouter.SetObjective(this, 35, !west.Lit || !east.Lit ? "Thắp sáng đủ hai hải đăng" :
                        !watermill.Passed ? "Cùng chèo thuyền vượt qua cối xay" : "Lên bờ, cùng nắm tay tại Bàn Thờ Ký Ức");
                    if (local != null && west.Lit && east.Lit && watermill.Passed)
                        GameplayHudRouter.WorldPromptNear(this, altar, local.transform, 3f, "H", "nắm tay tại Bàn Thờ Ký Ức", hold: true);
                    if (GameplayHudRouter.IsUnifiedHudActive)
                    {
                        GameplayHudRouter.SetContinuousQuest(this, 35, "MÀN 2 · BẾN BỜ", "Bàn Thờ Ký Ức", msg);
                        return;
                    }
                    GUI.Box(new Rect(20, 85, 650, 60), GameLocalization.Tr(msg));
                }
                return;
            }
            EnsureVictoryStyles();
            GUI.depth = -250;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            var oldColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            var r = new Rect(Screen.width / 2f - 310, Screen.height / 2f - 125, 620, 250);
            GUI.color = new Color(0.06f, 0.09f, 0.15f, 0.96f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(0.95f, 0.78f, 0.25f, 0.94f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2.5f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2.5f, r.width, 2.5f), Texture2D.whiteTexture);
            GUI.color = oldColor;

            GUI.Label(new Rect(r.x + 24, r.y + 22, r.width - 48, 68),
                GameLocalization.Tr("MÀN 2 HOÀN THÀNH\nNẮM TAY NHAU — BẾN BỜ BÌNH MINH"), m_WinTitleStyle);
            if (GUI.Button(new Rect(r.x + 35, r.y + 122, 250, 44), GameLocalization.Tr("QUAY VỀ LOBBY"), m_WinBtnStyle))
                InGameEscapeMenuManager.EnsureInstanceInScene().ReturnToLobby();
            GUI.enabled = IsServer && !transitioning;
            if (GUI.Button(new Rect(r.x + 335, r.y + 122, 250, 44), GameLocalization.Tr(transitioning ? "ĐANG CHUYỂN MÀN..." : "TIẾP TỤC MÀN 3"), m_WinGoldBtnStyle))
                ContinueToNextLevel();
            GUI.enabled = true;
            GUI.Label(new Rect(r.x + 35, r.y + 186, 550, 40),
                GameLocalization.Tr(transitionError ?? (IsServer ? "Tiến độ đã được lưu tự động." : "Đang chờ chủ phòng chuyển sang Màn 3.")), m_WinSubStyle);
        }
    }
}
