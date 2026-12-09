using System;
using System.Collections;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Keeps the "online" status in the Friends list fresh in every scene (lobby, gameplay, menus):
    /// pings the backend every 30s while logged in and reports offline when the game quits.
    /// The backend counts a player online while seen within 75s.
    /// </summary>
    public sealed class PresencePinger : MonoBehaviour
    {
        private const float IntervalSec = 30f;
        private static PresencePinger s_Instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_Instance != null) return;
            var go = new GameObject("PresencePinger");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<PresencePinger>();
        }

        private IEnumerator Start()
        {
            var wait = new WaitForSecondsRealtime(IntervalSec);
            while (true)
            {
                if (ApiClient.IsLoggedIn) Ping();
                yield return wait;
            }
        }

        private static async void Ping()
        {
            try { await ApiClient.PostAsync("/social/presence", "{}"); }
            catch (Exception) { } // Best effort: the next ping (or any other API call) retries.
        }

        private void OnApplicationQuit()
        {
            if (!ApiClient.IsLoggedIn) return;
            // Fire-and-forget: friends see "offline" right away instead of after the 75s timeout.
            try { _ = ApiClient.DeleteAsync("/social/presence"); }
            catch (Exception) { }
        }
    }
}
