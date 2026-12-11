using UnityEngine;

// Rivers: stretches of the course where you row through water, like kayaking.
// Water resistance grows with speed (quadratic drag, the way water and a rowing machine's damper behave): the faster
// you go, the harder each pull must be to keep your speed. It never pushes you backwards or stops you while you row
// (a constant push-back would recreate the uphill stall of test 6). Flowing water shows why you're slower; you hear a
// splash when you enter at speed.
// 11 Dec: five stretches instead of one ("when I land from the jump, that is when the river starts, and there's not a
// lot of it"). Three are where jumps land, so you splash down and row out; one is the run-out at the bottom of the
// part-3 downhill. All stay clear of hills, launch pads and stations. Positions from Builds/course_layout.csv.
// LocomotionTechnique adds this component and asks InRiver() each frame.
public class River : MonoBehaviour
{
    public bool riverOn = true;
    [Tooltip("Quadratic water drag (1/m): slowing = drag x speed^2. 0.15 at 4 m/s slows you by 2.4 m/s each second.")]
    public float waterDrag = 0.15f;
    [Tooltip("How fast the water visibly flows toward you (m/s).")]
    public float flowSpeed = 1.6f;
    [Tooltip("Width of each stretch (m).")]
    public float width = 10f;

    // Each stretch runs from where you enter to where you leave (in your direction of travel).
    static readonly (Vector2 from, Vector2 to, string where)[] Stretches =
    {
        (new Vector2(-0.6f, 39f),   new Vector2(8.5f, 54f),     "part 1, where jump 1 lands"),
        (new Vector2(5f, 87f),      new Vector2(-0.7f, 100.1f), "part 1, where jump 2 lands"),
        (new Vector2(-0.7f, 100.1f), new Vector2(4.4f, 111.6f), "part 1, after jump 2"),
        (new Vector2(58f, 178.6f),  new Vector2(88f, 171.5f),   "part 2, where jump 3 lands"),
        (new Vector2(87f, 14f),     new Vector2(68f, -3f),      "part 3, the run-out of the downhill"),
    };

    struct Built { public Vector3 centre, dir; public float length; }
    Built[] built = new Built[0];
    Material waterMat;
    float flowOffset;

    public float Drag => riverOn ? waterDrag : 0f;
    public int Count => built.Length;

    public void Build()
    {
        if (!riverOn) return;
        var probe = GameObject.CreatePrimitive(PrimitiveType.Cube); // borrow a built-in material (its shader is in the build)
        waterMat = new Material(probe.GetComponent<Renderer>().sharedMaterial) { mainTexture = WaterTexture(), color = Color.white };
        waterMat.SetFloat("_Glossiness", 0.85f);
        waterMat.mainTextureScale = new Vector2(2f, 1f); // one streak pattern per 6 m along the river
        Destroy(probe);

        var root = new GameObject("Rivers").transform;
        built = new Built[Stretches.Length];
        float total = 0f;
        for (int i = 0; i < Stretches.Length; i++)
        {
            var (from, to, _) = Stretches[i];
            Vector2 d2 = to - from;
            float length = d2.magnitude;
            Vector3 dir = new Vector3(d2.x, 0f, d2.y) / length;
            Vector2 c2 = (from + to) * 0.5f;
            var go = new GameObject("River " + (i + 1));
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(new Vector3(c2.x, 0f, c2.y), Quaternion.LookRotation(dir, Vector3.up));
            go.AddComponent<MeshFilter>().sharedMesh = WaterMesh(go.transform, length, width);
            go.AddComponent<MeshRenderer>().sharedMaterial = waterMat;
            built[i] = new Built { centre = go.transform.position, dir = dir, length = length };
            total += length;
        }
        Debug.Log($"River: built {built.Length} stretches, {total:0} m of water, drag {waterDrag}");
    }

    // Is this point (your feet) in any river?
    public bool InRiver(Vector3 p)
    {
        foreach (Built b in built)
        {
            Vector3 rel = p - b.centre;
            float along = Vector3.Dot(rel, b.dir);
            float across = Vector3.Dot(rel, Vector3.Cross(Vector3.up, b.dir));
            if (Mathf.Abs(along) <= b.length * 0.5f && Mathf.Abs(across) <= width * 0.5f) return true;
        }
        return false;
    }

    void Update()
    {
        if (waterMat == null) return;
        // The streaks flow toward someone travelling along a river (against your direction of travel).
        flowOffset += flowSpeed / 6f * Time.deltaTime;
        waterMat.mainTextureOffset = new Vector2(0f, flowOffset);
    }

    // A grid that follows the ground 3 cm above it (looking from 2 m above the ground, so tree tops can't catch it).
    static Mesh WaterMesh(Transform t, float length, float width)
    {
        int nz = Mathf.Max(8, Mathf.CeilToInt(length)), nx = 8;
        var verts = new Vector3[(nz + 1) * (nx + 1)];
        var uv = new Vector2[verts.Length];
        for (int iz = 0; iz <= nz; iz++)
            for (int ix = 0; ix <= nx; ix++)
            {
                float z = (iz / (float)nz - 0.5f) * length, x = (ix / (float)nx - 0.5f) * width;
                Vector3 world = t.TransformPoint(new Vector3(x, 0f, z));
                float y = -0.2f;
                if (Physics.Raycast(new Vector3(world.x, GroundGuess(world) + 2f, world.z), Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                    y = hit.point.y;
                verts[iz * (nx + 1) + ix] = new Vector3(x, y - t.position.y + 0.03f, z);
                uv[iz * (nx + 1) + ix] = new Vector2(ix / (float)nx, -z / 6f); // v decreases along travel: flow comes at you
            }
        var tris = new int[nz * nx * 6];
        int k = 0;
        for (int iz = 0; iz < nz; iz++)
            for (int ix = 0; ix < nx; ix++)
            {
                int a = iz * (nx + 1) + ix, b = a + 1, c = a + nx + 1, d = c + 1;
                tris[k++] = a; tris[k++] = c; tris[k++] = b;
                tris[k++] = b; tris[k++] = c; tris[k++] = d;
            }
        var mesh = new Mesh { name = "RiverWater", vertices = verts, uv = uv, triangles = tris };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // The part-3 run-out slopes from about 1.8 m down to the flat road at -0.2 m; elsewhere the ground is flat.
    static float GroundGuess(Vector3 world) => world.x > 66f && world.z < 22f ? Mathf.Lerp(-0.2f, 1.8f, Mathf.InverseLerp(-4f, 21f, world.z)) : -0.2f;

    // Deep blue with lighter wavy streaks along the flow.
    static Texture2D WaterTexture()
    {
        const int w = 128, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat };
        var px = new Color[w * h];
        Color deep = new(0.08f, 0.32f, 0.55f), light = new(0.55f, 0.8f, 0.95f);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w, v = y / (float)h;
                float wave = Mathf.Sin((v * 3f + Mathf.Sin(u * Mathf.PI * 4f) * 0.08f) * Mathf.PI * 2f);
                float streak = Mathf.Pow(Mathf.Clamp01(wave), 12f) * (0.6f + 0.4f * Mathf.Sin(u * Mathf.PI * 10f + v * 7f));
                px[y * w + x] = Color.Lerp(deep, light, Mathf.Clamp01(streak));
            }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }
}
