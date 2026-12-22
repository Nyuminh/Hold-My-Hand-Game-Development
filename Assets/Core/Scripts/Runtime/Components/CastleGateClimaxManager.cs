using System.Collections;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    public enum GateClimaxPhase { Drain, Opening, ChainBreak, Holding, ChildSliding, DadRetreat, Slamming, BossImpact, Victory }

    public sealed class CastleGateClimaxManager : LevelOneObstacle
    {
        public MonoBehaviour gateDriver;
        public Transform childLever, dadGrip, slideEntry, childSafe, dadSafe;
        public CoopCrawlVolume drain;
        public Transform blockers;
        public AudioSource impactAudio;
        public AudioClip chainBreakClip, gateSlamClip, bossImpactClip;
        public string nextLevelScene = "PlayScene2";
        private readonly NetworkVariable<float> lift = new NetworkVariable<float>();
        private readonly NetworkVariable<bool> enteredDrain = new NetworkVariable<bool>();
        private float phaseTimer;
        private int shownPhase = -1;
        private LevelOneBracePose brace;
        private Coroutine cinematic;
        private bool transitioning;
        private string transitionError;
        private bool showVictoryMenu;
        public GateClimaxPhase ClimaxPhase => (GateClimaxPhase)Phase;
        public override bool Solved => ClimaxPhase == GateClimaxPhase.Victory;
        protected override int SolvedPhase => (int)GateClimaxPhase.Victory;
        public float GateLift => lift.Value;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            (gateDriver as ILevelOneGateDriver)?.BeginClimaxControl();
            HideLegacyClimaxMarkers();
        }

        private void HideLegacyClimaxMarkers()
        {
            if (dadGrip != null) dadGrip.gameObject.SetActive(false);
            if (slideEntry != null) slideEntry.gameObject.SetActive(false);
            var holdMarker = transform.Find("HoldMarker") ?? GameObject.Find("HoldMarker")?.transform;
            if (holdMarker != null) holdMarker.gameObject.SetActive(false);
            var slideMarker = transform.Find("SlideMarker") ?? GameObject.Find("SlideMarker")?.transform;
            if (slideMarker != null) slideMarker.gameObject.SetActive(false);
        }

        private void SetPhase(GateClimaxPhase value) { phase.Value = (int)value; phaseTimer = 0; }

        public override bool TryInteract(CorePlayerManager player)
        {
            if (!CanInteract(player)) return false;
            bool dad = LevelOnePlayer.IsDad(player);
            if (!dad && ClimaxPhase == GateClimaxPhase.Drain && enteredDrain.Value && Near(player, childLever, 2f))
            {
                SetPhase(GateClimaxPhase.Opening);
                return true;
            }
            return false;
        }

        private bool HasEnteredCourtyard(CorePlayerManager player)
        {
            if (player == null) return false;
            Vector3 insideRef = dadSafe != null ? dadSafe.position : (childSafe != null ? childSafe.position : transform.position + transform.forward * 4f);
            Vector3 gatePos = transform.position;
            Vector3 inward = insideRef - gatePos;
            inward.y = 0f;
            if (inward.sqrMagnitude < 0.01f) inward = transform.forward;
            inward.Normalize();

            Vector3 delta = player.transform.position - gatePos;
            delta.y = 0f;
            // Đã bước qua ngưỡng cổng vào phía trong sân thành
            return Vector3.Dot(delta, inward) > 1.2f || (dadSafe != null && Near(player, dadSafe, 4.5f)) || (childSafe != null && Near(player, childSafe, 4.5f));
        }

        protected override void ServerTick()
        {
            if (boss.State != ChaseState.Chasing || Solved) return;
            phaseTimer += Time.deltaTime;
            var dad = FindRole(true); var child = FindRole(false);
            switch (ClimaxPhase)
            {
                case GateClimaxPhase.Drain:
                    if (child != null && drain != null)
                    {
                        var pos = drain.transform.InverseTransformPoint(child.transform.position);
                        if (Mathf.Abs(pos.x) < 1.35f && pos.z < -1.5f && pos.z > -8.5f) enteredDrain.Value = true;
                    }
                    break;
                case GateClimaxPhase.Opening:
                    lift.Value = Mathf.MoveTowards(lift.Value, 5.5f, Time.deltaTime * 4f);
                    // Khi cổng đã mở và CẢ Ba lẫn Con đều đã chạy vào trong sân thành -> tự động sập cổng (không cần bấm E đỡ/trượt!)
                    if (lift.Value >= 2.2f && HasEnteredCourtyard(dad) && HasEnteredCourtyard(child))
                    {
                        SetPhase(GateClimaxPhase.Slamming);
                    }
                    break;
                case GateClimaxPhase.Slamming:
                    // Thời gian sập cổng từ mở hết (5.5m) tới đóng: 1.5s. Chỉnh qua LevelTuning "castleGateSlamSeconds".
                    float slamSeconds = Mathf.Max(0.1f, LevelTuning.Get("castleGateSlamSeconds", 1.5f));
                    lift.Value = Mathf.MoveTowards(lift.Value, 0f, Time.deltaTime * (5.5f / slamSeconds));
                    if (lift.Value <= 0f) { SetPhase(GateClimaxPhase.BossImpact); boss.ChargeGate(); }
                    break;
                case GateClimaxPhase.BossImpact:
                    if (boss.TravelDistance >= boss.route.Length - 0.1f)
                    {
                        boss.SetCheckpoint(checkpointAfter);
                        boss.StopAtGate();
                        SetPhase(GateClimaxPhase.Victory);
                    }
                    break;
            }
        }

        protected override void Present()
        {
            (gateDriver as ILevelOneGateDriver)?.SetClimaxLift(lift.Value);
            if (blockers != null) blockers.localPosition = Vector3.up * lift.Value;
            bool holding = ClimaxPhase == GateClimaxPhase.Holding || ClimaxPhase == GateClimaxPhase.ChildSliding;
            if (holding && brace == null)
            {
                var dad = FindRole(true);
                if (dad != null) { brace = dad.gameObject.AddComponent<LevelOneBracePose>(); brace.Begin(dad); }
            }
            if (!holding && brace != null) { Destroy(brace); brace = null; }
            if (shownPhase == Phase) return;
            int previousShown = shownPhase;
            shownPhase = Phase;
            if (ClimaxPhase == GateClimaxPhase.ChainBreak) Impact(chainBreakClip,0.35f);
            if (ClimaxPhase == GateClimaxPhase.BossImpact) Impact(gateSlamClip,0.85f);
            if (Solved)
            {
                Impact(bossImpactClip,1.1f);
                // Story image only when the gate was just won live, not when loading a checkpoint past the castle.
                bool wonJustNow = previousShown >= 0 && previousShown != (int)GateClimaxPhase.Victory;
                if (wonJustNow && StoryImagePopup.Show(victoryStoryFolder, victoryStorySeconds, StartCourtyardStage)) return;
                StartCourtyardStage();
            }
        }

        [Header("Victory story image")]
        [Tooltip("Folder under Assets/Resources shown full-screen right after the gate climax is won.")]
        public string victoryStoryFolder = "CutScene 2";
        public float victoryStorySeconds = 7f;

        /// <summary>Runs after the story image closes so its "new quest" dialogue is not hidden behind the image.</summary>
        private void StartCourtyardStage()
        {
            if (this == null || !IsSpawned) return;
            if (CastleCourtyardQuestManager.Instance != null)
            {
                CastleCourtyardQuestManager.Instance.StartQuest();
            }
            else
            {
                OnCourtyardQuestVictory();
            }
        }

        public void OnCourtyardQuestVictory()
        {
            showVictoryMenu = true;
            PlayerPrefs.SetInt("HMH.Level1.Completed",1);
            PlayerPrefs.SetInt("HMH.Level1.Checkpoint",checkpointAfter);
            PlayerPrefs.Save();
            CampaignProgress.MarkCompleted(1); // Unlocks Level 2 on the backend for this account.
            MatchTracker.ChapterCompleted(1);
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            if (boss != null && boss.Players != null)
            {
                foreach(var player in boss.Players)
                    if(player != null && player.IsOwner) { player.CoreInput.enabled=false; player.SetMovementInputEnabled(false); }
            }
        }

        private void Impact(AudioClip clip,float strength)
        {
            if (impactAudio != null && clip != null) impactAudio.PlayOneShot(clip);
            if (CoreDirector.Instance != null) CoreDirector.RequestCameraShake().WithDuration(0.45f).WithVelocity(strength).Execute();
        }

        [Rpc(SendTo.Everyone)]
        private void MoveActorRpc(ulong id,Vector3 destination,float duration,bool slide)
        {
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id,out var obj)) return;
            var player=obj.GetComponent<CorePlayerManager>();
            if(player == null || !player.IsOwner) return;
            if(cinematic != null) StopCoroutine(cinematic);
            cinematic=StartCoroutine(MoveActor(player,destination,duration,slide));
        }

        private IEnumerator MoveActor(CorePlayerManager player,Vector3 destination,float duration,bool slide)
        {
            // Let a released brace restore its inputs before this cinematic takes control.
            yield return null;
            // SetPosition is owner-authoritative and replicated by the existing CoreMovement NetworkTransform.
            var motor=player.CoreMovement;
            bool inputWasEnabled=player.CoreInput.enabled;
            player.CoreInput.enabled=false; player.SetMovementInputEnabled(false);
            LevelOnePlayer.ReleaseCoop(player);
            var controller=player.GetComponent<CharacterController>();
            float height=controller.height; Vector3 center=controller.center;
            var start=player.transform.position;
            if(slide) { controller.height=0.9f; controller.center=Vector3.up*0.45f; motor.SetCrouchState(true); }
            else player.transform.forward=-transform.forward;
            try
            {
                float time=0;
                while(time<duration && player.PlayerState.IsActive)
                {
                    time+=Time.deltaTime; float t=Mathf.Clamp01(time/duration);
                    var position=Vector3.Lerp(start,destination,Mathf.SmoothStep(0,1,t));
                    if(!slide)position.y+=Mathf.Sin(t*Mathf.PI)*0.8f;
                    motor.SetPosition(position,false);
                    yield return null;
                }
            }
            finally
            {
                if(player != null)
                {
                    controller.height=height; controller.center=center;motor.SetCrouchState(false);motor.ResetMovementForces();
                    player.CoreInput.enabled=inputWasEnabled&&player.PlayerState.IsActive;
                    player.SetMovementInputEnabled(player.PlayerState.IsActive);
                    if(player.TryGetComponent<CoopBoostThrowAbility>(out var boost))boost.enabled=true;
                }
            }
            cinematic=null;
        }

        protected override void ResetForCheckpoint(int index)
        {
            base.ResetForCheckpoint(index);
            transitioning = false; transitionError = null;
            if(IsServer) { lift.Value=0;enteredDrain.Value=false;phaseTimer=0; }
        }

        protected override void Cleanup()
        {
            if(brace != null)Destroy(brace);brace=null;
            if(cinematic != null)StopCoroutine(cinematic);cinematic=null;
        }

        public async void ContinueToNextLevel()
        {
            if(!showVictoryMenu || transitioning || !IsServer) return;
            transitioning = true;
            try { await CampaignProgress.RefreshCatalog(); }
            catch (System.Exception ex) { transitioning = false; transitionError = ex.Message; return; }
            if (!this || !IsSpawned || !IsServer) return;
            int next = CampaignProgress.NextAvailable(1);
            transitioning = false;
            if (next == 0) { transitionError = "Đã hoàn thành các màn đang mở."; return; }
            nextLevelScene = CampaignProgress.Scene(next);
            if(!Application.CanStreamedLevelBeLoaded(nextLevelScene)) { transitionError="Không tìm thấy màn tiếp theo trong Build Settings.";return; }
            transitioning=true;
            PrepareNextLevelRpc(nextLevelScene);
            var status=NetworkManager.SceneManager.LoadScene(nextLevelScene,LoadSceneMode.Single);
            if(status!=SceneEventProgressStatus.Started){transitioning=false;transitionError="Chưa thể chuyển màn: "+status;}
        }

        [Rpc(SendTo.Everyone)]
        private void PrepareNextLevelRpc(string destination)
        {
            CampaignProgress.Select(CampaignProgress.Level(destination), 0);
            var transition=NetworkManager.gameObject.AddComponent<LevelOneSceneTransition>();
            transition.Begin(NetworkManager,destination);
        }

        protected override string Objective(CorePlayerManager local)
        {
            bool dad = LevelOnePlayer.IsDad(local);
            switch (ClimaxPhase)
            {
                case GateClimaxPhase.Drain: return dad ? "Chờ ở chân cổng, Con chui cống kéo cần mở cổng" : "Chui qua cống bên phải và kéo cần mở cổng";
                case GateClimaxPhase.Opening: return "Cổng đã mở! Cả hai cùng chạy vào trong lâu đài!";
                case GateClimaxPhase.Victory: return null;
                default: return "Chạy vào trong lâu đài!";
            }
        }

        protected override void Guide(CorePlayerManager local)
        {
            bool dad = LevelOnePlayer.IsDad(local);
            if (!dad && ClimaxPhase == GateClimaxPhase.Drain && enteredDrain.Value)
                GameplayHudRouter.WorldPromptNear(this, childLever, local.transform, 2f, "E", "kéo cần mở cổng", height: 1.4f);
        }

        protected override string Hint(CorePlayerManager player)
        {
            switch (ClimaxPhase)
            {
                case GateClimaxPhase.Drain: return LevelOnePlayer.IsDad(player) ? "Ba: chờ ở cổng thành. Con chui cống bên phải để kéo cần mở cổng." : "Con: chui cống bên phải, tới cần bên trong và bấm [E].";
                case GateClimaxPhase.Opening: return "Cổng đã mở! Cả hai cùng chạy qua cổng vào trong sân thành!";
                default: return "Chạy vào trong lâu đài!";
            }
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

        protected override void OnGUI()
        {
            if (!showVictoryMenu) { base.OnGUI(); return; }
            if (!IsSpawned) return;
            EnsureVictoryStyles();
            GUI.depth = -250;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            var oldColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            var rect = new Rect(Screen.width / 2f - 310, Screen.height / 2f - 125, 620, 250);
            GUI.color = new Color(0.06f, 0.09f, 0.15f, 0.96f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(0.95f, 0.78f, 0.25f, 0.94f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 2.5f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 2.5f, rect.width, 2.5f), Texture2D.whiteTexture);
            GUI.color = oldColor;

            GUI.Label(new Rect(rect.x + 24, rect.y + 22, rect.width - 48, 68),
                GameLocalization.Tr("MÀN 1 HOÀN THÀNH\nNẮM TAY BƯỚC RA KHỎI LÂU ĐÀI"), m_WinTitleStyle);
            if (GUI.Button(new Rect(rect.x + 40, rect.y + 122, 250, 44), GameLocalization.Tr("QUAY VỀ LOBBY"), m_WinBtnStyle))
                InGameEscapeMenuManager.EnsureInstanceInScene().ReturnToLobby();
            GUI.enabled = IsServer && !transitioning;
            if (GUI.Button(new Rect(rect.x + 330, rect.y + 122, 250, 44), GameLocalization.Tr(transitioning ? "ĐANG CHUYỂN MÀN..." : "TIẾP TỤC MÀN 2"), m_WinGoldBtnStyle))
                ContinueToNextLevel();
            GUI.enabled = true;
            GUI.Label(new Rect(rect.x + 40, rect.y + 186, 540, 40),
                GameLocalization.Tr(transitionError ?? (IsServer ? "Tiến độ đã được lưu tự động." : "Đang chờ chủ phòng chọn tiếp tục Màn 2.")), m_WinSubStyle);
        }
    }
}
