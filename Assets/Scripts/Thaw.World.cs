using System.Collections.Generic;
using UnityEngine;

// The second part of Thaw: the world that melts. Built once at the start (winter materials, grass and flowers, the finish tree,
// snowfall, birds, textures and sounds made in code), and warmed up as you melt more of the course (sky, sun, haze).
public partial class Thaw
{
    // sky and light
    Light sun;
    Color sunColor0, skyTint0;
    float sunIntensity0, skyThick0, skyExp0, ambient0, shownSpring;
    Material sky;

    // look and sound
    ParticleSystem snow, petals;
    AudioSource birds, sfx;
    AudioClip crackClip, swellClip;

    // finish tree
    Transform tree;
    Material blossomMat;
    float bloom, bloomTarget;
    bool finished;

    // ------------------------------------------------------------------ winter scenery

    // Swap the scenery's Standard materials for winter ones (one copy per material, roads get less snow).
    int ConvertScenery(Shader winter)
    {
        var cache = new Dictionary<(Material, bool), Material>();
        foreach (Transform root in new[] { terrainRoot, decorRoot, hillsRoot })
        {
            if (root == null) continue;
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool road = IsRoad(r.transform, root), changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (!Convertible(m)) continue;
                    if (!cache.TryGetValue((m, road), out Material w))
                    {
                        w = MakeWinter(winter, m, road ? farRoadSnow : 1f);
                        w.SetFloat("_Road", road ? 1f : 0f);
                        cache[(m, road)] = w;
                    }
                    mats[i] = w;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }
        return cache.Count;
    }

    static bool Convertible(Material m)
    {
        if (m == null || m.shader == null) return false;
        string s = m.shader.name;
        if (s != "Standard" && s != "Standard (Specular setup)") return false;
        return m.renderQueue <= 2450 && !m.IsKeywordEnabled("_ALPHABLEND_ON") &&
               !m.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") && !m.IsKeywordEnabled("_ALPHATEST_ON");
    }

    static Material MakeWinter(Shader winter, Material src, float snowAmount)
    {
        var m = new Material(winter) { name = src.name + " (winter)" };
        if (src.HasProperty("_MainTex"))
        {
            m.mainTexture = src.mainTexture;
            m.mainTextureScale = src.mainTextureScale;
            m.mainTextureOffset = src.mainTextureOffset;
        }
        if (src.HasProperty("_Color")) m.color = src.color;
        bool glows = src.IsKeywordEnabled("_EMISSION") && src.HasProperty("_EmissionColor");
        m.SetColor("_EmissionColor", glows ? src.GetColor("_EmissionColor") : Color.black);
        if (glows && src.HasProperty("_EmissionMap") && src.GetTexture("_EmissionMap") != null)
            m.SetTexture("_EmissionMap", src.GetTexture("_EmissionMap"));
        m.SetFloat("_SnowAmount", snowAmount);
        return m;
    }

    static bool IsRoad(Transform t, Transform root) // root: stop there (null = look all the way up)
    {
        for (; t != null && t != root; t = t.parent)
        {
            string n = t.name.ToLowerInvariant();
            if (n.Contains("mainroad") || n.StartsWith("tile-road")) return true;
        }
        return false;
    }

    // River.cs's water material gets the ice-or-water shader; its flow animation keeps working.
    void FreezeRivers(Shader water)
    {
        GameObject root = GameObject.Find("Rivers");
        if (root == null) return;
        var done = new HashSet<Material>();
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material m = r.sharedMaterial;
            if (m == null || !done.Add(m)) continue;
            m.shader = water;
            m.SetColor("_SpecColor", new Color(0.6f, 0.65f, 0.7f));
        }
    }

    // ------------------------------------------------------------------ the finish tree

    // A big copy of one of the course's trees, just past the final banner. It stands frozen all run; at the finish it
    // blooms (blossoms open in turn up to your share of the run's target effort) and petals fall.
    void BuildFinishTree(Shader flowerShader)
    {
        if (pc == null || pc.finalBanner == null || decorRoot == null) return;
        Transform src = null;
        foreach (Transform t in decorRoot) if (t.name.StartsWith("japan-tree")) { src = t; break; }
        if (src == null) foreach (Transform t in decorRoot) if (t.name.Contains("tree") && !t.name.Contains("dead")) { src = t; break; }
        if (src == null) return;

        Vector3 banner = pc.finalBanner.transform.position;
        Vector3 from = pc.objIX3 != null ? pc.objIX3.transform.position : banner - Vector3.forward;
        Vector3 dir = Flat(banner - from);
        if (dir == Vector3.zero) dir = Vector3.forward;
        Vector3 spot = banner + dir * 16f;
        spot.y = GroundAt(spot + Vector3.up * 60f, false, out Vector3 g) ? g.y : rig.position.y;

        tree = Instantiate(src.gameObject, spot, Quaternion.Euler(0f, 37f, 0f)).transform;
        tree.name = "ThawFinishTree";
        tree.localScale = src.lossyScale * 4f;
        foreach (Collider c in tree.GetComponentsInChildren<Collider>(true)) Destroy(c);

        Bounds b = new(spot + Vector3.up * 8f, Vector3.one * 8f);
        bool has = false;
        foreach (Renderer r in tree.GetComponentsInChildren<Renderer>())
        {
            if (!has) { b = r.bounds; has = true; }
            else b.Encapsulate(r.bounds);
        }

        // Blossoms: little five-petal stars on the canopy, each with its turn to open.
        var rng = new System.Random(9);
        var mb = new MeshBuild();
        Vector3 canopy = b.center + Vector3.up * b.extents.y * 0.25f;
        Vector3 radii = new(b.extents.x * 0.85f, b.extents.y * 0.55f, b.extents.z * 0.85f);
        Color32[] pinks = { new(255, 170, 205, 255), new(255, 205, 225, 255), new(250, 245, 250, 255), new(255, 135, 180, 255) };
        const int count = 320;
        for (int i = 0; i < count; i++)
        {
            Vector3 n = RandomOnSphere(rng);
            float k = 0.75f + 0.25f * (float)rng.NextDouble();
            Vector3 c = canopy + Vector3.Scale(n, radii) * k;
            float turn = (float)rng.NextDouble() * 0.96f;
            mb.Star(c, n, 0.3f + 0.25f * (float)rng.NextDouble(), pinks[rng.Next(pinks.Length)], new Color32(255, 230, 120, 255),
                    (float)rng.NextDouble() * 6.28f, turn);
        }
        blossomMat = new Material(flowerShader) { name = "Blossoms" };
        blossomMat.SetFloat("_BloomMode", 1f);
        blossomMat.SetFloat("_ThawBloom", 0f);
        mb.Make("ThawBlossoms", blossomMat);

        // Falling petals (off until the bloom).
        var go = new GameObject("ThawPetals");
        go.transform.position = canopy + Vector3.up * radii.y;
        petals = go.AddComponent<ParticleSystem>();
        petals.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = petals.main;
        main.startLifetime = 7f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.12f);
        main.startColor = new Color(1f, 0.75f, 0.85f, 1f);
        main.maxParticles = 300;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = petals.emission;
        em.rateOverTime = 0f;
        var shape = petals.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(radii.x * 2f, 1f, radii.z * 2f);
        var vel = petals.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        vel.y = new ParticleSystem.MinMaxCurve(-1.2f, -0.7f);
        vel.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        go.GetComponent<ParticleSystemRenderer>().material = new Material(Shader.Find("Sprites/Default")) { mainTexture = dotTex };
        petals.Play();
    }

    static Vector3 RandomOnSphere(System.Random rng)
    {
        float z = (float)rng.NextDouble() * 2f - 1f, a = (float)rng.NextDouble() * Mathf.PI * 2f;
        float r = Mathf.Sqrt(1f - z * z);
        return new Vector3(r * Mathf.Cos(a), z, r * Mathf.Sin(a));
    }

    // ------------------------------------------------------------------ flowers

    // Grass tufts and flowers on the open ground within about 16 m of the course (not on roads, water, roofs or rivers).
    // They stay shrunk to nothing until the snow under them melts, then pop up. Since 29 Dec they are big enough to see
    // while rowing (before: 1 cm thin sticks), and built in pieces of 30 x 30 m, so those behind you aren't drawn.
    int PlantFlowers(List<Vector3> pts, Shader shader)
    {
        var rng = new System.Random(7);
        var pieces = new Dictionary<(int, int), MeshBuild>();
        Color32[] petalColours =
        {
            new(255, 140, 190, 255), new(255, 226, 90, 255), new(250, 250, 255, 255), new(190, 140, 255, 255), new(255, 170, 90, 255)
        };
        Color32 stem = new(70, 140, 60, 255), heart = new(255, 210, 60, 255), root = new(44, 98, 34, 255), tip = new(142, 196, 70, 255);
        int planted = 0;
        for (int attempt = 0; attempt < flowerCount * 5 && planted < flowerCount; attempt++)
        {
            Vector3 p = pts[rng.Next(pts.Count)];
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, d = 1.5f + Mathf.Pow((float)rng.NextDouble(), 1.4f) * 14.5f;
            Vector3 from = new(p.x + Mathf.Cos(a) * d, p.y + 60f, p.z + Mathf.Sin(a) * d);
            // Every fourth one goes on a hill: you row right over those, and most of the rest of the course is street.
            if (hillsRoot != null && hillsRoot.childCount > 0 && attempt % 4 == 0)
            {
                Bounds hill = hillsRoot.GetChild(rng.Next(hillsRoot.childCount)).GetComponent<Renderer>().bounds;
                from = new Vector3(Mathf.Lerp(hill.min.x, hill.max.x, (float)rng.NextDouble()), hill.max.y + 30f,
                                   Mathf.Lerp(hill.min.z, hill.max.z, (float)rng.NextDouble()));
            }
            if (!GroundAt(from, true, out Vector3 b)) continue;
            if (river != null && river.InRiver(b)) continue;
            var key = (Mathf.FloorToInt(b.x / 30f), Mathf.FloorToInt(b.z / 30f));
            if (!pieces.TryGetValue(key, out MeshBuild mb)) pieces[key] = mb = new MeshBuild();
            mb.Tuft(b, rng, 7, 0.3f + 0.25f * (float)rng.NextDouble(), root, tip);
            int heads = rng.Next(4) - 1; // -1 and 0: just grass; up to 2 flowers
            Color32 petal = petalColours[rng.Next(petalColours.Length)];
            for (int k = 0; k < heads; k++)
            {
                float turn = (float)rng.NextDouble() * 6.28f, h = 0.36f + 0.24f * (float)rng.NextDouble();
                Vector3 side = new(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
                Vector3 foot = b + side * (0.05f + 0.1f * (float)rng.NextDouble());
                mb.Stem(foot, h, stem, b);
                mb.Star(foot + Vector3.up * h, (Vector3.up + side * 0.7f).normalized, 0.12f + 0.07f * (float)rng.NextDouble(), petal,
                        heart, turn, 0f, b);
            }
            planted++;
        }
        var mat = new Material(shader) { name = "Flowers" };
        mat.SetFloat("_BloomMode", 0f);
        foreach (MeshBuild mb in pieces.Values) mb.Make("ThawFlowers", mat);
        return planted;
    }

    // The highest walkable surface below `from`. With groundOnly, it must be open ground (the course's terrain or the
    // added hills, not a road or water); a roof or bridge above the ground counts as "no".
    bool GroundAt(Vector3 from, bool groundOnly, out Vector3 point)
    {
        point = default;
        RaycastHit best = default;
        bool found = false;
        foreach (RaycastHit h in Physics.RaycastAll(from, Vector3.down, 150f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.normal.y < 0.8f) continue;
            if (h.collider.transform.IsChildOf(rig)) continue;
            if (!found || h.point.y > best.point.y) { best = h; found = true; }
        }
        if (!found) return false;
        if (groundOnly)
        {
            Transform t = best.collider.transform;
            bool ground = (terrainRoot != null && t.IsChildOf(terrainRoot)) || (hillsRoot != null && t.IsChildOf(hillsRoot));
            if (!ground) return false;
            for (; t != null && t != terrainRoot && t != hillsRoot; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("road") || n.Contains("water")) return false;
            }
        }
        point = best.point;
        return true;
    }

    // Builds one mesh in world coordinates for the flower shader: every vertex carries its flower's base point
    // (uv1 = base x, z; uv2.x = base y) and its turn to open (uv2.y).
    class MeshBuild
    {
        readonly List<Vector3> v = new(), n = new();
        readonly List<Color32> col = new();
        readonly List<Vector2> uv1 = new(), uv2 = new();
        readonly List<int> tri = new();

        void Add(Vector3 p, Vector3 normal, Color32 c, Vector3 basePoint, float turn)
        {
            v.Add(p);
            n.Add(normal);
            col.Add(((Color)c).linear); // mesh colours aren't converted by Unity; without this they look washed out
            uv1.Add(new Vector2(basePoint.x, basePoint.z));
            uv2.Add(new Vector2(basePoint.y, turn));
        }

        // A few pointed blades leaning outwards, dark at the root and light at the tip.
        public void Tuft(Vector3 b, System.Random rng, int blades, float h, Color32 root, Color32 tip)
        {
            for (int k = 0; k < blades; k++)
            {
                float a = (k + (float)rng.NextDouble()) / blades * 6.28f, tall = h * (0.65f + 0.35f * (float)rng.NextDouble());
                Vector3 outward = new(Mathf.Cos(a), 0f, Mathf.Sin(a)), across = new(-outward.z, 0f, outward.x);
                Vector3 foot = b + outward * 0.04f;
                float w = 0.03f + 0.02f * (float)rng.NextDouble();
                int s = v.Count;
                Add(foot - across * w, Vector3.up, root, b, 0f);
                Add(foot + across * w, Vector3.up, root, b, 0f);
                Add(foot + Vector3.up * tall + outward * tall * (0.25f + 0.45f * (float)rng.NextDouble()), Vector3.up, tip, b, 0f);
                tri.AddRange(new[] { s, s + 2, s + 1 });
            }
        }

        public void Stem(Vector3 b, float h, Color32 c, Vector3? basePoint = null)
        {
            Vector3 bp = basePoint ?? b;
            const float w = 0.012f;
            foreach (Vector3 side in new[] { new Vector3(w, 0f, 0f), new Vector3(0f, 0f, w) })
            {
                int s = v.Count;
                Add(b - side, Vector3.up, c, bp, 0f);
                Add(b + side, Vector3.up, c, bp, 0f);
                Add(b + side + Vector3.up * h, Vector3.up, c, bp, 0f);
                Add(b - side + Vector3.up * h, Vector3.up, c, bp, 0f);
                tri.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
            }
        }

        // A flat five-pointed star facing `normal`, centred on `c`. It grows from basePoint (its own centre if null).
        public void Star(Vector3 c, Vector3 normal, float size, Color32 petal, Color32 heart, float spin, float turn, Vector3? basePoint = null)
        {
            Vector3 bp = basePoint ?? c;
            Vector3 a = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 b = Vector3.Cross(normal, a);
            int s = v.Count;
            Add(c + normal * 0.01f, normal, heart, bp, turn);
            for (int k = 0; k < 10; k++)
            {
                float ang = spin + k * Mathf.PI / 5f;
                float r = k % 2 == 0 ? size : size * 0.45f;
                Add(c + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * r + normal * 0.02f * size, normal, petal, bp, turn);
            }
            for (int k = 0; k < 10; k++) tri.AddRange(new[] { s, s + 1 + k, s + 1 + (k + 1) % 10 });
        }

        public void Make(string name, Material mat)
        {
            var mesh = new Mesh { name = name };
            if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetColors(col);
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    // ------------------------------------------------------------------ sky, snowfall, birds

    void SetupSky()
    {
        sun = RenderSettings.sun;
        if (sun == null)
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { sun = l; break; }
        if (sun != null)
        {
            sunColor0 = sun.color;
            sunIntensity0 = sun.intensity;
        }
        ambient0 = RenderSettings.ambientIntensity;
        if (RenderSettings.skybox != null && RenderSettings.skybox.HasProperty("_SkyTint"))
        {
            sky = new Material(RenderSettings.skybox);
            RenderSettings.skybox = sky;
            skyTint0 = sky.GetColor("_SkyTint");
            skyThick0 = sky.HasProperty("_AtmosphereThickness") ? sky.GetFloat("_AtmosphereThickness") : 1f;
            skyExp0 = sky.HasProperty("_Exposure") ? sky.GetFloat("_Exposure") : 1.3f;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        shownSpring = 0f;
        ApplySky(0f);
    }

    // The whole valley warms with the share of the course you've thawed: sun, haze, sky.
    void UpdateSky(float dt, float progress)
    {
        float target = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / 0.7f));
        shownSpring = Mathf.Lerp(shownSpring, target, 1f - Mathf.Exp(-dt / 3f));
        ApplySky(shownSpring);
    }

    void ApplySky(float s)
    {
        if (sun != null)
        {
            sun.color = Color.Lerp(new Color(0.92f, 0.94f, 1f), sunColor0, s);
            sun.intensity = Mathf.Lerp(0.75f * sunIntensity0, sunIntensity0, s);
        }
        RenderSettings.ambientIntensity = Mathf.Lerp(0.85f * ambient0, ambient0, s);
        RenderSettings.fogColor = Color.Lerp(new Color(0.74f, 0.79f, 0.86f), new Color(0.72f, 0.84f, 0.95f), s);
        Shader.SetGlobalColor("_ThawSkyColor", Color.Lerp(new Color(0.66f, 0.76f, 0.88f), new Color(0.55f, 0.76f, 0.97f), s));
        RenderSettings.fogStartDistance = Mathf.Lerp(25f, 150f, s);
        RenderSettings.fogEndDistance = Mathf.Lerp(190f, 900f, s);
        if (sky != null)
        {
            sky.SetColor("_SkyTint", Color.Lerp(new Color(0.62f, 0.65f, 0.7f), skyTint0, s));
            if (sky.HasProperty("_AtmosphereThickness")) sky.SetFloat("_AtmosphereThickness", Mathf.Lerp(0.7f, skyThick0, s)); // 0.7: a pale winter sky (1.4 gave a yellow horizon)
            if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", Mathf.Lerp(0.95f * skyExp0, skyExp0, s));
        }
    }

    // Light snow falling from 10 m up around you (sparse, slow and mostly away from your face). It stops where you've
    // melted the ground and fades as the valley warms.
    void MakeSnowfall()
    {
        var go = new GameObject("ThawSnowfall");
        snow = go.AddComponent<ParticleSystem>();
        snow.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = snow.main;
        main.startLifetime = 11f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
        main.startColor = new Color(1f, 1f, 1f, 0.85f);
        main.maxParticles = 700;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = snow.emission;
        em.rateOverTime = 50f;
        var shape = snow.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(50f, 1f, 50f);
        var vel = snow.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        vel.y = new ParticleSystem.MinMaxCurve(-1.1f, -0.8f);
        vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        go.GetComponent<ParticleSystemRenderer>().material = new Material(Shader.Find("Sprites/Default")) { mainTexture = dotTex };
        snow.Play();
    }

    void UpdateSnowfall(Vector3 feet, float progress)
    {
        if (snow == null) return;
        snow.transform.position = head.position + Vector3.up * 10f;
        var em = snow.emission;
        em.rateOverTime = 50f * (1f - Sample(snowMelt, feet)) * (1f - progress);
    }

    // Birdsong where the ground around you has thawed.
    void UpdateBirds(float dt, Vector3 feet)
    {
        if (birds == null) return;
        float local = (Sample(snowMelt, feet) + Sample(snowMelt, feet + Vector3.forward * 6f) + Sample(snowMelt, feet + Vector3.back * 6f) +
                       Sample(snowMelt, feet + Vector3.left * 6f) + Sample(snowMelt, feet + Vector3.right * 6f)) / 5f;
        float target = birdVolume * Mathf.SmoothStep(0f, 1f, local);
        birds.volume = Mathf.Lerp(birds.volume, target, 1f - Mathf.Exp(-dt / 1.5f));
    }

    // ------------------------------------------------------------------ made-up textures and sounds

    static Texture2D NoiseTexture()
    {
        const int n = 64;
        var rng = new System.Random(11);
        float[,] g8 = Grid(rng, 8), g16 = Grid(rng, 16);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)n, v = y / (float)n;
                float val = 0.65f * ValueNoise(g8, 8, u, v) + 0.35f * ValueNoise(g16, 16, u, v);
                byte b = (byte)(Mathf.Clamp01(val) * 255f);
                px[y * n + x] = new Color32(b, b, b, 255);
            }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = "ThawNoise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        tex.SetPixels32(px);
        tex.Apply(true);
        return tex;
    }

    static float[,] Grid(System.Random rng, int s)
    {
        var g = new float[s, s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++) g[x, y] = (float)rng.NextDouble();
        return g;
    }

    static float ValueNoise(float[,] g, int s, float u, float v)
    {
        float fx = u * s, fy = v * s;
        int x0 = (int)fx, y0 = (int)fy;
        float tx = fx - x0, ty = fy - y0;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        int x1 = (x0 + 1) % s, y1 = (y0 + 1) % s;
        x0 %= s;
        y0 %= s;
        return Mathf.Lerp(Mathf.Lerp(g[x0, y0], g[x1, y0], tx), Mathf.Lerp(g[x0, y1], g[x1, y1], tx), ty);
    }

    // One random direction per pixel, for the glints on the snow.
    static Texture2D SparkleTexture()
    {
        const int n = 128;
        var rng = new System.Random(3);
        var px = new Color32[n * n];
        for (int i = 0; i < px.Length; i++)
        {
            Vector3 v = RandomOnSphere(rng) * 127f;
            px[i] = new Color32((byte)(128f + v.x), (byte)(128f + v.y), (byte)(128f + v.z), 255);
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = "ThawSparkle", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        tex.SetPixels32(px);
        tex.Apply(true);
        return tex;
    }

    // Crack lines: the borders between random cells (a repeating pattern).
    static Texture2D CrackTexture()
    {
        const int n = 128, k = 18;
        var rng = new System.Random(5);
        var pts = new Vector2[k];
        for (int i = 0; i < k; i++) pts[i] = new Vector2((float)rng.NextDouble(), (float)rng.NextDouble());
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var p = new Vector2((x + 0.5f) / n, (y + 0.5f) / n);
                float f1 = 9f, f2 = 9f;
                foreach (Vector2 q in pts)
                    for (int ox = -1; ox <= 1; ox++)
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            float d = (p - (q + new Vector2(ox, oy))).magnitude;
                            if (d < f1) { f2 = f1; f1 = d; }
                            else if (d < f2) f2 = d;
                        }
                byte b = (byte)((1f - Mathf.Clamp01((f2 - f1) / 0.025f)) * 255f);
                px[y * n + x] = new Color32(b, b, b, 255);
            }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = "ThawCracks", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        tex.SetPixels32(px);
        tex.Apply(true);
        return tex;
    }

    static Texture2D DotTexture()
    {
        const int n = 32;
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy)), 1.5f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "ThawDot", wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    void MakeSounds()
    {
        const int rate = 22050;
        var rng = new System.Random(17);

        // Ice cracking: a few sharp ticks, each ringing briefly.
        var crack = new float[rate * 3 / 10];
        float tick = 0f;
        for (int k = 0; k < 4; k++)
        {
            int start = (int)(tick * rate);
            float f = 1700f + 1600f * (float)rng.NextDouble(), amp = 0.9f - 0.15f * k;
            for (int i = start; i < crack.Length; i++)
            {
                float s = (i - start) / (float)rate;
                float noise = s < 0.002f ? ((float)rng.NextDouble() * 2f - 1f) : 0f;
                crack[i] += amp * (noise + 0.6f * Mathf.Sin(2f * Mathf.PI * f * s) * Mathf.Exp(-70f * s));
            }
            tick += 0.02f + 0.05f * (float)rng.NextDouble();
        }
        crackClip = MakeClip("IceCrack", crack, rate);

        // The spring wave: a warm chord swelling up and fading.
        var swell = new float[(int)(rate * 2.6f)];
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        for (int i = 0; i < swell.Length; i++)
        {
            float s = i / (float)rate;
            float env = Mathf.Min(1f, s / 0.4f) * Mathf.Exp(-1.1f * Mathf.Max(0f, s - 0.4f));
            float sum = 0f;
            foreach (float f in notes) sum += Mathf.Sin(2f * Mathf.PI * f * s + f * 0.01f);
            swell[i] = 0.18f * sum * env;
        }
        swellClip = MakeClip("SpringSwell", swell, rate);

        // Birdsong: two birds, phrases of quick rising and falling chirps (10 s, looped).
        var song = new float[rate * 10];
        Chirps(song, rate, new System.Random(23), 2600f, 2600f, 0.28f);
        Chirps(song, rate, new System.Random(29), 1800f, 1300f, 0.2f);
        AudioClip songClip = MakeClip("Birdsong", song, rate);

        birds = head.gameObject.AddComponent<AudioSource>();
        birds.clip = songClip;
        birds.loop = true;
        birds.volume = 0f;
        birds.spatialBlend = 0f;
        birds.Play();
        sfx = head.gameObject.AddComponent<AudioSource>();
        sfx.playOnAwake = false;
        sfx.spatialBlend = 0f;
    }

    static void Chirps(float[] buf, int rate, System.Random rng, float lowHz, float rangeHz, float amp)
    {
        float t = 0.3f + (float)rng.NextDouble();
        float total = buf.Length / (float)rate;
        while (t < total - 1f)
        {
            int notes = 3 + rng.Next(5);
            float f0 = lowHz + rangeHz * (float)rng.NextDouble();
            for (int k = 0; k < notes && t < total - 0.5f; k++)
            {
                float dur = 0.05f + 0.08f * (float)rng.NextDouble();
                float fa = f0 * (0.85f + 0.3f * (float)rng.NextDouble()), fb = fa * (0.7f + 0.6f * (float)rng.NextDouble());
                int start = (int)(t * rate), len = (int)(dur * rate);
                float phase = 0f;
                for (int i = 0; i < len && start + i < buf.Length; i++)
                {
                    float s = i / (float)rate;
                    float f = Mathf.Lerp(fa, fb, s / dur) + 60f * Mathf.Sin(2f * Mathf.PI * 30f * s);
                    phase += 2f * Mathf.PI * f / rate;
                    float env = Mathf.Sin(Mathf.PI * s / dur);
                    buf[start + i] += amp * env * env * Mathf.Sin(phase);
                }
                t += dur + 0.03f + 0.06f * (float)rng.NextDouble();
            }
            t += 0.6f + 1.2f * (float)rng.NextDouble();
        }
    }

    static AudioClip MakeClip(string name, float[] data, int rate)
    {
        var clip = AudioClip.Create(name, data.Length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
