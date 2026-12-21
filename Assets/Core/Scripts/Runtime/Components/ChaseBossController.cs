using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;

namespace Blocks.Gameplay.Core
{
    public enum ChaseState : byte { Waiting, Chasing, Caught, Stopped }

    [RequireComponent(typeof(NetworkObject))]
    public sealed class ChaseBossController : NetworkBehaviour
    {
        [Serializable] public struct Checkpoint
        {
            public Transform dad;
            public Transform child;
            public float bossDistance;
        }

        public ChaseWaypointRoute route;
        public Transform bossVisual;
        public Checkpoint[] checkpoints = Array.Empty<Checkpoint>();
        public float baseSpeed = 4.5f;
        public float slowdownSpeed = 1.8f;
        public float dangerRadius = 8f;
        public float catchDistance = 2.2f;
        public float respawnDelay = 3f;
        public float startGrace = 5f;
        public AudioSource footsteps;
        public Animator bossAnimator;

        [Header("Off-route penalty")]
        [Tooltip("Players further than this (metres, horizontal) from the red chase route are off the trail.")]
        public float routeHalfWidth = 8f;
        [Tooltip("Seconds a player may stay off the trail before losing health (covers co-op throws and short detours).")]
        public float offRouteGrace = 1.5f;
        [Tooltip("Health lost per second while off the trail. Health 100 → about 3.3 s (≈5 s including the grace) until death.")]
        public float offRouteDamagePerSecond = 30f;
        [Tooltip("Extra areas where leaving the route is allowed (shortcuts, side paths). Use Box/Sphere/Capsule colliders; triggers are fine. Obstacle pace zones are included automatically.")]
        public Collider[] offRouteSafeZones = Array.Empty<Collider>();
        private const float OffRouteTick = 0.25f;
        private readonly Dictionary<CorePlayerManager, float> offRouteSince = new Dictionary<CorePlayerManager, float>();
        private float nextOffRouteTick;
        private float localOffRouteSince = -1f;

        [Header("Story cutscene")]
        [Tooltip("The boss waits for every player to finish the story slideshow, but never longer than this (seconds).")]
        public float storyWaitTimeout = 60f;
        private readonly HashSet<ulong> storyFinishedClients = new HashSet<ulong>();
        private bool storyReported;
        private float storyWaitStartedAt = -1f;
        public UnityEvent onPlayerCaught = new UnityEvent();
        public UnityEvent onBossStopped = new UnityEvent();
        public event Action<int> CheckpointReset;

        private readonly NetworkVariable<float> distance = new NetworkVariable<float>();
        private readonly NetworkVariable<int> checkpoint = new NetworkVariable<int>();
        private readonly NetworkVariable<ChaseState> state = new NetworkVariable<ChaseState>(ChaseState.Waiting);
        private readonly HashSet<UnityEngine.Object> obstacles = new HashSet<UnityEngine.Object>();
        private readonly List<CorePlayerManager> players = new List<CorePlayerManager>();
        private float refreshAt, moveAfter, nextFootstep, displayDistance;
        private Coroutine respawnRoutine;
        private bool finalCharge;
        private bool overrideVisualTracking;

        public void SetVisualOverride(bool overrideTracking)
        {
            overrideVisualTracking = overrideTracking;
        }

        public bool IsVisualOverridden => overrideVisualTracking;
        public IReadOnlyList<CorePlayerManager> Players => players;
        public ChaseState State => state.Value;
        public int CheckpointIndex => checkpoint.Value;
        public float TravelDistance => distance.Value;
        public float CurrentSpeed => obstacles.Count > 0 ? slowdownSpeed : baseSpeed;

        // Moderator level params (LevelTuning). Written into the fields only when the server sent a
        // value, so the Inspector values stay the fallback and validation scripts keep their overrides.
        private void ApplyTuning()
        {
            Tune("bossBaseSpeed", ref baseSpeed);
            Tune("bossSlowdownSpeed", ref slowdownSpeed);
            Tune("bossDangerRadius", ref dangerRadius);
            Tune("bossCatchDistance", ref catchDistance);
            Tune("bossStartGrace", ref startGrace);
            Tune("bossOffRouteDamagePerSecond", ref offRouteDamagePerSecond);
        }
        private static void Tune(string key, ref float field) { if (LevelTuning.Has(key)) field = LevelTuning.Get(key, field); }

        public override void OnNetworkSpawn()
        {
            LevelTuning.Bind(ApplyTuning);
            displayDistance = distance.Value;
            obstacleZones = null; // re-collected lazily once obstacles exist
            state.OnValueChanged += StateChanged;
            RefreshPlayers();
        }

        public override void OnNetworkDespawn()
        {
            state.OnValueChanged -= StateChanged;
            LevelTuning.Unbind(ApplyTuning);
            if (respawnRoutine != null) StopCoroutine(respawnRoutine);
            obstacles.Clear();
            players.Clear();
        }

        private void StateChanged(ChaseState previous, ChaseState current)
        {
            if (current == ChaseState.Caught) onPlayerCaught.Invoke();
            if (current == ChaseState.Stopped) onBossStopped.Invoke();
            UpdateBossAnimation();
        }

        private void RefreshPlayers()
        {
            players.Clear();
            foreach (var player in FindObjectsByType<CorePlayerManager>(FindObjectsSortMode.None))
                if (player.IsSpawned && player.GetComponent<SoloCompanionDummy>() == null) players.Add(player);
            refreshAt = Time.unscaledTime + 0.5f;
        }

        private void Update()
        {
            if (!IsSpawned || route == null || bossVisual == null) return;
            if (Time.unscaledTime >= refreshAt) RefreshPlayers();
            if (!storyReported && !CampaignStoryCutscene.BlocksGameplay)
            {
                storyReported = true;
                StoryFinishedRpc();
            }
            if (IsServer)
            {
                obstacles.RemoveWhere(item => item == null);
                // The chase starts only once both players have finished (or skipped) the story slideshow.
                if (state.Value == ChaseState.Waiting && HasBothRoles() && EveryoneFinishedStory())
                {
                    state.Value = ChaseState.Chasing;
                    moveAfter = Time.time + startGrace;
                }
                if (state.Value == ChaseState.Chasing && HasBothRoles())
                {
                    if (Time.time >= moveAfter || finalCharge) distance.Value = Mathf.Min(route.Length, distance.Value + (finalCharge ? Mathf.Max(12f, (route.Length - distance.Value) / 0.6f) : CurrentSpeed) * Time.deltaTime);
                    Vector3 bossPosition = route.Sample(distance.Value, out _);
                    foreach (var player in players)
                    {
                        if (player == null) continue;
                        if (!finalCharge && Time.time >= moveAfter && (!LevelOnePlayer.IsAlive(player) || Vector3.Distance(player.transform.position, bossPosition) < catchDistance))
                        { CatchTeam(); break; }
                    }
                }
            }
            UpdateOffRoutePenalty();
            if (!overrideVisualTracking)
            {
                // Server decides progress; remote views interpolate only the presentation.
                displayDistance = IsServer || Mathf.Abs(displayDistance - distance.Value) > 10f
                    ? distance.Value : Mathf.Lerp(displayDistance, distance.Value, 1f - Mathf.Exp(-18f * Time.deltaTime));
                bossVisual.position = route.Sample(displayDistance, out var forward);
                forward.y = 0;
                if (forward.sqrMagnitude > 0.001f) bossVisual.rotation = Quaternion.Slerp(bossVisual.rotation, Quaternion.LookRotation(forward), Time.deltaTime * 8f);
                UpdateThreatFeedback();
                UpdateBossAnimation();
            }

            if (GameplayHudRouter.IsUnifiedHudActive &&
                (state.Value == ChaseState.Waiting || state.Value == ChaseState.Chasing || state.Value == ChaseState.Caught))
            {
                string title = state.Value == ChaseState.Waiting ? "Chuẩn Bị Xuất Phát" : "Chạy Trốn Quái Vật";
                string detail = state.Value == ChaseState.Waiting
                    ? "Chờ đủ 2 người chơi (Ba & Con) sẵn sàng."
                    : "Vượt qua chướng ngại vật cùng nhau và chạy về phía Lâu Đài!";
                GameplayHudRouter.SetContinuousQuest(this, 10, "MÀN 1 · RỪNG SÂU", title, detail);
            }
            if (state.Value == ChaseState.Waiting)
                GameplayHudRouter.SetObjective(this, 10, "Chờ đồng đội sẵn sàng");
            else if (state.Value == ChaseState.Chasing)
                GameplayHudRouter.SetObjective(this, 10, "Chạy trốn khỏi quái đá theo đường mòn");
            else if (state.Value == ChaseState.Caught)
                GameplayHudRouter.SetObjective(this, 10, "Bị bắt! Đang quay về checkpoint...");

            if (GameplayHudRouter.IsAlertBannerActive)
            {
                if (state.Value == ChaseState.Caught)
                {
                    GameplayHudRouter.SetContinuousRedAlert(this, 100, "BOSS ĐÃ BẮT ĐƯỢC!\nBa và Con đang trở về checkpoint...");
                }
                else if (localOffRouteSince >= 0f)
                {
                    float left = offRouteGrace - (Time.time - localOffRouteSince);
                    string alertMsg = left > 0f
                        ? $"BẠN ĐANG RA KHỎI ĐƯỜNG CHẠY!\nQuay lại ngay ({left:0.0}s)"
                        : "BẠN ĐANG MẤT MÁU!\nQuay lại đường chạy trước khi kiệt sức!";
                    GameplayHudRouter.SetContinuousRedAlert(this, 90, alertMsg);
                }
            }
        }

        /// <summary>
        /// Health is owner-authoritative (CoreStatsHandler.ModifyStat only runs on the owner), so each client
        /// drains its own player. At 0 health CorePlayerManager marks the player Eliminated, which the server
        /// sees through LevelOnePlayer.IsAlive and resolves with the existing CatchTeam checkpoint reset.
        /// </summary>
        private void UpdateOffRoutePenalty()
        {
            bool active = state.Value == ChaseState.Chasing && !overrideVisualTracking && offRouteDamagePerSecond > 0f;
            localOffRouteSince = -1f;
            if (!active) { offRouteSince.Clear(); return; }

            bool tick = Time.time >= nextOffRouteTick;
            if (tick) nextOffRouteTick = Time.time + OffRouteTick;
            foreach (var player in players)
            {
                if (player == null || !player.IsOwner) continue;
                // Cutscenes and respawns disable input; do not punish players who cannot move.
                bool canPlay = LevelOnePlayer.IsAlive(player) && player.CoreInput != null && player.CoreInput.enabled;
                if (!canPlay || IsOnRoute(player.transform.position)) { offRouteSince.Remove(player); continue; }

                if (!offRouteSince.TryGetValue(player, out float since)) offRouteSince[player] = since = Time.time;
                localOffRouteSince = since;
                if (!tick || Time.time - since < offRouteGrace || player.CoreStats == null) continue;
                player.CoreStats.ModifyStat(StatKeys.Health, -offRouteDamagePerSecond * OffRouteTick,
                    player.OwnerClientId, ModificationSource.Environmental);
                if (CoreDirector.Instance != null)
                    CoreDirector.RequestCameraShake().WithDuration(0.15f).WithVelocity(0.12f).Execute();
            }
        }

        private bool IsOnRoute(Vector3 position)
        {
            if (route.HorizontalDistance(position) <= routeHalfWidth) return true;
            foreach (var zone in offRouteSafeZones)
                if (InsideZone(zone, position)) return true;
            // Puzzle areas (fallen tree, chasm, mudslide, castle climax) are always playable space.
            if (obstacleZones == null) obstacleZones = FindObstacleZones();
            foreach (var zone in obstacleZones)
                if (InsideZone(zone, position)) return true;
            return false;
        }

        private Collider[] obstacleZones;

        private Collider[] FindObstacleZones()
        {
            var zones = new List<Collider>();
            foreach (var obstacle in FindObjectsByType<LevelOneObstacle>(FindObjectsInactive.Include))
                if (obstacle.boss == this && obstacle.paceZone != null) zones.Add(obstacle.paceZone);
            return zones.ToArray();
        }

        // Collider.ClosestPoint returns the point itself when it is inside (Box/Sphere/Capsule/convex Mesh only).
        private static bool InsideZone(Collider zone, Vector3 position) =>
            zone != null && zone.enabled && zone.gameObject.activeInHierarchy &&
            (zone.ClosestPoint(position) - position).sqrMagnitude < 0.0001f;

        private void UpdateBossAnimation()
        {
            if (overrideVisualTracking) return;
            if (bossAnimator == null && bossVisual != null)
                bossAnimator = bossVisual.GetComponentInChildren<Animator>();
            if (bossAnimator != null)
            {
                bool isMoving = state.Value == ChaseState.Chasing && (Time.time >= moveAfter || finalCharge);
                bossAnimator.SetBool("IsMoving", isMoving);
            }
        }

        [Rpc(SendTo.Server)]
        private void StoryFinishedRpc(RpcParams rpcParams = default) => storyFinishedClients.Add(rpcParams.Receive.SenderClientId);

        /// <summary>Server: every connected client finished the story, or the safety timeout elapsed.</summary>
        private bool EveryoneFinishedStory()
        {
            if (storyWaitStartedAt < 0f) storyWaitStartedAt = Time.unscaledTime;
            if (Time.unscaledTime - storyWaitStartedAt >= storyWaitTimeout) return true;
            foreach (var id in NetworkManager.ConnectedClientsIds)
                if (!storyFinishedClients.Contains(id)) return false;
            return true;
        }

        private bool HasBothRoles()
        {
            bool dad = false, child = false;
            foreach (var player in players)
            {
                if (player == null) continue;
                if (LevelOnePlayer.IsDad(player)) dad = true; else child = true;
            }
            return dad && child;
        }

        private void UpdateThreatFeedback()
        {
            if (state.Value != ChaseState.Chasing || Time.time < nextFootstep) return;
            float nearestLocal = NearestLocalPlayerDistance();
            nextFootstep = Time.time + (obstacles.Count > 0 ? 0.85f : 0.55f);
            if (nearestLocal >= dangerRadius) return;
            float intensity = Mathf.Clamp01(1f - nearestLocal / dangerRadius);
            if (footsteps != null && footsteps.clip != null) footsteps.PlayOneShot(footsteps.clip, Mathf.Lerp(0.25f, 1f, intensity));
            if (CoreDirector.Instance != null)
                CoreDirector.RequestCameraShake().WithDuration(0.2f).WithVelocity(0.08f + intensity * 0.65f).Execute();
        }

        /// <summary>Khoảng cách từ boss tới người chơi cục bộ (còn sống) gần nhất; +Infinity nếu không có.</summary>
        public float NearestLocalPlayerDistance()
        {
            float nearest = float.PositiveInfinity;
            if (bossVisual == null) return nearest;
            foreach (var player in players)
                if (player != null && player.IsOwner && LevelOnePlayer.IsAlive(player))
                    nearest = Mathf.Min(nearest, Vector3.Distance(player.transform.position, bossVisual.position));
            return nearest;
        }

        public void SetObstacleActive(UnityEngine.Object source, bool active)
        {
            if (!IsServer || source == null) return;
            if (active) obstacles.Add(source); else obstacles.Remove(source);
        }

        public void RestoreCampaignCheckpoint(int index)
        {
            if (!IsServer || checkpoints.Length == 0) return;
            StopAllCoroutines(); respawnRoutine = null;
            checkpoint.Value = Mathf.Clamp(index, 0, checkpoints.Length - 1);
            finalCharge = false; obstacles.Clear();
            distance.Value = checkpoints[checkpoint.Value].bossDistance;
            moveAfter = Time.time + startGrace;
            // The last checkpoint is inside the castle, after the gate climax has
            // stopped the chase. Restoring it as Chasing re-enables the forest's
            // off-route damage while the players are correctly standing in the
            // courtyard, which is not part of the chase route.
            state.Value = checkpoint.Value == checkpoints.Length - 1
                ? ChaseState.Stopped
                : ChaseState.Chasing;
            RestoreCrewRpc(checkpoint.Value);
        }

        [Rpc(SendTo.Everyone)]
        private void RestoreCrewRpc(int index)
        {
            InGameEscapeMenuManager.Instance?.CloseMenu();
            if (respawnRoutine != null) { StopCoroutine(respawnRoutine); respawnRoutine = null; }
            RefreshPlayers();
            foreach (var player in players)
            {
                if (!player.IsOwner) continue;
                LevelOnePlayer.ReleaseCoop(player);
                LevelOnePlayer.Respawn(player, LevelOnePlayer.IsDad(player) ? checkpoints[index].dad : checkpoints[index].child);
                player.CoreInput.enabled = true;
                player.SetMovementInputEnabled(true);
            }
            CheckpointReset?.Invoke(index);
        }

        public void SetCheckpoint(int index)
        {
            if (!IsServer || index <= checkpoint.Value || index >= checkpoints.Length || state.Value != ChaseState.Chasing) return;
            checkpoint.Value = index;
        }

        public void EliminateAndRespawnTeam(int index)
        {
            if (checkpoints.Length == 0) return;
            index = Mathf.Clamp(index, 0, checkpoints.Length - 1);
            if (IsServer)
            {
                checkpoint.Value = index;
                BeginTeamRespawnRpc(index);
            }
            else if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
            {
                InGameEscapeMenuManager.Instance?.CloseMenu();
                if (respawnRoutine != null) StopCoroutine(respawnRoutine);
                respawnRoutine = StartCoroutine(RespawnOwners(index));
            }
        }

        public void CatchTeam()
        {
            if (!IsServer || state.Value != ChaseState.Chasing || checkpoints.Length == 0) return;
            state.Value = ChaseState.Caught;
            BeginTeamRespawnRpc(checkpoint.Value);
            StartCoroutine(ResumeChase());
        }

        [Rpc(SendTo.Everyone)]
        private void BeginTeamRespawnRpc(int index)
        {
            InGameEscapeMenuManager.Instance?.CloseMenu();
            if (respawnRoutine != null) StopCoroutine(respawnRoutine);
            respawnRoutine = StartCoroutine(RespawnOwners(index));
        }

        private IEnumerator RespawnOwners(int index)
        {
            RefreshPlayers();
            foreach (var player in players)
            {
                if (!player.IsOwner) continue;
                LevelOnePlayer.ReleaseCoop(player);
                // Same lifecycle consumed by Platformer VisualsAddon: elimination VFX/SFX and component shutdown.
                player.PlayerState.SetLifeState(PlayerLifeState.Eliminated);
            }
            CheckpointReset?.Invoke(index);
            yield return new WaitForSeconds(respawnDelay);
            RefreshPlayers();
            foreach (var player in players)
            {
                LevelOnePlayer.Respawn(player, LevelOnePlayer.IsDad(player) ? checkpoints[index].dad : checkpoints[index].child);
                if (player.IsOwner && index < checkpoints.Length - 1)
                { player.CoreInput.enabled = true; player.SetMovementInputEnabled(true); }
            }
            respawnRoutine = null;
        }

        private IEnumerator ResumeChase()
        {
            yield return new WaitForSeconds(respawnDelay + 0.5f);
            distance.Value = checkpoints[checkpoint.Value].bossDistance;
            obstacles.Clear();
            moveAfter = Time.time + startGrace;
            state.Value = ChaseState.Chasing;
        }

        public void StopAtGate()
        {
            if (!IsServer) return;
            state.Value = ChaseState.Stopped;
            obstacles.Clear();
        }

        public void ChargeGate()
        {
            if (IsServer && state.Value == ChaseState.Chasing) finalCharge = true;
        }

        private void OnGUI()
        {
            if (!IsSpawned || GameplayHudRouter.IsAlertBannerActive) return;
            if (state.Value == ChaseState.Caught)
            {
                GUI.Box(new Rect(Screen.width / 2f - 230, Screen.height * 0.3f, 460, 65),
                    GameLocalization.Tr("BOSS ĐÃ BẮT ĐƯỢC!\nBa và Con đang trở về checkpoint..."));
                return;
            }
            if (localOffRouteSince < 0f) return;
            float left = offRouteGrace - (Time.time - localOffRouteSince);
            GUI.Box(new Rect(Screen.width / 2f - 230, Screen.height * 0.22f, 460, 65), GameLocalization.Tr(left > 0f
                ? $"BẠN ĐANG RA KHỎI ĐƯỜNG CHẠY!\nQuay lại ngay ({left:0.0}s)"
                : "BẠN ĐANG MẤT MÁU!\nQuay lại đường chạy trước khi kiệt sức!"));
        }

        private void OnDrawGizmosSelected()
        {
            // Allowed corridor around the red route (ChaseWaypointRoute draws the centre line).
            if (route == null || route.waypoints == null || routeHalfWidth <= 0f) return;
            Gizmos.color = new Color(1f, 0.6f, 0f);
            for (int i = 1; i < route.waypoints.Length; i++)
            {
                if (!route.waypoints[i - 1] || !route.waypoints[i]) continue;
                Vector3 a = route.waypoints[i - 1].position, b = route.waypoints[i].position;
                Vector3 side = Vector3.Cross(Vector3.up, b - a); side.y = 0;
                if (side.sqrMagnitude < 0.0001f) continue;
                side = side.normalized * routeHalfWidth;
                Gizmos.DrawLine(a + side, b + side);
                Gizmos.DrawLine(a - side, b - side);
            }
        }
    }
}
