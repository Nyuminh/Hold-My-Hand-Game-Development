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

        // Fraction of the far clip plane used as sphere radius; stars sit behind clouds.
        [SerializeField, Range(0.5f, 0.99f)] private float farClipFraction = 0.9f;

        private MeshFilter m_MeshFilter;
        private Renderer m_Renderer;
        private Camera m_Camera;
        private bool m_IsCloudOrStarLayer;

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
            foreach (var filter in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                string n = filter.gameObject.name;
                float fraction = n == CloudsName ? 0.9f : n == StarsName ? 0.95f : 0f;
                if (fraction <= 0f || filter.GetComponent<SkyDomeCameraFollow>() != null) continue;
                filter.gameObject.AddComponent<SkyDomeCameraFollow>().farClipFraction = fraction;
            }
        }

        private void Awake()
        {
            m_MeshFilter = GetComponent<MeshFilter>();
            m_Renderer = GetComponent<Renderer>();
            m_IsCloudOrStarLayer = gameObject.name == CloudsName || gameObject.name == StarsName;
        }

        private void LateUpdate()
        {
            if (m_Camera == null || !m_Camera.isActiveAndEnabled) m_Camera = Camera.main;
            if (m_Camera == null || m_MeshFilter == null || m_MeshFilter.sharedMesh == null) return;

            // Tắt mây/sao khi đang ở trong sương mù dày (tránh lỗi shader mây đổi màu đen-đỏ-vàng khi thu hẹp farClipPlane)
            if (m_IsCloudOrStarLayer && m_Renderer != null)
            {
                bool hideInDenseFog = RenderSettings.fog && RenderSettings.fogDensity > 0.01f;
                if (m_Renderer.enabled == hideInDenseFog)
                {
                    m_Renderer.enabled = !hideInDenseFog;
                }
                if (hideInDenseFog) return;
            }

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
