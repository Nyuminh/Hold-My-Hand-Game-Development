using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>Login form backed by POST /api/auth/login.</summary>
    public class LoginManager : MonoBehaviour
    {
        [Header("UI")]
        [SerializeField] private GameObject loginForm;
        [SerializeField] private GameObject loggedInState;
        [SerializeField] private TMP_InputField usernameField;
        [SerializeField] private TMP_InputField passwordField;
        [SerializeField] private Button loginButton;
        [SerializeField] private Button playButton;
        [SerializeField] private Button logoutButton;
        [SerializeField] private TextMeshProUGUI welcomeLabel;
        [SerializeField] private TextMeshProUGUI statusLabel;
        [SerializeField] private TextMeshProUGUI versionLabel;
        [Tooltip("Nút thoát game. Để trống thì tự tạo ở góc trên phải canvas.")]
        [SerializeField] private Button quitButton;
        private Button langViButton;
        private Button langEnButton;
        [Header("Scene")]
        [SerializeField] private string lobbySceneName = "Lobby";

        private void OnEnable()
        {
            if (loginButton == null || usernameField == null || passwordField == null)
            {
                Debug.LogError("[LoginManager] Login UI references are missing.", this);
                return;
            }
            passwordField.contentType = TMP_InputField.ContentType.Password;
            if (versionLabel != null) versionLabel.text = "v1.0 — Hold My Hand";
            loginButton.onClick.AddListener(OnLoginClicked);
            if (passwordField != null) passwordField.onSubmit.AddListener(_ => OnLoginClicked());
            if (playButton != null) playButton.onClick.AddListener(OnPlayClicked);
            if (logoutButton != null) logoutButton.onClick.AddListener(OnLogoutClicked);
            EnsureQuitButton();
            EnsureLanguageButtons();
            if (quitButton != null) quitButton.onClick.AddListener(OnQuitClicked);
            if (langViButton != null) langViButton.onClick.AddListener(OnSelectVietnamese);
            if (langEnButton != null) langEnButton.onClick.AddListener(OnSelectEnglish);
            GameLocalization.OnLanguageChanged += OnLanguageChanged;
            RefreshLanguageButtons();
            ApiClient.OnSessionExpired += OnSessionExpired;
            string kickedNotice = PresencePinger.ConsumeLoginNotice();
            if (!string.IsNullOrEmpty(kickedNotice))
            {
                ShowLoginForm();
                SetStatus(kickedNotice);
            }
            else if (ApiClient.LoadSession())
            {
                ShowLoggedInState();
                SetStatus("");
                _ = CharacterStatsService.FetchCharacterStatsAsync();
            }
            else ShowLoginForm();
        }

        private void Update()
        {
            if (loginForm != null && loginForm.activeInHierarchy && usernameField != null && passwordField != null)
            {
                bool tabPressed = false;
#if ENABLE_INPUT_SYSTEM
                if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame) tabPressed = true;
#else
                if (Input.GetKeyDown(KeyCode.Tab)) tabPressed = true;
#endif
                if (tabPressed)
                {
                    if (usernameField.isFocused) passwordField.ActivateInputField();
                    else usernameField.ActivateInputField();
                }
            }
            else if (loggedInState != null && loggedInState.activeInHierarchy && playButton != null && playButton.interactable)
            {
                bool enterPressed = false;
#if ENABLE_INPUT_SYSTEM
                if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)) enterPressed = true;
#else
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) enterPressed = true;
#endif
                if (enterPressed) OnPlayClicked();
            }
        }

        private void OnDisable()
        {
            if (loginButton != null) loginButton.onClick.RemoveListener(OnLoginClicked);
            if (passwordField != null) passwordField.onSubmit.RemoveAllListeners();
            if (playButton != null) playButton.onClick.RemoveListener(OnPlayClicked);
            if (logoutButton != null) logoutButton.onClick.RemoveListener(OnLogoutClicked);
            if (quitButton != null) quitButton.onClick.RemoveListener(OnQuitClicked);
            if (langViButton != null) langViButton.onClick.RemoveListener(OnSelectVietnamese);
            if (langEnButton != null) langEnButton.onClick.RemoveListener(OnSelectEnglish);
            GameLocalization.OnLanguageChanged -= OnLanguageChanged;
            ApiClient.OnSessionExpired -= OnSessionExpired;
        }

        private void EnsureQuitButton()
        {
            if (quitButton != null) return;
            var canvas = loginButton.GetComponentInParent<Canvas>(true);
            if (canvas == null) return;
            quitButton = MenuButtonFactory.CreateAnchored(canvas.rootCanvas.transform, "quit-game-button", "THOÁT GAME",
                new Vector2(165f, 42f), new Vector2(1f, 1f), new Vector2(-20f, -20f));
        }

        private void EnsureLanguageButtons()
        {
            var canvas = loginButton.GetComponentInParent<Canvas>(true);
            if (canvas == null) return;
            var parent = canvas.rootCanvas.transform;
            if (langEnButton == null)
                langEnButton = MenuButtonFactory.CreateAnchored(parent, "lang-en-button", "English",
                    new Vector2(112f, 42f), new Vector2(1f, 1f), new Vector2(-196f, -20f));
            if (langViButton == null)
                langViButton = MenuButtonFactory.CreateAnchored(parent, "lang-vi-button", "Tiếng Việt",
                    new Vector2(124f, 42f), new Vector2(1f, 1f), new Vector2(-316f, -20f));
        }

        private void OnSelectVietnamese()
        {
            UISoundManager.PlayClick();
            GameLocalization.SetLanguage(GameLanguage.Vietnamese);
        }

        private void OnSelectEnglish()
        {
            UISoundManager.PlayClick();
            GameLocalization.SetLanguage(GameLanguage.English);
        }

        private void OnLanguageChanged(GameLanguage _)
        {
            RefreshLanguageButtons();
            if (loggedInState != null && loggedInState.activeSelf && welcomeLabel != null)
            {
                string name = !string.IsNullOrEmpty(ApiClient.DisplayName) ? ApiClient.DisplayName : ApiClient.Username;
                welcomeLabel.text = GameLocalization.Tr($"Xin chào, {name}!");
            }
        }

        private void RefreshLanguageButtons()
        {
            bool isEn = GameLocalization.IsEnglish;
            StyleLanguageButton(langViButton, !isEn);
            StyleLanguageButton(langEnButton, isEn);
        }

        private static void StyleLanguageButton(Button button, bool selected)
        {
            if (button == null) return;
            if (button.TryGetComponent<Image>(out var bg))
                bg.color = selected ? MenuButtonFactory.PrimaryColor : MenuButtonFactory.SecondaryColor;
            var accent = button.transform.Find("accent");
            if (accent != null) accent.gameObject.SetActive(!selected);
            var label = button.GetComponentInChildren<TMP_Text>();
            if (label != null)
                label.color = selected ? new Color(0.08f, 0.06f, 0.02f, 1f) : new Color(0.94f, 0.94f, 0.96f, 1f);
        }

        private void OnQuitClicked()
        {
            UISoundManager.PlayCancel();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnSessionExpired()
        {
            ShowLoginForm();
            SetStatus("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại!");
        }
        private void ShowLoginForm()
        {
            if (loginForm != null) loginForm.SetActive(true);
            if (loggedInState != null) loggedInState.SetActive(false);
            if (loginButton != null) loginButton.interactable = true;
        }
        private void ShowLoggedInState()
        {
            if (loginForm != null) loginForm.SetActive(false);
            if (loggedInState != null) loggedInState.SetActive(true);
            if (welcomeLabel != null)
            {
                string name = !string.IsNullOrEmpty(ApiClient.DisplayName) ? ApiClient.DisplayName : ApiClient.Username;
                welcomeLabel.text = $"Xin chào, {name}!";
            }
        }
        private async void OnPlayClicked()
        {
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                UISoundManager.PlayError();
                SetStatus("Máy đang mất kết nối mạng! Vui lòng kiểm tra Wi-Fi / LAN.");
                return;
            }
            UISoundManager.PlayConfirm();
            SetStatus("Đang tải dữ liệu và vào Lobby...");
            if (playButton != null) playButton.interactable = false;
            if (logoutButton != null) logoutButton.interactable = false;
            try
            {
                await CharacterStatsService.EnsureLoadedAsync();
                SceneManager.LoadScene(lobbySceneName);
            }
            catch (System.Exception ex)
            {
                SetStatus("Không thể tải dữ liệu nhân vật. Vui lòng thử lại!");
                if (playButton != null) playButton.interactable = true;
                if (logoutButton != null) logoutButton.interactable = true;
                Debug.LogError($"[LoginManager] {ex}");
            }
        }
        private async void OnLogoutClicked()
        {
            UISoundManager.PlayCancel();
            if (logoutButton != null) logoutButton.interactable = false;
            SetStatus("Đang đăng xuất...");
            try
            {
                await ApiClient.LogoutAsync();
            }
            finally
            {
                if (logoutButton != null) logoutButton.interactable = true;
            }
            ShowLoginForm();
            SetStatus("Đã đăng xuất.");
        }
        private async void OnLoginClicked()
        {
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                UISoundManager.PlayError();
                SetStatus("Máy đang mất kết nối mạng! Vui lòng kiểm tra Wi-Fi / LAN.");
                return;
            }
            string username = usernameField.text?.Trim();
            string password = passwordField.text;
            if (string.IsNullOrWhiteSpace(username))
            {
                UISoundManager.PlayError();
                SetStatus("Vui lòng nhập tên đăng nhập!");
                return;
            }
            if (string.IsNullOrWhiteSpace(password))
            {
                UISoundManager.PlayError();
                SetStatus("Vui lòng nhập mật khẩu!");
                return;
            }
            loginButton.interactable = false;
            SetStatus("Đang đăng nhập...");
            try
            {
                await ApiClient.LoginAsync(username, password);
                UISoundManager.PlaySuccess();
                SetStatus("");
                ShowLoggedInState();
                _ = CharacterStatsService.FetchCharacterStatsAsync();
            }
            catch (ApiException apiEx)
            {
                UISoundManager.PlayError();
                string msg = apiEx.Message ?? "";
                bool isBanned = apiEx.StatusCode == 403 ||
                                msg.IndexOf("banned", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                                msg.IndexOf("khóa", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isBanned)
                {
                    SetStatus(string.IsNullOrWhiteSpace(msg) ? "Tài khoản đã bị khóa." : $"Tài khoản đã bị khóa ({msg})");
                }
                else if (apiEx.StatusCode == 409)
                {
                    SetStatus("Tài khoản đang được sử dụng trên thiết bị khác!");
                }
                else if (apiEx.StatusCode == 401)
                {
                    SetStatus("Sai tên đăng nhập hoặc mật khẩu!");
                }
                else
                {
                    SetStatus($"Lỗi: {msg}");
                }
                Debug.LogError($"[LoginManager] API error: {apiEx}");
            }
            catch (System.Exception ex)
            {
                UISoundManager.PlayError();
                SetStatus("Không thể kết nối máy chủ! Vui lòng kiểm tra mạng.");
                Debug.LogError($"[LoginManager] {ex}");
            }
            finally { if (loginButton != null) loginButton.interactable = true; }
        }
        private void SetStatus(string message)
        {
            if (statusLabel != null) statusLabel.text = message;
        }
    }
}
