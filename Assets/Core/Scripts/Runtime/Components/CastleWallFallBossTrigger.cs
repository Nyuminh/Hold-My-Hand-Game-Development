using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Trigger component placed on exterior drop-off areas beneath the castle walls.
    /// ACTIVE ONLY IN PHASE 2 (Courtyard Rear Gate Key Quest).
    /// In Phase 1 (forest chase), this component remains completely inactive.
    /// If a player jumps/falls outside the fortress during the key quest, the Boss immediately
    /// rushes towards them men theo chân tường ngoài (Exterior Clearance Highway), eliminates the team on contact,
    /// and respawns them safely inside Checkpoint 4 (Courtyard).
    /// Synchronized across Host and Clients via Netcode RPCs.
    /// </summary>
    public class CastleWallFallBossTrigger : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private ChaseBossController boss;
        [SerializeField] private CastleCourtyardQuestManager quest;
        [SerializeField] private Transform fortressTransform;

        [Header("Punish Settings")]
        [SerializeField] private float bossChargeSpeed = 24f;
        [SerializeField] private float catchDistance = 2.5f;

        private bool isAmbushing;
        private Coroutine ambushRoutine;
        private string activeDeathNotice = "";
        private float noticeTimer = 0f;

        private bool hasSavedOriginalTransform;
        private Vector3 originalBossPos;
        private Quaternion originalBossRot;

        private bool HasAuthority => NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening || IsServer;
        private float nextAmbushAllowedAt;

        /// <summary>Danh sách người chơi còn sống (chạy được cả khi chơi offline, không chỉ khi đã có Netcode).</summary>
        private static IEnumerable<CorePlayerManager> AlivePlayers()
        {
            var net = NetworkManager.Singleton;
            if (net != null && net.IsListening)
            {
                foreach (var p in LevelTwoActors.All) yield return p;
                yield break;
            }
            foreach (var p in Object.FindObjectsByType<CorePlayerManager>(FindObjectsSortMode.None))
                if (p != null && LevelOnePlayer.IsAlive(p)) yield return p;
        }

        // Footprint (local fortress space) that counts as "inside the walls".
        private const float FootprintHalfX = 3.32f;
        private const float FootprintHalfZ = 3.02f;
        // Player must be this close to the outside terrain to count as "fallen out" (world units).
        private const float MaxHeightAboveGround = 2.5f;
        // Player must stay outside continuously for this long before the boss reacts.
        private const float OutsideDwellSeconds = 0.5f;

        private readonly Dictionary<CorePlayerManager, float> outsideSince = new Dictionary<CorePlayerManager, float>();
        private static readonly RaycastHit[] groundHits = new RaycastHit[16];

        private bool IsOutsideFootprint(Vector3 worldPos)
        {
            if (fortressTransform == null) return false;
            Vector3 localPos = fortressTransform.InverseTransformPoint(worldPos);
            return Mathf.Abs(localPos.x) > FootprintHalfX || Mathf.Abs(localPos.z) > FootprintHalfZ;
        }

        /// <summary>
        /// True only when the player is outside the wall footprint AND actually down on the outside ground.
        /// Standing / walking / jumping on top of the walls or towers is NOT "outside" (the outer half of the
        /// wall top lies beyond the footprint, which used to trigger the ambush falsely).
        /// </summary>
        private bool IsOutsideFortress(CorePlayerManager player)
        {
            if (player == null || fortressTransform == null) return false;
            Vector3 pos = player.transform.position;
            if (!IsOutsideFootprint(pos)) return false;
            if (IsStandingOnFortress(player)) return false;
            return pos.y - OutsideGroundHeight(pos) <= MaxHeightAboveGround;
        }

        /// <summary>Raycasts down from the player; true if the first solid surface below belongs to the castle.</summary>
        private bool IsStandingOnFortress(CorePlayerManager player)
        {
            Vector3 origin = player.transform.position + Vector3.up * 0.5f;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Transform bestHit = null;
            for (int i = 0; i < count; i++)
            {
                var col = groundHits[i].collider;
                if (col == null || col.transform.IsChildOf(player.transform)) continue;
                if (groundHits[i].distance < best) { best = groundHits[i].distance; bestHit = col.transform; }
            }
            return bestHit != null && bestHit.IsChildOf(fortressTransform);
        }

        /// <summary>Height of the outside terrain under worldPos, ignoring the castle geometry.</summary>
        private float OutsideGroundHeight(Vector3 worldPos)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain != null && terrain.terrainData != null)
            {
                Vector3 tp = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (worldPos.x >= tp.x && worldPos.x <= tp.x + size.x && worldPos.z >= tp.z && worldPos.z <= tp.z + size.z)
                    return terrain.SampleHeight(worldPos) + tp.y;
            }

            Vector3 origin = new Vector3(worldPos.x, worldPos.y + 40f, worldPos.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 200f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float lowest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var col = groundHits[i].collider;
                if (col == null || col.transform.IsChildOf(fortressTransform)) continue;
                if (col.GetComponentInParent<CorePlayerManager>() != null) continue;
                lowest = Mathf.Min(lowest, groundHits[i].point.y);
            }
            return lowest < float.MaxValue ? lowest : fortressTransform.position.y;
        }

        /// <summary>Clamp a world point so it stays outside the fortress footprint (boss never enters the courtyard).</summary>
        private Vector3 ClampOutsideFootprint(Vector3 worldPos)
        {
            if (fortressTransform == null) return worldPos;
            Vector3 l = fortressTransform.InverseTransformPoint(worldPos);
            const float margin = 0.35f; // keep boss clear of the outer wall face
            float hx = FootprintHalfX + margin, hz = FootprintHalfZ + margin;
            if (Mathf.Abs(l.x) < hx && Mathf.Abs(l.z) < hz)
            {
                // Push out through the nearest side.
                if (hx - Mathf.Abs(l.x) < hz - Mathf.Abs(l.z)) l.x = Mathf.Sign(l.x == 0f ? 1f : l.x) * hx;
                else l.z = Mathf.Sign(l.z == 0f ? 1f : l.z) * hz;
            }
            Vector3 w = fortressTransform.TransformPoint(l);
            w.y = OutsideGroundHeight(w);
            return w;
        }

        private bool IsCourtyardPhaseActive()
        {
            var q = quest != null ? quest : CastleCourtyardQuestManager.Instance;
            if (q != null && q.CurrentStep >= CourtyardQuestStep.RearGateUnlocked) return false;
            if (q != null && q.CurrentStep >= CourtyardQuestStep.TalkToFrontGuard) return true;
            return boss != null && boss.State == ChaseState.Stopped;
        }

        private void Awake()
        {
            EnsureReferences();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            EnsureReferences();
        }

        private void EnsureReferences()
        {
            if (boss == null) boss = Object.FindFirstObjectByType<ChaseBossController>();
            if (quest == null) quest = Object.FindFirstObjectByType<CastleCourtyardQuestManager>();
            if (fortressTransform == null)
            {
                var f = GameObject.Find("Castle_Fortress_v2");
                if (f != null) fortressTransform = f.transform;
            }
        }

        private void Update()
        {
            if (noticeTimer > 0f)
            {
                noticeTimer -= Time.deltaTime;
                if (noticeTimer <= 0f)
                {
                    activeDeathNotice = "";
                }
            }

            // Fail-safe perimeter check for any alive player landing outside the castle walls during Phase 2
            if (HasAuthority && !isAmbushing && Time.time >= nextAmbushAllowedAt)
            {
                EnsureReferences();
                if (IsCourtyardPhaseActive() && fortressTransform != null)
                {
                    foreach (var p in AlivePlayers())
                    {
                        if (p == null) continue;
                        if (!LevelOnePlayer.IsAlive(p) || !IsOutsideFortress(p))
                        {
                            outsideSince.Remove(p);
                            continue;
                        }
                        if (!outsideSince.TryGetValue(p, out float since))
                        {
                            outsideSince[p] = Time.time;
                            continue;
                        }
                        if (Time.time - since >= OutsideDwellSeconds)
                        {
                            outsideSince.Clear();
                            TriggerAmbush(p);
                            break;
                        }
                    }
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!HasAuthority || isAmbushing || Time.time < nextAmbushAllowedAt) return;

            EnsureReferences();
            if (!IsCourtyardPhaseActive())
                return;

            var player = other.GetComponentInParent<CorePlayerManager>();
            if (player == null || !LevelOnePlayer.IsAlive(player)) return;
            // The trigger strips overlap the wall footprint: only ambush players really down on the outside ground.
            if (!IsOutsideFortress(player)) return;

            TriggerAmbush(player);
        }

        private void TriggerAmbush(CorePlayerManager player)
        {
            if (isAmbushing || player == null) return;

            Vector3[] waypoints = BuildPerimeterPath(player.transform.position);

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                StartWallAmbushRpc(player.NetworkObjectId, waypoints);
            }
            else
            {
                if (ambushRoutine != null) StopCoroutine(ambushRoutine);
                ambushRoutine = StartCoroutine(FollowAmbushPathRoutine(player, waypoints));
            }
        }

        /// <summary>
        /// Builds a collision-free path men theo chân tường ngoài của lâu đài Castle_Fortress_v2.
        /// Tuyệt đối không bao giờ đâm xuyên qua tường thành hay tháp canh.
        /// </summary>
        public Vector3[] BuildPerimeterPath(Vector3 targetWorldPos)
        {
            EnsureReferences();
            if (fortressTransform == null)
            {
                return new Vector3[] { targetWorldPos };
            }

            // Local coordinates of target relative to fortress
            Vector3 localTarget = fortressTransform.InverseTransformPoint(targetWorldPos);

            // Exterior Highway Ring in local fortress space (radius ~4.5 - 4.8)
            // 0: Front Gate (South in local space: Z = +4.2)
            // 1: Corner 1 (Front-Right: X = +4.5, Z = +4.5)
            // 2: Mid-Right (X = +4.8, Z = 0)
            // 3: Corner 2 (Rear-Right, near Key: X = +4.5, Z = -4.5)
            // 4: Rear Gate (North in local space: Z = -4.8)
            // 5: Corner 3 (Rear-Left: X = -4.5, Z = -4.5)
            // 6: Mid-Left (X = -4.8, Z = 0)
            // 7: Corner 4 (Front-Left: X = -4.5, Z = +4.5)
            Vector3[] ringLocal = new Vector3[]
            {
                new Vector3(0f, 0.05f, 4.2f),      // 0: Front gate
                new Vector3(4.5f, 0.05f, 4.5f),    // 1: Corner 1 (Front-Right)
                new Vector3(4.8f, 0.05f, 0f),      // 2: Mid-Right
                new Vector3(4.5f, 0.05f, -4.5f),   // 3: Corner 2 (Rear-Right)
                new Vector3(0f, 0.05f, -4.8f),     // 4: Rear gate
                new Vector3(-4.5f, 0.05f, -4.5f),  // 5: Corner 3 (Rear-Left)
                new Vector3(-4.8f, 0.05f, 0f),     // 6: Mid-Left
                new Vector3(-4.5f, 0.05f, 4.5f)    // 7: Corner 4 (Front-Left)
            };

            List<Vector3> path = new List<Vector3>();

            // Always start at Front Gate where the boss is standing
            path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[0])));

            // Determine flank: localTarget.x >= 0 means Right flank (towards Key/East), else Left flank (towards West)
            bool isRightFlank = localTarget.x >= 0f;

            if (isRightFlank)
            {
                // Go around right flank towards target
                path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[1]))); // Corner 1
                if (localTarget.z < 2.5f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[2]))); // Mid-Right
                }
                if (localTarget.z < -2.0f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[3]))); // Corner 2
                }
                if (localTarget.z < -4.0f && localTarget.x < 2.5f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[4]))); // Rear Gate
                }
            }
            else
            {
                // Go around left flank towards target
                path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[7]))); // Corner 4
                if (localTarget.z < 2.5f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[6]))); // Mid-Left
                }
                if (localTarget.z < -2.0f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[5]))); // Corner 3
                }
                if (localTarget.z < -4.0f && localTarget.x > -2.5f)
                {
                    path.Add(SnapToGround(fortressTransform.TransformPoint(ringLocal[4]))); // Rear Gate
                }
            }

            // Finally add the player's ground position outside the wall (never inside the courtyard)
            path.Add(ClampOutsideFootprint(targetWorldPos));

            return path.ToArray();
        }

        private Vector3 SnapToGround(Vector3 worldPos)
        {
            if (Physics.Raycast(worldPos + Vector3.up * 10f, Vector3.down, out RaycastHit hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.point;
            }
            return worldPos;
        }

        [Rpc(SendTo.Everyone)]
        private void StartWallAmbushRpc(ulong victimNetworkObjectId, Vector3[] waypoints)
        {
            EnsureReferences();
            CorePlayerManager victim = null;

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.SpawnManager != null)
            {
                if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(victimNetworkObjectId, out var netObj))
                {
                    victim = netObj.GetComponent<CorePlayerManager>();
                }
            }

            if (victim == null)
            {
                var players = Object.FindObjectsByType<CorePlayerManager>(FindObjectsSortMode.None);
                foreach (var p in players)
                {
                    if (p != null && p.NetworkObjectId == victimNetworkObjectId)
                    {
                        victim = p;
                        break;
                    }
                }
            }

            if (ambushRoutine != null) StopCoroutine(ambushRoutine);
            ambushRoutine = StartCoroutine(FollowAmbushPathRoutine(victim, waypoints));
        }

        private IEnumerator FollowAmbushPathRoutine(CorePlayerManager victim, Vector3[] waypoints)
        {
            EnsureReferences();
            if (boss == null || boss.bossVisual == null) yield break;

            isAmbushing = true;
            Transform visual = boss.bossVisual;

            if (!hasSavedOriginalTransform)
            {
                originalBossPos = visual.position;
                originalBossRot = visual.rotation;
                hasSavedOriginalTransform = true;
            }

            // Unlock boss visual from route sampling so it can charge freely on all peers
            boss.SetVisualOverride(true);

            // Place boss at starting waypoint (front gate exterior)
            if (waypoints != null && waypoints.Length > 0)
            {
                visual.position = waypoints[0];
            }

            // Start Run animation on boss
            if (boss.bossAnimator != null)
            {
                boss.bossAnimator.SetBool("IsMoving", true);
            }

            ShowDeathNoticeLocal("QUÁI VẬT ĐÃ PHÁT HIỆN KẺ RƠI RA NGOÀI THÀNH!", 3.5f);

            int currentWpIndex = 0;
            float timeout = 22f;
            bool caught = false;

            while (timeout > 0f)
            {
                timeout -= Time.deltaTime;

                // Nếu nạn nhân đã trèo lại vào trong thành thì dừng rượt (sau 1.5s để tránh nhiễu lúc vừa rơi)
                if (timeout < 20.5f && victim != null && LevelOnePlayer.IsAlive(victim) && !IsOutsideFortress(victim))
                    break;

                // Determine target position: waypoints first, then directly to victim
                Vector3 targetPos;
                if (waypoints != null && currentWpIndex < waypoints.Length - 1)
                {
                    targetPos = waypoints[currentWpIndex];
                    Vector3 diff = targetPos - visual.position;
                    diff.y = 0;
                    if (diff.magnitude <= 3.0f)
                    {
                        currentWpIndex++;
                        targetPos = waypoints[currentWpIndex];
                    }
                }
                else
                {
                    targetPos = victim != null && LevelOnePlayer.IsAlive(victim)
                        ? ClampOutsideFootprint(victim.transform.position)
                        : (waypoints != null && waypoints.Length > 0 ? waypoints[waypoints.Length - 1] : visual.position);
                }

                Vector3 dir = targetPos - visual.position;
                dir.y = 0;

                if (dir.sqrMagnitude > 0.01f)
                {
                    visual.rotation = Quaternion.Slerp(visual.rotation, Quaternion.LookRotation(dir.normalized), Time.deltaTime * 14f);
                }

                float speed = Mathf.Max(22f, LevelTuning.Get("castleBossChargeSpeed", bossChargeSpeed));
                // Move on the horizontal plane only, glued to the outside ground (no flying up onto walls / into the courtyard).
                Vector3 flatTarget = new Vector3(targetPos.x, visual.position.y, targetPos.z);
                Vector3 next = Vector3.MoveTowards(visual.position, flatTarget, speed * Time.deltaTime);
                next.y = OutsideGroundHeight(next);
                visual.position = next;

                // Elimination check (Server authoritatively verifies distance to victim; victim must really be outside on the ground)
                Vector3 victimPos = victim != null ? victim.transform.position : targetPos;
                Vector3 distVector = victimPos - visual.position;
                distVector.y = 0;
                bool victimReachable = victim == null || IsOutsideFortress(victim);

                if (victimReachable && distVector.magnitude <= catchDistance)
                {
                    caught = true;
                    break;
                }

                yield return null;
            }

            nextAmbushAllowedAt = Time.time + 3f;
            if (HasAuthority)
            {
                if (caught)
                {
                    ShowDeathNoticeRpc("BẠN ĐÃ RƠI RA NGOÀI THÀNH VÀ BỊ QUÁI VẬT TIÊU DIỆT!\nĐang hồi sinh tại Sân Thành...", 3.5f);
                    boss.EliminateAndRespawnTeam(4);
                    yield return new WaitForSeconds(3.0f);
                }
                // LUÔN kết thúc rượt (kể cả khi hết giờ chưa bắt được) để lần rơi sau Boss vẫn rượt tiếp!
                EndAmbush();
            }
        }

        private void EndAmbush()
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsServer)
            {
                EndWallAmbushRpc();
            }
            else
            {
                EndAmbushLocal();
            }
        }

        [Rpc(SendTo.Everyone)]
        private void EndWallAmbushRpc()
        {
            EndAmbushLocal();
        }

        private void EndAmbushLocal()
        {
            if (ambushRoutine != null)
            {
                StopCoroutine(ambushRoutine);
                ambushRoutine = null;
            }

            EnsureReferences();
            if (boss != null && boss.bossVisual != null)
            {
                if (hasSavedOriginalTransform)
                {
                    boss.bossVisual.position = originalBossPos;
                    boss.bossVisual.rotation = originalBossRot;
                }

                if (boss.bossAnimator != null)
                {
                    boss.bossAnimator.SetBool("IsMoving", false);
                }

                boss.SetVisualOverride(false);
            }

            hasSavedOriginalTransform = false;
            isAmbushing = false;
        }

        private void ShowDeathNoticeLocal(string message, float duration)
        {
            if (GameplayHudRouter.IsAlertBannerActive)
            {
                GameplayHudRouter.PushRedAlert(message, duration);
                return;
            }
            activeDeathNotice = message;
            noticeTimer = duration;
        }

        private void ShowDeathNotice(string message, float duration)
        {
            if (GameplayHudRouter.IsAlertBannerActive)
            {
                GameplayHudRouter.PushRedAlert(message, duration);
            }
            else
            {
                activeDeathNotice = message;
                noticeTimer = duration;
            }
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsServer)
            {
                ShowDeathNoticeRpc(message, duration);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void ShowDeathNoticeRpc(string message, float duration)
        {
            if (GameplayHudRouter.IsAlertBannerActive)
            {
                GameplayHudRouter.PushRedAlert(message, duration);
                return;
            }
            activeDeathNotice = message;
            noticeTimer = duration;
        }

        private void OnGUI()
        {
            if (GameplayHudRouter.IsAlertBannerActive || string.IsNullOrEmpty(activeDeathNotice)) return;

            float boxWidth = 520f;
            float boxHeight = 75f;
            Rect rect = new Rect((Screen.width - boxWidth) / 2f, Screen.height * 0.28f, boxWidth, boxHeight);

            GUI.color = new Color(0.6f, 0f, 0f, 0.88f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.95f, 0.4f) }
            };

            GUI.Label(rect, GameLocalization.Tr(activeDeathNotice), style);
        }
    }
}
