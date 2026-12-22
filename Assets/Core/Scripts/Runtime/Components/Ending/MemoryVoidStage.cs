using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>Local-only black void, star field, memory screens, and cinematic camera.</summary>
    public sealed class MemoryVoidStage : MonoBehaviour
    {
        static readonly string[] Captions =
        {
            "Ngày con chào đời, bàn tay bé xíu đã nắm lấy ngón tay Ba.",
            "Từ những bước chân đầu tiên, Ba luôn dang tay chờ con phía trước.",
            "Một ngày mưa cũng hóa thành cuộc phiêu lưu khi hai cha con ở bên nhau.",
            "Ngày đầu đến trường, con can đảm bước vào vì biết Ba vẫn ở ngay sau lưng.",
            "Rồi Ba buông tay khỏi chiếc xe, để con tự tin đi bằng chính đôi chân mình.",
            "Gian bếp nhỏ từng đầy bột mì, bánh cháy và tiếng cười của hai cha con.",
            "Dưới bầu trời đầy sao, Ba lắng nghe mọi ước mơ của con.",
            "Những đêm con ốm, bàn tay Ba vẫn ở đó cho đến khi con ngủ yên.",
            "Có những lúc chẳng hiểu nhau, nhưng hai cha con luôn chọn ngồi lại và nắm tay.",
            "Và khi cánh cửa kỳ diệu lại mở ra, hai cha con vẫn chọn nắm tay bước tiếp."
        };

        Camera endingCamera;
        readonly List<MemoryScreenNode> screens = new();
        Vector3 cameraVelocity;
        Material particleMaterial;

        public int MemoryCount => screens.Count;

        public static MemoryVoidStage Create()
        {
            var root = new GameObject("Memory Void Stage"); root.transform.position = new Vector3(0, -500, 0);
            var stage = root.AddComponent<MemoryVoidStage>(); stage.Build(); root.SetActive(false); return stage;
        }

        void Build()
        {
            var cameraObject = new GameObject("Ending Camera"); cameraObject.transform.SetParent(transform, false);
            cameraObject.transform.localPosition = Vector3.zero;
            endingCamera = cameraObject.AddComponent<Camera>(); endingCamera.depth = 50;
            endingCamera.clearFlags = CameraClearFlags.SolidColor; endingCamera.backgroundColor = new Color(.008f, .012f, .03f);
            endingCamera.fieldOfView = 52; endingCamera.enabled = false;
            BuildStars();

            var memories = LoadMemories();
            if (memories.Length == 0) memories = new[] { Texture2D.blackTexture };
            int count = Mathf.Min(memories.Length, 10);
            for (int i = 0; i < count; i++)
            {
                bool hero = i == count - 1;
                var screen = MemoryScreenNode.Create(transform, "Memory Screen " + (i + 1), memories[i], hero);
                float side = i % 2 == 0 ? -1 : 1;
                float row = i * 4.8f + 9f;
                screen.transform.localPosition = new Vector3(side * (hero ? 0 : 4.2f + (i % 3) * .45f), Mathf.Sin(i * 1.7f) * 1.25f, row);
                Vector3 look = transform.position + new Vector3(0, 0, row - 5f) - screen.transform.position;
                screen.transform.rotation = Quaternion.LookRotation(-look.normalized, Vector3.up);
                screen.CaptureBasePose(); screens.Add(screen);
            }
        }

        public void Reveal()
        {
            gameObject.SetActive(true); endingCamera.enabled = true;
            endingCamera.transform.localPosition = new Vector3(0, .25f, 0);
            endingCamera.transform.localRotation = Quaternion.identity;
            foreach (var screen in screens) screen.SetImmediate(0);
        }

        public IEnumerator Play(EndingTransitionOverlay overlay, System.Func<bool> skipRequested)
        {
            for (int i = 0; i < screens.Count; i++)
            {
                if (skipRequested()) yield break;
                var active = screens[i]; active.FadeTo(1);
                if (i > 0) screens[i - 1].FadeTo(.28f);
                overlay.SetSubtitle(Captions[Mathf.Min(i, Captions.Length - 1)], 1);
                float elapsed = 0;
                while (elapsed < 3.5f)
                {
                    if (skipRequested()) yield break;
                    elapsed += Time.unscaledDeltaTime;
                    Vector3 target = active.transform.position - active.transform.forward * 6.2f;
                    endingCamera.transform.position = Vector3.SmoothDamp(endingCamera.transform.position, target, ref cameraVelocity, .75f, 20, Time.unscaledDeltaTime);
                    Quaternion look = Quaternion.LookRotation(active.transform.position - endingCamera.transform.position, Vector3.up);
                    endingCamera.transform.rotation = Quaternion.Slerp(endingCamera.transform.rotation, look, Time.unscaledDeltaTime * 2.3f);
                    yield return null;
                }
            }
            overlay.SetSubtitle(string.Empty, 0);
        }

        public void ResetPresentation()
        {
            foreach (var screen in screens) screen.SetImmediate(0);
            cameraVelocity = Vector3.zero;
            endingCamera.transform.localPosition = new Vector3(0, .25f, 0);
            endingCamera.transform.localRotation = Quaternion.identity;
        }

        static Texture2D[] LoadMemories()
        {
            var preferred = Resources.LoadAll<Texture2D>("EndingMemories");
            if (preferred.Length > 0) return NaturalOrder(preferred);
            return new[] { "CutScene 1", "CutScene 2", "CutScene3" }
                .SelectMany(folder => NaturalOrder(Resources.LoadAll<Texture2D>(folder))).ToArray();
        }

        static Texture2D[] NaturalOrder(IEnumerable<Texture2D> textures) => textures
            .OrderBy(t => Number(t.name)).ThenBy(t => t.name, System.StringComparer.OrdinalIgnoreCase).ToArray();

        static int Number(string name)
        {
            var match = Regex.Match(name, @"\d+");
            return match.Success && int.TryParse(match.Value, out int value) ? value : int.MaxValue;
        }

        void BuildStars()
        {
            var stars = new GameObject("Starfield", typeof(ParticleSystem)); stars.transform.SetParent(transform, false);
            var particles = stars.GetComponent<ParticleSystem>();
            var main = particles.main; main.loop = true; main.prewarm = true; main.maxParticles = 400;
            main.startLifetime = 90; main.startSpeed = new ParticleSystem.MinMaxCurve(.01f, .055f);
            main.startSize = new ParticleSystem.MinMaxCurve(.04f, .14f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(.65f, .8f, 1), new Color(1, .86f, .65f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var emission = particles.emission; emission.rateOverTime = 12;
            var shape = particles.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 45; shape.radiusThickness = 1;
            var renderer = stars.GetComponent<ParticleSystemRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            if (shader != null) { particleMaterial = new Material(shader) { name = "Ending Stars (Runtime)" }; renderer.material = particleMaterial; }
            particles.Play();
        }

        void OnDestroy()
        {
            if (particleMaterial != null) Destroy(particleMaterial);
        }
    }
}
