using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Receives animation events triggered by the boss's humanoid animations (e.g. Run_Fwd, Walk)
    /// to avoid "AnimationEvent has no receiver" warnings and sync footsteps/effects.
    /// </summary>
    public sealed class BossAnimationEventReceiver : MonoBehaviour
    {
        [SerializeField] private ChaseBossController bossController;
        [SerializeField] private AudioSource audioSource;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponentInParent<ChaseBossController>();
            }
            if (audioSource == null)
            {
                audioSource = GetComponentInParent<AudioSource>();
            }
        }

        public void SetBossController(ChaseBossController controller)
        {
            bossController = controller;
        }

        /// <summary>
        /// Called by AnimationEvent on Run_Fwd
        /// </summary>
        public void OnFootstepRun()
        {
            if (bossController != null)
            {
                bossController.TriggerAnimationFootstep();
            }
            else if (audioSource != null && audioSource.clip != null)
            {
                audioSource.PlayOneShot(audioSource.clip, 0.5f);
            }
        }

        /// <summary>
        /// Called by AnimationEvent on Walk animations if any
        /// </summary>
        public void OnFootstepWalk()
        {
            OnFootstepRun();
        }

        /// <summary>
        /// Fallback for land events
        /// </summary>
        public void OnLand()
        {
        }
    }
}
