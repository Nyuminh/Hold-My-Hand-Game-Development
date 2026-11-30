using System.Collections;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Trigger component placed on exterior drop-off areas beneath the castle walls.
    /// During the rear gate key quest, if a player jumps/falls outside the fortress,
    /// the Boss immediately rushes towards them and eliminates the team on contact,
    /// respawning them safely inside the castle courtyard at Checkpoint 4.
    /// </summary>
    public class CastleWallFallBossTrigger : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private ChaseBossController boss;
        [SerializeField] private CastleCourtyardQuestManager quest;

        [Header("Punish Settings")]
        [SerializeField] private float bossChargeSpeed = 16f;
        [SerializeField] private float catchDistance = 2.5f;

        private bool isAmbushing;
        private Coroutine ambushRoutine;
        private string activeDeathNotice = "";
        private float noticeTimer = 0f;

        private void Awake()
        {
            EnsureReferences();
        }

        private void EnsureReferences()
        {
            if (boss == null) boss = Object.FindFirstObjectByType<ChaseBossController>();
            if (quest == null) quest = Object.FindFirstObjectByType<CastleCourtyardQuestManager>();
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

            // Server-side fail-safe perimeter check for any player landing on ground outside the castle walls
            if (IsServer && !isAmbushing)
            {
                EnsureReferences();
                var q = quest != null ? quest : CastleCourtyardQuestManager.Instance;
                if (q != null && q.CurrentStep >= CourtyardQuestStep.TalkToRearGuard && q.CurrentStep <= CourtyardQuestStep.ReturnKeyToRearGuard)
                {
                    var players = Object.FindObjectsByType<CorePlayerManager>(FindObjectsSortMode.None);
                    foreach (var p in players)
                    {
                        if (p != null && LevelOnePlayer.IsAlive(p))
                        {
                            Vector3 pos = p.transform.position;
                            // Cobblestone courtyard: X:[275, 450], Z:[285, 460]. Wall planks: Y = 10.57f.
                            bool isOutsidePerimeter = (pos.z > 458f || pos.x < 282f || pos.x > 445f || pos.z < 285f);
                            if (isOutsidePerimeter && pos.y < 5.5f)
                            {
                                ambushRoutine = StartCoroutine(AmbushFallenPlayerRoutine(p));
                                break;
                            }
                        }
                    }
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!IsServer) return;
            if (isAmbushing) return;

            EnsureReferences();
            var q = quest != null ? quest : CastleCourtyardQuestManager.Instance;
            if (q == null) return;

            // Only active during key quest (from talking to rear guard until gate is unlocked)
            if (q.CurrentStep < CourtyardQuestStep.TalkToRearGuard || q.CurrentStep >= CourtyardQuestStep.RearGateUnlocked)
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

            // Teleport boss outside near player (~22m away) so the charge is visible and terrifying
            Vector3 toPlayer = (victim.transform.position - visual.position).normalized;
            if (toPlayer.sqrMagnitude < 0.01f) toPlayer = -victim.transform.forward;
            toPlayer.y = 0;

            Vector3 spawnPos = victim.transform.position - toPlayer.normalized * 20f;
            spawnPos.y = victim.transform.position.y;
            visual.position = spawnPos;

            // Enable Run animation on boss
            if (boss.bossAnimator != null)
            {
                boss.bossAnimator.SetBool("IsMoving", true);
            }

            ShowDeathNoticeRpc("QUÁI VẬT ĐÃ PHÁT HIỆN KẺ RƠI RA NGOÀI THÀNH!", 3.5f);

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
                ShowDeathNoticeRpc("BẠN ĐÃ RƠI RA NGOÀI THÀNH VÀ BỊ QUÁI VẬT TIÊU DIỆT!\nĐang hồi sinh tại Sân Thành...", 3.5f);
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

            isAmbushing = false;
            ambushRoutine = null;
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

            float boxWidth = 500f;
            float boxHeight = 75f;
            Rect rect = new Rect((Screen.width - boxWidth) / 2f, Screen.height * 0.28f, boxWidth, boxHeight);

            GUI.color = new Color(0.6f, 0f, 0f, 0.85f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.95f, 0.4f) }
            };

            GUI.Label(rect, activeDeathNotice, style);
        }
    }
}
