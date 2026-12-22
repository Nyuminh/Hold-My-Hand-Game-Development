using System.Linq;
using UnityEngine.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    public sealed class LevelThreeManager : NetworkBehaviour
    {
        public CoopTetherChain tether;
        [Tooltip("Dải lụa nối Ba và Con có được nối sẵn khi vào màn không. Người chơi bật/tắt bằng phím K.")]
        public bool tetherOnAtStart = true;
        const string TetherTiedNotice = "Đã nối dải lụa giữa Ba và Con. Nhấn [K] để tháo.";
        const string TetherUntiedNotice = "Đã tháo dải lụa. Nhấn [K] để nối lại.";
        const string TetherHint = "[K] Nối / tháo dải lụa";
        bool? lastTetherEnabled;
        string toastText;
        float toastUntil;
        [Tooltip("Thời gian chờ (giây) sau khi một người ngã/chết trước khi cả đội cùng hồi sinh, giống Màn 1 và 2.")]
        public float crewRespawnDelay = 3f;
        // Server time at which the eliminated crew is revived together (-1: no crew wipe in progress).
        readonly NetworkVariable<double> crewRespawnAt = new(-1);
        bool crewWiping;
        // Server: after Restore, wait until both revived life states have replicated back (see Update).
        bool awaitingRevive;
        float reviveTimeout;
        public LevelThreeDrawbridgePulley bridge;
        public LevelThreeCryptCrawlGate gate;
        public CollapsingPlatform[] pillars;
        public DualAltarPortal altar;
        public LevelThreeEndingDirector endingDirector;
        public Transform[] checkpoints;
        public Text objective;
        [SerializeField] AudioClip checkpointChime;
        readonly NetworkVariable<int> progress = new(-1);
        // Moderator level params chosen by the host (see LevelTuning); replicated so both peers agree.
        readonly NetworkVariable<FixedString4096Bytes> tuning = new();
        // Server time at which a fallen Child is given up on and the crew restarts (-1: nobody is falling).
        readonly NetworkVariable<double> hangDeadline = new(-1);
        bool ready;
        float recoverAfter;
        int start;
        const float DefaultHangRescueSeconds = 15f;
        static float HangRescueSeconds => LevelTuning.Get("childHangRescueSeconds", DefaultHangRescueSeconds);
        public int Checkpoint => progress.Value;
        static readonly string[] StageQuests = { "drawbridge", "crypt", "pillars" };
        static readonly string[] Objectives = {
            "Ba giữ F để ném Con qua vực. Con nhấn E ở tời để hạ cầu.",
            "Con chui qua khe bên phải rồi nhấn E ở cần gạt để mở cổng cho Ba.",
            "Cùng vượt năm cọc đá. Mỗi cọc sụp sau {0} giây.",
            "Né bánh răng và con lắc. Ba đứng bệ trái, Con đứng bệ phải.",
            "Hai cha con đã mở Cổng Ánh Sáng. Hoàn thành Màn 3!"
        };
        /// <summary>
        /// Gradient (trilight) ambient so faces turned away from the low sun are never pitch black.
        /// The scene's skybox ambient came from another scene's baked lighting data and rendered silhouettes black.
        /// </summary>
        public static void ApplyAmbientLighting()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.42f, .47f, .56f);
            RenderSettings.ambientEquatorColor = new Color(.34f, .33f, .30f);
            RenderSettings.ambientGroundColor = new Color(.16f, .15f, .14f);
            RenderSettings.ambientIntensity = .95f;
        }

        void Awake() => ApplyAmbientLighting();

        public override void OnNetworkSpawn()
        {
            if (endingDirector == null) endingDirector = GetComponent<LevelThreeEndingDirector>();
            if (endingDirector == null) endingDirector = FindAnyObjectByType<LevelThreeEndingDirector>();
            if (endingDirector != null)
            {
                endingDirector.campaign = this;
                endingDirector.tether = tether;
                endingDirector.altar = altar;
                altar.endingDirector = endingDirector;
            }
            tuning.OnValueChanged += ApplyTuning;
            if (IsServer) tuning.Value = new FixedString4096Bytes(CampaignProgress.TuningSnapshot(3));
            LevelTuning.Apply(tuning.Value.ToString());
            progress.OnValueChanged += Present;
            if (IsServer) { start = Mathf.Min(3, CampaignProgress.ConsumeStart(3)); tether.CrewFell += Recover; }
            Present(-1, progress.Value);
        }
        public override void OnNetworkDespawn()
        {
            progress.OnValueChanged -= Present;
            tether.CrewFell -= Recover;
            tuning.OnValueChanged -= ApplyTuning;
            LevelTuning.Clear();
        }
        void ApplyTuning(FixedString4096Bytes oldValue, FixedString4096Bytes value)
        {
            LevelTuning.Apply(value.ToString());
            if (progress.Value >= 0 && objective != null && (altar == null || !altar.Lit)) objective.text = ObjectiveText(progress.Value);
        }
        string ObjectiveText(int value)
        {
            float delay = pillars != null && pillars.Length > 0 && pillars[0] != null ? pillars[0].Delay : 1.5f;
            return string.Format(Objectives[Mathf.Clamp(value, 0, Objectives.Length - 1)],
                delay.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ','));
        }
        void Present(int oldValue, int value)
        {
            objective.text = value < 0 ? "Đang chờ đủ Ba và Con…" : ObjectiveText(value);
            if (value < 0) return;
            // Progress only reaches 4 when the altar is lit (restores cap at 3), so this is a real victory.
            if (value == 4) { PlayerPrefs.SetInt("HMH.Level3.Completed", 1); MatchTracker.ChapterCompleted(3); }
            CampaignProgress.Save(3, value);
        }
        void Update()
        {
            PresentPortalObjective();
            if (IsSpawned && GameplayHudRouter.IsUnifiedHudActive && objective != null)
            {
                var legacyCanvas = objective.GetComponentInParent<Canvas>();
                if (legacyCanvas != null && legacyCanvas.enabled) legacyCanvas.enabled = false;
                string detail = altar != null && altar.Lit ? objective.text : progress.Value < 0 ? "Đang chờ đủ Ba và Con…" : ObjectiveText(progress.Value);
                bool canToggle = CanToggleTether;
                GameplayHudRouter.SetContinuousQuest(this, 10, "MÀN 3 · PHÁO ĐÀI", "Chinh Phục Pháo Đài", detail, canToggle ? TetherHint : null);
            }
            if (IsSpawned) GameplayHudRouter.SetObjective(this, 10, ShortObjective());
            HandleTetherToggle();
            PresentCrewAlerts();

            if (IsSpawned && !IsServer && GameManager.TakeNewLocalPlacement(ref handledPlacement)) CrewMemberPlacedRpc();
            if (!IsServer || !IsSpawned) return;
            if (ready) SeatPendingCrew();
            if (!ready)
            {
                if (!LevelTwoActors.All.Any(LevelOnePlayer.IsDad) || !LevelTwoActors.All.Any(p => !LevelOnePlayer.IsDad(p))) return;
                ready = true;
                tether.SetChainEnabled(tetherOnAtStart);
                Restore(start);
                return;
            }
            if (endingDirector != null && endingDirector.HasStarted) return;
            if (crewWiping)
            {
                // Cooldown like Levels 1/2: both players stay down, then are revived together.
                if (NetworkManager.ServerTime.Time >= crewRespawnAt.Value) Restore(progress.Value);
                return;
            }
            if (awaitingRevive)
            {
                // Each owner revives its own player when PlaceCrewRpc arrives, and the client's life state
                // replicates back a few frames later. Until then the server still sees "Eliminated":
                // judging it now would knock the crew down again forever.
                if (LevelTwoActors.AllPlayers.Any(IsEliminated) && Time.time < reviveTimeout) return;
                awaitingRevive = false;
                recoverAfter = Mathf.Max(recoverAfter, Time.time + 1f);
            }
            // Co-op rule: if either player dies, the whole crew restarts together at the checkpoint
            // (otherwise only the dead player respawns and the other one is left hanging on the ribbon).
            if (LevelTwoActors.AllPlayers.Any(IsEliminated)) { BeginCrewWipe(); return; }
            if (Time.time < recoverAfter) return;
            // Dad pulled into the abyss, or anyone falling who is not hanging on the ribbon (untied with K,
            // or the ribbon was still detached) -> the crew is down.
            // Standing on solid ground is never "in the abyss" (a checkpoint may sit below the abyss curve).
            bool anyoneInAbyss = tether.abyss != null &&
                LevelTwoActors.All.Any(a => tether.abyss.Below(a.transform) && !OnGround(a.transform.position));
            if (tether.CrewIsFalling || (anyoneInAbyss && !tether.IsSuspended)) { BeginCrewWipe(); return; }
            if (UpdateChildRescueTimer()) return;
            int enabledStage = NextStage(progress.Value);
            if (enabledStage != progress.Value) { Restore(enabledStage); return; }
            switch (progress.Value)
            {
                case 0: if (bridge.Open && BothBeyond(bridge.landing)) ReachCheckpoint(1); break;
                case 1: if (gate.Open && BothBeyond(gate.lever)) ReachCheckpoint(2); break;
                case 2: if (BothBeyond(checkpoints[6])) { ReachCheckpoint(3); altar.Armed = true; } break;
                case 3: if (altar.Lit) ReachCheckpoint(4); break;
            }
        }

        void ReachCheckpoint(int index)
        {
            if (index <= progress.Value) return;
            progress.Value = index;
            PresentCheckpointRpc();
        }

        [Rpc(SendTo.Everyone)]
        void PresentCheckpointRpc() => CheckpointFeedback.Show(checkpointChime);
        bool CanToggleTether => IsSpawned && tether != null && tether.IsSpawned && progress.Value >= 0 &&
            (endingDirector == null || !endingDirector.HasStarted) && !tether.CrewIsFalling && crewRespawnAt.Value < 0;

        /// <summary>Server: knock the whole crew down together and revive both after <see cref="crewRespawnDelay"/>.</summary>
        void BeginCrewWipe()
        {
            if (crewWiping) return;
            crewWiping = true;
            hangDeadline.Value = -1;
            crewRespawnAt.Value = NetworkManager.ServerTime.Time + Mathf.Max(.5f, crewRespawnDelay);
            tether.ResetForCheckpoint();
            EliminateCrewRpc();
        }

        [Rpc(SendTo.Everyone)]
        void EliminateCrewRpc()
        {
            tether.BeginRespawnGrace();
            foreach (var actor in LevelTwoActors.AllPlayers)
            {
                if (!actor.IsOwner) continue;
                LevelOnePlayer.ReleaseCoop(actor);
                // Same lifecycle as Level 1: elimination VFX, movement off; Restore revives both at once.
                if (!IsEliminated(actor)) actor.PlayerState.SetLifeState(PlayerLifeState.Eliminated);
            }
        }

        /// <summary>K: either player ties/unties the silk ribbon between Dad and Child (server-authoritative).</summary>
        void HandleTetherToggle()
        {
            if (tether == null || !tether.IsSpawned) return;
            bool pressed = false;
#if ENABLE_INPUT_SYSTEM
            pressed = Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame;
#else
            pressed = Input.GetKeyDown(KeyCode.K);
#endif
            // Send the explicit target state so simultaneous presses on both peers can't cancel out.
            if (pressed && CanToggleTether) tether.SetChainEnabled(!tether.IsChainEnabled);

            bool enabled = tether.IsChainEnabled;
            if (lastTetherEnabled.HasValue && lastTetherEnabled.Value != enabled && CanToggleTether)
            {
                toastText = enabled ? TetherTiedNotice : TetherUntiedNotice;
                toastUntil = Time.unscaledTime + 2.5f;
                if (GameplayHudRouter.IsUnifiedHudActive) GameplayHudRouter.PushNotice(toastText, 2.5f);
                UISoundManager.PlayClick();
            }
            lastTetherEnabled = enabled;
        }

        string ShortObjective()
        {
            if (altar != null && altar.Lit) return "Cùng nhau bước vào Cổng Ánh Sáng";
            switch (progress.Value)
            {
                case 0: return "Tìm cách hạ cầu: Ba ném Con qua vực, Con quay tời";
                case 1: return "Con chui qua khe bên phải, kéo cần mở cổng cho Ba";
                case 2: return "Cùng nhảy qua năm cọc đá trước khi chúng sụp";
                case 3: return "Né bánh răng và con lắc, Ba lên bệ trái, Con lên bệ phải";
                case 4: return "Cùng nhau bước vào Cổng Ánh Sáng";
                default: return "Chờ đủ Ba và Con...";
            }
        }

        void PresentPortalObjective()
        {
            if (objective == null || altar == null || !altar.Lit || (endingDirector != null && endingDirector.HasStarted)) return;
            if (altar.DadEnteredPortal && !altar.ChildEnteredPortal)
                objective.text = "Ba đã bước vào Cổng! Đang chờ Con bước vào cùng...";
            else if (!altar.DadEnteredPortal && altar.ChildEnteredPortal)
                objective.text = "Con đã bước vào Cổng! Đang chờ Ba bước vào cùng...";
            else
                objective.text = "Cổng Ánh Sáng đã mở! Hai cha con hãy cùng bước qua cánh cổng.";
        }
        static readonly RaycastHit[] GroundHits = new RaycastHit[8];
        static bool OnGround(Vector3 feet)
        {
            int n = Physics.RaycastNonAlloc(feet + Vector3.up * .2f, Vector3.down, GroundHits, .7f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (GroundHits[i].collider is not CharacterController) return true;
            return false;
        }

        static bool IsEliminated(CorePlayerManager actor) =>
            actor != null && actor.PlayerState != null && actor.PlayerState.LifeState == PlayerLifeState.Eliminated;

        /// <summary>
        /// Con rơi (treo trên xích hoặc đã rơi xuống vực) quá thời hạn mà Ba chưa kéo lên được -> cả đội về checkpoint.
        /// Returns true when it restarted the crew this frame.
        /// </summary>
        bool UpdateChildRescueTimer()
        {
            bool childFallen = tether.IsSuspended;
            double now = NetworkManager.ServerTime.Time;
            if (!childFallen)
            {
                if (hangDeadline.Value >= 0) hangDeadline.Value = -1;
                return false;
            }
            if (hangDeadline.Value < 0) { hangDeadline.Value = now + HangRescueSeconds; return false; }
            if (now < hangDeadline.Value) return false;
            BeginCrewWipe();
            return true;
        }

        string CrewAlertText()
        {
            if (IsSpawned && crewRespawnAt.Value >= 0)
            {
                int wait = Mathf.Max(1, Mathf.CeilToInt((float)(crewRespawnAt.Value - NetworkManager.ServerTime.Time)));
                return $"Một người đã ngã xuống! Cả đội hồi sinh sau {wait} giây...";
            }
            if (!IsSpawned || hangDeadline.Value < 0 || !tether.IsChainEnabled) return null;
            int left = Mathf.Max(0, Mathf.CeilToInt((float)(hangDeadline.Value - NetworkManager.ServerTime.Time)));
            return $"Con đang rơi! Ba giữ [G] kéo Con lên — còn {left} giây";
        }

        void PresentCrewAlerts()
        {
            if (!GameplayHudRouter.IsUnifiedHudActive) return;
            string text = CrewAlertText();
            if (text != null) GameplayHudRouter.SetContinuousRedAlert(this, 90, text);
        }

        private GUIStyle m_AlertBoxStyle;

        void OnGUI()
        {
            if (GameplayHudRouter.IsUnifiedHudActive) return;
            m_AlertBoxStyle ??= new GUIStyle(GUI.skin.box) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            if (toastText != null && Time.unscaledTime < toastUntil)
                GUI.Box(new Rect((Screen.width - 620) * 0.5f, Screen.height * 0.2f, 620, 48), GameLocalization.Tr(toastText), m_AlertBoxStyle);
            string text = CrewAlertText();
            if (text == null) return;
            GUI.Box(new Rect((Screen.width - 560) * 0.5f, Screen.height * 0.3f, 560, 54), GameLocalization.Tr(text), m_AlertBoxStyle);
        }

        static bool BothBeyond(Transform marker)
        {
            bool dad = false, child = false;
            foreach (var actor in LevelTwoActors.All)
                if (actor.transform.position.z >= marker.position.z - .25f && actor.transform.position.y >= marker.position.y - 1f)
                {
                    if (LevelOnePlayer.IsDad(actor)) dad = true; else child = true;
                }
            return dad && child;
        }
        void Recover()
        {
            if (endingDirector != null && endingDirector.HasStarted) return;
            if (ready && Time.time >= recoverAfter) BeginCrewWipe();
        }
        public void RequestRestart(bool fromBeginning) => RestartRpc(fromBeginning);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void RestartRpc(bool fromBeginning, RpcParams rpc = default)
        {
            if (!ready || crewWiping || (endingDirector != null && endingDirector.HasStarted) || tether.CrewIsFalling || Time.time < recoverAfter || !LevelTwoActors.Sender(NetworkManager, rpc.Receive.SenderClientId)) return;
            Restore(fromBeginning ? 0 : Mathf.Min(progress.Value, 3));
        }
        int handledPlacement;
        bool seatPending;
        // Client: GameManager just put our player at the scene's default spawn (first join,
        // "Continue", or a rejoin), possibly after the host's checkpoint restore. Ask to be seated again.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void CrewMemberPlacedRpc()
        {
            // Nếu là người chơi vừa mất mạng vào lại: giữ nguyên vị trí lúc mất kết nối, không kéo cả 2 về checkpoint!
            if (CoopConnectionMonitor.Instance != null && CoopConnectionMonitor.Instance.HasSavedPartnerPosition) return;
            seatPending = true;
        }
        void SeatPendingCrew()
        {
            if (!seatPending || !ready || crewWiping || tether.CrewIsFalling || Time.time < recoverAfter) return;
            seatPending = false;
            if (progress.Value < 4 && (endingDirector == null || !endingDirector.HasStarted)) Restore(Mathf.Min(progress.Value, 3));
        }
        static int NextStage(int index)
        {
            while (index >= 0 && index < StageQuests.Length && CampaignProgress.SkipQuest(3, StageQuests[index])) index++;
            return index;
        }
        void Restore(int index)
        {
            index = NextStage(index);
            recoverAfter = Time.time + 1;
            crewWiping = false;
            crewRespawnAt.Value = -1;
            awaitingRevive = true;
            reviveTimeout = Time.time + 3f;
            hangDeadline.Value = -1;
            progress.Value = index;
            tether.ResetForCheckpoint();
            bridge.Restore(index >= 1 || CampaignProgress.SkipQuest(3, "drawbridge"));
            gate.Restore(index >= 2 || CampaignProgress.SkipQuest(3, "crypt"));
            foreach (var platform in pillars) platform.Restore();
            altar.Armed = index >= 3;
            altar.Restore(index == 4);
            PlaceCrewRpc(index);
        }
        [Rpc(SendTo.Everyone)]
        void PlaceCrewRpc(int index)
        {
            // Freeze the tether locally first: this RPC arrives before `suspended`/partner positions replicate,
            // and the stale "crew falling" state would otherwise drag the Child back toward the old Dad position.
            tether.BeginRespawnGrace();
            // AllPlayers (not All): an eliminated player must be revived here too, together with the other one.
            foreach (var actor in LevelTwoActors.AllPlayers)
            {
                if (!actor.IsOwner) continue;
                LevelOnePlayer.ReleaseCoop(actor);
                LevelOnePlayer.Respawn(actor, checkpoints[index * 2 + (LevelOnePlayer.IsDad(actor) ? 0 : 1)]);
            }
        }
    }
}
