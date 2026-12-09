#if UNITY_EDITOR || (DEVELOPMENT_BUILD && UNITY_STANDALONE_WIN)
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core.QuestTools
{
    public sealed class QuestNavigatorOverlay : MonoBehaviour
    {
        readonly QuestNavigator navigator = new QuestNavigator();
        string search = string.Empty;
        string status;
        bool bringPartner = true;
        bool open;
        Vector2 scroll;
        CursorLockMode previousLock;
        bool previousVisibility;
        CorePlayerManager inputOwner;
        InputActionMap suspendedActions;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            var overlay = new GameObject("Quest Navigator").AddComponent<QuestNavigatorOverlay>();
            DontDestroyOnLoad(overlay.gameObject);
        }

        void OnEnable() => SceneManager.activeSceneChanged += OnSceneChanged;

        void OnDisable()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            Close();
        }

        void OnSceneChanged(Scene previous, Scene current) => Close();

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
            {
                if (open) Close();
                else Open();
            }
            if (!open) return;
            if (InGameEscapeMenuManager.Instance != null && InGameEscapeMenuManager.Instance.IsOpen)
            {
                Close();
                return;
            }
            var local = LevelTwoActors.Local;
            if (local != null && local != inputOwner)
            {
                inputOwner = local;
                var actions = local.CoreInput?.DebugPlayerActions;
                suspendedActions = actions != null && actions.enabled ? actions : null;
                suspendedActions?.Disable();
            }
        }

        void Open()
        {
            if (InGameEscapeMenuManager.Instance != null && InGameEscapeMenuManager.Instance.IsOpen) return;
            navigator.Refresh(string.CompareOrdinal);
            previousLock = Cursor.lockState;
            previousVisibility = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            status = string.Empty;
            open = true;
        }

        void Close()
        {
            if (!open) return;
            open = false;
            if (inputOwner != null && inputOwner.IsSpawned && inputOwner.IsOwner)
                suspendedActions?.Enable();
            suspendedActions = null;
            inputOwner = null;
            if (InGameEscapeMenuManager.Instance == null || !InGameEscapeMenuManager.Instance.IsOpen)
            {
                Cursor.lockState = previousLock;
                Cursor.visible = previousVisibility;
            }
        }

        void OnGUI()
        {
            if (!open) return;
            GUI.depth = -1500;
            var panel = new Rect(8, 8, Mathf.Min(560, Screen.width - 16), Mathf.Min(620, Screen.height - 16));
            GUI.ModalWindow(0x514E4156, panel, DrawWindow, "Quest Navigator");
        }

        void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(GameLocalization.Tr("Tìm quest"), GUILayout.ExpandWidth(false));
            search = GUILayout.TextField(search);
            if (GUILayout.Button(GameLocalization.Tr("Làm mới"), GUILayout.ExpandWidth(false))) navigator.Refresh(string.CompareOrdinal);
            if (GUILayout.Button(GameLocalization.Tr("Đóng (F8)"), GUILayout.ExpandWidth(false))) Close();
            GUILayout.EndHorizontal();
            bringPartner = GUILayout.Toggle(bringPartner, GameLocalization.Tr("Kéo cả đồng đội"));

            scroll = GUILayout.BeginScrollView(scroll);
            string filter = search.Trim();
            string scene = null;
            int shown = 0;
            foreach (var entry in navigator.Entries)
            {
                if (entry.target == null) continue;
                if (entry.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    entry.kind.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (scene != entry.scene)
                {
                    scene = entry.scene;
                    GUILayout.Label(scene);
                }
                shown++;
                GUI.enabled = entry.target.gameObject.activeInHierarchy;
                if (GUILayout.Button(entry.kind + "  —  " + GameLocalization.Tr(entry.name)))
                    status = QuestNavigator.Teleport(entry, bringPartner);
                GUI.enabled = true;
            }
            if (shown == 0) GUILayout.Label(GameLocalization.Tr("Không tìm thấy quest phù hợp trong màn hiện tại."));
            GUILayout.EndScrollView();
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(GameLocalization.Tr(status));
        }
    }
}
#endif
