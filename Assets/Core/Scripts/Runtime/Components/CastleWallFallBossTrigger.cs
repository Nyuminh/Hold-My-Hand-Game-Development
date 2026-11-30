using System.Collections;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Trigger component placed on exterior drop-off areas beneath the castle walls.
    /// ACTIVE ONLY IN PHASE 2 (Courtyard Rear Gate Key Quest).
    /// In Phase 1 (forest chase), this component remains completely inactive.
    /// If a player jumps/falls outside the fortress during the key quest, the Boss immediately
    /// rushes towards them, eliminates the team on contact, and respawns them safely inside Checkpoint 4.
    /// </summary>
    public class CastleWallFallBossTrigger : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private ChaseBossController boss;
        [SerializeField] private CastleCourtyardQuestManager quest;
        [SerializeField] private Transform fortressTransform;

        [Header("Punish Settings")]
        [SerializeField] private float bossChargeSpeed = 16f;
        [SerializeField] private float catchDistance = 2.5f;

        private bool isAmbushing;
        private Coroutine ambushRoutine;
        private string activeDeathNotice = "";
        private float noticeTimer = 0f;

        private bool HasAuthority => NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening || IsServer;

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
            if (HasAuthority && !isAmbushing)
            {
                EnsureReferences();
                var q = quest != null ? quest : CastleCourtyardQuestManager.Instance;
                
                // PHASE ISOLATION: Only active in Phase 2 during courtyard quest
                if (q != null && q.CurrentStep >= CourtyardQuestStep.TalkToFrontGuard && q.CurrentStep < CourtyardQuestStep.RearGateUnlocked)
                {
                    if (fortressTransform != null)
                    {
                        var players = Object.FindObjectsByType<CorePlayerManager>(FindObjectsSortMode.None);
                        foreach (var p in players)
                        {
                            if (p != null && LevelOnePlayer.IsAlive(p))
                            {
                                Vector3 localPos = fortressTransform.InverseTransformPoint(p.transform.position);
                                // Sân thành: local X: [-3.32, 3.32], local Z: [-3.02, 3.02].
                                // Sàn đi bộ trên tường: local Y >= 0.40f. Mặt đất bên ngoài: local Y < 0.35f.
                                bool isOutsideFortress = (Mathf.Abs(localPos.x) > 3.32f || Mathf.Abs(localPos.z) > 3.02f);
                                if (isOutsideFortress && localPos.y < 0.35f)
                                {
                                    ambushRoutine = StartCoroutine(AmbushFallenPlayerRoutine(p));
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!HasAuthority || isAmbushing) return;

            EnsureReferences();
            var q = quest != null ? quest : CastleCourtyardQuestManager.Instance;

            // PHASE ISOLATION: In Phase 1 (forest chase, CurrentStep == NotStarted), ignore completely!
            if (q == null || q.CurrentStep < CourtyardQuestStep.TalkToFrontGuard || q.CurrentStep >= CourtyardQuestStep.RearGateUnlocked)
                return;

            var player = other.GetComponentInParent<CorePlayerManager>();
            if (player == null || !LevelOnePlayer.IsAlive(player)) return;

            ambushRoutine = StartCoroutine(AmbushFallenPlayerRoutine(player));
        }

        private IEnumerator AmbushFallenPlayerRoutine(CorePlayerManager victim)
        {
            EnsureReferences();
            if (boss == null || boss.bossVisual == null) yield break;

            isAmbushing = true;
            Transform visual = boss.bossVisual;
            Vector3 originalPos = visual.position;
            Quaternion originalRot = visual.rotation;

            // Unlock boss visual from route sampling so it can charge freely
            boss.SetVisualOverride(true);

            // Teleport boss outside near player (~18m away)
            Vector3 toPlayer = (victim.transform.position - visual.position).normalized;
            if (toPlayer.sqrMagnitude < 0.01f) toPlayer = -victim.transform.forward;
            toPlayer.y = 0;

            Vector3 spawnPos = victim.transform.position - toPlayer.normalized * 18f;
            spawnPos.y = victim.transform.position.y;
            visual.position = spawnPos;

            // Start Run animation on boss
            if (boss.bossAnimator != null)
            {
                boss.bossAnimator.SetBool("IsMoving", true);
            }

            ShowDeathNotice("QUÁI VẬT ĐÃ PHÁT HIỆN KẺ RƠI RA NGOÀI THÀNH!", 3.5f);

            // Charge towards the player
            float timeout = 8f;
            bool caught = false;
            while (timeout > 0f && victim != null && LevelOnePlayer.IsAlive(victim))
            {
                timeout -= Time.deltaTime;
                Vector3 targetPos = victim.transform.position;
                Vector3 dir = targetPos - visual.position;
                dir.y = 0;

                if (dir.sqrMagnitude > 0.01f)
                {
                    visual.rotation = Quaternion.Slerp(visual.rotation, Quaternion.LookRotation(dir.normalized), Time.deltaTime * 14f);
                }

                visual.position = Vector3.MoveTowards(visual.position, targetPos, bossChargeSpeed * Time.deltaTime);

                if (Vector3.Distance(visual.position, targetPos) <= catchDistance)
                {
                    caught = true;
                    break;
                }

                yield return null;
            }

            if (caught)
            {
                ShowDeathNotice("BẠN ĐÃ RƠI RA NGOÀI THÀNH VÀ BỊ QUÁI VẬT TIÊU DIỆT!\nĐang hồi sinh tại Sân Thành...", 3.5f);
                // Checkpoint 4 is the courtyard checkpoint
                boss.EliminateAndRespawnTeam(4);
            }

            yield return new WaitForSeconds(3.5f);

            // Restore boss back to front gate standby
            visual.position = originalPos;
            visual.rotation = originalRot;
            if (boss.bossAnimator != null)
            {
                boss.bossAnimator.SetBool("IsMoving", false);
            }

            // Re-lock boss visual to route sampling
            boss.SetVisualOverride(false);

            isAmbushing = false;
            ambushRoutine = null;
        }

        private void ShowDeathNotice(string message, float duration)
        {
            activeDeathNotice = message;
            noticeTimer = duration;
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsServer)
            {
                ShowDeathNoticeRpc(message, duration);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void ShowDeathNoticeRpc(string message, float duration)
        {
            activeDeathNotice = message;
            noticeTimer = duration;
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(activeDeathNotice)) return;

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

            GUI.Label(rect, activeDeathNotice, style);
        }
    }
}
