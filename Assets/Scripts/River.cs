using UnityEngine;

// River (experiment): one stretch of the course where you row through water, like kayaking.
// Water resistance grows with speed (quadratic drag, the way water and a rowing machine's damper behave): the faster
// you go, the harder each pull must be to keep your speed. It never pushes you backwards or stops you while you row
// (a constant push-back would recreate the uphill stall of test 6). Flowing water shows why you're slower; you hear a
// splash when you enter at speed. Placed at the end of part 2's flat road, just before the climb; the part-2 jump arc
// lands in it. On flat ground, so water flowing toward you looks natural.
// Positions from Builds/course_layout.csv. LocomotionTechnique adds this component and asks InRiver() each frame.
public class River : MonoBehaviour
{
    public bool riverOn = true;
    [Tooltip("Quadratic water drag (1/m): slowing = drag x speed^2. 0.15 at 4 m/s slows you by 2.4 m/s each second.")]
    public float waterDrag = 0.15f;
    [Tooltip("How fast the water visibly flows toward you (m/s).")]
    public float flowSpeed = 1.6f;

    static readonly Vector2 Start = new(58f, 178.6f), End = new(88f, 171.5f);
    const float Width = 14f;

    public float Drag => riverOn ? waterDrag : 0f;

    Vector3 dir, centre;
    float length;
    Material waterMat;
    float flowOffset;
    bool built;

    public void Build()
    {
        if (!riverOn) return;
        Vector2 d2 = End - Start;
        length = d2.magnitude;
        dir = new Vector3(d2.x, 0f, d2.y) / length;
        Vector2 c2 = (Start + End) * 0.5f;
        centre = new Vector3(c2.x, 0f, c2.y);

        // Water: a grid that follows the ground 3 cm above it, with a flowing streak texture.
        var probe = GameObject.CreatePrimitive(PrimitiveType.Cube); // borrow a built-in material (its shader is in the build)
        waterMat = new Material(probe.GetComponent<Renderer>().sharedMaterial) { mainTexture = WaterTexture(), color = Color.white };
        waterMat.SetFloat("_Glossiness", 0.85f);
        waterMat.mainTextureScale = new Vector2(2f, length / 6f);
        Destroy(probe);

        var go = new GameObject("River");
        go.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(dir, Vector3.up));
        go.AddComponent<MeshFilter>().sharedMesh = WaterMesh(go.transform);
        go.AddComponent<MeshRenderer>().sharedMaterial = waterMat;
        built = true;
        Debug.Log($"River: built, {length:0} m long, drag {waterDrag}");
    }

    // Is this point (your feet) on the river?
    public bool InRiver(Vector3 p)
    {
        if (!built) return false;
        Vector3 rel = p - centre;
        float along = Vector3.Dot(rel, dir);
        float across = Vector3.Dot(rel, Vector3.Cross(Vector3.up, dir));
        return Mathf.Abs(along) <= length * 0.5f && Mathf.Abs(across) <= Width * 0.5f;
    }

    void Update()
    {
        if (!built) return;
        // The streaks flow toward someone travelling along the river (against your direction of travel).
        flowOffset += flowSpeed / 6f * Time.deltaTime;
        waterMat.mainTextureOffset = new Vector2(0f, flowOffset);
    }

    Mesh WaterMesh(Transform t)
    {
        const int nz = 30, nx = 8;
        var verts = new Vector3[(nz + 1) * (nx + 1)];
        var uv = new Vector2[verts.Length];
        for (int iz = 0; iz <= nz; iz++)
            for (int ix = 0; ix <= nx; ix++)
            {
                float z = (iz / (float)nz - 0.5f) * length, x = (ix / (float)nx - 0.5f) * Width;
                Vector3 world = t.TransformPoint(new Vector3(x, 0f, z));
                float y = -0.2f;
                // Look from 2 m above the flat road, not from high up (tree tops would catch the ray).
                if (Physics.Raycast(new Vector3(world.x, 2f, world.z), Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                    y = hit.point.y;
                verts[iz * (nx + 1) + ix] = new Vector3(x, y - t.position.y + 0.03f, z);
                uv[iz * (nx + 1) + ix] = new Vector2(ix / (float)nx, -iz / (float)nz); // v decreases along travel: flow comes at you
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
