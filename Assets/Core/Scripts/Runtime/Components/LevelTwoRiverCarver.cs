using System.Linq;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Dynamically carves the river bed and clears waterway foliage in memory when Level 2 loads.
    /// This avoids committing a 125MB duplicated TerrainData binary asset to Git,
    /// ensuring zero-cost git push and total isolation from other levels.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class LevelTwoRiverCarver : MonoBehaviour
    {
        public const float WaterSurfaceY = 0.5f;
        private const float ShoreBedY = 0f;   // Bed height at the river edge (unchanged shoreline).

        [Tooltip("Độ sâu lòng sông tính từ mặt nước (m).")]
        [SerializeField] private float riverDepth = 4f;

        [Tooltip("Độ rộng dải dốc từ mép sông xuống đáy sâu (m).")]
        [SerializeField] private float bankSlopeWidth = 4f;

        /// <summary>Half width of the river channel at world Z (wide marsh basin in the middle).</summary>
        public static float HalfWidthAt(float z) => z > 151f && z < 215f ? 25f : 13f;

        /// <summary>True when the world XZ point lies inside the carved river channel.</summary>
        public static bool InRiver(float x, float z) => z >= 23f && z <= 265f && Mathf.Abs(x - 100f) <= HalfWidthAt(z);

        private void Awake()
        {
            if (GetComponent<LevelTwoWaterHazard>() == null) gameObject.AddComponent<LevelTwoWaterHazard>();

            var ground = Terrain.activeTerrain;
            if (ground == null) ground = FindFirstObjectByType<Terrain>();
            if (ground == null || ground.terrainData == null) return;

            // Clone TerrainData in memory so the shared on-disk Demo.asset is never modified.
            var bed = Instantiate(ground.terrainData);
            bed.name = "LevelTwoRiverBed_RuntimeInstance";

            // The heightmap cannot go below the terrain origin. Lower the origin and grow the
            // height range so every existing world height stays exactly where it was.
            float deepBedY = WaterSurfaceY - Mathf.Max(riverDepth, WaterSurfaceY);
            float shift = Mathf.Max(0f, ground.transform.position.y - deepBedY);
            if (shift > 0f) ShiftTerrainDown(ground, bed, shift);

            ground.terrainData = bed;
            if (ground.TryGetComponent<TerrainCollider>(out var col))
            {
                col.terrainData = bed;
            }

            CarveChannel(ground, bed, deepBedY);

            // Tắt đổ bóng thừa cho các mặt nước transparent để giảm tải GPU trong màn chèo thuyền
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (r != null && (r.name == "Water" || r.name.StartsWith("Water ") || r.name.StartsWith("Water_")))
                {
                    if (r.name.StartsWith("Water_Lily")) continue;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            // Filter out trees inside the river channel
            bed.treeInstances = bed.treeInstances.Where(tree =>
            {
                var p = ground.transform.position + Vector3.Scale(tree.position, bed.size);
                return !InRiver(p.x, p.z);
            }).ToArray();
        }

        private static void ShiftTerrainDown(Terrain ground, TerrainData bed, float shift)
        {
            int res = bed.heightmapResolution;
            float oldY = bed.size.y;
            float newY = oldY + shift;

            var heights = bed.GetHeights(0, 0, res, res);
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                    heights[z, x] = (heights[z, x] * oldY + shift) / newY;

            bed.size = new Vector3(bed.size.x, newY, bed.size.z);
            bed.SetHeightsDelayLOD(0, 0, heights);
            bed.SyncHeightmap();

            var trees = bed.treeInstances;
            for (int i = 0; i < trees.Length; i++)
            {
                var p = trees[i].position;
                p.y = (p.y * oldY + shift) / newY;
                trees[i].position = p;
            }
            bed.treeInstances = trees;

            ground.transform.position -= new Vector3(0f, shift, 0f);
        }

        private void CarveChannel(Terrain ground, TerrainData bed, float deepBedY)
        {
            // Carve riverbed trench in the bounding box: wx in [75, 125], wz in [23, 265]
            Vector3 origin = ground.transform.position;
            int resolution = bed.heightmapResolution;
            float xMinNorm = (75f - origin.x) / bed.size.x;
            float xMaxNorm = (125f - origin.x) / bed.size.x;
            float zMinNorm = (23f - origin.z) / bed.size.z;
            float zMaxNorm = (265f - origin.z) / bed.size.z;

            int xBase = Mathf.Clamp(Mathf.FloorToInt(xMinNorm * (resolution - 1)), 0, resolution - 1);
            int zBase = Mathf.Clamp(Mathf.FloorToInt(zMinNorm * (resolution - 1)), 0, resolution - 1);
            int width = Mathf.Clamp(Mathf.CeilToInt((xMaxNorm - xMinNorm) * (resolution - 1)) + 1, 1, resolution - xBase);
            int height = Mathf.Clamp(Mathf.CeilToInt((zMaxNorm - zMinNorm) * (resolution - 1)) + 1, 1, resolution - zBase);

            float slope = Mathf.Max(0.01f, bankSlopeWidth);
            var subHeights = bed.GetHeights(xBase, zBase, width, height);
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    float wx = origin.x + (xBase + x) * bed.size.x / (resolution - 1);
                    float wz = origin.z + (zBase + z) * bed.size.z / (resolution - 1);
                    if (!InRiver(wx, wz)) continue;

                    // Keep the old shoreline at the edge, then slope down to the deep bed.
                    float inset = Mathf.Min(HalfWidthAt(wz) - Mathf.Abs(wx - 100f), Mathf.Min(wz - 23f, 265f - wz));
                    float t = Mathf.SmoothStep(0f, 1f, inset / slope);
                    float targetY = Mathf.Lerp(ShoreBedY, deepBedY, t);
                    float targetNorm = Mathf.Clamp01((targetY - origin.y) / bed.size.y);
                    subHeights[z, x] = Mathf.Min(subHeights[z, x], targetNorm);
                }
            }
            bed.SetHeights(xBase, zBase, subHeights);
        }
    }
}
