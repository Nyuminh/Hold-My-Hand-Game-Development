using UnityEngine;
using Unity.Netcode;
using System.Collections;
using UnityEngine.UIElements;
using System.Collections.Generic;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Manages the player's heads-up display (HUD) using Unity's UI Toolkit.
    /// This component handles health/stamina bars, notifications, respawn overlays, and player status updates.
    /// Only active for the local player (owner).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CoreHUD : NetworkBehaviour
    {
        #region Fields & Properties

        [Header("Component Dependencies")]
        [SerializeField] private CoreStatsHandler coreStats;

        [Header("Listening to Events")]
        [SerializeField] private StatChangeEvent onStatChanged;
        [SerializeField] private NotificationEvent onNotification;
        [SerializeField] private RespawnStatusEvent onRespawnStatusChanged;

        public static CoreHUD LocalInstance { get; private set; }

        public bool IsUnifiedQuestCardEnabled
        {
            get
            {
                if (!IsSpawned || !IsOwner || !enabled) return false;
                string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.ToLower();
                return !sceneName.Contains("lobby") && !sceneName.Contains("login") && !sceneName.Contains("tutorial") &&
                    !sceneName.Contains("ending") && !LevelThreeEndingDirector.IsEndingActive;
            }
        }

        public bool IsAlertBannerEnabled
        {
            get
            {
                if (!IsSpawned || !IsOwner || !enabled) return false;
                string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.ToLower();
                return !sceneName.Contains("lobby") && !sceneName.Contains("login");
            }
        }

        // UI Element References
        private Label m_MessageLabel;
        private Label m_CountdownLabel;
        private Label m_HealthValueLabel;
        private Label m_StaminaValueLabel;
        private UIDocument m_UIDocument;
        private ProgressBar m_PlayerHealthBar;
        private ProgressBar m_PlayerStaminaBar;
        private VisualElement m_MessageOverlay;
        private VisualElement m_PlayerHealthBarFill;
        private VisualElement m_PlayerStaminaBarFill;
        private VisualElement m_HealthInfoContainer;
        private VisualElement m_NotificationContainer;

        // Unified Top-Right Quest Card & Top-Center Critical Red Alert
        private VisualElement m_CriticalAlertBanner;
        private Label m_CriticalAlertLabel;
        private VisualElement m_QuestHudCard;
        private Label m_QuestStageBadge;
        private Label m_QuestTitleLabel;
        private Label m_QuestDetailLabel;
        private Label m_QuestSubnoteLabel;
        private Label m_QuestFooterLabel;
        private VisualElement m_QuestNoticeDivider;
        private VisualElement m_QuestNoticeBox;
        private Label m_QuestNoticeLabel;
        private VisualElement m_StandaloneNotice;
        private Label m_StandaloneNoticeTitleLabel;
        private Label m_StandaloneNoticeLabel;
        private float m_StandaloneNoticeUntil;
        private WaitRoomManager m_CachedWaitRoom;
        private float m_NextWaitRoomCheck;

        // Notification System
        private readonly List<NotificationData> m_ActiveNotifications = new List<NotificationData>();

        // Lifecycle Management
        private Coroutine m_EliminatedCoroutine;

        // Constants
        private const int k_MaxNotifications = 3;
        private const float k_NotificationDuration = 3f;
        private static readonly Color k_StaminaBarColor = new Color(0.83f, 0.29f, 0.29f, 0.75f);
        private static readonly Color k_HealthBarColor = new Color(0.29f, 0.83f, 0.43f, 0.75f);

        #endregion

        #region Nested Classes

        /// <summary>
        /// Represents a single notification with its UI element and lifecycle management.
        /// </summary>
        private class NotificationData
        {
            public VisualElement Element;
            public Label Label;
            public Coroutine LifetimeCoroutine;
            public string Message;
        }

        #endregion

        #region Unity & Network Lifecycle

        /// <summary>
        /// Handles network spawn initialization for the local player's HUD.
        /// </summary>
        public override void OnNetworkSpawn()
        {
            if (!IsOwner)
            {
                DisableForNonOwner();
                return;
            }

            if (!ValidateComponents()) return;

            LocalInstance = this;
            CreateHUD();
            Initialize();
            RegisterEventListeners();
            StartCoroutine(InitialHUDUpdate());
        }

        /// <summary>
        /// Called during OnNetworkSpawn to allow derived classes to perform additional initialization.
        /// </summary>
        protected virtual void Initialize()
        {
            // Override in derived classes for additional initialization
        }

        /// <summary>
        /// Handles cleanup when the network object is despawned.
        /// </summary>
        public override void OnNetworkDespawn()
        {
            if (LocalInstance == this) LocalInstance = null;
            if (IsOwner)
            {
                UnregisterEventListeners();
                ClearAllNotifications();
            }
        }

        #endregion

        #region Event Management

        /// <summary>
        /// Registers all event listeners for HUD updates.
        /// </summary>
        private void RegisterEventListeners()
        {
            if (onStatChanged != null) onStatChanged.RegisterListener(HandleStatChanged);
            if (onRespawnStatusChanged != null) onRespawnStatusChanged.RegisterListener(HandleRespawnStatusChanged);
            if (onNotification != null) onNotification.RegisterListener(HandleNotification);

            RegisterAdditionalListeners();
        }

        /// <summary>
        /// Registers additional event listeners.
        /// </summary>
        protected virtual void RegisterAdditionalListeners()
        {
        }

        /// <summary>
        /// Unregisters all event listeners to prevent memory leaks.
        /// </summary>
        private void UnregisterEventListeners()
        {
            if (onStatChanged != null) onStatChanged.UnregisterListener(HandleStatChanged);
            if (onRespawnStatusChanged != null) onRespawnStatusChanged.UnregisterListener(HandleRespawnStatusChanged);
            if (onNotification != null) onNotification.UnregisterListener(HandleNotification);

            UnregisterAdditionalListeners();
        }

        /// <summary>
        /// Unregisters additional event listeners.
        /// </summary>
        protected virtual void UnregisterAdditionalListeners()
        {
        }

        #endregion

        #region Event Handlers

        /// <summary>
        /// Handles respawn status changes, updating the overlay message and countdown.
        /// </summary>
        /// <param name="payload">The respawn status payload.</param>
        private void HandleRespawnStatusChanged(RespawnStatusPayload payload)
        {
            if (payload.playerId != OwnerClientId) return;

            var divider = m_MessageOverlay?.Q<VisualElement>("message-divider");

            // Hide overlay if both message and subtext are empty
            if (string.IsNullOrEmpty(payload.message) && string.IsNullOrEmpty(payload.subtext))
            {
                if (m_MessageOverlay != null)
                {
                    m_MessageOverlay.style.display = DisplayStyle.None;
                }
                return;
            }

            // Show overlay with message
            if (m_MessageOverlay != null)
            {
                m_MessageOverlay.style.display = DisplayStyle.Flex;

                if (m_MessageLabel != null)
                {
                    m_MessageLabel.text = payload.message;
                }

                // Control countdown/divider visibility
                if (m_CountdownLabel != null)
                {
                    m_CountdownLabel.text = payload.subtext;
                    m_CountdownLabel.style.display = payload.showSubtext ? DisplayStyle.Flex : DisplayStyle.None;
                }

                if (divider != null)
                {
                    divider.style.display = payload.showSubtext ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
        }

        /// <summary>
        /// Handles stat change events, updating progress bars and handling elimination notifications.
        /// </summary>
        /// <param name="payload">The stat change payload.</param>
        private void HandleStatChanged(StatChangePayload payload)
        {
            // Handle elimination notifications
            ProcessEliminationNotification(payload);

            // Process networked stat changes (available to all clients)
            HandleStatChangedNetworked(payload);

            // Process local player stat changes
            if (payload.targetPlayerId == OwnerClientId)
            {
                UpdateLocalPlayerStats(payload);
                HandleStatChangedLocal(payload);
            }
        }

        /// <summary>
        /// Handles local player stat changes.
        /// </summary>
        /// <param name="payload">The stat change payload.</param>
        protected virtual void HandleStatChangedLocal(StatChangePayload payload)
        {
            // Override in derived classes to handle additional local stat changes
        }

        /// <summary>
        /// Handles networked stat changes visible to all clients.
        /// </summary>
        /// <param name="payload">The stat change payload.</param>
        protected virtual void HandleStatChangedNetworked(StatChangePayload payload)
        {
            // Override in derived classes to handle additional networked stat changes
        }

        /// <summary>
        /// Handles notification events by displaying them in the HUD.
        /// </summary>
        /// <param name="payload">The notification payload containing the client ID and message.</param>
        private void HandleNotification(NotificationPayload payload)
        {
            AddNotification(payload.message);
        }

        #endregion

        #region UI Creation & Setup

        /// <summary>
        /// Creates and initializes the HUD using the UIDocument component.
        /// </summary>
        private void CreateHUD()
        {
            m_UIDocument = GetComponent<UIDocument>();
            if (m_UIDocument == null)
            {
                Debug.LogError("CoreHUD requires a UIDocument component.", this);
                return;
            }

            var root = m_UIDocument.rootVisualElement;
            CacheUIElements(root);
            ConfigureUIElements();
            QueryHUDElements(root);
            SetHUDDefaults();
        }

        /// <summary>
        /// Caches references to common UI elements from the root visual element.
        /// </summary>
        /// <param name="root">The root visual element of the UIDocument.</param>
        private void CacheUIElements(VisualElement root)
        {
            m_MessageLabel = root.Q<Label>("message-label");
            m_CountdownLabel = root.Q<Label>("countdown-label");
            m_MessageOverlay = root.Q<VisualElement>("message-overlay");
            m_HealthInfoContainer = root.Q<VisualElement>("health-info-container");
            m_HealthValueLabel = root.Q<Label>("player-health-value-label");
            m_StaminaValueLabel = root.Q<Label>("player-stamina-value-label");
            m_PlayerHealthBar = root.Q<ProgressBar>("player-health-bar");
            m_PlayerStaminaBar = root.Q<ProgressBar>("player-stamina-bar");
            m_NotificationContainer = root.Q<VisualElement>("notification-container");

            m_CriticalAlertBanner = root.Q<VisualElement>("critical-alert-banner");
            m_CriticalAlertLabel = root.Q<Label>("critical-alert-label");
            m_QuestHudCard = root.Q<VisualElement>("quest-hud-card");
            m_QuestStageBadge = root.Q<Label>("quest-stage-badge");
            m_QuestTitleLabel = root.Q<Label>("quest-title-label");
            m_QuestDetailLabel = root.Q<Label>("quest-detail-label");
            m_QuestSubnoteLabel = root.Q<Label>("quest-subnote-label");
            m_QuestFooterLabel = root.Q<Label>("quest-footer-label");
            m_QuestNoticeDivider = root.Q<VisualElement>("quest-notice-divider");
            m_QuestNoticeBox = root.Q<VisualElement>("quest-notice-box");
            m_QuestNoticeLabel = root.Q<Label>("quest-notice-label");
            m_StandaloneNotice = root.Q<VisualElement>("standalone-notice");
            m_StandaloneNoticeTitleLabel = root.Q<Label>("standalone-notice-title");
            m_StandaloneNoticeLabel = root.Q<Label>("standalone-notice-label");
        }

        /// <summary>Shows a short toast outside the quest card.</summary>
        public void ShowStandaloneNotice(string message, float duration = 3.5f)
        {
            if (m_StandaloneNotice == null || m_StandaloneNoticeLabel == null || string.IsNullOrEmpty(message)) return;
            if (m_StandaloneNoticeTitleLabel != null)
                m_StandaloneNoticeTitleLabel.text = GameLocalization.Tr("TIẾN TRÌNH ĐÃ LƯU");
            m_StandaloneNoticeLabel.text = GameLocalization.Tr(message);
            m_StandaloneNoticeUntil = Time.unscaledTime + Mathf.Max(0.5f, duration);
            m_StandaloneNotice.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// Configures the appearance and initial state of UI elements.
        /// </summary>
        private void ConfigureUIElements()
        {
            // Configure message overlay
            if (m_MessageOverlay != null)
            {
                m_MessageOverlay.style.display = DisplayStyle.None;
            }

            // Tự động kiểm tra Scene: Chỉ hiển thị thanh máu & thể lực trong Scene Gameplay (Tutorial, PlayScene1,...)
            // Ẩn thanh máu & thể lực khi ở các scene sảnh/đăng nhập (Lobby, LoginScene).
            UpdateSurvivalStatsVisibility();

            // Configure progress bar colors
            if (m_PlayerHealthBar != null)
            {
                m_PlayerHealthBarFill = m_PlayerHealthBar.Q<VisualElement>(null, "unity-progress-bar__progress");
                if (m_PlayerHealthBarFill != null)
                {
                    m_PlayerHealthBarFill.style.backgroundColor = k_HealthBarColor;
                }
            }

            if (m_PlayerStaminaBar != null)
            {
                m_PlayerStaminaBarFill = m_PlayerStaminaBar.Q<VisualElement>(null, "unity-progress-bar__progress");
                if (m_PlayerStaminaBarFill != null)
                {
                    m_PlayerStaminaBarFill.style.backgroundColor = k_StaminaBarColor;
                }
            }

            // Nạp ngay số liệu ban đầu nếu coreStats đã có sẵn
            if (coreStats != null)
            {
                foreach (var stat in coreStats.GetAllStats())
                {
                    int statHash = Animator.StringToHash(stat.name);
                    UpdateLocalPlayerStats(new StatChangePayload
                    {
                        targetPlayerId = OwnerClientId,
                        sourcePlayerId = OwnerClientId,
                        statID = statHash,
                        statName = stat.name,
                        currentValue = stat.current,
                        maxValue = stat.max
                    });
                }
            }
        }

        /// <summary>
        /// Queries for additional HUD elements.
        /// </summary>
        /// <param name="root">The root visual element of the UIDocument.</param>
        protected virtual void QueryHUDElements(VisualElement root)
        {
            // Override in derived classes to query additional HUD elements
        }

        /// <summary>
        /// Sets default HUD states.
        /// </summary>
        protected virtual void SetHUDDefaults()
        {
            // Override in derived classes to set default HUD states
        }

        #endregion

        #region Notification System

        /// <summary>
        /// Adds a notification to the HUD notification system.
        /// </summary>
        /// <param name="message">The message text to display.</param>
        private void AddNotification(string message)
        {
            if (IsUnifiedQuestCardEnabled)
            {
                GameplayHudRouter.PushNotice(message, k_NotificationDuration, HudNoticeKind.Info);
                return;
            }

            if (m_NotificationContainer == null) return;

            // Remove the oldest notification if at capacity
            if (m_ActiveNotifications.Count >= k_MaxNotifications)
            {
                RemoveNotification(m_ActiveNotifications[0]);
            }

            // Create notification elements
            var notificationElement = new VisualElement();
            notificationElement.AddToClassList("notification-item");

            var label = new Label(message);
            notificationElement.Add(label);

            // Create notification data
            var notificationData = new NotificationData
            {
                Element = notificationElement,
                Label = label,
                Message = message
            };

            // Add to UI and tracking
            m_NotificationContainer.Add(notificationElement);
            m_ActiveNotifications.Add(notificationData);

            // Start lifetime management
            notificationData.LifetimeCoroutine = StartCoroutine(NotificationLifetimeCoroutine(notificationData));
        }

        /// <summary>
        /// Manages the lifetime of a notification, including fade-out animation.
        /// </summary>
        /// <param name="notification">The notification data to manage.</param>
        /// <returns>IEnumerator for coroutine execution.</returns>
        private IEnumerator NotificationLifetimeCoroutine(NotificationData notification)
        {
            yield return new WaitForSeconds(k_NotificationDuration);

            // Fade out animation
            if (notification.Element != null)
            {
                notification.Element.AddToClassList("notification-fade-out");
                // Wait for fade animation
                yield return new WaitForSeconds(0.3f);
            }

            RemoveNotification(notification);
        }

        /// <summary>
        /// Removes a notification from the HUD and cleans up its resources.
        /// </summary>
        /// <param name="notification">The notification to remove.</param>
        private void RemoveNotification(NotificationData notification)
        {
            if (notification == null) return;

            if (notification.LifetimeCoroutine != null)
            {
                StopCoroutine(notification.LifetimeCoroutine);
            }

            if (notification.Element != null && m_NotificationContainer != null)
            {
                m_NotificationContainer.Remove(notification.Element);
            }

            m_ActiveNotifications.Remove(notification);
        }

        /// <summary>
        /// Clears all active notifications from the HUD.
        /// </summary>
        private void ClearAllNotifications()
        {
            var notificationsToRemove = new List<NotificationData>(m_ActiveNotifications);
            foreach (var notification in notificationsToRemove)
            {
                RemoveNotification(notification);
            }
        }

        #endregion

        #region Private Helper Methods

        /// <summary>
        /// Validates that all required components are present.
        /// </summary>
        /// <returns>True if all components are valid, false otherwise.</returns>
        private bool ValidateComponents()
        {
            if (coreStats == null)
            {
                Debug.LogError("CoreHUD could not find CoreStatsHandler! The HUD will not function.", this);
                enabled = false;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Disables the HUD for non-owner clients.
        /// </summary>
        private void DisableForNonOwner()
        {
            if (TryGetComponent<UIDocument>(out var uiDoc))
            {
                uiDoc.enabled = false;
            }
            enabled = false;
        }

        /// <summary>
        /// Coroutine that performs initial HUD updates after spawn.
        /// </summary>
        /// <returns>IEnumerator for coroutine execution.</returns>
        private IEnumerator InitialHUDUpdate()
        {
            yield return null;

            if (coreStats != null)
            {
                foreach (var stat in coreStats.GetAllStats())
                {
                    int statHash = Animator.StringToHash(stat.name);
                    HandleStatChanged(new StatChangePayload
                    {
                        targetPlayerId = OwnerClientId,
                        sourcePlayerId = OwnerClientId,
                        statID = statHash,
                        statName = stat.name,
                        currentValue = stat.current,
                        maxValue = stat.max
                    });
                }
            }
        }

        /// <summary>
        /// Updates the local player's stat displays (health and stamina bars).
        /// </summary>
        /// <param name="payload">The stat change payload.</param>
        private void UpdateLocalPlayerStats(StatChangePayload payload)
        {
            // Đảm bảo hiển thị thanh HP & Stamina trong các scene gameplay
            UpdateSurvivalStatsVisibility();

            int id = payload.statID != 0 ? payload.statID : Animator.StringToHash(payload.statName ?? "");

            if (id == StatKeys.Health || (payload.statName != null && payload.statName.Equals("Health", System.StringComparison.OrdinalIgnoreCase)))
            {
                float max = payload.maxValue > 0 ? payload.maxValue : 100f;

                if (m_PlayerHealthBar != null)
                {
                    m_PlayerHealthBar.highValue = max;
                    m_PlayerHealthBar.value = payload.currentValue;
                    m_PlayerHealthBar.title = $"{Mathf.CeilToInt(payload.currentValue)} / {Mathf.CeilToInt(max)}";

                    if (m_PlayerHealthBarFill == null)
                    {
                        m_PlayerHealthBarFill = m_PlayerHealthBar.Q<VisualElement>(null, "unity-progress-bar__progress");
                        if (m_PlayerHealthBarFill != null) m_PlayerHealthBarFill.style.backgroundColor = k_HealthBarColor;
                    }
                }

                if (m_HealthValueLabel != null)
                {
                    m_HealthValueLabel.text = $"{Mathf.CeilToInt(payload.currentValue)} / {Mathf.CeilToInt(max)}";
                }
            }
            else if (id == StatKeys.Stamina || (payload.statName != null && payload.statName.Equals("Stamina", System.StringComparison.OrdinalIgnoreCase)))
            {
                float max = payload.maxValue > 0 ? payload.maxValue : 100f;

                if (m_PlayerStaminaBar != null)
                {
                    m_PlayerStaminaBar.highValue = max;
                    m_PlayerStaminaBar.value = payload.currentValue;
                    m_PlayerStaminaBar.title = $"{Mathf.CeilToInt(payload.currentValue)} / {Mathf.CeilToInt(max)}";

                    if (m_PlayerStaminaBarFill == null)
                    {
                        m_PlayerStaminaBarFill = m_PlayerStaminaBar.Q<VisualElement>(null, "unity-progress-bar__progress");
                        if (m_PlayerStaminaBarFill != null) m_PlayerStaminaBarFill.style.backgroundColor = k_StaminaBarColor;
                    }
                }

                if (m_StaminaValueLabel != null)
                {
                    m_StaminaValueLabel.text = $"{Mathf.CeilToInt(payload.currentValue)} / {Mathf.CeilToInt(max)}";
                }
            }
        }

        /// <summary>
        /// Processes elimination notifications when a player's health reaches zero.
        /// </summary>
        /// <param name="payload">The stat change payload to check for elimination.</param>
        private void ProcessEliminationNotification(StatChangePayload payload)
        {
            if (payload.statID == StatKeys.Health && payload.currentValue <= 0 && payload.sourceType == ModificationSource.Damage)
            {
                string sourcePlayerName = GetPlayerName(payload.sourcePlayerId);
                string targetPlayerName = GetPlayerName(payload.targetPlayerId);

                string eliminationMessage = (sourcePlayerName == targetPlayerName && payload.sourcePlayerId == payload.targetPlayerId)
                    ? $"{targetPlayerName} eliminated themselves"
                    : $"{sourcePlayerName} eliminated {targetPlayerName}";

                AddNotification(eliminationMessage);
            }
        }

        /// <summary>
        /// Gets a player name by ID, looking up from CorePlayerState.
        /// </summary>
        /// <param name="playerId">The player's network client ID.</param>
        /// <returns>The player's display name or a fallback format.</returns>
        private string GetPlayerName(ulong playerId)
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.SpawnManager != null)
            {
                var playerObject = NetworkManager.Singleton.SpawnManager.GetPlayerNetworkObject(playerId);
                if (playerObject != null && playerObject.TryGetComponent<CorePlayerState>(out var playerState))
                {
                    string playerName = playerState.PlayerName;
                    if (!string.IsNullOrEmpty(playerName))
                    {
                        return playerName;
                    }
                }
            }
            return $"Player-{playerId}";
        }

        private void LateUpdate()
        {
            if (!IsSpawned || !IsOwner) return;
            UpdateSurvivalStatsVisibility();
            UpdateUnifiedHud();
        }

        private void UpdateSurvivalStatsVisibility()
        {
            if (m_HealthInfoContainer == null) return;

            string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.ToLowerInvariant();
            bool hidden = sceneName.Contains("lobby") || sceneName.Contains("login") ||
                sceneName.Contains("ending") || LevelThreeEndingDirector.IsEndingActive;
            m_HealthInfoContainer.style.display = hidden ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>True while cutscenes, the escape menu or the wait room should hide gameplay overlays.</summary>
        public bool IsOverlaySuppressed => ShouldSuppressOverlayHud();

        private bool ShouldSuppressOverlayHud()
        {
            if (LevelThreeEndingDirector.IsEndingActive) return true;
            if (TutorialIntroCutscene.IsAnyPlaying) return true;
            if (InGameEscapeMenuManager.Instance != null && InGameEscapeMenuManager.Instance.IsOpen) return true;

            if (m_CachedWaitRoom == null && Time.unscaledTime >= m_NextWaitRoomCheck)
            {
                m_CachedWaitRoom = FindFirstObjectByType<WaitRoomManager>();
                m_NextWaitRoomCheck = Time.unscaledTime + 1.0f;
            }
            if (m_CachedWaitRoom != null && m_CachedWaitRoom.IsWaiting) return true;

            return false;
        }

        private void UpdateUnifiedHud()
        {
            bool suppressAll = ShouldSuppressOverlayHud();
            bool showRedBanner = !suppressAll && IsAlertBannerEnabled;
            bool showQuestCard = !suppressAll && IsUnifiedQuestCardEnabled;

            if (m_StandaloneNotice != null)
            {
                bool showStandalone = !suppressAll && Time.unscaledTime < m_StandaloneNoticeUntil;
                m_StandaloneNotice.style.display = showStandalone ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_NotificationContainer != null)
            {
                m_NotificationContainer.style.display = suppressAll || IsUnifiedQuestCardEnabled
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
            }

            // 1. Top-Center Critical Red Alert Banner (positioned right below GuidanceHudOverlay objective banner if visible)
            if (m_CriticalAlertBanner != null && m_CriticalAlertLabel != null)
            {
                string alert = showRedBanner ? GameplayHudRouter.GetRedAlert() : null;
                if (string.IsNullOrEmpty(alert))
                {
                    m_CriticalAlertBanner.style.display = DisplayStyle.None;
                }
                else
                {
                    float objBottomPx = GuidanceHudOverlay.ObjectiveBannerBottomScreenPx;
                    if (objBottomPx > 0f)
                    {
                        float gapPx = 10f * Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
                        float targetScreenY = objBottomPx + gapPx;
                        float panelHeight = m_UIDocument != null && m_UIDocument.rootVisualElement != null
                            ? m_UIDocument.rootVisualElement.layout.height
                            : 0f;
                        float topInPanel = (panelHeight > 1f && Screen.height > 0)
                            ? (targetScreenY * panelHeight / Screen.height)
                            : targetScreenY;
                        m_CriticalAlertBanner.style.top = topInPanel;
                    }
                    else
                    {
                        m_CriticalAlertBanner.style.top = 16f;
                    }

                    m_CriticalAlertLabel.text = alert;
                    m_CriticalAlertBanner.style.display = DisplayStyle.Flex;
                }
            }

            // 2. Top-Right Unified Ongoing Quest & Notice Card
            if (m_QuestHudCard == null) return;

            if (!showQuestCard)
            {
                m_QuestHudCard.style.display = DisplayStyle.None;
                return;
            }

            var quest = GameplayHudRouter.GetBestQuest();
            var notices = GameplayHudRouter.GetNoticeSnapshot();

            bool hasAnyContent = quest.hasQuest || notices.hasNotice;
            if (!hasAnyContent)
            {
                m_QuestHudCard.style.display = DisplayStyle.None;
                return;
            }

            m_QuestHudCard.style.display = DisplayStyle.Flex;

            if (m_QuestStageBadge != null)
            {
                bool hasStage = !string.IsNullOrEmpty(quest.stageTag);
                m_QuestStageBadge.text = hasStage ? quest.stageTag : string.Empty;
                m_QuestStageBadge.style.display = hasStage ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_QuestTitleLabel != null)
            {
                bool hasTitle = !string.IsNullOrEmpty(quest.title);
                m_QuestTitleLabel.text = hasTitle ? quest.title : string.Empty;
                m_QuestTitleLabel.style.display = hasTitle ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_QuestDetailLabel != null)
            {
                bool hasDetail = !string.IsNullOrEmpty(quest.detail);
                m_QuestDetailLabel.text = hasDetail ? quest.detail : string.Empty;
                m_QuestDetailLabel.style.display = hasDetail ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_QuestSubnoteLabel != null)
            {
                bool hasSub = !string.IsNullOrEmpty(quest.subNote);
                m_QuestSubnoteLabel.text = hasSub ? quest.subNote : string.Empty;
                m_QuestSubnoteLabel.style.display = hasSub ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_QuestFooterLabel != null)
            {
                bool hasFooter = !string.IsNullOrEmpty(quest.footerStatus);
                m_QuestFooterLabel.text = hasFooter ? quest.footerStatus : string.Empty;
                m_QuestFooterLabel.style.display = hasFooter ? DisplayStyle.Flex : DisplayStyle.None;
            }

            bool hasNoticeSection = notices.hasNotice;
            if (m_QuestNoticeDivider != null)
            {
                m_QuestNoticeDivider.style.display = (quest.hasQuest && hasNoticeSection) ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (m_QuestNoticeBox != null && m_QuestNoticeLabel != null)
            {
                if (notices.hasNotice)
                {
                    m_QuestNoticeLabel.text = notices.noticeText;
                    m_QuestNoticeBox.RemoveFromClassList("notice-action");
                    m_QuestNoticeBox.RemoveFromClassList("notice-warning");
                    if (notices.noticeKind == HudNoticeKind.Action) m_QuestNoticeBox.AddToClassList("notice-action");
                    else if (notices.noticeKind == HudNoticeKind.Warning) m_QuestNoticeBox.AddToClassList("notice-warning");
                    m_QuestNoticeBox.style.display = DisplayStyle.Flex;
                }
                else
                {
                    m_QuestNoticeBox.style.display = DisplayStyle.None;
                }
            }
        }

        #endregion
    }
}
