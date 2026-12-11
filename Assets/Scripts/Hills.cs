using UnityEngine;

// Rolling hills on the course's flat stretches, so the downhill roll (test 6: "superb") happens several times per run.
// Each hill is a smooth bump (a cosine profile, 1.2-2 m high, slopes of about 21-24 degrees) laid across the path
// between two coins, ending 2 m before each coin so coin heights don't change. Hills stay clear of the jump arcs and
// launch pads (see devlog/course_hills_map.png). Each has a mesh collider, so you row up it and roll down it.
// Positions come from Builds/course_layout.csv (Parkour > Dump Course Layout), 9 Dec 2026.
// LocomotionTechnique adds this component automatically.
public class Hills : MonoBehaviour
{
    public bool addHills = true;
    [Tooltip("Hill width across the path (m); the last 2 m on each side slope down to the ground.")]
    public float width = 10f;
    [Tooltip("Height per metre of hill length (clamped to 1.2-2.2 m).")]
    public float heightPerLength = 0.12f;

    // Each hill sits between two points on the path (coin positions, or the banner at the start of part 2).
    static readonly (Vector2 from, Vector2 to)[] Spots =
    {
        (new Vector2(15.31f, 56.12f),  new Vector2(27.62f, 62.52f)),   // part 1: two hills back to back
        (new Vector2(27.62f, 62.52f),  new Vector2(28.99f, 74.75f)),
        (new Vector2(5.10f, 113.79f),  new Vector2(23.60f, 117.90f)),  // part 1: two more before station 1
        (new Vector2(23.60f, 117.90f), new Vector2(29.30f, 129.90f)),
        (new Vector2(-0.53f, 160.2f),  new Vector2(13.15f, 176.0f)),   // part 2: right after the banner
        (new Vector2(17.15f, 176.0f),  new Vector2(33.15f, 172.65f)),  // part 2: between the first two coin rows
    };

    public int Count { get; private set; }

    public void Build()
    {
        if (!addHills) return;
        // Borrow the material of a built-in shape (the same shader the stone and the hoop use on the headset),
        // so the shader is surely in the build.
        var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var mat = new Material(probe.GetComponent<Renderer>().sharedMaterial) { color = new Color(0.36f, 0.52f, 0.26f) };
        mat.SetFloat("_Glossiness", 0.08f);
        Destroy(probe);
        var root = new GameObject("Hills").transform;
        int made = 0;
        foreach (var (from, to) in Spots)
        {
            Vector2 d2 = to - from;
            float seg = d2.magnitude;
            float length = Mathf.Min(18f, seg - 4f);
            if (length < 6f) continue;
            float height = Mathf.Clamp(heightPerLength * length, 1.2f, 2.2f);
            Vector2 c2 = (from + to) * 0.5f;
            // The ground height at the hill's centre (the flat terrain under it).
            float baseY = -0.2f;
            if (Physics.Raycast(new Vector3(c2.x, 50f, c2.y), Vector3.down, out RaycastHit hit, 100f, ~0, QueryTriggerInteraction.Ignore))
                baseY = hit.point.y;
            var hill = new GameObject("Hill").transform;
            hill.SetParent(root, false);
            hill.SetPositionAndRotation(new Vector3(c2.x, baseY, c2.y),
                                        Quaternion.LookRotation(new Vector3(d2.x, 0f, d2.y), Vector3.up));
            Mesh mesh = BumpMesh(length, width, height);
            hill.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            hill.gameObject.AddComponent<MeshRenderer>().sharedMaterial = mat;
            hill.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
            made++;
        }
        Count = made;
        Debug.Log($"Hills: built {made} hills");
    }

    // A smooth bump along local z (length) and x (width): height = H * (1 - cos(2 pi s)) / 2 along the length,
    // with the last 2 m of each side sloping smoothly to zero. It starts and ends 5 cm below the ground, so there
    // is no seam where it meets the terrain.
    static Mesh BumpMesh(float length, float width, float height)
    {
        const int nz = 40, nx = 14;
        var verts = new Vector3[(nz + 1) * (nx + 1)];
        var uv = new Vector2[verts.Length];
        for (int iz = 0; iz <= nz; iz++)
        {
            float s = iz / (float)nz;
            float along = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * s));
            for (int ix = 0; ix <= nx; ix++)
            {
                float w = (ix / (float)nx - 0.5f) * width;
                float edge = Mathf.Clamp01((width * 0.5f - Mathf.Abs(w)) / 2f);
                float across = edge * edge * (3f - 2f * edge); // smoothstep
                float y = -0.05f + (height + 0.05f) * along * across;
                verts[iz * (nx + 1) + ix] = new Vector3(w, y, (s - 0.5f) * length);
                uv[iz * (nx + 1) + ix] = new Vector2(ix / (float)nx, s);
            }
        }
        var tris = new int[nz * nx * 6];
        int t = 0;
        for (int iz = 0; iz < nz; iz++)
            for (int ix = 0; ix < nx; ix++)
            {
                int a = iz * (nx + 1) + ix, b = a + 1, c = a + nx + 1, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;   // faces up
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
        var mesh = new Mesh { name = "HillBump", vertices = verts, uv = uv, triangles = tris };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
