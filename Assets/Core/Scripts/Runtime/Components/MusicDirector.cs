using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Nhạc nền toàn game (singleton, DontDestroyOnLoad):
    /// - PlayCue: crossfade sang một MusicCue mới, giữ nhạc liền mạch khi đổi scene.
    /// - SetIntensity: nhạc thích ứng, bật/tắt từng stem theo ngưỡng (vd: boss càng gần càng nhiều lớp).
    /// - PlayStinger / Duck / Silence: các điểm nhấn kịch tính (boss gầm, bị bắt, checkpoint...).
    /// Âm lượng người chơi dùng chung với LobbyMusicPlayer (HMH_MusicVolume / HMH_MusicMuted).
    /// Chỉ là âm thanh cục bộ: mỗi client tự điều khiển từ các NetworkVariable/RPC sẵn có.
    /// </summary>
    public class MusicDirector : MonoBehaviour
    {
        private class Deck
        {
            public MusicCue Cue;
            public readonly List<AudioSource> Sources = new List<AudioSource>();
            public float[] StemGains = System.Array.Empty<float>();
            public float Gain;       // envelope crossfade 0..1
            public float GainTarget;
            public float GainSpeed;  // đơn vị/giây
        }

        private static MusicDirector s_Instance;

        /// <summary>Instance hiện tại (có thể null nếu chưa ai dùng tới).</summary>
        public static MusicDirector Instance => s_Instance;

        /// <summary>Trả về instance, tự tạo nếu chưa có.</summary>
        public static MusicDirector EnsureInstance()
        {
            if (s_Instance != null) return s_Instance;
            var go = new GameObject("[MusicDirector]");
            s_Instance = go.AddComponent<MusicDirector>();
            DontDestroyOnLoad(go);
            return s_Instance;
        }

        private AudioMixerGroup m_OutputGroup;
        private readonly Deck[] m_Decks = { new Deck(), new Deck() };
        private int m_Active; // index deck đang là "hiện tại"
        private AudioSource m_StingerSource;

        private float m_Intensity;
        private float m_DuckGain = 1f;
        private float m_DuckTarget = 1f;
        private float m_DuckRelease;
        private float m_DuckHoldUntil;
        private float m_SilenceUntil;
        private float m_SilenceGain = 1f;
        private float m_SilenceRecover = 1f;
        private bool m_CutsceneSuppressed;

        public void SetCutsceneSuppressed(bool suppressed)
        {
            m_CutsceneSuppressed = suppressed;
        }

        /// <summary>Cue đang phát (null nếu im lặng).</summary>
        public MusicCue CurrentCue => m_Decks[m_Active].Cue;

        /// <summary>Intensity hiện tại 0..1.</summary>
        public float Intensity => m_Intensity;

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            if (transform.parent == null) DontDestroyOnLoad(gameObject);

            m_StingerSource = CreateSource("Stinger");
            m_StingerSource.loop = false;
        }

        private void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
        }

        /// <summary>Đặt mixer group cho nhạc (group Music của DefaultMixer). Gọi được nhiều lần.</summary>
        public void SetOutputGroup(AudioMixerGroup group)
        {
            if (group == null || group == m_OutputGroup) return;
            m_OutputGroup = group;
            m_StingerSource.outputAudioMixerGroup = group;
            foreach (var deck in m_Decks)
                foreach (var src in deck.Sources)
                    src.outputAudioMixerGroup = group;
        }

        /// <summary>Chuyển sang cue mới bằng crossfade. Không làm gì nếu cue đó đang phát.</summary>
        public void PlayCue(MusicCue cue, bool restartIfSame = false)
        {
            if (cue == null) { Stop(); return; }
            var current = m_Decks[m_Active];
            if (current.Cue == cue && current.GainTarget > 0f && !restartIfSame) return;

            float fade = Mathf.Max(0.01f, cue.crossfadeTime);

            // Deck hiện tại fade out
            FadeDeck(current, 0f, fade);

            // Nạp cue vào deck còn lại
            m_Active = 1 - m_Active;
            var next = m_Decks[m_Active];
            LoadDeck(next, cue);
            next.Gain = 0f;
            FadeDeck(next, 1f, fade);
        }

        /// <summary>Tắt nhạc dần trong fadeTime giây.</summary>
        public void Stop(float fadeTime = 1.5f)
        {
            foreach (var deck in m_Decks) FadeDeck(deck, 0f, Mathf.Max(0.01f, fadeTime));
        }

        /// <summary>Đặt intensity 0..1 cho nhạc thích ứng.</summary>
        public void SetIntensity(float intensity)
        {
            m_Intensity = Mathf.Clamp01(intensity);
        }

        /// <summary>Phát một đoạn nhấn (stinger) 2D qua kênh nhạc, có thể kèm duck nhạc nền.</summary>
        public void PlayStinger(AudioClip clip, float volume = 1f, float duckTo = 0.35f)
        {
            if (clip == null) return;
            m_StingerSource.PlayOneShot(clip, Mathf.Clamp01(volume));
            if (duckTo < 1f) Duck(duckTo, clip.length * 0.8f, 1f);
        }

        /// <summary>Hạ nhạc nền xuống mức level (0..1) trong holdTime giây rồi trả lại trong releaseTime giây.</summary>
        public void Duck(float level, float holdTime, float releaseTime = 0.8f)
        {
            m_DuckTarget = Mathf.Clamp01(level);
            m_DuckGain = Mathf.Min(m_DuckGain, m_DuckTarget);
            m_DuckHoldUntil = Time.unscaledTime + Mathf.Max(0f, holdTime);
            m_DuckRelease = Mathf.Max(0.01f, releaseTime);
        }

        /// <summary>Cắt nhạc ngay lập tức trong duration giây (im lặng đáng sợ), rồi hồi lại trong recoverTime giây.</summary>
        public void Silence(float duration, float recoverTime = 1.5f)
        {
            m_SilenceGain = 0f;
            m_SilenceUntil = Time.unscaledTime + Mathf.Max(0f, duration);
            m_SilenceRecover = Mathf.Max(0.01f, recoverTime);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;

            // Duck envelope
            if (now >= m_DuckHoldUntil)
                m_DuckGain = Mathf.MoveTowards(m_DuckGain, 1f, dt / m_DuckRelease);

            // Silence envelope
            if (now >= m_SilenceUntil)
                m_SilenceGain = Mathf.MoveTowards(m_SilenceGain, 1f, dt / m_SilenceRecover);

            float user = LobbyMusicPlayer.Muted ? 0f : LobbyMusicPlayer.UserVolume;
            float global = user * m_DuckGain * m_SilenceGain * (m_CutsceneSuppressed ? 0f : 1f);

            foreach (var deck in m_Decks)
            {
                if (deck.Cue == null) continue;

                deck.Gain = Mathf.MoveTowards(deck.Gain, deck.GainTarget, dt * deck.GainSpeed);

                var stems = deck.Cue.stems;
                float stemSpeed = 1f / Mathf.Max(0.05f, deck.Cue.stemFadeTime);
                for (int i = 0; i < deck.Sources.Count && i < stems.Length; i++)
                {
                    var stem = stems[i];
                    float target = (stem == null || m_Intensity + 0.0001f < stem.threshold) ? 0f : 1f;
                    deck.StemGains[i] = Mathf.MoveTowards(deck.StemGains[i], target, dt * stemSpeed);
                    float v = stem == null ? 0f : stem.volume;
                    deck.Sources[i].volume = deck.Cue.volume * v * deck.StemGains[i] * deck.Gain * global;
                }

                // Giải phóng deck đã fade xong
                if (deck.GainTarget <= 0f && deck.Gain <= 0f)
                {
                    foreach (var src in deck.Sources) src.Stop();
                    deck.Cue = null;
                }
            }

            m_StingerSource.volume = user;
        }

        private static void FadeDeck(Deck deck, float target, float seconds)
        {
            deck.GainTarget = target;
            deck.GainSpeed = 1f / Mathf.Max(0.01f, seconds);
        }

        private void LoadDeck(Deck deck, MusicCue cue)
        {
            foreach (var src in deck.Sources) src.Stop();

            var stems = cue.stems ?? System.Array.Empty<MusicCue.Stem>();
            while (deck.Sources.Count < stems.Length)
                deck.Sources.Add(CreateSource("Stem"));

            deck.Cue = cue;
            deck.StemGains = new float[stems.Length];

            // Đồng bộ tất cả stem trên cùng mốc dspTime để giữ nhịp.
            double startAt = AudioSettings.dspTime + 0.1;
            for (int i = 0; i < stems.Length; i++)
            {
                var src = deck.Sources[i];
                var stem = stems[i];
                src.clip = stem != null ? stem.clip : null;
                src.loop = cue.loop;
                src.volume = 0f;
                // Stem nào đã đủ ngưỡng thì vào ngay theo crossfade, không phải chờ stemFadeTime.
                deck.StemGains[i] = (stem != null && m_Intensity + 0.0001f >= stem.threshold) ? 1f : 0f;
                if (src.clip != null) src.PlayScheduled(startAt);
            }
        }

        private AudioSource CreateSource(string label)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.priority = 0;
            src.ignoreListenerPause = true;
            src.outputAudioMixerGroup = m_OutputGroup;
            return src;
        }
    }
}
