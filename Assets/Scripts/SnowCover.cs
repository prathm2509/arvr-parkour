using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

// The deep snow along the course (29 Dec 2026). Before, the snow was only a pale colour painted on the ground.
// This lays a grid (one point every 0.4 m) over the ground within 13 m of the course and stores how deep the snow is at
// each point: about 15 cm on the road, 40 cm beside it, with higher drifts further out, so the banks also show where
// the road goes. The shader (Resources/Thaw/ThawDeepSnow) raises the grid by that depth and lowers it again where you
// plough and melt, using Thaw's melt map.
// It is only something to look at: it has no collider, and you still move on the ground underneath.
// Snow stays off the rivers, launch pads, stations and the start, and tapers to nothing at edges and drops.
// Thaw adds this component and calls Build once the course is ready.
public class SnowCover : MonoBehaviour
{
    [Tooltip("Snow depth on the road (m). About ankle deep.")]
    public float roadDepth = 0.15f;
    [Tooltip("Snow depth beside the road (m).")]
    public float bankDepth = 0.4f;
    [Tooltip("Extra height of the drifts further from the road (m).")]
    public float driftHeight = 0.6f;

    const float Cell = 0.4f;    // distance between grid points (m)
    const float Reach = 13f;    // how far from the course the deep snow goes (m)
    const int ChunkCells = 60;  // one mesh covers 24 x 24 m, so what's behind you isn't drawn
    const float MaxStep = 0.45f; // a bigger height difference between neighbours is a wall or a drop: no snow across it

    // The course's path with the ground height at each point, from Builds/course_layout.csv (Parkour > Dump Course Layout).
    static readonly Vector3[] Path =
    {
        new(0f, -0.2f, -6f), new(0f, -0.2f, 0f), new(-0.6f, -0.2f, 15.5f), new(-0.6f, -0.2f, 41.4f), new(3f, -0.2f, 52.1f),
        new(15.3f, -0.2f, 56.1f), new(27.6f, -0.2f, 62.5f), new(29f, -0.2f, 74.75f), new(24.8f, -0.2f, 82.8f),
        new(15.4f, -0.2f, 85.95f), new(3.1f, -0.2f, 90f), new(-0.7f, -0.2f, 100.1f), new(5.1f, -0.2f, 113.8f),
        new(23.6f, -0.2f, 117.9f), new(29.3f, -0.2f, 129.9f), new(27f, -0.2f, 140.9f), new(13.5f, -0.2f, 145.8f),
        new(-0.5f, -0.2f, 160.2f), new(13.15f, -0.2f, 176f), new(17.15f, -0.2f, 176f), new(33.15f, -0.2f, 172.65f),
        new(43.15f, -0.2f, 177f), new(57.15f, -0.2f, 179.2f), new(73f, -0.2f, 175.9f), new(83f, -0.2f, 174.2f),
        new(87f, -0.2f, 170.9f), new(92.5f, 0.3f, 158.4f), new(92.5f, 3.19f, 143.96f), new(86.26f, 4.51f, 137.35f),
        new(86.2f, 7.28f, 123.5f), new(92.6f, 8.54f, 117.2f), new(92.6f, 9.34f, 113.2f), new(89.7f, 11.8f, 92.4f),
        new(89.41f, 11.8f, 86.4f), new(89.47f, 10.58f, 64.8f), new(89.43f, 1.78f, 20.8f), new(68f, -0.2f, -3f),
        new(53.4f, -0.2f, -3.9f), new(25.4f, -0.2f, -3.9f), new(9.1f, -0.2f, -4f), new(-8f, -0.2f, -4f)
    };

    public int Triangles { get; private set; }
    public int Chunks { get; private set; }

    // the grid
    int nx, nz;
    Vector2 origin;
    float[] ground, depth;      // height of the ground and depth of the snow at each point (depth < 0: no point here)
    byte[] offRoad;             // 0 on a road, 1 elsewhere

    // The ground height to expect at a place near the course, from the path above (exact at its points, straight between).
    public static float PathHeight(float x, float z)
    {
        float best = float.MaxValue, y = Path[0].y;
        var p = new Vector2(x, z);
        for (int k = 0; k + 1 < Path.Length; k++)
        {
            Vector2 a = new(Path[k].x, Path[k].z), ab = new Vector2(Path[k + 1].x, Path[k + 1].z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude)), d = (p - a - ab * t).sqrMagnitude;
            if (d < best) { best = d; y = Mathf.Lerp(Path[k].y, Path[k + 1].y, t); }
        }
        return y;
    }

    // How deep the untouched snow is at this place (m), 0 where there is none.
    public float DepthAt(Vector3 p)
    {
        if (depth == null) return 0f;
        int x = Mathf.RoundToInt((p.x - origin.x) / Cell), z = Mathf.RoundToInt((p.z - origin.y) / Cell);
        if (x < 0 || z < 0 || x >= nx || z >= nz) return 0f;
        int i = z * nx + x;
        return depth[i] <= 0f || Mathf.Abs(ground[i] - p.y) > 1f ? 0f : depth[i];
    }

    // keepClear: places without snow (x, height, z, and w = radius in m).
    public void Build(Shader shader, Transform rig, River river, List<Vector4> keepClear, Func<Transform, bool> isRoad)
    {
        float began = Time.realtimeSinceStartup;
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        foreach (Vector3 p in Path)
        {
            lo = Vector2.Min(lo, new Vector2(p.x, p.z));
            hi = Vector2.Max(hi, new Vector2(p.x, p.z));
        }
        origin = lo - Vector2.one * (Reach + 1f);
        nx = Mathf.CeilToInt((hi.x - lo.x + 2f * (Reach + 1f)) / Cell) + 1;
        nz = Mathf.CeilToInt((hi.y - lo.y + 2f * (Reach + 1f)) / Cell) + 1;
        int total = nx * nz;
        ground = new float[total];
        depth = new float[total];
        offRoad = new byte[total];
        var fromPath = new float[total];
        for (int i = 0; i < total; i++) { depth[i] = -1f; fromPath[i] = float.MaxValue; }

        // 1. The points near the path, and the ground height to expect there.
        for (int k = 0; k + 1 < Path.Length; k++) MarkSegment(Path[k], Path[k + 1], fromPath);
        var points = new List<int>();
        for (int i = 0; i < total; i++) if (fromPath[i] <= Reach) points.Add(i);

        // 2. Look for the ground under all of them at once (from 3 m above, so roofs and tree tops don't count).
        FindGround(points, rig, isRoad);

        // 3. How deep the snow is.
        foreach (int i in points)
            if (depth[i] >= 0f) depth[i] = SnowDepth(Position(i), fromPath[i], offRoad[i] == 1, river, keepClear);
        CoverKerbs(points);
        TaperAtEdges(points, fromPath);
        Smooth(points);

        // 4. Meshes.
        var mat = new Material(shader) { name = "DeepSnow" };
        var root = new GameObject("DeepSnow").transform;
        for (int cz = 0; cz < nz - 1; cz += ChunkCells)
            for (int cx = 0; cx < nx - 1; cx += ChunkCells) MakeChunk(cx, cz, mat, root);
        Debug.Log($"SnowCover: {points.Count} points, {Triangles} triangles in {Chunks} pieces, " +
                  $"{(Time.realtimeSinceStartup - began) * 1000f:0} ms");
    }

    Vector3 Position(int i) => new(origin.x + i % nx * Cell, ground[i], origin.y + i / nx * Cell);

    void MarkSegment(Vector3 a, Vector3 b, float[] fromPath)
    {
        int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - Reach - origin.x) / Cell));
        int x1 = Mathf.Min(nx - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + Reach - origin.x) / Cell));
        int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, b.z) - Reach - origin.y) / Cell));
        int z1 = Mathf.Min(nz - 1, Mathf.CeilToInt((Mathf.Max(a.z, b.z) + Reach - origin.y) / Cell));
        Vector2 from = new(a.x, a.z), line = new(b.x - a.x, b.z - a.z);
        float len2 = Mathf.Max(1e-4f, line.sqrMagnitude);
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                Vector2 p = new(origin.x + x * Cell, origin.y + z * Cell);
                float t = Mathf.Clamp01(Vector2.Dot(p - from, line) / len2);
                float d = (p - from - line * t).magnitude;
                int i = z * nx + x;
                if (d >= fromPath[i]) continue;
                fromPath[i] = d;
                ground[i] = Mathf.Lerp(a.y, b.y, t);
            }
    }

    void FindGround(List<int> points, Transform rig, Func<Transform, bool> isRoad)
    {
        var rays = new NativeArray<RaycastCommand>(points.Count, Allocator.TempJob);
        var hits = new NativeArray<RaycastHit>(points.Count, Allocator.TempJob);
        var ask = new QueryParameters(~0, false, QueryTriggerInteraction.Ignore, false);
        for (int k = 0; k < points.Count; k++)
            rays[k] = new RaycastCommand(Position(points[k]) + Vector3.up * 3f, Vector3.down, ask, 6f);
        RaycastCommand.ScheduleBatch(rays, hits, 256, 1).Complete();

        var roads = new Dictionary<Collider, bool>();
        for (int k = 0; k < points.Count; k++)
        {
            int i = points[k];
            Collider c = hits[k].collider;
            if (c == null) continue;                              // a drop beside the bridge: no snow
            if (c.transform.IsChildOf(rig)) { depth[i] = 0f; offRoad[i] = 0; continue; } // you, standing at the start
            if (hits[k].normal.y < 0.6f) continue;                // a wall or a steep side
            ground[i] = hits[k].point.y;
            depth[i] = 0f;
            if (!roads.TryGetValue(c, out bool road)) roads[c] = road = isRoad(c.transform);
            offRoad[i] = (byte)(road ? 0 : 1);
        }
        rays.Dispose();
        hits.Dispose();
    }

    float SnowDepth(Vector3 p, float fromPath, bool off, River river, List<Vector4> keepClear)
    {
        // Rolling drifts: two sizes of soft noise.
        float soft = Mathf.PerlinNoise(p.x * 0.16f + 31.7f, p.z * 0.16f + 12.3f);
        float fine = Mathf.PerlinNoise(p.x * 0.55f + 7.1f, p.z * 0.55f + 44.9f);
        float d = roadDepth * (0.8f + 0.25f * soft + 0.15f * fine);
        // Banks along both sides. On road pieces they start further out (the course counts pavements and side streets as
        // road, so going by the ground alone left the whole street flat).
        float side = Mathf.SmoothStep(0f, 1f, off ? Mathf.InverseLerp(2.5f, 6f, fromPath) : Mathf.InverseLerp(3.6f, 6.4f, fromPath));
        d = Mathf.Lerp(d, bankDepth * (0.75f + 0.5f * soft), side);
        {
            float drift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 0.8f, soft)) * Mathf.InverseLerp(5.5f, 8.5f, fromPath);
            d += driftHeight * drift;
        }
        d *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Reach - 0.3f, Reach - 3f, fromPath)); // thin out at the far side

        foreach (Vector4 c in keepClear)
        {
            if (Mathf.Abs(c.y - p.y) > 2.5f) continue;
            float away = new Vector2(p.x - c.x, p.z - c.z).magnitude;
            d *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(c.w, c.w + 1.3f, away));
        }
        if (river != null && d > 0f)
        {
            // Snow ends at the water; the bank rises over the first metre and a half.
            float nearWater = 1f;
            if (river.InRiver(p)) nearWater = 0f;
            else
                for (int k = 0; k < 8 && nearWater > 0f; k++)
                {
                    Vector3 dir = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                    if (river.InRiver(p + dir * 0.6f)) nearWater = Mathf.Min(nearWater, 0.25f);
                    else if (river.InRiver(p + dir * 1.3f)) nearWater = Mathf.Min(nearWater, 0.7f);
                }
            d *= nearWater;
        }
        return Mathf.Max(0f, d);
    }

    // A kerb between two grid points would poke through thin snow: next to one, the snow is as much deeper as the kerb is high.
    void CoverKerbs(List<int> points)
    {
        var old = (float[])depth.Clone();
        foreach (int i in points)
        {
            if (old[i] <= 0.03f) continue;
            float high = ground[i];
            foreach (int j in new[] { i - 1, i + 1, i - nx, i + nx })
                if (j >= 0 && j < old.Length && old[j] > 0.03f && ground[j] - ground[i] < 0.3f) high = Mathf.Max(high, ground[j]);
            depth[i] = old[i] + (high - ground[i]);
        }
    }

    // Next to a drop, a wall top or a missing point, snow gets thinner instead of ending in a cut.
    void TaperAtEdges(List<int> points, float[] fromPath)
    {
        var next = new int[] { 1, -1, nx, -nx };
        var steps = new Dictionary<int, int>();
        var wave = new List<int>();
        foreach (int i in points)
        {
            if (depth[i] < 0f || fromPath[i] > Reach - 1f) continue;
            foreach (int n in next)
            {
                int j = i + n;
                if (j < 0 || j >= depth.Length || (depth[j] >= 0f && Mathf.Abs(ground[j] - ground[i]) < MaxStep)) continue;
                steps[i] = 0;
                wave.Add(i);
                break;
            }
        }
        float[] keep = { 0.1f, 0.5f, 0.85f };
        for (int s = 0; s < keep.Length; s++)
        {
            var after = new List<int>();
            foreach (int i in wave)
            {
                depth[i] *= keep[s];
                foreach (int n in next)
                {
                    int j = i + n;
                    if (j < 0 || j >= depth.Length || depth[j] < 0f || steps.ContainsKey(j)) continue;
                    steps[j] = s + 1;
                    after.Add(j);
                }
            }
            wave = after;
        }
    }

    // One pass of averaging, so the step from the road to the bank is a soft slope. Clear places stay clear.
    void Smooth(List<int> points)
    {
        var old = (float[])depth.Clone();
        foreach (int i in points)
        {
            if (old[i] <= 0f) continue;
            float sum = old[i] * 2f, weight = 2f;
            foreach (int j in new[] { i - 1, i + 1, i - nx, i + nx })
                if (j >= 0 && j < old.Length && old[j] >= 0f) { sum += old[j]; weight += 1f; }
            depth[i] = sum / weight;
        }
    }

    void MakeChunk(int cx, int cz, Material mat, Transform root)
    {
        int ex = Mathf.Min(cx + ChunkCells, nx - 1), ez = Mathf.Min(cz + ChunkCells, nz - 1);
        var index = new Dictionary<int, int>();
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var uv = new List<Vector2>();
        var tris = new List<int>();

        int Vertex(int i)
        {
            if (index.TryGetValue(i, out int v)) return v;
            v = verts.Count;
            index[i] = v;
            verts.Add(Position(i));
            normals.Add(Normal(i));
            uv.Add(new Vector2(depth[i], offRoad[i]));
            return v;
        }

        for (int z = cz; z < ez; z++)
            for (int x = cx; x < ex; x++)
            {
                int a = z * nx + x, b = a + 1, c = a + nx, d = c + 1;
                if (depth[a] < 0f || depth[b] < 0f || depth[c] < 0f || depth[d] < 0f) continue;
                if (depth[a] + depth[b] + depth[c] + depth[d] < 0.02f) continue; // nothing to see here
                float low = Mathf.Min(Mathf.Min(ground[a], ground[b]), Mathf.Min(ground[c], ground[d]));
                float high = Mathf.Max(Mathf.Max(ground[a], ground[b]), Mathf.Max(ground[c], ground[d]));
                if (high - low > MaxStep) continue;
                int va = Vertex(a), vb = Vertex(b), vc = Vertex(c), vd = Vertex(d);
                tris.Add(va); tris.Add(vc); tris.Add(vb); // faces up
                tris.Add(vb); tris.Add(vc); tris.Add(vd);
            }
        if (tris.Count == 0) return;

        var mesh = new Mesh { name = "DeepSnow" };
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        Bounds box = mesh.bounds;
        box.Expand(new Vector3(0f, 3f, 0f)); // the shader raises it
        mesh.bounds = box;
        mesh.UploadMeshData(true);

        var go = new GameObject("DeepSnow " + cx / ChunkCells + "," + cz / ChunkCells);
        go.transform.SetParent(root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        Triangles += tris.Count / 3;
        Chunks++;
    }

    // Which way the untouched snow surface faces at a point.
    Vector3 Normal(int i)
    {
        float Top(int j, float fallback) =>
            j < 0 || j >= depth.Length || depth[j] < 0f || Mathf.Abs(ground[j] - ground[i]) > MaxStep ? fallback : ground[j] + depth[j];
        float here = ground[i] + depth[i];
        float dx = Top(i + 1, here) - Top(i - 1, here), dz = Top(i + nx, here) - Top(i - nx, here);
        return new Vector3(-dx, 2f * Cell, -dz).normalized;
    }
}
