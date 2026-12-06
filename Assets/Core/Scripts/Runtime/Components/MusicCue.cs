using System;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Một bản nhạc nền dạng nhiều lớp (stems) dùng cho MusicDirector.
    /// Tất cả stem được phát đồng bộ (cùng dspTime) và lặp lại; mỗi stem chỉ được nghe thấy
    /// khi intensity hiện tại >= threshold của nó. Bản nhạc thường (không adaptive) = 1 stem với threshold 0.
    /// </summary>
    [CreateAssetMenu(fileName = "MusicCue", menuName = "Hold My Hand/Audio/Music Cue", order = 10001)]
    public class MusicCue : ScriptableObject
    {
        [Serializable]
        public class Stem
        {
            [Tooltip("Clip của lớp nhạc. Mọi stem trong một cue nên có cùng độ dài / BPM để lặp khớp nhịp.")]
            public AudioClip clip;

            [Tooltip("Intensity (0..1) tối thiểu để lớp này vang lên. 0 = luôn bật.")]
            [Range(0f, 1f)] public float threshold;

            [Tooltip("Âm lượng tối đa của lớp này.")]
            [Range(0f, 1f)] public float volume = 1f;
        }

        [Tooltip("Các lớp nhạc. Lớp nền đặt threshold = 0.")]
        public Stem[] stems = Array.Empty<Stem>();

        [Tooltip("Âm lượng tổng của cue.")]
        [Range(0f, 1f)] public float volume = 0.8f;

        [Tooltip("Thời gian crossfade khi chuyển từ cue khác sang cue này (giây).")]
        [Range(0f, 10f)] public float crossfadeTime = 2.5f;

        [Tooltip("Tốc độ một stem bật/tắt khi intensity thay đổi (giây để đi hết 0→1).")]
        [Range(0.05f, 5f)] public float stemFadeTime = 1.2f;

        [Tooltip("Lặp lại bản nhạc.")]
        public bool loop = true;
    }
}
