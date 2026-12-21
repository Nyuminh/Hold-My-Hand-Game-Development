using System.Collections;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class LevelThreeEndingDirector : NetworkBehaviour
    {
        public static bool IsEndingActive { get; private set; }

        public CoopTetherChain tether;
        public DualAltarPortal altar;
        public LevelThreeManager campaign;
        public Light portalLight;
        readonly NetworkVariable<bool> started = new(false);

        EndingTransitionOverlay overlay;
        MemoryVoidStage stage;
        Coroutine sequence;
        bool skipRequested, showingCredits, replaying;
        bool savedFog;
        bool previousFog;
        Light directional;
        bool directionalWasEnabled;
        AudioSource endingMusicSource;
        bool suppressedMusicDirector;

        public bool HasStarted => started.Value;

        public override void OnNetworkSpawn()
        {
            if (altar == null) altar = FindAnyObjectByType<DualAltarPortal>();
            if (campaign == null) campaign = FindAnyObjectByType<LevelThreeManager>();
            if (tether == null && campaign != null) tether = campaign.tether;
            if (portalLight == null && altar != null && altar.portal != null) portalLight = altar.portal.GetComponent<Light>();
            if (altar != null) altar.endingDirector = this;
        }

        public void ServerBeginEnding()
        {
            if (!IsServer || started.Value) return;
            started.Value = true;
            if (tether != null)
            {
                tether.SetChainEnabled(false);
                if (tether.abyss != null) tether.abyss.enabled = false;
            }
            PlayerPrefs.SetInt("HMH.Level3.Completed", 1);
            CampaignProgress.Save(3, 4);
            double startAt = NetworkManager.ServerTime.Time + .15d;
            BeginEndingRpc(startAt);
        }

        [Rpc(SendTo.Everyone)]
        void BeginEndingRpc(double serverStartTime)
        {
            if (sequence != null) return;
            IsEndingActive = true;
            sequence = StartCoroutine(EndingSequence(serverStartTime));
        }

        public void BeginEditorTest()
        {
            if (sequence != null) return;
            IsEndingActive = true;
            sequence = StartCoroutine(EndingSequence(-1));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetEndingState() => IsEndingActive = false;

        IEnumerator EndingSequence(double serverStartTime)
        {
            if (serverStartTime >= 0 && NetworkManager.Singleton != null)
                while (NetworkManager.Singleton.ServerTime.Time < serverStartTime) yield return null;

            LockLocalInput();
            StartEndingMusic();
            if (overlay == null) overlay = EndingTransitionOverlay.Create(transform);
            overlay.Bind(ReturnToLobby, Replay);
            if (stage == null) stage = MemoryVoidStage.Create();

            float originalIntensity = portalLight != null ? portalLight.intensity : 8;
            for (float t = 0; t < 1f; t += Time.unscaledDeltaTime)
            {
                float p = Mathf.Clamp01(t); overlay.SetWhite(p * p * p);
                if (portalLight != null) portalLight.intensity = Mathf.Lerp(originalIntensity, 35, Mathf.Clamp01(t / .6f));
                yield return null;
            }
            overlay.SetWhite(1); HideGameplayUi(true); yield return WaitRealtime(.6f);

            for (float t = 0; t < 1f; t += Time.unscaledDeltaTime)
            {
                float p = Mathf.SmoothStep(0, 1, t); overlay.SetEyes(1 - p); yield return null;
            }
            overlay.SetEyes(0); overlay.SetWhite(0); EnterVoid(); yield return WaitRealtime(.6f);

            yield return AnimateEyes(0, .35f, .45f);
            yield return AnimateEyes(.35f, .15f, .25f);
            yield return AnimateEyes(.15f, 1, 1.1f);
            overlay.SetEyes(1);

            skipRequested = false;
            yield return WaitRealtime(3f);
            overlay.SetSkipVisible(true);
            yield return stage.Play(overlay, () => skipRequested);
            ShowCredits();
        }

        IEnumerator AnimateEyes(float from, float to, float duration)
        {
            for (float t = 0; t < duration; t += Time.unscaledDeltaTime)
            {
                overlay.SetEyes(Mathf.Lerp(from, to, Mathf.SmoothStep(0, 1, t / duration))); yield return null;
            }
            overlay.SetEyes(to);
        }

        static IEnumerator WaitRealtime(float seconds)
        {
            float end = Time.unscaledTime + seconds;
            while (Time.unscaledTime < end) yield return null;
        }

        void EnterVoid()
        {
            previousFog = RenderSettings.fog; savedFog = true; RenderSettings.fog = false;
            directional = RenderSettings.sun;
            if (directional == null) directional = FindObjectsByType<Light>(FindObjectsInactive.Include)
                .FirstOrDefault(light => light.type == LightType.Directional);
            if (directional != null) { directionalWasEnabled = directional.enabled; directional.enabled = false; }
            stage.Reveal();
        }

        void ShowCredits()
        {
            showingCredits = true; replaying = false; skipRequested = false;
            StopEndingMusic();
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            overlay.SetSubtitle(string.Empty, 0); overlay.SetSkipVisible(false);
            StartCoroutine(FadeCredits());
        }

        IEnumerator FadeCredits()
        {
            const float duration = .8f;
            overlay.SetCredits(0, false);
            for (float t = 0; t < duration; t += Time.unscaledDeltaTime)
            {
                overlay.SetCredits(t / duration, false); yield return null;
            }
            overlay.SetCredits(1, true);
        }

        void Replay()
        {
            if (replaying || stage == null) return;
            replaying = true; showingCredits = false; skipRequested = false;
            StartEndingMusic();
            overlay.ShowCredits(false); overlay.SetSkipVisible(true); stage.ResetPresentation();
            if (sequence != null) StopCoroutine(sequence);
            sequence = StartCoroutine(ReplaySequence());
        }

        IEnumerator ReplaySequence()
        {
            yield return stage.Play(overlay, () => skipRequested); ShowCredits();
        }

        void Update()
        {
            if (endingMusicSource != null && endingMusicSource.isPlaying)
            {
                endingMusicSource.volume = LobbyMusicPlayer.Muted ? 0f : LobbyMusicPlayer.UserVolume;
            }
            if (sequence == null || showingCredits) return;
            bool pressed = false;
            try { pressed = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape); }
            catch (System.InvalidOperationException) { }
#if ENABLE_INPUT_SYSTEM
            pressed |= Keyboard.current != null && (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.escapeKey.wasPressedThisFrame);
#endif
            if (pressed) skipRequested = true;
        }

        void LockLocalInput()
        {
            foreach (var player in FindObjectsByType<CorePlayerManager>())
            {
                if (!player.IsOwner) continue;
                if (player.CoreInput != null) player.CoreInput.enabled = false;
                player.SetMovementInputEnabled(false);
            }
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }

        void HideGameplayUi(bool hidden)
        {
            if (campaign != null && campaign.objective != null)
            {
                var objectiveCanvas = campaign.objective.canvas;
                if (objectiveCanvas != null) objectiveCanvas.gameObject.SetActive(!hidden);
                else campaign.objective.gameObject.SetActive(!hidden);
            }
        }

        void ReturnToLobby()
        {
            StopEndingMusic();
            var menu = InGameEscapeMenuManager.EnsureInstanceInScene();
            if (menu != null) { menu.ReturnToLobby(); return; }
            if (NetworkManager.Singleton != null) NetworkManager.Singleton.Shutdown();
            if (Application.CanStreamedLevelBeLoaded("Lobby")) SceneManager.LoadScene("Lobby");
        }

        void StartEndingMusic()
        {
            var config = CutsceneAudioConfig.Load();
            var clip = config != null ? config.endingMusic : null;
            if (clip == null) return;

            if (MusicDirector.Instance != null)
            {
                MusicDirector.Instance.SetCutsceneSuppressed(true);
                suppressedMusicDirector = true;
            }

            if (endingMusicSource == null)
            {
                endingMusicSource = gameObject.AddComponent<AudioSource>();
                endingMusicSource.playOnAwake = false;
                endingMusicSource.loop = true;
                endingMusicSource.spatialBlend = 0f;
            }
            endingMusicSource.clip = clip;
            endingMusicSource.volume = LobbyMusicPlayer.Muted ? 0f : LobbyMusicPlayer.UserVolume;
            endingMusicSource.Play();
        }

        void StopEndingMusic()
        {
            if (endingMusicSource != null && endingMusicSource.isPlaying)
            {
                endingMusicSource.Stop();
            }
            if (suppressedMusicDirector)
            {
                suppressedMusicDirector = false;
                if (MusicDirector.Instance != null)
                {
                    MusicDirector.Instance.SetCutsceneSuppressed(false);
                }
            }
        }

        public override void OnDestroy()
        {
            StopEndingMusic();
            IsEndingActive = false;
            if (savedFog) RenderSettings.fog = previousFog;
            if (directional != null) directional.enabled = directionalWasEnabled;
            if (stage != null) Destroy(stage.gameObject);
            base.OnDestroy();
        }
    }
}
