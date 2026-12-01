using UnityEditor;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Story images under Assets/Resources/CutScene* are full-screen 16:9 art. Unity's default import rescales
    /// non-power-of-two textures to the nearest power of two (1376×768 → 1024×1024), which squashes them.
    /// Keep the original size, skip mipmaps and use high-quality compression for every image dropped in there.
    /// </summary>
    public sealed class CutsceneTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            var path = assetPath.Replace('\\', '/');
            if (!path.StartsWith("Assets/Resources/CutScene", System.StringComparison.OrdinalIgnoreCase)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
