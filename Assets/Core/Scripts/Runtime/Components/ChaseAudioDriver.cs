using UnityEngine;
using UnityEngine.Audio;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Âm thanh rượt đuổi Level 1 (PlayScene1). Chỉ đọc trạng thái đã đồng bộ của ChaseBossController,
    /// nên mỗi client tự phát âm thanh cục bộ, không cần thêm networking.
    /// - Boss xuất hiện (Waiting → Chasing): stinger + gầm + vào nhạc chase.
    /// - Đang rượt: intensity theo khoảng cách → MusicDirector, tiếng tim đập nhanh dần, thở gấp khi boss sát.
    /// - Boss gầm 3D định kỳ để người chơi nghe được hướng boss.
    /// - Bị bắt: cắt nhạc, stinger, im lặng rồi hồi lại.
    /// - Boss dừng ở cổng: nhạc tắt dần.
    /// </summary>
    public class ChaseAudioDriver : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ChaseBossController boss;
        [SerializeField] private AudioMixerGroup musicMixerGroup;
        [SerializeField] private AudioMixerGroup sfxMixerGroup;

        [Header("Music")]
        [SerializeField] private MusicCue chaseCue;
        [Tooltip("Khoảng cách (m) bắt đầu tăng intensity nhạc.")]
        [SerializeField] private float musicRange = 35f;

        [Header("Stingers")]
        [SerializeField] private AudioClip revealStinger;
        [SerializeField] private AudioClip caughtStinger;
        [Tooltip("Tùy chọn: phát khi đội đạt checkpoint mới.")]
        [SerializeField] private AudioClip checkpointStinger;
        [Tooltip("Thời gian im lặng sau khi bị bắt (giây).")]
        [SerializeField] private float caughtSilence = 1.5f;

        [Header("Boss Roar (3D)")]
        [SerializeField] private AudioClip roarClip;
        [Range(0f, 1f)] [SerializeField] private float roarVolume = 1f;
        [SerializeField] private Vector2 roarInterval = new Vector2(9f, 16f);
        [SerializeField] private float roarMaxDistance = 90f;

        [Header("Heartbeat (2D loop)")]
        [SerializeField] private AudioClip heartbeatLoop;
        [Tooltip("Khoảng cách (m) bắt đầu nghe tiếng tim.")]
        [SerializeField] private float heartbeatRange = 18f;
        [Range(0f, 1f)] [SerializeField] private float heartbeatMaxVolume = 0.9f;
        [SerializeField] private Vector2 heartbeatPitch = new Vector2(0.9f, 1.3f);

        [Header("Panting (2D loop)")]
        [SerializeField] private AudioClip pantingLoop;
        [Range(0f, 1f)] [SerializeField] private float pantingMaxVolume = 0.6f;

        private AudioSource m_Heartbeat;
        private AudioSource m_Panting;
        private AudioSource m_Roar;
        private bool m_HasState;
        private ChaseState m_LastState;
        private int m_LastCheckpoint;
        private float m_NextRoar;
        private float m_Threat;  // 0..1 theo heartbeatRange
        private float m_Danger;  // 0..1 theo dangerRadius

        private void Awake()
        {
            if (boss == null) boss = FindAnyObjectByType<ChaseBossController>();
            m_Heartbeat = CreateLoop("Heartbeat", heartbeatLoop);
            m_Panting = CreateLoop("Panting", pantingLoop);
        }

        private void Start()
        {
            var director = MusicDirector.EnsureInstance();
            director.SetOutputGroup(musicMixerGroup);
            if (boss != null && boss.bossVisual != null && roarClip != null)
            {
                var go = new GameObject("BossRoarAudio");
                go.transform.SetParent(boss.bossVisual, false);
                m_Roar = go.AddComponent<AudioSource>();
                m_Roar.playOnAwake = false;
                m_Roar.spatialBlend = 1f;
                m_Roar.rolloffMode = AudioRolloffMode.Linear;
                m_Roar.minDistance = 6f;
                m_Roar.maxDistance = roarMaxDistance;
                m_Roar.dopplerLevel = 0f;
                m_Roar.outputAudioMixerGroup = sfxMixerGroup;
            }
        }

        private void OnDestroy()
        {
            // Rời scene: không để nhạc chase lan sang level sau.
            var director = MusicDirector.Instance;
            if (director != null && chaseCue != null && director.CurrentCue == chaseCue) director.Stop(2f);
        }

        private void Update()
        {
            if (boss == null || !boss.IsSpawned) return;

            var state = boss.State;
            if (!m_HasState || state != m_LastState)
            {
                OnStateChanged(m_HasState ? m_LastState : (ChaseState?)null, state);
                m_HasState = true;
                m_LastState = state;
                m_LastCheckpoint = boss.CheckpointIndex;
            }

            if (state == ChaseState.Chasing)
            {
                if (boss.CheckpointIndex > m_LastCheckpoint)
                {
                    m_LastCheckpoint = boss.CheckpointIndex;
                    OnCheckpoint();
                }
                UpdateChase();
            }
            else
            {
                m_Threat = Mathf.MoveTowards(m_Threat, 0f, Time.deltaTime * 0.8f);
                m_Danger = Mathf.MoveTowards(m_Danger, 0f, Time.deltaTime * 0.8f);
            }

            ApplyLoops();
        }

        private void OnStateChanged(ChaseState? previous, ChaseState current)
        {
            var director = MusicDirector.EnsureInstance();
            switch (current)
            {
                case ChaseState.Waiting:
                    director.Stop(2f);
                    break;

                case ChaseState.Chasing:
                    if (previous == ChaseState.Waiting)
                    {
                        // Khoảnh khắc boss xuất hiện.
                        director.PlayStinger(revealStinger, 1f, 0.3f);
                        PlayRoar();
                    }
                    director.SetIntensity(0f);
                    director.PlayCue(chaseCue);
                    m_NextRoar = Time.time + Random.Range(roarInterval.x, roarInterval.y);
                    break;

                case ChaseState.Caught:
                    // Cắt nhạc đột ngột + stinger, rồi im lặng: sự im lặng đáng sợ hơn tiếng ồn.
                    director.Silence(caughtSilence, 2.5f);
                    director.PlayStinger(caughtStinger, 1f, 1f);
                    m_Threat = 0f;
                    m_Danger = 0f;
                    break;

                case ChaseState.Stopped:
                    PlayRoar();
                    director.Stop(3f);
                    break;
            }
        }

        private void OnCheckpoint()
        {
            var director = MusicDirector.EnsureInstance();
            if (checkpointStinger != null) director.PlayStinger(checkpointStinger, 0.8f, 0.5f);
            else director.Duck(0.6f, 1.5f, 2f);
        }

        private void UpdateChase()
        {
            float d = boss.NearestLocalPlayerDistance();
            float catchD = boss.catchDistance;

            float music = 1f - Mathf.Clamp01((d - catchD) / Mathf.Max(0.1f, musicRange - catchD));
            MusicDirector.EnsureInstance().SetIntensity(music);

            float threat = 1f - Mathf.Clamp01((d - catchD) / Mathf.Max(0.1f, heartbeatRange - catchD));
            float danger = 1f - Mathf.Clamp01((d - catchD) / Mathf.Max(0.1f, boss.dangerRadius - catchD));
            m_Threat = Mathf.MoveTowards(m_Threat, threat, Time.deltaTime * 1.5f);
            m_Danger = Mathf.MoveTowards(m_Danger, danger, Time.deltaTime * 1.5f);

            if (Time.time >= m_NextRoar)
            {
                PlayRoar();
                m_NextRoar = Time.time + Random.Range(roarInterval.x, roarInterval.y);
            }
        }

        private void ApplyLoops()
        {
            if (m_Heartbeat != null)
            {
                m_Heartbeat.volume = m_Threat * m_Threat * heartbeatMaxVolume;
                m_Heartbeat.pitch = Mathf.Lerp(heartbeatPitch.x, heartbeatPitch.y, m_Threat);
            }
            if (m_Panting != null)
                m_Panting.volume = m_Danger * pantingMaxVolume;
        }

        private void PlayRoar()
        {
            if (m_Roar == null || roarClip == null) return;
            m_Roar.PlayOneShot(roarClip, roarVolume);
            MusicDirector.Instance?.Duck(0.6f, 1.5f, 1.5f);
        }

        private AudioSource CreateLoop(string label, AudioClip clip)
        {
            if (clip == null) return null;
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = 0f;
            src.outputAudioMixerGroup = sfxMixerGroup;
            src.Play();
            return src;
        }
    }
}
