using UnityEngine;
using UnityEngine.Audio;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Đặt trong mỗi scene gameplay: khi scene bắt đầu sẽ yêu cầu MusicDirector crossfade sang cue của scene.
    /// Để trống cue = tắt nhạc dần khi vào scene.
    /// </summary>
    public class SceneMusic : MonoBehaviour
    {
        [Tooltip("Bản nhạc của scene này.")]
        [SerializeField] private MusicCue cue;

        [Tooltip("Mixer group Music (DefaultMixer). Nên gán để thanh âm lượng mixer có tác dụng.")]
        [SerializeField] private AudioMixerGroup musicMixerGroup;

        [Tooltip("Intensity ban đầu cho nhạc thích ứng.")]
        [Range(0f, 1f)] [SerializeField] private float startIntensity;

        [Tooltip("Tắt dần nhạc khi rời scene (để nhạc không lan sang scene chưa có SceneMusic).")]
        [SerializeField] private bool stopOnSceneExit = true;

        private void OnDestroy()
        {
            var director = MusicDirector.Instance;
            if (stopOnSceneExit && director != null && cue != null && director.CurrentCue == cue) director.Stop(2f);
        }

        private void Start()
        {
            var director = MusicDirector.EnsureInstance();
            director.SetOutputGroup(musicMixerGroup);
            director.SetIntensity(startIntensity);
            if (cue != null) director.PlayCue(cue);
            else director.Stop();
        }
    }
}
