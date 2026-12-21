using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Reports the co-op match to the backend so Admin live rooms, player stats, match history and
    /// pair ranking have data. Rooms run on Unity Lobby (not /game/lobby), so every peer registers
    /// itself with the Unity lobby code: POST /game/sessions/join, then heartbeat every 20 s,
    /// chapter clears, final completion, and leave when returning to the Lobby.
    /// All calls are best effort: a backend failure never blocks gameplay.
    /// </summary>
    public static class MatchTracker
    {
        [Serializable] private class JoinRequest { public string lobbyCode; public string role; public string scene; }
        [Serializable] private class JoinResponse { public string sessionId; }
        [Serializable] private class SceneBody { public string scene; }

        private const float HeartbeatSec = 20f;
        private static string sessionId, sessionLobby;
        public static string CurrentSessionId => sessionId;
        private static bool finished;
        private static Task queue = Task.CompletedTask;
        private static Runner runner;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sessionId = null; sessionLobby = null; finished = false;
            queue = Task.CompletedTask; runner = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            SceneManager.activeSceneChanged += OnSceneChanged;
            OnSceneChanged(default, SceneManager.GetActiveScene());
        }

        private static bool IsGameplay(string scene) => CampaignProgress.Level(scene) >= 1;

        private static void OnSceneChanged(Scene _, Scene next)
        {
            if (IsGameplay(next.name))
            {
                EnsureRunner();
                Enqueue(() => Join(next.name));
            }
            else if (next.name == "Lobby" || next.name == "LoginScene")
            {
                Enqueue(Leave);
            }
        }

        /// <summary>Call on every peer when a campaign level is won (idempotent on the server).</summary>
        public static void ChapterCompleted(int level)
        {
            string scene = CampaignProgress.Scene(level);
            ClientEventLog.NoteChapterCompleted(level);
            Enqueue(async () =>
            {
                if (sessionId == null) await Join(scene);
                if (sessionId == null) return;
                await Post($"/game/sessions/{sessionId}/chapters/complete", new SceneBody { scene = scene });
                // Level 3 ends the campaign: close the match as Completed (full run when all levels were cleared).
                bool lastLevel = level == 3 || (CampaignProgress.Available(level) && CampaignProgress.NextAvailable(level) == 0);
                if (lastLevel && await Post($"/game/sessions/{sessionId}/complete", null) == 0)
                {
                    finished = true;
                    ClientEventLog.Session("MatchCompleted", "level", level.ToString());
                }
            });
        }

        private static async Task Join(string scene)
        {
            string code = LobbySessionContext.CurrentLobbyCode;
            if (!ApiClient.IsLoggedIn || string.IsNullOrEmpty(code)) return;
            if (sessionLobby != code) { sessionId = null; finished = false; }
            var body = new JoinRequest { lobbyCode = code, role = Lobby3DManager.AmIDad ? "Dad" : "Child", scene = scene };
            try
            {
                var result = JsonUtility.FromJson<JoinResponse>(await ApiClient.PostAsync("/game/sessions/join", JsonUtility.ToJson(body)));
                if (string.IsNullOrEmpty(result?.sessionId)) return;
                bool newMatch = result.sessionId != sessionId;
                if (newMatch) finished = false;
                sessionId = result.sessionId;
                sessionLobby = code;
                if (newMatch)
                    ClientEventLog.Session(LobbySessionContext.IsRejoiningMatch ? "MatchRejoined" : "MatchStarted", "scene", scene);
            }
            catch (Exception ex) { Debug.LogWarning("[MatchTracker] Không đăng ký được trận: " + ex.Message); }
        }

        private static async Task Leave()
        {
            string id = sessionId;
            // Rời về Lobby khi trận chưa xong = thoát giữa chừng (ghi trước khi bỏ sessionId để log gắn đúng trận).
            if (id != null && !finished && ApiClient.IsLoggedIn) ClientEventLog.Session("MatchAbandoned");
            sessionId = null; sessionLobby = null;
            if (id == null || finished || !ApiClient.IsLoggedIn) { finished = false; return; }
            finished = false;
            await Post($"/game/sessions/{id}/leave", null);
        }

        /// <summary>0 on success, the HTTP status on an API error, -1 on a network error.</summary>
        private static async Task<long> Post(string endpoint, object body)
        {
            try
            {
                await ApiClient.PostAsync(endpoint, body == null ? "{}" : JsonUtility.ToJson(body));
                return 0;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MatchTracker] {endpoint}: {ex.Message}");
                return ex is ApiException api ? api.StatusCode : -1;
            }
        }

        // Calls run one at a time, in order, on the main thread (UnityWebRequest requirement).
        private static void Enqueue(Func<Task> work) => queue = Run(queue, work);
        private static async Task Run(Task previous, Func<Task> work)
        {
            try { await previous; } catch { /* previous call already logged */ }
            try { await work(); } catch (Exception ex) { Debug.LogWarning("[MatchTracker] " + ex.Message); }
        }

        private static void EnsureRunner()
        {
            if (runner != null) return;
            var go = new GameObject("MatchTracker");
            UnityEngine.Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
        }

        private sealed class Runner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                var wait = new WaitForSecondsRealtime(HeartbeatSec);
                while (true)
                {
                    yield return wait;
                    string scene = SceneManager.GetActiveScene().name;
                    if (sessionId != null && !finished && IsGameplay(scene))
                    {
                        string id = sessionId;
                        Enqueue(async () =>
                        {
                            // 409: the match was closed elsewhere (Admin abort, partner left). Stop reporting
                            // instead of opening a new match; network errors simply retry next tick.
                            long status = await Post($"/game/sessions/{id}/heartbeat", new SceneBody { scene = scene });
                            if ((status == 409 || status == 404 || status == 403) && sessionId == id)
                            {
                                finished = true;
                                // Phiên bị đóng phía server: Mod/Admin cưỡng chế đóng phòng hoặc đồng đội đã kết thúc trận.
                                ClientEventLog.Session("SessionClosedByServer", "status", status.ToString());
                            }
                        });
                    }
                }
            }
        }
    }
}
