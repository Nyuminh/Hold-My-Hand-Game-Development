using System.Linq;
using UnityEngine.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    public sealed class LevelThreeManager : NetworkBehaviour
    {
        public CoopTetherChain tether;
        public LevelThreeDrawbridgePulley bridge;
        public LevelThreeCryptCrawlGate gate;
        public CollapsingPlatform[] pillars;
        public DualAltarPortal altar;
        public LevelThreeEndingDirector endingDirector;
        public Transform[] checkpoints;
        public Text objective;
        readonly NetworkVariable<int> progress = new(-1);
        // Moderator level params chosen by the host (see LevelTuning); replicated so both peers agree.
        readonly NetworkVariable<FixedString4096Bytes> tuning = new();
        // Server time at which a fallen Child is given up on and the crew restarts (-1: nobody is falling).
        readonly NetworkVariable<double> hangDeadline = new(-1);
        bool ready;
        float recoverAfter;
        float wipeAt = -1f;
        float crewDownUntil;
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
                GameplayHudRouter.SetContinuousQuest(this, 10, "MÀN 3 · PHÁO ĐÀI", "Chinh Phục Pháo Đài", detail);
            }
            PresentCrewAlerts();

            if (!IsServer || !IsSpawned) return;
            if (!ready)
            {
                if (!LevelTwoActors.All.Any(LevelOnePlayer.IsDad) || !LevelTwoActors.All.Any(p => !LevelOnePlayer.IsDad(p))) return;
                ready = true;
                Restore(start);
                return;
            }
            if (endingDirector != null && endingDirector.HasStarted) return;
            // Co-op rule: if either player dies, the whole crew restarts together at the checkpoint
            // (otherwise only the dead player respawns and the other one is left hanging on the chain).
            if (LevelTwoActors.AllPlayers.Any(IsEliminated))
            {
                if (wipeAt < 0f) { wipeAt = Time.time + 2f; CrewDownRpc(); }
                else if (Time.time >= wipeAt) { wipeAt = -1f; Restore(progress.Value); }
                return;
            }
            wipeAt = -1f;
            if (tether.CrewIsFalling || Time.time < recoverAfter) return;
            if (UpdateChildRescueTimer()) return;
            int enabledStage = NextStage(progress.Value);
            if (enabledStage != progress.Value) { Restore(enabledStage); return; }
            switch (progress.Value)
            {
                case 0: if (bridge.Open && BothBeyond(bridge.landing)) progress.Value = 1; break;
                case 1: if (gate.Open && BothBeyond(gate.lever)) progress.Value = 2; break;
                case 2: if (BothBeyond(checkpoints[6])) { progress.Value = 3; altar.Armed = true; } break;
                case 3: if (altar.Lit) progress.Value = 4; break;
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
        static bool IsEliminated(CorePlayerManager actor) =>
            actor != null && actor.PlayerState != null && actor.PlayerState.LifeState == PlayerLifeState.Eliminated;

        /// <summary>
        /// Con rơi (treo trên xích hoặc đã rơi xuống vực) quá thời hạn mà Ba chưa kéo lên được -> cả đội về checkpoint.
        /// Returns true when it restarted the crew this frame.
        /// </summary>
        bool UpdateChildRescueTimer()
        {
            var child = LevelTwoActors.All.FirstOrDefault(p => !LevelOnePlayer.IsDad(p));
            bool childFallen = tether.IsSuspended ||
                (child != null && tether.abyss != null && tether.abyss.Below(child.transform));
            double now = NetworkManager.ServerTime.Time;
            if (!childFallen)
            {
                if (hangDeadline.Value >= 0) hangDeadline.Value = -1;
                return false;
            }
            if (hangDeadline.Value < 0) { hangDeadline.Value = now + HangRescueSeconds; return false; }
            if (now < hangDeadline.Value) return false;
            hangDeadline.Value = -1;
            Restore(progress.Value);
            return true;
        }

        [Rpc(SendTo.Everyone)]
        void CrewDownRpc() => crewDownUntil = Time.unscaledTime + 3f;

        string CrewAlertText()
        {
            if (Time.unscaledTime < crewDownUntil) return "Một người đã ngã xuống! Cả đội quay lại checkpoint...";
            if (!IsSpawned || hangDeadline.Value < 0) return null;
            int left = Mathf.Max(0, Mathf.CeilToInt((float)(hangDeadline.Value - NetworkManager.ServerTime.Time)));
            return $"Con đang rơi! Ba giữ [G] kéo Con lên — còn {left} giây";
        }

        void PresentCrewAlerts()
        {
            if (!GameplayHudRouter.IsUnifiedHudActive) return;
            string text = CrewAlertText();
            if (text != null) GameplayHudRouter.SetContinuousRedAlert(this, 90, text);
        }

        void OnGUI()
        {
            if (GameplayHudRouter.IsUnifiedHudActive) return;
            string text = CrewAlertText();
            if (text == null) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect((Screen.width - 560) * 0.5f, Screen.height * 0.3f, 560, 54), GameLocalization.Tr(text), style);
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
            if (ready && Time.time >= recoverAfter) Restore(progress.Value);
        }
        public void RequestRestart(bool fromBeginning) => RestartRpc(fromBeginning);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void RestartRpc(bool fromBeginning, RpcParams rpc = default)
        {
            if (!ready || (endingDirector != null && endingDirector.HasStarted) || tether.CrewIsFalling || Time.time < recoverAfter || !LevelTwoActors.Sender(NetworkManager, rpc.Receive.SenderClientId)) return;
            Restore(fromBeginning ? 0 : Mathf.Min(progress.Value, 3));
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
            wipeAt = -1f;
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
