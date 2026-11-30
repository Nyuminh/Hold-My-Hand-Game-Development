using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Story slideshow shown before a campaign level starts.
    ///  1. Waiting screen until both players are spawned (the host usually arrives first).
    ///  2. Each player reads the images (Resources/&lt;folder&gt;, ordered by the number in the file name)
    ///     at their own pace: Continue = next image, Skip = finish.
    ///  3. Gameplay starts only after both players finished; until then <see cref="BlocksGameplay"/> holds the
    ///     boss chase and the level intro panorama.
    /// Sync uses Netcode named messages, so the scene needs no extra NetworkObject.
    /// </summary>
    public sealed class CampaignStoryCutscene : MonoBehaviour
    {
        /// <summary>Scene → folder under Assets/Resources holding the story images.</summary>
        static readonly Dictionary<string, string> StoryFolders = new Dictionary<string, string>
        {
            { "PlayScene1", "CutScene 1" },
        };

        const int RequiredPlayers = 2;
        const string MsgDone = "HMH_StoryDone";   // client → server: this client finished the story
        const string MsgStart = "HMH_StoryStart"; // server → clients: everyone finished, start playing
        const float FadeSeconds = 0.35f;
        const float ResendSeconds = 2f;

        /// <summary>True while the story (or the wait before it) must keep gameplay on hold.</summary>
        public static bool BlocksGameplay { get; private set; }

        enum Phase { WaitingForPlayers, Story, WaitingForPartner, Finished }

        Texture2D[] slides;
        Phase phase = Phase.WaitingForPlayers;
        int index;
        float slideShownAt;
        float nextResend;
        bool handlersRegistered;
        CorePlayerManager lockedPlayer;
        readonly HashSet<ulong> doneClients = new HashSet<ulong>();
        GUIStyle titleStyle, textStyle, buttonStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single || !StoryFolders.TryGetValue(scene.name, out var folder))
            {
                if (mode == LoadSceneMode.Single) BlocksGameplay = false;
                return;
            }
            var director = new GameObject("Campaign Story Cutscene");
            SceneManager.MoveGameObjectToScene(director, scene);
            director.AddComponent<CampaignStoryCutscene>().Load(folder);
            BlocksGameplay = true;
        }

        void Load(string folder)
        {
            // Natural order by the number in the name: "hmh2" before "hmh10"; stray spaces in names are fine.
            slides = Resources.LoadAll<Texture2D>(folder)
                .OrderBy(t => SlideNumber(t.name)).ThenBy(t => t.name, System.StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (slides.Length == 0) Debug.LogWarning($"[StoryCutscene] No images found in Resources/{folder}.");
        }

        static int SlideNumber(string name)
        {
            var match = Regex.Match(name, @"\d+");
            return match.Success && int.TryParse(match.Value, out int n) ? n : int.MaxValue;
        }

        static NetworkManager Net => NetworkManager.Singleton;
        static bool Networked => Net != null && Net.IsListening;

        void Update()
        {
            RegisterHandlers();
            HoldLocalPlayer(phase != Phase.Finished);

            switch (phase)
            {
                case Phase.WaitingForPlayers:
                    if (!Networked || SpawnedPlayerCount() >= RequiredPlayers) BeginStory();
                    break;
                case Phase.WaitingForPartner:
                    if (Time.unscaledTime >= nextResend) ReportDone(); // tolerate lost/early messages
                    break;
            }
        }

        static int SpawnedPlayerCount() => FindObjectsByType<CorePlayerManager>()
            .Count(p => p.IsSpawned && p.GetComponent<SoloCompanionDummy>() == null);

        void BeginStory()
        {
            if (slides == null || slides.Length == 0) { FinishLocal(); return; }
            phase = Phase.Story;
            index = 0;
            slideShownAt = Time.unscaledTime;
        }

        void Next()
        {
            if (phase != Phase.Story) return;
            if (index + 1 >= slides.Length) { FinishLocal(); return; }
            index++;
            slideShownAt = Time.unscaledTime;
        }

        void FinishLocal()
        {
            phase = Phase.WaitingForPartner;
            if (!Networked) { StartGameplay(); return; }
            ReportDone();
        }

        void ReportDone()
        {
            nextResend = Time.unscaledTime + ResendSeconds;
            if (Net.IsServer) { MarkDone(Net.LocalClientId); return; }
            using var writer = new FastBufferWriter(1, Allocator.Temp);
            Net.CustomMessagingManager?.SendNamedMessage(MsgDone, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
        }

        // ── Server ────────────────────────────────────────────────
        void OnDoneReceived(ulong sender, FastBufferReader _)
        {
            if (!Net.IsServer) return;
            if (phase == Phase.Finished) { SendStart(sender); return; } // late resend: just answer that client
            MarkDone(sender);
        }

        void MarkDone(ulong clientId)
        {
            doneClients.Add(clientId);
            var connected = Net.ConnectedClientsIds;
            if (connected.Count == 0 || !connected.All(doneClients.Contains)) return;
            foreach (var id in connected)
                if (id != NetworkManager.ServerClientId) SendStart(id);
            StartGameplay();
        }

        void SendStart(ulong clientId)
        {
            using var writer = new FastBufferWriter(1, Allocator.Temp);
            Net.CustomMessagingManager?.SendNamedMessage(MsgStart, clientId, writer, NetworkDelivery.Reliable);
        }

        // ── Client ────────────────────────────────────────────────
        void OnStartReceived(ulong sender, FastBufferReader _) => StartGameplay();

        void StartGameplay()
        {
            if (phase == Phase.Finished) return;
            phase = Phase.Finished;
            BlocksGameplay = false;
            HoldLocalPlayer(false);
        }

        void RegisterHandlers()
        {
            if (handlersRegistered || !Networked || Net.CustomMessagingManager == null) return;
            Net.CustomMessagingManager.RegisterNamedMessageHandler(MsgDone, OnDoneReceived);
            Net.CustomMessagingManager.RegisterNamedMessageHandler(MsgStart, OnStartReceived);
            handlersRegistered = true;
        }

        void OnDestroy()
        {
            if (handlersRegistered && Net != null && Net.CustomMessagingManager != null)
            {
                Net.CustomMessagingManager.UnregisterNamedMessageHandler(MsgDone);
                Net.CustomMessagingManager.UnregisterNamedMessageHandler(MsgStart);
            }
            if (phase != Phase.Finished) { BlocksGameplay = false; HoldLocalPlayer(false); }
        }

        /// <summary>Freezes the local player and frees the cursor while the overlay is up; restores afterwards.</summary>
        void HoldLocalPlayer(bool hold)
        {
            if (hold)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (lockedPlayer != null)
                {
                    // Spawn/wait-room setup may re-enable input after us; keep the player frozen.
                    if (lockedPlayer.CoreInput != null && lockedPlayer.CoreInput.enabled)
                    {
                        lockedPlayer.CoreInput.enabled = false;
                        lockedPlayer.SetMovementInputEnabled(false);
                    }
                    return;
                }
                var local = FindObjectsByType<CorePlayerManager>().FirstOrDefault(p => p.IsSpawned && p.IsOwner &&
                    p.GetComponent<SoloCompanionDummy>() == null);
                if (local == null || local.CoreInput == null) return;
                local.CoreInput.enabled = false;
                local.SetMovementInputEnabled(false);
                lockedPlayer = local;
                return;
            }
            if (lockedPlayer == null) return;
            if (lockedPlayer.CoreInput != null) lockedPlayer.CoreInput.enabled = true;
            lockedPlayer.SetMovementInputEnabled(true);
            lockedPlayer = null;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // ── Presentation ──────────────────────────────────────────
        void OnGUI()
        {
            if (phase == Phase.Finished) return;
            GUI.depth = -1000;
            EnsureStyles();
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            var previous = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
            GUI.color = previous;

            switch (phase)
            {
                case Phase.WaitingForPlayers:
                    Centered($"Đang chờ người chơi còn lại vào màn...\n({Mathf.Min(SpawnedPlayerCount(), RequiredPlayers)}/{RequiredPlayers}){Dots()}");
#if UNITY_EDITOR
                    if (GUI.Button(new Rect(Screen.width - 230, Screen.height - 70, 200, 44), "Bỏ chờ (Editor)", buttonStyle)) BeginStory();
#endif
                    break;
                case Phase.WaitingForPartner:
                    Centered($"Đang chờ bạn đồng hành xem xong cốt truyện{Dots()}");
                    break;
                case Phase.Story:
                    DrawSlide(screen);
                    break;
            }
        }

        void DrawSlide(Rect screen)
        {
            var slide = slides[index];
            var previous = GUI.color;
            GUI.color = new Color(1, 1, 1, Mathf.Clamp01((Time.unscaledTime - slideShownAt) / FadeSeconds));
            // Fill the whole screen; 16:9 art on a 16:9 screen loses nothing, other ratios crop the edges evenly.
            GUI.DrawTexture(screen, slide, ScaleMode.ScaleAndCrop);
            GUI.color = previous;

            float h = Mathf.Max(30, Screen.height * 0.042f), w = h * 3.2f, margin = h * 0.6f;
            bool last = index == slides.Length - 1;
            GUI.Label(new Rect(margin, Screen.height - h - margin, w, h), $"{index + 1} / {slides.Length}", textStyle);
            if (GUI.Button(new Rect(Screen.width - w - margin, Screen.height - h - margin, w, h), last ? "Bắt đầu  »" : "Tiếp tục  »", buttonStyle)) Next();
            if (GUI.Button(new Rect(Screen.width - 2 * w - 2 * margin, Screen.height - h - margin, w, h), "Bỏ qua", buttonStyle)) FinishLocal();

            var e = Event.current;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Space || e.keyCode == KeyCode.Return ||
                e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.RightArrow))
            {
                Next();
                e.Use();
            }
        }

        void Centered(string text) => GUI.Label(new Rect(0, 0, Screen.width, Screen.height), text, titleStyle);

        static string Dots() => new string('.', 1 + (int)(Time.unscaledTime * 2f) % 3);

        void EnsureStyles()
        {
            int size = Mathf.Max(16, Screen.height / 32);
            if (titleStyle != null && titleStyle.fontSize == size) return;
            titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = size, wordWrap = true };
            titleStyle.normal.textColor = Color.white;
            textStyle = new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleLeft, fontSize = Mathf.RoundToInt(size * 0.6f) };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(size * 0.55f), fontStyle = FontStyle.Bold };
        }
    }
}
