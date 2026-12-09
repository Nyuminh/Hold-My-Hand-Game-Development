using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Sân khấu 3D độc lập (Preview Stage) hiển thị model trang phục xoay 360 độ qua RenderTexture.
    /// Hoạt động độc lập ở tọa độ cách ly để không ảnh hưởng đến scene Lobby chính.
    /// The previewed character is a clean copy of the lobby character (base outfit + lobby idle
    /// animation) with the chosen skin applied the same way the lobby applies it.
    /// </summary>
    public class StorePreviewStage : MonoBehaviour, IDragHandler
    {
        [Header("Render Texture")]
        // Portrait: a standing character fills the frame instead of a thin strip in a square.
        [SerializeField] private int textureWidth = 600;
        [SerializeField] private int textureHeight = 800;
        [SerializeField] private float rotationSpeed = 1.2f;

        private static readonly Vector3 StageOrigin = new Vector3(800f, 800f, 800f);
        private const float FramePadding = 1.12f;

        private RenderTexture m_RenderTexture;
        private Camera m_PreviewCamera;
        private Light m_StageLight;
        private Transform m_ModelRotator;
        private GameObject m_CurrentModel;
        private string m_CurrentSkinId;
        private int m_FramePendingFrames;

        public RenderTexture TargetTexture => m_RenderTexture;

        /// <summary>Width / height of the preview image (for the UI's AspectRatioFitter).</summary>
        public float Aspect => (float)textureWidth / textureHeight;

        public void Initialize()
        {
            if (m_RenderTexture != null) return;

            // 1. Tạo RenderTexture
            m_RenderTexture = new RenderTexture(textureWidth, textureHeight, 16, RenderTextureFormat.ARGB32)
            {
                name = "Store_Preview_RT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear
            };
            m_RenderTexture.Create();

            // 2. Tạo Root GameObject cho Stage ở tọa độ cách ly
            var stageRoot = new GameObject("[Store_Preview_Stage]");
            stageRoot.transform.position = StageOrigin;
            stageRoot.transform.rotation = Quaternion.identity;
            DontDestroyOnLoad(stageRoot);

            // 3. Tạo Camera riêng biệt (vị trí được căn lại theo model trong FrameModel)
            var camGo = new GameObject("Preview_Camera");
            camGo.transform.SetParent(stageRoot.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.0f, -3.5f);
            camGo.transform.localRotation = Quaternion.identity;

            m_PreviewCamera = camGo.AddComponent<Camera>();
            m_PreviewCamera.clearFlags = CameraClearFlags.SolidColor;
            m_PreviewCamera.backgroundColor = new Color(0.05f, 0.06f, 0.085f, 1f); // Khớp nền khung preview của cửa hàng
            m_PreviewCamera.fieldOfView = 30f;
            m_PreviewCamera.nearClipPlane = 0.1f;
            m_PreviewCamera.farClipPlane = 20f;
            m_PreviewCamera.targetTexture = m_RenderTexture;
            m_PreviewCamera.enabled = true;

            // 4. Tạo Ánh sáng 3 điểm (Key Light + Fill Light)
            var lightGo = new GameObject("Preview_KeyLight");
            lightGo.transform.SetParent(stageRoot.transform, false);
            lightGo.transform.localPosition = new Vector3(1.5f, 2.5f, -1.5f);
            lightGo.transform.localRotation = Quaternion.Euler(45f, -30f, 0f);
            m_StageLight = lightGo.AddComponent<Light>();
            m_StageLight.type = LightType.Directional;
            m_StageLight.color = new Color(1f, 0.98f, 0.94f);
            m_StageLight.intensity = 1.3f;

            var fillLightGo = new GameObject("Preview_FillLight");
            fillLightGo.transform.SetParent(stageRoot.transform, false);
            fillLightGo.transform.localPosition = new Vector3(-1.5f, 1.5f, -1f);
            fillLightGo.transform.localRotation = Quaternion.Euler(30f, 60f, 0f);
            var fillLight = fillLightGo.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(0.7f, 0.8f, 0.95f);
            fillLight.intensity = 0.7f;

            // 5. Tạo Transform xoay model
            var rotatorGo = new GameObject("Model_Rotator");
            rotatorGo.transform.SetParent(stageRoot.transform, false);
            rotatorGo.transform.localPosition = Vector3.zero;
            m_ModelRotator = rotatorGo.transform;
        }

        public void ShowSkin(string skinId)
        {
            if (m_ModelRotator == null) Initialize();
            if (m_CurrentSkinId == skinId && m_CurrentModel != null) return;

            m_CurrentSkinId = skinId;
            if (m_CurrentModel != null)
            {
                Destroy(m_CurrentModel);
                m_CurrentModel = null;
            }

            bool isDefault = string.IsNullOrEmpty(skinId) || skinId == "default" || skinId == "default_dad" || skinId == "default_child";
            bool isChild = skinId == "default_child";
            if (!isDefault)
            {
                var db = SkinDatabase.Load();
                if (db == null || !db.TryGet(skinId, out var entry) || entry.Model == null)
                {
                    Debug.LogWarning($"[StorePreviewStage] Không tìm thấy model cho skin: {skinId}");
                    return;
                }
                isChild = string.Equals(entry.Role, "Child", StringComparison.OrdinalIgnoreCase);
            }

            var lobby = Lobby3DManager.Instance;
            var source = lobby == null ? null : (isChild ? lobby.Player2Preview : lobby.Player1Preview);
            if (source == null)
            {
                Debug.LogWarning("[StorePreviewStage] Lobby preview character is missing.");
                return;
            }

            // Build the clone under an inactive holder so none of its scripts run before it is cleaned up.
            var holder = new GameObject("Preview_Model");
            holder.SetActive(false);
            holder.transform.SetParent(m_ModelRotator, false);
            m_CurrentModel = holder;

            var clone = Instantiate(source, holder.transform);
            clone.SetActive(true);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = source.transform.lossyScale;

            // The lobby character may be wearing an equipped skin: strip it so "default" shows the
            // base outfit and other skins never stack on top of the equipped one.
            if (source.TryGetComponent<LobbyPreviewSkin>(out var sourceSkin) && sourceSkin.SpawnedSkin != null)
            {
                var copy = clone.transform.Find(RelativePath(sourceSkin.SpawnedSkin.transform, source.transform));
                if (copy != null) DestroyImmediate(copy.gameObject);
            }
            if (clone.TryGetComponent<LobbyPreviewSkin>(out var copiedSkin)) DestroyImmediate(copiedSkin);
            foreach (var renderer in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                renderer.forceRenderingOff = false;

            // Keep only the idle animation driver; gameplay/network scripts stay off.
            foreach (var comp in clone.GetComponentsInChildren<MonoBehaviour>(true))
                comp.enabled = comp is LobbyPreviewAnimator;
            foreach (var col in clone.GetComponentsInChildren<Collider>(true))
                col.enabled = false;
            var animator = clone.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            holder.SetActive(true);
            // Lobby idle (not a T-pose): the same clips as the characters standing in the lobby.
            if (clone.TryGetComponent<LobbyPreviewAnimator>(out var idle) && lobby.LobbyIdleClips != null)
                idle.Configure(lobby.LobbyIdleClips);

            if (!isDefault)
            {
                var skin = clone.AddComponent<LobbyPreviewSkin>();
                skin.Initialize(!isChild);
                skin.ApplySkin(skinId);
            }

            ResetRotation();
            // Skinned bounds are only right once the animation has posed the mesh: frame a few frames later.
            m_FramePendingFrames = 3;
        }

        private void LateUpdate()
        {
            if (m_FramePendingFrames <= 0 || m_CurrentModel == null) return;
            if (--m_FramePendingFrames > 0) return;
            FrameModel();
        }

        /// <summary>Moves the camera so the whole character (head to feet) fits in the portrait frame.</summary>
        private void FrameModel()
        {
            if (m_PreviewCamera == null) return;
            bool hasBounds = false;
            Bounds bounds = default;
            foreach (var renderer in m_CurrentModel.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled || renderer.forceRenderingOff || renderer is ParticleSystemRenderer) continue;
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            if (!hasBounds) return;

            var stage = m_PreviewCamera.transform.parent;
            Vector3 center = stage.InverseTransformPoint(bounds.center);
            float depth = Mathf.Max(bounds.size.x, bounds.size.z);
            float height = bounds.size.y * FramePadding;
            // Widest horizontal extent, so the model still fits while being rotated.
            float width = depth * FramePadding;
            float tanHalfFov = Mathf.Tan(m_PreviewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float distance = Mathf.Max(height * 0.5f / tanHalfFov, width * 0.5f / (tanHalfFov * Aspect)) + depth * 0.5f;

            m_PreviewCamera.transform.localPosition = new Vector3(center.x, center.y, center.z - distance);
            m_PreviewCamera.transform.localRotation = Quaternion.identity;
            m_PreviewCamera.farClipPlane = distance + 10f;
        }

        private static string RelativePath(Transform target, Transform root)
        {
            string path = target.name;
            for (var t = target.parent; t != null && t != root; t = t.parent) path = t.name + "/" + path;
            return path;
        }

        public void RotateModel(float deltaX)
        {
            if (m_ModelRotator != null)
            {
                m_ModelRotator.Rotate(0f, -deltaX * rotationSpeed, 0f, Space.World);
            }
        }

        public void ResetRotation()
        {
            if (m_ModelRotator != null)
            {
                // Camera đứng phía -Z nhìn về +Z: quay model 180° để mặt nhân vật hướng vào camera.
                m_ModelRotator.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            RotateModel(eventData.delta.x);
        }

        private void OnDestroy()
        {
            if (m_CurrentModel != null) Destroy(m_CurrentModel);
            if (m_RenderTexture != null)
            {
                m_RenderTexture.Release();
                Destroy(m_RenderTexture);
                m_RenderTexture = null;
            }
            if (m_PreviewCamera != null && m_PreviewCamera.transform.parent != null)
            {
                Destroy(m_PreviewCamera.transform.parent.gameObject);
            }
        }
    }
}
