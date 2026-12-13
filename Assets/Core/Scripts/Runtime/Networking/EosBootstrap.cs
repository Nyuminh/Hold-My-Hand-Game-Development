using System;
using System.Threading.Tasks;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using Epic.OnlineServices.P2P;
using PlayEveryWare.EpicOnlineServices;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Quản lý khởi tạo Epic Online Services (EOS) và đăng nhập Connect ẩn danh bằng DeviceId
    /// (không cần người chơi tạo tài khoản Epic hay cài Epic Games Launcher).
    /// Cung cấp ProductUserId (PUID) để Host và Client kết nối P2P trực tiếp (NAT Hole Punching)
    /// với ping thấp (~15-35ms tại Việt Nam), tự động fallback sang Relay của Epic nếu gặp Symmetric NAT.
    /// </summary>
    public static class EosBootstrap
    {
        public static string LastError { get; private set; }
        public static string LocalProductUserId
        {
            get
            {
                var puid = EOSManager.Instance != null ? EOSManager.Instance.GetProductUserId() : null;
                return puid != null && puid.IsValid() ? puid.ToString() : null;
            }
        }

        private static bool s_RelayControlConfigured;

        /// <summary>Kiểm tra EOS Platform đã khởi tạo thành công với 5 mã cấu hình từ Epic Developer Portal chưa.</summary>
        public static bool IsPlatformReady
        {
            get
            {
                try
                {
                    return EOSManager.Instance != null && EOSManager.Instance.GetEOSPlatformInterface() != null;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>Đảm bảo có một EOSManager GameObject (DontDestroyOnLoad) chạy trong scene.</summary>
        public static void EnsureManager()
        {
            if (UnityEngine.Object.FindAnyObjectByType<EOSManager>() != null) return;
            var go = new GameObject("[EOSManager]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<EOSManager>();
        }

        /// <summary>
        /// Đảm bảo người chơi hiện tại đã đăng nhập EOS Connect (qua DeviceId ẩn danh) và trả về PUID.
        /// Trả về null nếu chưa cấu hình EOS (cần điền 5 mã tại menu Unity: EOS Plugin -> EOS Configuration).
        /// </summary>
        public static async Task<string> EnsureLoggedInAsync(string displayName = null, int timeoutMs = 12000)
        {
            LastError = null;
            EnsureManager();
            var mgr = EOSManager.Instance;
            if (mgr == null)
            {
                LastError = "Không tạo được EOSManager.";
                return null;
            }

            // Chờ tối đa 2 giây để EOSManager.Awake/Start nạp cấu hình từ StreamingAssets/EOS
            float waitUntil = Time.realtimeSinceStartup + 2f;
            while (!IsPlatformReady && Time.realtimeSinceStartup < waitUntil)
            {
                await Task.Delay(100);
            }

            if (!IsPlatformReady)
            {
                LastError = "Chưa cấu hình EOS Credentials (vào Unity -> EOS Plugin -> EOS Configuration để điền 5 mã).";
                Debug.LogWarning("[EosBootstrap] " + LastError);
                return null;
            }

            // Đã đăng nhập trước đó
            if (mgr.HasLoggedInWithConnect())
            {
                var existingPuid = mgr.GetProductUserId();
                if (existingPuid != null && existingPuid.IsValid())
                {
                    ConfigureP2PRelayControl();
                    return existingPuid.ToString();
                }
            }

            var platform = mgr.GetEOSPlatformInterface();
            var connect = platform.GetConnectInterface();
            if (connect == null)
            {
                LastError = "EOS ConnectInterface không khả dụng.";
                return null;
            }

            // 1. Tạo DeviceId cục bộ (nếu máy đã có rồi sẽ trả về DuplicateNotAllowed — hoàn toàn bình thường)
            var createTcs = new TaskCompletionSource<Result>();
            var createOpts = new CreateDeviceIdOptions
            {
                DeviceModel = string.IsNullOrWhiteSpace(SystemInfo.deviceModel) ? "WindowsPC" : SystemInfo.deviceModel
            };
            connect.CreateDeviceId(ref createOpts, null, (ref CreateDeviceIdCallbackInfo info) =>
            {
                createTcs.TrySetResult(info.ResultCode);
            });

            var createDone = await Task.WhenAny(createTcs.Task, Task.Delay(timeoutMs));
            if (createDone != createTcs.Task)
            {
                LastError = "Hết thời gian chờ EOS CreateDeviceId.";
                return null;
            }

            var createResult = createTcs.Task.Result;
            if (createResult != Result.Success && createResult != Result.DuplicateNotAllowed)
            {
                LastError = $"EOS CreateDeviceId thất bại: {createResult}";
                Debug.LogWarning("[EosBootstrap] " + LastError);
                return null;
            }

            // 2. Đăng nhập ẩn danh bằng DeviceId token để lấy ProductUserId (PUID)
            string safeName = SanitizeDisplayName(displayName);
            var loginTcs = new TaskCompletionSource<Epic.OnlineServices.Connect.LoginCallbackInfo>();
            mgr.StartConnectLoginWithDeviceToken(safeName, (Epic.OnlineServices.Connect.LoginCallbackInfo info) =>
            {
                loginTcs.TrySetResult(info);
            });

            var loginDone = await Task.WhenAny(loginTcs.Task, Task.Delay(timeoutMs));
            if (loginDone != loginTcs.Task)
            {
                LastError = "Hết thời gian chờ đăng nhập EOS Connect.";
                return null;
            }

            var loginInfo = loginTcs.Task.Result;
            if (loginInfo.ResultCode != Result.Success || loginInfo.LocalUserId == null || !loginInfo.LocalUserId.IsValid())
            {
                LastError = $"EOS Connect login thất bại: {loginInfo.ResultCode}";
                Debug.LogWarning("[EosBootstrap] " + LastError);
                return null;
            }

            ConfigureP2PRelayControl();
            string puidStr = loginInfo.LocalUserId.ToString();
            Debug.Log($"[EosBootstrap] Đăng nhập EOS Connect thành công! PUID={puidStr}");
            return puidStr;
        }

        /// <summary>
        /// Cho phép EOS ưu tiên nối thẳng P2P (NAT Hole Punching) để ping ~15-35ms,
        /// và tự động dùng Epic Relay nếu 1 trong 2 máy bị Symmetric NAT không đục lỗ được.
        /// </summary>
        private static void ConfigureP2PRelayControl()
        {
            if (s_RelayControlConfigured) return;
            try
            {
                var p2p = EOSManager.Instance?.GetEOSPlatformInterface()?.GetP2PInterface();
                if (p2p == null) return;
                var relayOpts = new SetRelayControlOptions { RelayControl = RelayControl.AllowRelays };
                var res = p2p.SetRelayControl(ref relayOpts);
                s_RelayControlConfigured = true;
                Debug.Log($"[EosBootstrap] EOS P2P RelayControl = AllowRelays ({res})");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[EosBootstrap] SetRelayControl warning: {ex.Message}");
            }
        }

        private static string SanitizeDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                raw = !string.IsNullOrWhiteSpace(ApiClient.DisplayName) ? ApiClient.DisplayName : ApiClient.Username;
            if (string.IsNullOrWhiteSpace(raw)) raw = "HMHPlayer";
            raw = raw.Trim();
            return raw.Length > 32 ? raw.Substring(0, 32) : raw;
        }
    }
}
