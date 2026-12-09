using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core.QuestTools
{
    /// <summary>
    /// Lists every quest / objective point in the loaded scenes.
    /// Edit Mode: click to select and frame it in the Scene view.
    /// Play Mode: click to teleport the local player (and optionally the partner) to it.
    /// </summary>
    public sealed class QuestNavigatorWindow : EditorWindow
    {
        private static readonly string[] QuickScenes =
        {
            "Assets/Core/Scenes/Tutorial.unity",
            "Assets/Core/Scenes/PlayScene1.unity",
            "Assets/Core/Scenes/PlayScene2.unity",
            "Assets/Core/Scenes/PlayScene3.unity",
            "Assets/Core/Scenes/PlayScene4.unity",
        };

        private readonly QuestNavigator m_Navigator = new QuestNavigator();
        private readonly HashSet<string> m_Collapsed = new HashSet<string>();
        private string m_Search = string.Empty;
        private bool m_BringPartner = true;
        private Vector2 m_Scroll;
        private string m_Status;

        [MenuItem("Hold My Hand/Quest Navigator %#q", priority = 0)]
        public static void Open()
        {
            var window = GetWindow<QuestNavigatorWindow>("Quest Navigator");
            window.minSize = new Vector2(320, 300);
            window.Refresh();
        }

        private void OnEnable()
        {
            EditorApplication.hierarchyChanged += Refresh;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Refresh();
        }

        private void OnDisable()
        {
            EditorApplication.hierarchyChanged -= Refresh;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }

        private void OnPlayModeChanged(PlayModeStateChange _) => Refresh();

        private void Refresh()
        {
            m_Navigator.Refresh(EditorUtility.NaturalCompare);
            Repaint();
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (!Application.isPlaying) DrawSceneButtons();

            EditorGUILayout.HelpBox(Application.isPlaying
                ? "Play Mode: bấm vào quest để teleport tới đó."
                : "Edit Mode: bấm vào quest để chọn & focus trong Scene view. Vào Play Mode để teleport.",
                MessageType.None);

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            string search = m_Search.Trim();
            string currentScene = null;
            bool collapsed = false;
            int shown = 0;
            foreach (var entry in m_Navigator.Entries)
            {
                if (entry.target == null) continue;
                if (search.Length > 0 &&
                    entry.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    entry.kind.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;

                if (entry.scene != currentScene)
                {
                    currentScene = entry.scene;
                    collapsed = m_Collapsed.Contains(currentScene);
                    bool open = EditorGUILayout.Foldout(!collapsed, currentScene, true, EditorStyles.foldoutHeader);
                    if (open == collapsed)
                    {
                        if (open) m_Collapsed.Remove(currentScene); else m_Collapsed.Add(currentScene);
                        collapsed = !open;
                    }
                }
                if (collapsed) continue;

                shown++;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(14);
                    GUI.enabled = entry.target.gameObject.activeInHierarchy || !Application.isPlaying;
                    if (GUILayout.Button(new GUIContent(entry.kind + "  —  " + entry.name, Path(entry.target)), EditorStyles.miniButtonLeft))
                        Go(entry);
                    GUI.enabled = true;
                    if (GUILayout.Button(new GUIContent("◎", "Chọn trong Hierarchy"), EditorStyles.miniButtonRight, GUILayout.Width(24)))
                        Ping(entry.target);
                }
            }
            if (shown == 0 && m_Navigator.Entries.Count == 0)
                EditorGUILayout.LabelField("Không tìm thấy quest nào trong các scene đang mở.", EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(m_Status))
                EditorGUILayout.LabelField(m_Status, EditorStyles.miniLabel);
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                m_Search = GUILayout.TextField(m_Search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(80));
                m_BringPartner = GUILayout.Toggle(m_BringPartner, new GUIContent("Kéo cả đồng đội", "Teleport cả Ba và Con (Play Mode)"), EditorStyles.toolbarButton);
                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(60))) Refresh();
            }
        }

        private void DrawSceneButtons()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var path in QuickScenes)
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) continue;
                    string label = System.IO.Path.GetFileNameWithoutExtension(path).Replace("PlayScene", "Scene ");
                    if (GUILayout.Button(label, EditorStyles.miniButton) && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    {
                        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                        Refresh();
                    }
                }
            }
        }

        private void Go(QuestNavigator.QuestEntry entry)
        {
            if (Application.isPlaying) m_Status = QuestNavigator.Teleport(entry, m_BringPartner);
            else
            {
                Ping(entry.target);
                SceneView.lastActiveSceneView?.FrameSelected();
                m_Status = "Đã focus: " + entry.name;
            }
        }

        private static void Ping(Transform target)
        {
            Selection.activeTransform = target;
            EditorGUIUtility.PingObject(target.gameObject);
        }

        private static string Path(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }
    }
}
