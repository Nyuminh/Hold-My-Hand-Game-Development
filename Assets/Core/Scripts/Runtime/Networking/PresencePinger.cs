using System;
using System.Collections;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Giữ trạng thái online ở mọi scene và đồng thời giám sát phiên đăng nhập toàn cục (Single Active Session):
    /// - Ping backend mỗi 10s; nếu tài khoản bị đăng nhập ở thiết bị khác hoặc bị Admin/Mod khóa (401),
    ///   tự động rời phòng Lobby, ngắt Netcode và đưa về LoginScene kèm thông báo rõ ràng.
    /// </summary>
    public sealed class PresencePinger : MonoBehaviour
    {
        private const float IntervalSec = 10f;
        private static PresencePinger s_Instance;
        private static bool s_HandlingExpiry;

        public static string PendingLoginNotice { get; set; }

        public static string ConsumeLoginNotice()
        {
            string msg = PendingLoginNotice;
            PendingLoginNotice = null;
            return msg;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_Instance != null) return;
            var go = new GameObject("PresencePinger");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<PresencePinger>();
        }

        private void OnEnable()
        {
            ApiClient.OnSessionExpired += HandleGlobalSessionExpired;
        }

        private void OnDisable()
        {
            ApiClient.OnSessionExpired -= HandleGlobalSessionExpired;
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
            catch (Exception) { } // ApiClient tự phát OnSessionExpired khi gặp 401
        }

        private static async void HandleGlobalSessionExpired()
        {
            if (s_HandlingExpiry) return;
            string currentScene = SceneManager.GetActiveScene().name;
            if (currentScene.IndexOf("Login", StringComparison.OrdinalIgnoreCase) >= 0) return;

            s_HandlingExpiry = true;
            Debug.LogWarning($"[AUTH_SINGLE_SESSION] Phiên bị thu hồi (401) tại scene '{currentScene}' — tài khoản đã đăng nhập trên thiết bị khác hoặc hết hạn.");

            try
            {
                string lobbyId = LobbySessionContext.CurrentLobbyId;
                if (!string.IsNullOrEmpty(lobbyId) && AuthenticationService.Instance.IsSignedIn)
                {
                    try { await LobbyService.Instance.RemovePlayerAsync(lobbyId, AuthenticationService.Instance.PlayerId); }
                    catch { }
                }
                LobbySessionContext.Clear();
                LobbySessionContext.ForgetRejoin();

                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                {
                    NetworkManager.Singleton.Shutdown();
                }

                Time.timeScale = 1f;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;

                PendingLoginNotice = "Tài khoản đã được đăng nhập trên thiết bị khác hoặc phiên đã hết hạn. Vui lòng đăng nhập lại!";
                SceneManager.LoadScene("LoginScene");
            }
            finally
            {
                s_HandlingExpiry = false;
            }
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
