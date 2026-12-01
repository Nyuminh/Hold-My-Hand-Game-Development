using UnityEngine;
using UnityEngine.Video;

namespace Blocks.Gameplay.Core
{
    /// <summary>A floating 16:9 memory screen with an emissive four-piece frame.</summary>
    public sealed class MemoryScreenNode : MonoBehaviour
    {
        Material imageMaterial, frameMaterial;
        Transform content;
        VideoPlayer videoPlayer;
        RenderTexture videoTexture;
        Vector3 basePosition, baseScale;
        float alpha, targetAlpha, phase;

        public static MemoryScreenNode Create(Transform parent, string name, Texture2D texture, bool hero)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var node = go.AddComponent<MemoryScreenNode>();
            node.Build(texture, hero ? new Vector2(4.6f, 2.6f) : new Vector2(3.2f, 1.8f));
            return node;
        }

        void Build(Texture texture, Vector2 size)
        {
            content = new GameObject("Screen Content").transform; content.SetParent(transform, false);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Memory Image"; quad.transform.SetParent(content, false);
            quad.transform.localScale = new Vector3(size.x, size.y, 1);
            Destroy(quad.GetComponent<Collider>());
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            imageMaterial = new Material(shader) { name = "Memory Image (Runtime)" };
            if (imageMaterial.HasProperty("_BaseMap")) imageMaterial.SetTexture("_BaseMap", texture);
            if (imageMaterial.HasProperty("_MainTex")) imageMaterial.SetTexture("_MainTex", texture);
            SetTransparent(imageMaterial);
            quad.GetComponent<MeshRenderer>().material = imageMaterial;

            frameMaterial = new Material(shader) { name = "Memory Frame (Runtime)" };
            Color glow = new Color(2.2f, 2.5f, 3f, 1);
            if (frameMaterial.HasProperty("_BaseColor")) frameMaterial.SetColor("_BaseColor", glow);
            if (frameMaterial.HasProperty("_Color")) frameMaterial.SetColor("_Color", glow);
            SetTransparent(frameMaterial);
            const float border = .035f;
            Frame("Top", new Vector3(0, size.y * .5f + border, -.015f), new Vector3(size.x + border * 2, border, border));
            Frame("Bottom", new Vector3(0, -size.y * .5f - border, -.015f), new Vector3(size.x + border * 2, border, border));
            Frame("Left", new Vector3(-size.x * .5f - border, 0, -.015f), new Vector3(border, size.y, border));
            Frame("Right", new Vector3(size.x * .5f + border, 0, -.015f), new Vector3(border, size.y, border));
            baseScale = Vector3.one; phase = Random.value * 10f; SetImmediate(0);
        }

        void Frame(string label, Vector3 position, Vector3 scale)
        {
            var frame = GameObject.CreatePrimitive(PrimitiveType.Cube); frame.name = label + " Frame";
            frame.transform.SetParent(content, false); frame.transform.localPosition = position; frame.transform.localScale = scale;
            Destroy(frame.GetComponent<Collider>()); frame.GetComponent<MeshRenderer>().material = frameMaterial;
        }

        public void SetTexture(Texture texture)
        {
            if (imageMaterial.HasProperty("_BaseMap")) imageMaterial.SetTexture("_BaseMap", texture);
            if (imageMaterial.HasProperty("_MainTex")) imageMaterial.SetTexture("_MainTex", texture);
        }

        public void SetVideo(VideoClip clip)
        {
            if (clip == null) return;
            videoTexture = new RenderTexture(1280, 720, 0) { name = name + " Video" }; videoTexture.Create();
            videoPlayer = gameObject.AddComponent<VideoPlayer>(); videoPlayer.playOnAwake = false;
            videoPlayer.isLooping = true; videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
            videoPlayer.renderMode = VideoRenderMode.RenderTexture; videoPlayer.targetTexture = videoTexture;
            videoPlayer.clip = clip; SetTexture(videoTexture); videoPlayer.Play();
        }

        public void CaptureBasePose()
        {
            basePosition = transform.localPosition; baseScale = transform.localScale;
        }

        public void FadeTo(float value) => targetAlpha = Mathf.Clamp01(value);
        public void SetImmediate(float value) { alpha = targetAlpha = Mathf.Clamp01(value); ApplyAlpha(); }

        void Update()
        {
            alpha = Mathf.MoveTowards(alpha, targetAlpha, Time.unscaledDeltaTime * 1.15f);
            ApplyAlpha();
            transform.localPosition = basePosition + Vector3.up * (Mathf.Sin(Time.unscaledTime * .55f + phase) * .08f);
            float reveal = Mathf.Lerp(.9f, 1f, alpha);
            transform.localScale = baseScale * reveal;
        }

        void ApplyAlpha()
        {
            SetMaterialAlpha(imageMaterial, alpha);
            SetMaterialAlpha(frameMaterial, Mathf.Clamp01(alpha * 1.8f));
        }

        static void SetMaterialAlpha(Material material, float value)
        {
            if (material == null) return;
            string property = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
            if (!material.HasProperty(property)) return;
            Color color = material.GetColor(property); color.a = value; material.SetColor(property, color);
        }

        static void SetTransparent(Material material)
        {
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1);
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0); material.renderQueue = 3000;
        }

        void OnDestroy()
        {
            if (videoPlayer != null) videoPlayer.Stop();
            if (videoTexture != null) { videoTexture.Release(); Destroy(videoTexture); }
            if (imageMaterial != null) Destroy(imageMaterial);
            if (frameMaterial != null) Destroy(frameMaterial);
        }
    }
}
