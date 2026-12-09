using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Khởi tạo và bảo đảm môi trường Co-op cho PlayScene3:
    /// 1. Tự động dịch chuyển Hộp Điện Zone 3 (Zone3_Electrical_Box) lên mặt sàn gỗ thoáng đãng,
    ///    tránh hoàn toàn va chạm hoặc bị vách đá che lấp.
    /// 2. Điều chỉnh tảng đá Pushable_Boulder để lối đi xuyên qua cao nguyên luôn thông suốt.
    /// 3. Kích hoạt Bộ Chỉ Hướng Mục Tiêu & La Bàn (PlayScene3ObjectiveDirector).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class PlayScene3CoopBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void OnSceneLoaded()
        {
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.name != "PlayScene3") return;

            var existing = FindAnyObjectByType<PlayScene3CoopBootstrap>();
            if (existing == null)
            {
                var go = new GameObject("[PlayScene3_Coop_Bootstrap]");
                go.AddComponent<PlayScene3CoopBootstrap>();
            }
        }

        private bool m_AppliedOneTimeFixes;

        private void Awake()
        {
            FixObstructions();
            EnsureObjectiveDirector();
            EnsureRespawnManager();
            EnsureSoloPracticeManager();
            EnsureIntroCutscene();
            EnsureDemoCheatConsole();
            if (GetComponent<PlayScene3PerformanceOptimizer>() == null)
                gameObject.AddComponent<PlayScene3PerformanceOptimizer>();
        }

        private void Start()
        {
            FixObstructions();
            ApplyOneTimeLayoutFixes();
            EnsureRespawnManager();
        }

        private void FixObstructions()
        {
            // 1. Hộp điện Zone 3: đặt lên bờ sàn gỗ thông thoáng
            var electricBox = GameObject.Find("Zone3_Electrical_Box");
            if (electricBox != null)
            {
                electricBox.transform.position = new Vector3(0.15f, 14.35f, -45.50f);
            }

            // 2. Chốt tời Zone 3
            var z3Lever = GameObject.Find("Zone3_Return_Lever");
            if (z3Lever != null)
            {
                z3Lever.transform.position = new Vector3(0.50f, 14.20f, -45.50f);
            }

            // 3. Tảng đá Pushable_Boulder: đặt hơi lệch sang bên lề để không chắn lối đi
            var boulder = GameObject.Find("Pushable_Boulder");
            if (boulder != null)
            {
                boulder.transform.position = new Vector3(-4.20f, 15.40f, -54.00f);
                var sphereCol = boulder.GetComponent<SphereCollider>();
                if (sphereCol != null)
                {
                    sphereCol.radius = 0.55f;
                }
            }

            // 4. Khớp thang máy cáp treo (Crane_Lift_Platform & Safety_Enclosure) vào đúng cao độ dây cáp
            var liftPlatform = GameObject.Find("Crane_Lift_Platform");
            if (liftPlatform != null)
            {
                liftPlatform.transform.position = new Vector3(-1.00f, 10.66f, -24.80f);
            }
        }

        private void ApplyOneTimeLayoutFixes()
        {
            if (m_AppliedOneTimeFixes) return;
            m_AppliedOneTimeFixes = true;

            FixCoveWinchAndWestSocket();
            FixFlight2StaircaseRamp();
            BuildUpCoveBeachShore();
            CleanCastleCourtyardDecor();
        }

        /// <summary>
        /// Nâng cao SuspBridge_West_Socket để Cha & Con chui qua thoải mái, dọn gọn Cove_Winch_Assembly
        /// sang mép sàn không chắn lối đi, nối dây cáp lên SuspBridge_West_Socket,
        /// và dựng cầu dốc nối từ Cove_Bridge_East lên SuspBridge_West_Socket.
        /// </summary>
        private void FixCoveWinchAndWestSocket()
        {
            var westSocket = GameObject.Find("SuspBridge_West_Socket");
            Vector3 westSocketFloorPos = Vector3.zero;
            if (westSocket != null)
            {
                // Lưu cao độ sàn ban đầu trước khi nâng khung cổng lên cho Cha & Con chui qua
                var wsRend = westSocket.GetComponentInChildren<Renderer>();
                westSocketFloorPos = wsRend != null
                    ? new Vector3(wsRend.bounds.center.x, wsRend.bounds.min.y, wsRend.bounds.center.z)
                    : westSocket.transform.position;

                // Nâng khung SuspBridge_West_Socket cao thêm 1.45m để Cha (cao ~1.8m) & Con chui qua thoải mái
                westSocket.transform.position += new Vector3(0f, 1.45f, 0f);
            }

            var coveWinch = GameObject.Find("Cove_Winch_Assembly");
            if (coveWinch != null)
            {
                // Thu gọn & đẩy cụm Cove_Winch_Assembly sang sát mép lề để trả lại lối đi rộng rãi giữa cầu
                coveWinch.transform.localScale = Vector3.one * 0.65f;
                coveWinch.transform.position += new Vector3(0f, 0f, -1.65f);

                // Tắt toàn bộ collider cản đường trên cụm tời để Cha & Con không bao giờ bị vướng khi qua cầu
                foreach (var col in coveWinch.GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                }
            }

            // Dọn sạch nếu Cove_Winch_To_WestSocket_Cable hoặc Cove_East_To_WestSocket_Ramp còn tồn tại
            var oldCable = GameObject.Find("Cove_Winch_To_WestSocket_Cable");
            if (oldCable != null) oldCable.SetActive(false);
            var oldRamp = GameObject.Find("Cove_East_To_WestSocket_Ramp");
            if (oldRamp != null) oldRamp.SetActive(false);
        }

        /// <summary>
        /// Cầu thang Flight2_Step_0..7 ban đầu dốc ~60.6° (> slopeLimit 45°) nên không đi bộ lên được.
        /// Trải mượt bậc thang xuống độ dốc ~36° và tạo Ramp Collider phẳng mịn để đi bộ thẳng lên êm ru.
        /// </summary>
        private void FixFlight2StaircaseRamp()
        {
            var steps = new Transform[8];
            int foundCount = 0;
            for (int i = 0; i < 8; i++)
            {
                var go = GameObject.Find($"Flight2_Step_{i}");
                if (go != null)
                {
                    steps[i] = go.transform;
                    foundCount++;
                }
            }

            if (foundCount < 2 || steps[0] == null || steps[7] == null) return;

            // Tọa độ đầu & cuối gốc: Step_0 (27.112, 5.744, -73.4) -> Step_7 (25.985, 7.741, -73.4)
            // Kéo chân thang dài thêm 1.65m về phía +X để giảm độ dốc từ 60.6° xuống ~35.5° (< 45° slopeLimit)
            Vector3 topPos = steps[7].position;
            Vector3 newBottomPos = new Vector3(topPos.x + 2.75f, steps[0].position.y, topPos.z);

            for (int i = 0; i < 8; i++)
            {
                if (steps[i] == null) continue;
                float t = i / 7f;
                steps[i].position = Vector3.Lerp(newBottomPos, topPos, t);

                // Tắt collider gờ từng bậc để không bị vấp chân (dùng Ramp Collider phẳng bên dưới thay thế)
                foreach (var col in steps[i].GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                }
            }

            // Tạo Smooth Stair Ramp Collider phủ kín từ chân Step_0 lên đỉnh Step_7
            if (GameObject.Find("Flight2_Smooth_Walk_Ramp") == null)
            {
                Vector3 startTop = newBottomPos + Vector3.up * 0.16f;
                Vector3 endTop = topPos + Vector3.up * 0.16f;
                Vector3 dir = endTop - startTop;
                float length = dir.magnitude + 0.45f;

                var rampGo = new GameObject("Flight2_Smooth_Walk_Ramp");
                rampGo.transform.position = (startTop + endTop) * 0.5f - Vector3.up * 0.12f;
                rampGo.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

                var box = rampGo.AddComponent<BoxCollider>();
                box.size = new Vector3(1.85f, 0.24f, length);
                box.isTrigger = false;
            }
        }

        /// <summary>
        /// Bồi đắp thêm bãi cát tự nhiên dọc theo Cove_Beach_Rim để bờ vịnh đầy đặn, không còn cảm giác chỉ là một dải viền mỏng.
        /// </summary>
        private void BuildUpCoveBeachShore()
        {
            if (GameObject.Find("Cove_Beach_Sand_Bank") != null) return;

            var beachRim = GameObject.Find("Cove_Beach_Rim");
            if (beachRim == null) return;

            var bankRoot = new GameObject("Cove_Beach_Sand_Bank");
            Color sandColor = new Color(0.84f, 0.74f, 0.52f);
            var rimRend = beachRim.GetComponentInChildren<Renderer>();
            if (rimRend != null && rimRend.sharedMaterial != null && rimRend.sharedMaterial.HasProperty("_BaseColor"))
            {
                sandColor = rimRend.sharedMaterial.GetColor("_BaseColor");
            }

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var matSand = new Material(shader) { color = sandColor };
            matSand.SetFloat("_Smoothness", 0.08f);

            // Tạo chuỗi gò cát thoai thoải bồi lên dọc theo bờ vịnh phía Đông & phía Nam
            var mounds = new (Vector3 pos, Vector3 scale, float yaw)[]
            {
                (new Vector3(31.5f, 2.25f, -31.5f), new Vector3(18.0f, 1.9f, 11.0f), 12f),
                (new Vector3(45.5f, 2.35f, -34.0f), new Vector3(16.0f, 2.1f, 12.0f), -18f),
                (new Vector3(53.0f, 2.40f, -46.5f), new Vector3(14.0f, 2.3f, 20.0f), -8f),
                (new Vector3(52.5f, 2.35f, -63.0f), new Vector3(15.0f, 2.2f, 18.0f), 14f),
                (new Vector3(42.5f, 2.25f, -74.5f), new Vector3(20.0f, 2.0f, 13.0f), 25f),
                (new Vector3(28.5f, 2.15f, -79.0f), new Vector3(16.0f, 1.8f, 10.0f), -10f)
            };

            for (int i = 0; i < mounds.Length; i++)
            {
                var (pos, scale, yaw) = mounds[i];
                var sand = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sand.name = $"Cove_Sand_Mound_{i}";
                sand.transform.SetParent(bankRoot.transform, false);
                sand.transform.position = pos;
                sand.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                sand.transform.localScale = scale;
                sand.GetComponent<MeshRenderer>().sharedMaterial = matSand;
            }
        }

        private void EnsureObjectiveDirector()
        {
            if (FindAnyObjectByType<PlayScene3ObjectiveDirector>() == null)
            {
                var directorGo = new GameObject("PlayScene3_ObjectiveDirector");
                directorGo.AddComponent<PlayScene3ObjectiveDirector>();
                Debug.Log("<color=cyan>[PlayScene3] Đã kích hoạt Bộ Chỉ Hướng Mục Tiêu & La Bàn Dẫn Đường!</color>");
            }
        }

        private void EnsureRespawnManager()
        {
            if (FindAnyObjectByType<PlayScene3RespawnManager>() == null)
            {
                var respawnGo = new GameObject("PlayScene3_RespawnManager");
                respawnGo.AddComponent<PlayScene3RespawnManager>();
                Debug.Log("<color=green>[PlayScene3] Đã kích hoạt Quản Lý Điểm Hồi Sinh (Checkpoints & Fall Damage Zone)!</color>");
            }
        }

        private void EnsureSoloPracticeManager()
        {
            if (FindAnyObjectByType<PlayScene3SoloPracticeManager>() == null)
            {
                var soloGo = new GameObject("PlayScene3_SoloPracticeManager");
                soloGo.AddComponent<PlayScene3SoloPracticeManager>();
            }
        }

        private void EnsureIntroCutscene()
        {
            if (FindAnyObjectByType<PlayScene3IntroCutscene>() == null)
            {
                var introGo = new GameObject("PlayScene3_IntroCutscene");
                introGo.AddComponent<PlayScene3IntroCutscene>();
            }
        }

        private void EnsureDemoCheatConsole()
        {
            if (FindAnyObjectByType<PlayScene3DemoCheatConsole>() == null)
            {
                var cheatGo = new GameObject("PlayScene3_DemoCheatConsole");
                cheatGo.AddComponent<PlayScene3DemoCheatConsole>();
            }
        }

        /// <summary>
        /// Dọn bớt trang trí thừa / trùng lặp gây rối mắt trong & sau Sân Lâu Đài (thảm đè chéo, rương rải rác, đom đóm bảy sắc).
        /// </summary>
        private void CleanCastleCourtyardDecor()
        {
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t == null || !t.gameObject.activeSelf) continue;
                string n = t.name;
                string parentName = t.parent != null ? t.parent.name : "";

                if (n.StartsWith("FireFlies") || n.StartsWith("Ambient_FireFlies_"))
                {
                    t.gameObject.SetActive(false);
                }
                else if ((n == "Carpet_Red" && parentName == "Floor_Yard") || n == "Royal_Throne_RedCarpet")
                {
                    t.gameObject.SetActive(false);
                }
                else if (n == "Chest" && t.position.z < -100f && t.position.z > -136f && Mathf.Abs(t.position.x) > 4f)
                {
                    t.gameObject.SetActive(false);
                }
            }
        }
    }
}
