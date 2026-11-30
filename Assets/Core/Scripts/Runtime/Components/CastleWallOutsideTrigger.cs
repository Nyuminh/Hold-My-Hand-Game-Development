using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Detects when a player falls or jumps outside the castle walls during the courtyard key quest.
    /// Alerts the boss outside to hunt and eliminate the fallen player.
    /// </summary>
    public class CastleWallOutsideTrigger : MonoBehaviour
    {
        private void OnTriggerEnter(Collider other)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;

            var player = other.GetComponent<CorePlayerManager>() ?? other.GetComponentInParent<CorePlayerManager>();
            if (player == null || !LevelOnePlayer.IsAlive(player)) return;

            var quest = CastleCourtyardQuestManager.Instance;
            if (quest == null) return;

            // Only active once the front gate is closed and players are in the courtyard questline
            if (quest.CurrentStep >= CourtyardQuestStep.TalkToFrontGuard && quest.CurrentStep < CourtyardQuestStep.Completed)
            {
                var boss = Object.FindAnyObjectByType<ChaseBossController>();
                if (boss != null)
                {
                    quest.ShowDialogueRpc("Cảnh Báo", "Bạn đã rơi ra ngoài tường thành! Quái vật đang lao tới!", 4f);
                    boss.TriggerOutsideWallKill(player);
                }
            }
        }
    }
}
