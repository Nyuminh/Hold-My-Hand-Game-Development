using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Receives and handles animation events emitted by Boss locomotion clips (e.g. OnFootstepRun, OnFootstepWalk).
    /// Resolves "AnimationEvent has no receiver" errors and synchronizes footsteps with Boss animations.
    /// </summary>
    public class BossAnimationReceiver : MonoBehaviour
    {
        [Header("Audio Settings")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private float footstepVolume = 0.6f;

        private void Awake()
        {
            if (audioSource == null) audioSource = GetComponent<AudioSource>();
        }

        /// <summary>
        /// Invoked by AnimationEvent 'OnFootstepRun' on locomotion clips.
        /// </summary>
        public void OnFootstepRun()
        {
            if (audioSource != null && audioSource.clip != null && !audioSource.isPlaying)
            {
                audioSource.PlayOneShot(audioSource.clip, footstepVolume);
            }
        }

        /// <summary>
        /// Invoked by AnimationEvent 'OnFootstepWalk' on locomotion clips.
        /// </summary>
        public void OnFootstepWalk()
        {
            if (audioSource != null && audioSource.clip != null && !audioSource.isPlaying)
            {
                audioSource.PlayOneShot(audioSource.clip, footstepVolume * 0.7f);
            }
        }
    }
}
