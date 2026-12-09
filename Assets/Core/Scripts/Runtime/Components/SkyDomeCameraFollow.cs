using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Keeps the Day-Night-Manager sky layers (cloud / star spheres) centred on the active camera and
    /// sized to fit inside its far clip plane. The pack was authored for a 50 000 m far plane; with the
    /// gameplay camera's 1 000 m far plane the oversized sphere was clipped into a visible round hole.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkyDomeCameraFollow : MonoBehaviour
    {
        private const string CloudsName = "hybrid_sky_layer_cube_clouds";
        private const string StarsName = "hybrid_sky_layer_cube_stars";

        /// <summary>
        /// Khi true (ví dụ từ đầu Màn 2 cho tới khi sương mù đầm lầy tan hết), toàn bộ lớp mây sẽ bị tắt
        /// để tránh lỗi shader mây bị cháy màu đỏ-vàng-đen khi kết hợp với sương mù.
        /// </summary>
        public static bool ForceHideClouds { get; set; }

        // Fraction of the far clip plane used as sphere radius; stars sit behind clouds.
        [SerializeField, Range(0.5f, 0.99f)] private float farClipFraction = 0.9f;

        private MeshFilter m_MeshFilter;
        private Renderer[] m_Renderers;
        private Camera m_Camera;
        private bool m_IsCloudLayer;
        private bool m_IsStarLayer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AttachAll();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachAll();

        private static void AttachAll()
        {
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (r == null) continue;
                var go = r.gameObject;
                string n = go.name;
                string parentName = go.transform.parent != null ? go.transform.parent.name : string.Empty;
                string matName = r.sharedMaterial != null ? r.sharedMaterial.name : string.Empty;

                bool isCloud = n == CloudsName || parentName == CloudsName ||
                               matName.IndexOf("Clouds", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isStar = !isCloud && (n == StarsName || parentName == StarsName);
                if (!isCloud && !isStar) continue;

                var follow = go.GetComponent<SkyDomeCameraFollow>();
                if (follow == null) follow = go.AddComponent<SkyDomeCameraFollow>();
                follow.farClipFraction = isCloud ? 0.9f : 0.95f;
                follow.m_IsCloudLayer = isCloud;
                follow.m_IsStarLayer = isStar;
                follow.ApplyCloudVisibilityNow();
            }
        }

        private void Awake()
        {
            m_MeshFilter = GetComponent<MeshFilter>();
            m_Renderers = GetComponentsInChildren<Renderer>(true);
            string n = gameObject.name;
            string parentName = transform.parent != null ? transform.parent.name : string.Empty;
            m_IsCloudLayer = m_IsCloudLayer || n == CloudsName || parentName == CloudsName;
            m_IsStarLayer = m_IsStarLayer || (!m_IsCloudLayer && (n == StarsName || parentName == StarsName));
            ApplyCloudVisibilityNow();
        }

        private bool ShouldHide()
        {
            bool denseFog = RenderSettings.fog && RenderSettings.fogMode != FogMode.Linear && RenderSettings.fogDensity > 0.01f;
            if (m_IsCloudLayer) return ForceHideClouds || denseFog;
            if (m_IsStarLayer) return denseFog;
            return false;
        }

        private void ApplyCloudVisibilityNow()
        {
            if (m_Renderers == null || m_Renderers.Length == 0) m_Renderers = GetComponentsInChildren<Renderer>(true);
            bool hide = ShouldHide();
            for (int i = 0; i < m_Renderers.Length; i++)
            {
                var r = m_Renderers[i];
                if (r != null && r.enabled == hide) r.enabled = !hide;
            }
        }

        private void LateUpdate()
        {
            if (m_IsCloudLayer || m_IsStarLayer)
            {
                bool hide = ShouldHide();
                if (m_Renderers == null || m_Renderers.Length == 0) m_Renderers = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < m_Renderers.Length; i++)
                {
                    var r = m_Renderers[i];
                    if (r != null && r.enabled == hide) r.enabled = !hide;
                }
                if (hide) return;
            }

            if (m_Camera == null || !m_Camera.isActiveAndEnabled) m_Camera = Camera.main;
            if (m_Camera == null || m_MeshFilter == null || m_MeshFilter.sharedMesh == null) return;

            // Mesh is a rounded cube: farthest vertex is ~3% beyond the axis extent.
            float meshRadius = m_MeshFilter.sharedMesh.bounds.extents.x * 1.04f;
            if (meshRadius <= 0f) return;

            float targetScale = m_Camera.farClipPlane * farClipFraction / meshRadius;
            var parent = transform.parent;
            float parentScale = parent != null ? Mathf.Max(parent.lossyScale.x, 1e-4f) : 1f;
            transform.localScale = Vector3.one * (targetScale / parentScale);
            transform.position = m_Camera.transform.position;
        }
    }
}
