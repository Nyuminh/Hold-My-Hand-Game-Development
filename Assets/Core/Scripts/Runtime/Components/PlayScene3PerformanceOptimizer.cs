using System.Collections.Generic;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Tự động tối ưu hiệu năng PlayScene3 theo khoảng cách Camera (Distance Culling):
    /// - Tắt/bật các đèn PointLight trang trí khi nằm xa Camera (> 52m).
    /// - Tạm dừng/phát lại các ParticleSystem lặp trang trí khi nằm xa Camera (> 58m).
    /// - Không ảnh hưởng tới Directional Light, Cutscene mở màn hay Pháo hoa Khinh khí cầu.
    /// </summary>
    public class PlayScene3PerformanceOptimizer : MonoBehaviour
    {
        [SerializeField] private float lightCullDistance = 52f;
        [SerializeField] private float particleCullDistance = 58f;
        [SerializeField] private float checkInterval = 0.25f;

        private readonly List<Light> trackedLights = new List<Light>();
        private readonly List<ParticleSystem> trackedParticles = new List<ParticleSystem>();
        private float nextCheckTime;
        private float nextRefreshTime;

        private void Start()
        {
            CollectTargets();
            nextCheckTime = Time.time + 0.5f;
            nextRefreshTime = Time.time + 8.0f;
        }

        private void CollectTargets()
        {
            trackedLights.Clear();
            trackedParticles.Clear();

            foreach (var l in FindObjectsByType<Light>())
            {
                if (l == null || l.type != LightType.Point) continue;
                // Không động vào đèn có phạm vi siêu rộng hoặc đèn thuộc khinh khí cầu/pháo hoa
                if (l.range > 30f) continue;
                string n = l.gameObject.name;
                if (n.StartsWith("Zephyr_") || n.StartsWith("Procedural_Firework")) continue;

                // Đảm bảo tắt bóng đổ trên mọi PointLight trang trí sinh lúc runtime
                if (l.shadows != LightShadows.None) l.shadows = LightShadows.None;
                trackedLights.Add(l);
            }

            foreach (var ps in FindObjectsByType<ParticleSystem>())
            {
                if (ps == null || !ps.main.loop) continue;
                string n = ps.gameObject.name;
                if (n.StartsWith("Zephyr_") || n.StartsWith("Procedural_Firework") || n.Contains("Spark")) continue;
                trackedParticles.Add(ps);
            }
        }

        private void Update()
        {
            if (Time.time < nextCheckTime) return;
            nextCheckTime = Time.time + checkInterval;

            if (Time.time >= nextRefreshTime)
            {
                nextRefreshTime = Time.time + 15f;
                CollectTargets();
            }

            var cam = Camera.main;
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;

            float lightDistSq = lightCullDistance * lightCullDistance;
            for (int i = 0; i < trackedLights.Count; i++)
            {
                var l = trackedLights[i];
                if (l == null || !l.gameObject.activeInHierarchy) continue;
                bool shouldEnable = (l.transform.position - camPos).sqrMagnitude <= lightDistSq;
                if (l.enabled != shouldEnable) l.enabled = shouldEnable;
            }

            float psDistSq = particleCullDistance * particleCullDistance;
            for (int i = 0; i < trackedParticles.Count; i++)
            {
                var ps = trackedParticles[i];
                if (ps == null || !ps.gameObject.activeInHierarchy) continue;
                bool shouldPlay = (ps.transform.position - camPos).sqrMagnitude <= psDistSq;
                if (shouldPlay && !ps.isPlaying) ps.Play();
                else if (!shouldPlay && ps.isPlaying) ps.Pause();
            }
        }
    }
}
