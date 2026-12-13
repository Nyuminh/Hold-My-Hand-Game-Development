using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Mô phỏng vật lý dây nối 2 cha con (Verlet) với độ giật mượt mà, chống xuyên tường/xuyên sàn tại mép vực.
    /// Hiển thị dạng dải lụa (mặc định) hoặc mắt xích sắt (legacy).
    /// </summary>
    internal sealed class HangingChain
    {
        const int Capacity = 56;
        int activeLinks = Capacity;
        const float Radius = 0.032f; // Thu nhỏ bán kính va chạm cho mắt xích 1/2
        readonly Vector3[] points = new Vector3[Capacity + 1];
        readonly Vector3[] previous = new Vector3[Capacity + 1];
        readonly Vector3[] surface = new Vector3[Capacity + 1];
        readonly Vector3[] normal = new Vector3[Capacity + 1];
        readonly Vector3[] groundCurve = new Vector3[Capacity + 1];
        readonly float[] groundDistances = new float[Capacity + 1];
        readonly Transform[] links = new Transform[Capacity];
        readonly GameObject root;
        readonly float pitch;
        readonly Vector3 meshOffset;
        float accumulator;
        int lastPivotIdx = -1;
        const float Dt = 1f / 60;
        public bool Visible => root.activeSelf;
        /// <summary>Number of simulated segments currently in use (shrinks while the tether is reeled in).</summary>
        public int ActiveSegments => activeLinks;

        // Silk ribbon mode: one flat, double-sided strip instead of iron link meshes.
        readonly bool ribbon;
        readonly float ribbonHalfWidth;
        readonly Mesh ribbonMesh;
        readonly Vector3[] ribbonVertices;
        readonly Vector3[] ribbonNormals;

        /// <summary>Soft silk ribbon tether (dải lụa) rendered as a procedural double-sided strip.</summary>
        public HangingChain(Transform parent, Material material, float width, float length)
        {
            ribbon = true;
            pitch = length / Capacity;
            ribbonHalfWidth = Mathf.Max(.005f, width * .5f);
            root = new GameObject("Silk Ribbon", typeof(MeshFilter), typeof(MeshRenderer));
            root.transform.SetParent(parent, false);

            int columns = Capacity + 1;
            // Front face uses vertices [0, 2*columns), back face the second half with flipped normals.
            ribbonVertices = new Vector3[columns * 4];
            ribbonNormals = new Vector3[columns * 4];
            var uv = new Vector2[columns * 4];
            var triangles = new int[Capacity * 12];
            int back = columns * 2;
            for (int i = 0; i < columns; i++)
            {
                float u = i / (float)Capacity * length / Mathf.Max(.01f, width * 4f);
                uv[i * 2] = uv[back + i * 2] = new Vector2(u, 0);
                uv[i * 2 + 1] = uv[back + i * 2 + 1] = new Vector2(u, 1);
            }
            for (int i = 0, t = 0; i < Capacity; i++)
            {
                int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
                triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
                triangles[t++] = back + a; triangles[t++] = back + b; triangles[t++] = back + c;
                triangles[t++] = back + b; triangles[t++] = back + d; triangles[t++] = back + c;
            }
            ribbonMesh = new Mesh { name = "Silk Ribbon" };
            ribbonMesh.MarkDynamic();
            ribbonMesh.vertices = ribbonVertices;
            ribbonMesh.normals = ribbonNormals;
            ribbonMesh.uv = uv;
            ribbonMesh.triangles = triangles;
            root.GetComponent<MeshFilter>().sharedMesh = ribbonMesh;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Hide();
        }

        public HangingChain(Transform parent, GameObject model, float length)
        {
            pitch = length / Capacity;
            root = new GameObject("Iron Chain");
            root.transform.SetParent(parent, false);
            var source = model.GetComponentsInChildren<MeshFilter>();
            var mesh = source[0].sharedMesh;
            var material = source[0].GetComponent<MeshRenderer>().sharedMaterial;

            float modelPitch = (source[0].transform.localPosition - source[1].transform.localPosition).magnitude;
            float scale = pitch / modelPitch;
            meshOffset = mesh.bounds.center * scale;

            for (int i = 0; i < Capacity; i++)
            {
                var link = new GameObject("Chain link " + (i + 1), typeof(MeshFilter), typeof(MeshRenderer));
                links[i] = link.transform;
                links[i].SetParent(root.transform, false);
                links[i].localScale = Vector3.one * scale;
                link.GetComponent<MeshFilter>().sharedMesh = mesh;
                link.GetComponent<MeshRenderer>().sharedMaterial = material;
            }
            Hide();
        }

        public void Hide() { root.SetActive(false); accumulator = 0; }

        public void Step(Vector3 a, Vector3 b, float elapsed, float length, Vector3? pivot, float? groundY)
        {
            int count = Mathf.Clamp(Mathf.CeilToInt(length / pitch), 2, Capacity);
            bool countChanged = count != activeLinks;
            if (!ribbon)
                for (int i = Mathf.Min(count, activeLinks); i < Mathf.Max(count, activeLinks); i++)
                    links[i].gameObject.SetActive(i < count);
            activeLinks = count;
            int pivotIdx = -1;
            Vector3 pivotPos = Vector3.zero;

            if (pivot.HasValue)
            {
                pivotPos = pivot.Value;
                float distA = Vector3.Distance(a, pivotPos);
                float distB = Vector3.Distance(pivotPos, b);
                float totalSpan = distA + distB;

                float ratio = distA / Mathf.Max(0.01f, totalSpan);
                // Phân bổ mắt xích cân bằng giữa sàn và đoạn rủ xuống, luôn giữ tối thiểu 4 mắt xích mỗi đoạn
                pivotIdx = Mathf.Clamp(Mathf.RoundToInt(ratio * activeLinks), 1, activeLinks - 1);
            }

            bool wasNoPivot = lastPivotIdx <= 0 && pivotIdx > 0;
            lastPivotIdx = pivotIdx;

            if (!Visible || countChanged || wasNoPivot || Vector3.Distance(a, points[0]) > length * 0.5f ||
                Vector3.Distance(b, points[activeLinks]) > length * 0.5f)
            {
                if (pivotIdx > 0)
                {
                    for (int i = 0; i <= pivotIdx; i++)
                    {
                        float t = i / (float)pivotIdx;
                        Vector3 pos = Vector3.Lerp(a, pivotPos, t);
                        pos.y = Mathf.Max(pos.y, pivotPos.y);
                        previous[i] = points[i] = pos;
                    }
                    for (int i = pivotIdx + 1; i <= activeLinks; i++)
                    {
                        float t = (i - pivotIdx) / (float)(activeLinks - pivotIdx);
                        previous[i] = points[i] = Vector3.Lerp(pivotPos, b, t);
                    }
                }
                else
                {
                    var side = Vector3.ProjectOnPlane(Vector3.down, (b - a).normalized).normalized;
                    if (side == Vector3.zero) side = Vector3.forward;
                    float bow = Mathf.Sqrt(Mathf.Max(0, length * length - (b - a).sqrMagnitude)) * 0.5f;
                    for (int i = 0; i <= activeLinks; i++)
                    {
                        float t = i / (float)activeLinks;
                        previous[i] = points[i] = Vector3.Lerp(a, b, t) + side * (bow * Mathf.Sin(Mathf.PI * t));
                    }
                }
                root.SetActive(true);
            }

            if (groundY.HasValue && TryLayOnFloor(a, b, groundY.Value + Radius, length))
            {
                accumulator = 0;
                Draw();
                return;
            }

            accumulator = Mathf.Min(accumulator + elapsed, 4 * Dt);
            while (accumulator >= Dt)
            {
                Simulate(a, b, pivotIdx, pivotPos);
                accumulator -= Dt;
            }

            points[0] = a;
            points[activeLinks] = b;
            if (pivotIdx > 0)
            {
                points[pivotIdx] = pivotPos;
                PinLengthsRange(0, pivotIdx, pivotPos, pitch);
                float distB = Vector3.Distance(pivotPos, b);
                int hangCount = activeLinks - pivotIdx;
                float hangPitch = Mathf.Max(pitch, distB / hangCount);
                PinLengthsRange(pivotIdx, activeLinks, b, hangPitch);
            }
            else
            {
                PinLengthsRange(0, activeLinks, b, pitch);
            }
            ResolveWallAndFloorCollisions(pivotIdx, pivotPos);
            Draw();
        }

        // On a level floor, lay out the slack directly. Extra chain rests to
        // one side once the hanging section reaches the floor.
        bool TryLayOnFloor(Vector3 a, Vector3 b, float floor, float length)
        {
            Vector3 horizontal = Vector3.ProjectOnPlane(b - a, Vector3.up);
            if (horizontal.sqrMagnitude < .06f) return false;
            Vector3 side = Vector3.Cross(horizontal.normalized, Vector3.up);
            float low = 0f, high = length;
            for (int pass = 0; pass < 10; pass++)
            {
                float sag = (low + high) * .5f;
                groundCurve[0] = a;
                groundDistances[0] = 0f;
                for (int i = 1; i <= activeLinks; i++)
                {
                    float t = i / (float)activeLinks;
                    Vector3 point = Vector3.Lerp(a, b, t);
                    point.y -= 4f * t * (1f - t) * sag;
                    if (point.y < floor)
                    {
                        point += side * (floor - point.y);
                        point.y = floor;
                    }
                    groundCurve[i] = point;
                    groundDistances[i] = groundDistances[i - 1] + Vector3.Distance(point, groundCurve[i - 1]);
                }
                if (groundDistances[activeLinks] > length) high = sag;
                else low = sag;
            }

            // Use the collision solver across gaps, steps and walls.
            for (int i = 4; i < activeLinks; i += 4)
            {
                Vector3 probe = groundCurve[i];
                probe.y = floor + .22f;
                if (!Physics.Raycast(probe, Vector3.down, out var hit, .34f,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                    hit.collider is CharacterController || Mathf.Abs(hit.point.y + Radius - floor) > .08f ||
                    (Physics.Linecast(groundCurve[i - 4], groundCurve[i], out var obstacle, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore) && obstacle.collider is not CharacterController)) return false;
            }
            int segment = 1;
            for (int i = 0; i <= activeLinks; i++)
            {
                float distance = groundDistances[activeLinks] * i / activeLinks;
                while (segment < activeLinks && groundDistances[segment] < distance) segment++;
                float t = Mathf.InverseLerp(groundDistances[segment - 1], groundDistances[segment], distance);
                points[i] = previous[i] = Vector3.Lerp(groundCurve[segment - 1], groundCurve[segment], t);
            }
            return true;
        }

        void Simulate(Vector3 a, Vector3 b, int pivotIdx, Vector3 pivotPos)
        {
            points[0] = a;
            points[activeLinks] = b;
            if (pivotIdx > 0)
            {
                points[pivotIdx] = pivotPos;
            }

            for (int i = 1; i < activeLinks; i++)
            {
                if (i == pivotIdx) continue;

                var p = points[i];
                // Damping 0.90f giúp triệt tiêu rung giật, chống quăng quật mạnh khi nhân vật di chuyển
                var delta = (p - previous[i]) * 0.90f + Physics.gravity * (Dt * Dt);
                previous[i] = p;
                points[i] += delta;
                normal[i] = Vector3.zero;

                // Nếu là mắt xích trên sàn (nằm trước mép vực): giữ cao độ tối thiểu ngang sàn
                if (pivotIdx > 0 && i < pivotIdx)
                {
                    if (points[i].y < pivotPos.y)
                    {
                        points[i].y = pivotPos.y;
                        previous[i].y = pivotPos.y;
                    }
                }

                // Quét va chạm địa hình / sàn / tường
                if (Physics.SphereCast(p, Radius, delta.normalized, out var hit, delta.magnitude + 0.02f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.collider is not CharacterController)
                {
                    normal[i] = hit.normal;
                    surface[i] = hit.point + hit.normal * Radius;
                }
                else if (Physics.Raycast(points[i] + Vector3.up * 1.0f, Vector3.down, out hit, 1.0f + Radius + 0.1f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.collider is not CharacterController)
                {
                    if (points[i].y <= hit.point.y + Radius + 0.05f)
                    {
                        normal[i] = hit.normal;
                        surface[i] = hit.point + hit.normal * Radius;
                    }
                }
            }

            for (int pass = 0; pass < 12; pass++)
            {
                for (int k = 0; k < activeLinks; k++)
                {
                    int i = (pass & 1) == 0 ? k : activeLinks - 1 - k;
                    var span = points[i + 1] - points[i];
                    float d = span.magnitude;
                    if (d < 0.00001f) continue;
                    var correction = span * ((d - pitch) / d);

                    bool p0Pinned = (i == 0 || i == pivotIdx);
                    bool p1Pinned = (i + 1 == activeLinks || i + 1 == pivotIdx);

                    if (p0Pinned && p1Pinned) continue;
                    if (p0Pinned) points[i + 1] -= correction;
                    else if (p1Pinned) points[i] += correction;
                    else { points[i] += correction * 0.5f; points[i + 1] -= correction * 0.5f; }
                }

                for (int i = 1; i < activeLinks; i++)
                {
                    if (i == pivotIdx) continue;

                    // Giữ mắt xích trên sàn không chìm xuống dưới sàn
                    if (pivotIdx > 0 && i < pivotIdx && points[i].y < pivotPos.y)
                    {
                        points[i].y = pivotPos.y;
                    }

                    if (normal[i] != Vector3.zero)
                    {
                        float penetration = Vector3.Dot(surface[i] - points[i], normal[i]);
                        if (penetration > 0)
                        {
                            points[i] += normal[i] * penetration;
                            var vel = points[i] - previous[i];
                            vel = Vector3.ProjectOnPlane(vel, normal[i]) * 0.4f;
                            previous[i] = points[i] - vel;
                        }
                    }
                }
            }

            if (pivotIdx > 0)
            {
                PinLengthsRange(0, pivotIdx, pivotPos, pitch);
                float distB = Vector3.Distance(pivotPos, b);
                int hangCount = activeLinks - pivotIdx;
                float hangPitch = Mathf.Max(pitch, distB / hangCount);
                PinLengthsRange(pivotIdx, activeLinks, b, hangPitch);
            }
            else
            {
                PinLengthsRange(0, activeLinks, b, pitch);
            }
        }

        void PinLengthsRange(int startIdx, int endIdx, Vector3 end, float segPitch)
        {
            for (int i = startIdx + 1; i < endIdx; i++)
            {
                var origin = points[i - 1];
                var direction = (points[i] - origin).normalized;
                if (direction == Vector3.zero) direction = Vector3.down;
                var target = origin + direction * segPitch;
                float remaining = (endIdx - i) * segPitch;
                if (i == endIdx - 1 || (end - target).sqrMagnitude > remaining * remaining)
                {
                    var axis = end - origin;
                    float d = axis.magnitude;
                    if (d > 0.00001f)
                    {
                        axis /= d;
                        float along = Mathf.Clamp((d * d + segPitch * segPitch - remaining * remaining) / (2 * d), -segPitch, segPitch);
                        var side = Vector3.ProjectOnPlane(direction, axis);
                        if (side.sqrMagnitude < 0.000001f)
                            side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right);
                        target = origin + axis * along + side.normalized * Mathf.Sqrt(Mathf.Max(0, segPitch * segPitch - along * along));
                    }
                }
                points[i] = target;
            }
        }

        /// <summary>
        /// Xử lý va chạm sàn và góc tường:
        /// Giữ mắt xích nằm phẳng tự nhiên trên mặt sàn, triệt tiêu nảy giật và chống xuyên tường.
        /// </summary>
        void ResolveWallAndFloorCollisions(int pivotIdx = -1, Vector3 pivotPos = default)
        {
            for (int i = 1; i < activeLinks; i++)
            {
                // Nếu là mắt xích trên sàn trước mép vực: Đảm bảo 100% nằm trên mặt sàn
                if (pivotIdx > 0 && i <= pivotIdx)
                {
                    if (points[i].y < pivotPos.y)
                    {
                        points[i].y = pivotPos.y;
                        previous[i].y = pivotPos.y;
                        previous[i].x = Mathf.Lerp(previous[i].x, points[i].x, 0.4f);
                        previous[i].z = Mathf.Lerp(previous[i].z, points[i].z, 0.4f);
                    }
                }

                // 1. Kiểm tra va chạm sàn: Nâng mắt xích nổi trên mặt sàn và triệt tiêu vận tốc nảy dọc
                if (Physics.Raycast(points[i] + Vector3.up * 1.5f, Vector3.down, out var floorHit, 2.5f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && floorHit.collider is not CharacterController)
                {
                    float minHeight = floorHit.point.y + Radius;
                    if (points[i].y < minHeight)
                    {
                        points[i].y = minHeight;
                        previous[i].y = minHeight; // Triệt tiêu nảy phương dọc -> nằm yên trên sàn, không rung giật
                        // Ma sát sàn triệt tiêu rung giật
                        previous[i].x = Mathf.Lerp(previous[i].x, points[i].x, 0.4f);
                        previous[i].z = Mathf.Lerp(previous[i].z, points[i].z, 0.4f);
                    }
                }

                // 2. Chống xuyên qua mép tường/gờ đá giữa 2 mắt xích liền kề
                Vector3 seg = points[i] - points[i - 1];
                float segLen = seg.magnitude;
                if (segLen > 0.001f)
                {
                    if (Physics.Raycast(points[i - 1], seg.normalized, out var wallHit, segLen,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && wallHit.collider is not CharacterController)
                    {
                        points[i] = wallHit.point + wallHit.normal * Radius;
                        previous[i] = points[i];
                    }
                }
            }
        }

        void Draw()
        {
            if (ribbon) { DrawRibbon(); return; }
            var forward = Vector3.forward;
            for (int i = 0; i < activeLinks; i++)
            {
                var up = (points[i + 1] - points[i]).normalized;
                forward = Vector3.ProjectOnPlane(forward, up);
                if (forward.sqrMagnitude < 0.0001f)
                    forward = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right);
                forward.Normalize();
                var pose = Quaternion.LookRotation(forward, up);
                if ((i & 1) != 0) pose *= Quaternion.AngleAxis(90, Vector3.up);
                links[i].SetPositionAndRotation((points[i] + points[i + 1]) * 0.5f - pose * meshOffset, pose);
            }
        }

        void DrawRibbon()
        {
            var space = root.transform;
            int back = (Capacity + 1) * 2;
            float time = Time.time;
            // Keep the strip's width roughly horizontal (it lies flat on floors), then add a soft flutter twist.
            Vector3 side = Vector3.right;
            for (int i = 0; i <= Capacity; i++)
            {
                int p = Mathf.Min(i, activeLinks);
                Vector3 tangent = p < activeLinks ? points[p + 1] - points[p] : points[p] - points[Mathf.Max(0, p - 1)];
                if (tangent.sqrMagnitude < 1e-8f) tangent = Vector3.forward;
                tangent.Normalize();

                Vector3 flat = Vector3.Cross(Vector3.up, tangent);
                if (flat.sqrMagnitude > 1e-4f)
                {
                    flat.Normalize();
                    // Avoid sudden 180° flips between neighbouring columns.
                    if (i > 0 && Vector3.Dot(flat, side) < 0f) flat = -flat;
                    side = flat;
                }
                else side = Vector3.ProjectOnPlane(side, tangent).normalized;

                float along = activeLinks > 0 ? p / (float)activeLinks : 0f;
                float twist = Mathf.Sin(along * Mathf.PI * 3f + time * 1.6f) * 28f * Mathf.Sin(along * Mathf.PI);
                Vector3 w = Quaternion.AngleAxis(twist, tangent) * side;
                // Matches the front-face winding (a, c, b) used in the constructor.
                Vector3 n = Vector3.Cross(tangent, w).normalized;

                Vector3 centre = space.InverseTransformPoint(points[p]);
                Vector3 offset = space.InverseTransformVector(w * ribbonHalfWidth);
                Vector3 localNormal = space.InverseTransformDirection(n);
                ribbonVertices[i * 2] = ribbonVertices[back + i * 2] = centre - offset;
                ribbonVertices[i * 2 + 1] = ribbonVertices[back + i * 2 + 1] = centre + offset;
                ribbonNormals[i * 2] = ribbonNormals[i * 2 + 1] = localNormal;
                ribbonNormals[back + i * 2] = ribbonNormals[back + i * 2 + 1] = -localNormal;
            }
            ribbonMesh.vertices = ribbonVertices;
            ribbonMesh.normals = ribbonNormals;
            ribbonMesh.RecalculateBounds();
        }
    }
}
