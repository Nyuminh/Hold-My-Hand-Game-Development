using System;
using System.Collections.Generic;
using System.Linq;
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
        private struct QuestKind
        {
            public Type type;
            public string label;
            public QuestKind(Type type, string label) { this.type = type; this.label = label; }
        }

        private sealed class QuestEntry
        {
            public string scene;
            public string kind;
            public string name;
            public Transform target;
            public Transform approach;
            public int order;
        }

        // Order = rough gameplay order inside a level; the list is sorted by it.
        private static readonly QuestKind[] Kinds =
        {
            // Tutorial
            new QuestKind(typeof(TutorialJumpPad), "Tutorial · Jump Pad"),
            // Level 1
            new QuestKind(typeof(FallenTreeObstacle), "Cây đổ"),
            new QuestKind(typeof(BrokenChasmObstacle), "Vực gãy"),
            new QuestKind(typeof(MudslideRunTrigger), "Lở bùn"),
            new QuestKind(typeof(CastleCourtyardNPC), "NPC sân thành"),
            new QuestKind(typeof(CastleRearGateKey), "Chìa khóa cổng sau"),
            new QuestKind(typeof(CastleRearGateExitTrigger), "Cổng sau"),
            new QuestKind(typeof(CastleWallFallBossTrigger), "Tường sập (Boss)"),
            new QuestKind(typeof(CastleGateClimaxManager), "Cổng thành (Climax)"),
            // Level 2
            new QuestKind(typeof(RiverSlalomGate), "Cổng phao"),
            new QuestKind(typeof(SluiceGateObstacle), "Thủy môn"),
            new QuestKind(typeof(LighthouseTurnWheel), "Bánh lái hải đăng"),
            new QuestKind(typeof(LighthouseFallenLog), "Khúc gỗ hải đăng"),
            new QuestKind(typeof(LighthousePrismSocket), "Ổ lăng kính"),
            new QuestKind(typeof(MarshBeaconTrigger), "Hải đăng đầm lầy"),
            new QuestKind(typeof(LuminaMillSensor), "Cảm biến cối xay"),
            new QuestKind(typeof(GiantWatermillObstacle), "Cối xay nước"),
            new QuestKind(typeof(ShipwreckCoopController), "Khu tàu đắm"),
            new QuestKind(typeof(CoveDrawbridgeCoopController), "Cầu cửa vịnh"),
            new QuestKind(typeof(Stage3ZiplineCoopController), "Zipline"),
            new QuestKind(typeof(CraneElevatorController), "Thang cẩu"),
            new QuestKind(typeof(GiantGearTurntableController), "Bàn xoay bánh răng"),
            new QuestKind(typeof(LevelTwoClimaxManager), "Bàn thờ ký ức (Climax)"),
            // Level 3
            new QuestKind(typeof(LevelThreeDrawbridgePulley), "Tời hạ cầu"),
            new QuestKind(typeof(LevelThreeCryptCrawlGate), "Cổng hầm mộ"),
            new QuestKind(typeof(CollapsingPlatform), "Cọc đá sụp"),
            new QuestKind(typeof(DualAltarPortal), "Bệ thờ đôi"),
            // Shared
            new QuestKind(typeof(CoopLevelExitPortal), "Cổng thoát màn"),
        };

        private static readonly string[] QuickScenes =
        {
            "Assets/Core/Scenes/Tutorial.unity",
            "Assets/Core/Scenes/PlayScene1.unity",
            "Assets/Core/Scenes/PlayScene2.unity",
            "Assets/Core/Scenes/PlayScene3.unity",
            "Assets/Core/Scenes/PlayScene4.unity",
        };

        private readonly List<QuestEntry> m_Entries = new List<QuestEntry>();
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
            m_Entries.Clear();
            for (int k = 0; k < Kinds.Length; k++)
            {
                foreach (var component in FindObjectsByType(Kinds[k].type, FindObjectsInactive.Include))
                {
                    var behaviour = component as Component;
                    if (behaviour == null || !behaviour.gameObject.scene.IsValid()) continue;
                    Add(behaviour.transform, Kinds[k].label, behaviour.name, k * 100, Approach(behaviour));
                }
            }

            // Explicit checkpoint transforms authored on the level managers.
            foreach (var manager in FindObjectsByType<LevelThreeManager>(FindObjectsInactive.Include))
            {
                if (manager.checkpoints == null) continue;
                for (int i = 0; i < manager.checkpoints.Length; i++)
                    Add(manager.checkpoints[i], "Checkpoint", "Màn 3 · Checkpoint " + i, -1000 + i);
            }
            foreach (var boss in FindObjectsByType<ChaseBossController>(FindObjectsInactive.Include))
            {
                if (boss.checkpoints == null) continue;
                for (int i = 0; i < boss.checkpoints.Length; i++)
                    Add(boss.checkpoints[i].dad != null ? boss.checkpoints[i].dad : boss.checkpoints[i].child,
                        "Checkpoint", "Rừng sâu · Checkpoint " + i, -1000 + i);
            }

            m_Entries.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.scene, b.scene);
                if (c != 0) return c;
                c = a.order.CompareTo(b.order);
                return c != 0 ? c : EditorUtility.NaturalCompare(a.name, b.name);
            });
            Repaint();
        }

        /// <summary>
        /// Where players should stand to start a quest. The quest root is often the middle of the obstacle
        /// (e.g. the bottom of a chasm), so obstacles with a known start marker teleport there instead.
        /// </summary>
        private static Transform Approach(Component quest)
        {
            switch (quest)
            {
                case BrokenChasmObstacle chasm: return chasm.throwPad;          // throw pad before the raised bridge
                case FallenTreeObstacle tree: return tree.dadGrip;
                case CastleGateClimaxManager gate: return gate.dadGrip;
                case LevelThreeDrawbridgePulley pulley: return pulley.launch;
                case DualAltarPortal altar: return altar.dadPad;
                default: return null;
            }
        }

        private void Add(Transform target, string kind, string name, int order, Transform approach = null)
        {
            if (target == null) return;
            m_Entries.Add(new QuestEntry
            {
                scene = target.gameObject.scene.name,
                kind = kind,
                name = name,
                target = target,
                approach = approach != null ? approach : target,
                order = order
            });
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
            foreach (var entry in m_Entries)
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
            if (shown == 0 && m_Entries.Count == 0)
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

        private void Go(QuestEntry entry)
        {
            if (Application.isPlaying) Teleport(entry);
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

        private void Teleport(QuestEntry entry)
        {
            var local = LevelTwoActors.Local;
            if (local == null || local.CoreMovement == null)
            {
                m_Status = "Chưa có player local (đợi spawn xong rồi thử lại).";
                return;
            }

            var point = entry.approach != null ? entry.approach : entry.target;
            Vector3 landing = FindLanding(point.position);
            var movers = m_BringPartner ? LevelTwoActors.AllPlayers.Where(p => p != null && p.CoreMovement != null).ToList()
                                        : new List<CorePlayerManager> { local };
            if (!movers.Contains(local)) movers.Add(local);

            foreach (var player in movers)
            {
                float side = player == local ? 0f : (LevelOnePlayer.IsDad(player) ? -1.2f : 1.2f);
                player.CoreMovement.RequestTeleport(FindLanding(point.position + point.right * side, landing.y));
            }
            m_Status = "Đã teleport " + movers.Count + " player tới: " + entry.name;
        }

        /// <summary>Drops a ray from just above the point and returns a standable spot on the first solid surface.</summary>
        private static Vector3 FindLanding(Vector3 point, float fallbackY = float.NaN)
        {
            var origin = point + Vector3.up * 2f;
            var hits = Physics.RaycastAll(origin, Vector3.down, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits.OrderBy(h => h.distance))
            {
                if (hit.collider.GetComponentInParent<CorePlayerManager>() != null) continue;
                return hit.point + Vector3.up * 0.15f;
            }
            return new Vector3(point.x, float.IsNaN(fallbackY) ? point.y + 1f : fallbackY, point.z);
        }

        private static string Path(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }
    }
}
