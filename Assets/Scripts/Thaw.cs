using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Thaw: the course starts in deep winter, and rowing fast melts it back into spring.
//   SNOW    lies knee-high beside the road (SnowCover). Any rowing presses a groove into it and throws snow (SnowSpray); only
//           fast rowing (over 4 m/s, 2.4 m/s in rivers) or flying ploughs down to the ground and melts it. What melts stays
//           melted, so your fast stretches become a green trail with flowers and birdsong.
//   RIVERS  are frozen: slush that drags more until you break the ice.
//   FINISH  a giant tree blooms in proportion to the effort of the round (a pull = 1 point, a curl = 1 per 5 kg).
//
// How it works: one top-down "melt map" texture over the course (red = snow melted, green = ice melted, blue = snow pressed down
// or heaped up). The scenery gets a winter shader that reads it (Resources/Thaw). Nothing here moves your view.
//
// The class is spread over two files:
//   Thaw.cs        this one: the melt map, melting, your trench, what the main script asks and tells
//   Thaw.World.cs  the world that melts: winter materials, flowers, finish tree, sky, snowfall, birds, textures, sounds
public partial class Thaw : MonoBehaviour
{
    [Header("Melting (only where you row fast)")]
    [Tooltip("Rowing speed (m/s) needed to melt anything on land. Top speed is 6.5 m/s.")]
    public float meltSpeed = 4f;
    [Tooltip("Rowing speed (m/s) needed in a river, where water drag slows everyone.")]
    public float waterMeltSpeed = 2.4f;
    [Tooltip("Seconds after your last stroke that still count as rowing (so coasting downhill doesn't melt).")]
    public float rowingWindow = 2.5f;
    [Tooltip("Melt half-width (m) at the threshold speed and at top speed.")]
    public float minRadius = 4f;
    public float fullRadius = 12f;
    [Tooltip("River drag on unmelted ice (slush), as a multiple of open-water drag.")]
    public float slushDrag = 1.5f;
    [Tooltip("Effort points over a whole run for the finish tree to bloom fully (about 120 strokes and 30 heavy curls).")]
    public float bloomEffort = 160f;
    [Tooltip("Painted snow on roads beyond the deep snow (0-1).")]
    public float farRoadSnow = 0.9f;

    [Header("Deep snow and your trench (29 Dec)")]
    public bool deepSnow = true;
    [Tooltip("Half the width of your trench (m) when slow and at top speed.")]
    public float slowTrench = 0.8f;
    public float fastTrench = 1.5f;
    [Tooltip("How far slow rowing presses the snow down (0-1). It stays white: only fast rowing melts.")]
    [Range(0f, 1f)] public float slowPress = 0.65f;
    [Tooltip("How far ahead of you (m) the trench opens, slow and at top speed. Closer than this you'd hardly see it while rowing.")]
    public float slowReach = 1.4f;
    public float fastReach = 2.4f;
    [Tooltip("Height (m) of the wave of snow you push at top speed.")]
    public float bowWave = 0.3f;

    [Header("Look and sound")]
    public bool snowfall = true;
    public bool flowers = true;
    public int flowerCount = 1500;
    [Range(0f, 1f)] public float birdVolume = 0.35f;

    [Header("Debug (read only)")]
    [SerializeField] float radius;
    [SerializeField] float speed;
    [SerializeField] bool fast;
    [SerializeField] float meltedPercent;
    [SerializeField] float runEffort;

    public bool Active { get; private set; }

    const int N = 1024;     // melt map resolution (pixels per side, about 0.3 m each)
    const int PatchN = 128; // only the changed part (38 x 38 m) is sent to the graphics chip

    Transform rig, head, terrainRoot, decorRoot, hillsRoot;
    StoneCharger stone;
    StoneRow row;
    River river;
    WorkoutHud hud;
    ParkourCounter pc;

    // the melt map
    Vector2 rectMin;
    float rectSize, cell;
    float[] snowMelt, iceMelt, pushed; // pushed: -1 = pressed flat, 1 = heaped up
    byte[] pix, patchPix;
    const int bpp = 4;
    bool sendPatches;
    int dirtyX0 = N, dirtyZ0 = N, dirtyX1 = -1, dirtyZ1 = -1;
    bool[] zone;
    int zoneCount, zoneMelted;
    Texture2D mask, patch, noiseTex, crackTex, dotTex;
    SnowCover cover;
    SnowSpray spray;
    float bow;           // height of the wave of snow in front of you now (m)
    bool wasFlying;
    bool dirty;
    float nextUpload, nextLog, nextCrack;

    // speed and travel
    bool flying, inWater;
    Vector3 lastFeet, travel = Vector3.forward;
    bool hasLast;


    Transform fadeSphere;
    Material fadeMat;

    // ------------------------------------------------------------------ setup

    public void Init(Transform rigRoot, Transform headTransform, StoneCharger charger, StoneRow stoneRow, River riv,
                     WorkoutHud workoutHud, ParkourCounter counter)
    {
        rig = rigRoot;
        head = headTransform;
        stone = charger;
        row = stoneRow;
        river = riv;
        hud = workoutHud;
        pc = counter;
        Active = false;
        Shader.SetGlobalFloat("_ThawWinter", 0f);
        Shader winter = LoadShader("ThawWinter", "Thaw/Winter");
        Shader water = LoadShader("ThawWater", "Thaw/Water");
        Shader flower = LoadShader("ThawFlower", "Thaw/Flower");
        Shader deep = LoadShader("ThawDeepSnow", "Thaw/DeepSnow");
        Shader lump = LoadShader("ThawClod", "Thaw/Clod");
        if (winter == null)
        {
            Debug.LogError("Thaw: the winter shader is missing from the build, so the world stays as it was.");
            return;
        }
        Active = true;

        GameObject env = GameObject.Find("Environment");
        if (env != null)
        {
            terrainRoot = env.transform.Find("terrain");
            decorRoot = env.transform.Find("decorations");
        }
        GameObject hillsGo = GameObject.Find("Hills");
        if (hillsGo != null) hillsRoot = hillsGo.transform;

        List<Vector3> course = CoursePoints();
        SetupMask(course);
        noiseTex = NoiseTexture();
        crackTex = CrackTexture();
        dotTex = DotTexture();
        Shader.SetGlobalTexture("_ThawNoise", noiseTex);
        Shader.SetGlobalTexture("_ThawCracks", crackTex);
        Texture2D surface = Resources.Load<Texture2D>("Thaw/SnowSurface");
        if (surface == null) Debug.LogWarning("Thaw: the snow surface picture is missing");
        Shader.SetGlobalTexture("_ThawSurface", surface != null ? surface : Texture2D.grayTexture);
        Shader.SetGlobalTexture("_ThawSparkleTex", SparkleTexture());
        Shader.SetGlobalColor("_ThawSnowColor", new Color(0.97f, 0.98f, 1f));
        Shader.SetGlobalColor("_ThawShadeColor", new Color(0.84f, 0.92f, 1f));
        Shader.SetGlobalVector("_ThawBow", new Vector4(0f, 0f, 0f, 1f));
        Shader.SetGlobalVector("_ThawBowDir", new Vector4(0f, 1f, 0f, 0f));
        Shader.SetGlobalColor("_ThawFrostTint", new Color(0.82f, 0.88f, 1f));

        int converted = ConvertScenery(winter);
        if (water != null) FreezeRivers(water);
        if (deepSnow && deep != null)
        {
            cover = gameObject.AddComponent<SnowCover>();
            cover.Build(deep, rig, river, KeepClear(), t => IsRoad(t, null));
        }
        if (lump != null)
        {
            spray = gameObject.AddComponent<SnowSpray>();
            spray.Init(lump, dotTex, head, decorRoot);
        }
        int planted = flowers && flower != null ? PlantFlowers(course, flower) : 0;
        if (flower != null) BuildFinishTree(flower);
        SetupSky();
        if (snowfall) MakeSnowfall();
        MakeSounds();
        MakeFade();

        stone.CurlCounted += joules => AddEffort(joules / (5f * 9.81f * 0.35f));
        row.StrokeFinished += travelMetres => AddEffort(Mathf.Clamp(travelMetres / 0.32f, 0.4f, 1.5f));

        Shader.SetGlobalFloat("_ThawWinter", 1f);
        hud.Flash($"WINTER: row faster than {meltSpeed:0} m/s and the valley melts where you go. Slow ground stays frozen.", 6f);
        Debug.Log($"Thaw: winter on, {converted} materials, {planted} flowers, " +
                  $"map {rectSize:0} m ({cell:0.00} m per pixel), " +
                  $"{(spray != null ? spray.TreeCount : 0)} snowy trees, map sent in {(sendPatches ? "patches" : "one piece")}");
    }

    // Places without deep snow: the start (the stone rack), the launch pads and their arrows, the stations.
    List<Vector4> KeepClear()
    {
        var clear = new List<Vector4> { new(rig.position.x, rig.position.y, rig.position.z, 1.9f) };
        foreach (GameObject pad in FindObjectsByType<GameObject>(FindObjectsSortMode.None))
        {
            if (pad.name != "LaunchPad") continue;
            Vector3 p = pad.transform.position + pad.transform.forward * 0.9f;
            clear.Add(new Vector4(p.x, p.y, p.z, 2.1f));
        }
        if (pc != null)
            foreach (GameObject g in new[] { pc.objIX1, pc.objIX2, pc.objIX3 })
                if (g != null) clear.Add(new Vector4(g.transform.position.x, g.transform.position.y, g.transform.position.z, 3.2f));
        return clear;
    }

    static Shader LoadShader(string file, string shaderName)
    {
        Shader s = Resources.Load<Shader>("Thaw/" + file);
        if (s == null) s = Shader.Find(shaderName);
        if (s == null) Debug.LogWarning("Thaw: shader not found: " + shaderName);
        return s;
    }

    // Coins (including sections not shown yet), banners, stations and the start: the course's outline.
    List<Vector3> CoursePoints()
    {
        var pts = new List<Vector3>();
        if (pc != null)
        {
            foreach (GameObject g in new[] { pc.firstCoins, pc.secondCoins, pc.finalCoins })
            {
                if (g == null) continue;
                foreach (Collider c in g.GetComponentsInChildren<Collider>(true))
                    if (c.CompareTag("coin")) pts.Add(c.transform.position);
            }
            foreach (GameObject g in new[] { pc.startBanner, pc.firstBanner, pc.secondBanner, pc.finalBanner, pc.objIX1, pc.objIX2, pc.objIX3 })
                if (g != null) pts.Add(g.transform.position);
        }
        pts.Add(rig.position);
        return pts;
    }

    void SetupMask(List<Vector3> pts)
    {
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        foreach (Vector3 p in pts)
        {
            lo = Vector2.Min(lo, new Vector2(p.x, p.z));
            hi = Vector2.Max(hi, new Vector2(p.x, p.z));
        }
        const float margin = 60f;
        Vector2 centre = (lo + hi) * 0.5f;
        rectSize = Mathf.Max(hi.x - lo.x, hi.y - lo.y) + 2f * margin;
        rectMin = centre - Vector2.one * (rectSize * 0.5f);
        cell = rectSize / N;

        snowMelt = new float[N * N];
        iceMelt = new float[N * N];
        pushed = new float[N * N];
        zone = new bool[N * N];
        pix = new byte[N * N * bpp];
        for (int i = 2; i < pix.Length; i += bpp) pix[i] = 128; // blue: untouched
        mask = new Texture2D(N, N, TextureFormat.RGBA32, false, true)
        {
            name = "ThawMeltMap",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        mask.SetPixelData(pix, 0);
        mask.Apply(false);
        sendPatches = (SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) != 0;
        if (sendPatches)
        {
            patchPix = new byte[PatchN * PatchN * bpp];
            patch = new Texture2D(PatchN, PatchN, TextureFormat.RGBA32, false, true) { name = "ThawMeltPatch" };
        }
        Shader.SetGlobalTexture("_ThawMask", mask);
        Shader.SetGlobalVector("_ThawRect", new Vector4(rectMin.x, rectMin.y, 1f / rectSize, 1f / rectSize));

        // "The course" for the progress (sky, fog, light, the log): everything within 22 m of its points.
        float zr = 22f / cell;
        foreach (Vector3 p in pts)
        {
            float px = (p.x - rectMin.x) / cell, pz = (p.z - rectMin.y) / cell;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(px - zr)), x1 = Mathf.Min(N - 1, Mathf.CeilToInt(px + zr));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(pz - zr)), z1 = Mathf.Min(N - 1, Mathf.CeilToInt(pz + zr));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - px, dz = z + 0.5f - pz;
                    int i = z * N + x;
                    if (!zone[i] && dx * dx + dz * dz <= zr * zr) { zone[i] = true; zoneCount++; }
                }
        }
    }

    // ------------------------------------------------------------------ every frame

    void Update()
    {
        if (!Active) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        Vector3 feet = new(head.position.x, rig.position.y, head.position.z);

        // Melting needs speed: rowing (or a slingshot flight) faster than the threshold. The faster, the wider.
        float need = inWater ? waterMeltSpeed : meltSpeed;
        bool rowing = flying || (row != null && Time.time - row.LastStrokeTime < rowingWindow);
        fast = rowing && speed >= need;
        float over = Mathf.InverseLerp(need, need + 2.5f, speed);
        float targetRadius = fast ? Mathf.Lerp(minRadius, fullRadius, over) : 0f;
        radius = fast ? (radius <= 0f ? targetRadius : Mathf.Lerp(radius, targetRadius, 1f - Mathf.Exp(-dt / 0.4f))) : 0f;

        // Direction of travel (for the icebreaker): where you're moving, or where you face when standing.
        if (hasLast)
        {
            Vector3 v = (feet - lastFeet) / Mathf.Max(dt, 1e-4f);
            v.y = 0f;
            Vector3 want = v.sqrMagnitude > 0.25f && v.sqrMagnitude < 900f ? v.normalized : Flat(head.forward);
            if (want.sqrMagnitude > 0.5f) travel = Vector3.Slerp(travel, want, 1f - Mathf.Exp(-dt / 0.4f)).normalized;
        }
        lastFeet = feet;
        hasLast = true;

        // Only while fast: snow and ice melt around you, and ahead of you (the icebreaker).
        if (fast)
        {
            Vector3 ahead = feet + travel * (3f + 6f * over);
            float before = Sample(iceMelt, ahead);
            Paint(feet, radius, dt * 1.6f, false, true); // ice, as before
            Paint(ahead, 2f + 4f * over, dt * 1.6f, false, true);
            // Snow (29 Dec): it stays in front of you until you plough it, and spring opens behind the bow, wider and wider,
            // like a ship's wake (before, the snow was gone before you reached it, so there was nothing to row through).
            Paint(feet + travel * (Reach - 0.5f + 2f * over - radius), radius, dt * 3f, true, false, 0.65f);
            if (before < 0.5f && Sample(iceMelt, ahead) >= 0.5f && river != null && river.InRiver(ahead) && Time.time > nextCrack)
            {
                sfx.PlayOneShot(crackClip, 0.5f + 0.5f * over);
                nextCrack = Time.time + 0.35f;
            }
        }

        UpdatePlough(dt, feet, over);

        if (dirty && Time.time >= nextUpload)
        {
            SendMap();
            dirty = false;
            nextUpload = Time.time + (sendPatches ? 1f / 40f : 1f / 15f);
        }

        float progress = zoneCount > 0 ? (float)zoneMelted / zoneCount : 0f;
        meltedPercent = progress * 100f;
        UpdateSky(dt, progress);
        UpdateSnowfall(feet, progress);
        UpdateBirds(dt, feet);
        UpdateFinish(dt);

        if (Time.time >= nextLog)
        {
            nextLog = Time.time + 5f;
            hud.Log("thaw", speed, meltedPercent); // your speed now (m/s) and the share of the course thawed
        }
    }

    // LocomotionTechnique tells it every frame how fast you're going (rowing glide, or the flight's horizontal speed).
    public void Motion(float metresPerSecond, bool inFlight, bool onWater)
    {
        speed = metresPerSecond;
        flying = inFlight;
        inWater = onWater;
    }

    void AddEffort(float points)
    {
        if (!Active) return;
        if (pc != null && pc.parkourStart) runEffort += points;
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.zero;
    }

    // Melt within r of c: full strength inside `hard` of the radius, fading to nothing at the edge.
    void Paint(Vector3 c, float r, float amount, bool snowToo, bool iceToo, float hard = 0.6f)
    {
        if (amount <= 0f || r <= 0f) return;
        float px = (c.x - rectMin.x) / cell, pz = (c.z - rectMin.y) / cell, rp = r / cell;
        int x0 = Mathf.Max(1, Mathf.FloorToInt(px - rp)), x1 = Mathf.Min(N - 2, Mathf.CeilToInt(px + rp));
        int z0 = Mathf.Max(1, Mathf.FloorToInt(pz - rp)), z1 = Mathf.Min(N - 2, Mathf.CeilToInt(pz + rp));
        if (x0 > x1 || z0 > z1) return;
        float inv = 1f / Mathf.Max(0.5f, rp);
        for (int z = z0; z <= z1; z++)
        {
            float dz = (z + 0.5f - pz) * inv;
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x + 0.5f - px) * inv;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d >= 1f) continue;
                float f = d <= hard ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - hard) / (1f - hard));
                float add = amount * f;
                int i = z * N + x;
                if (snowToo && snowMelt[i] < 1f)
                {
                    float old = snowMelt[i], now = Mathf.Min(1f, old + add);
                    snowMelt[i] = now;
                    pix[i * bpp] = (byte)(now * 255f);
                    if (old < 0.5f && now >= 0.5f && zone[i]) zoneMelted++;
                }
                if (iceToo && iceMelt[i] < 1f)
                {
                    float now = Mathf.Min(1f, iceMelt[i] + add);
                    iceMelt[i] = now;
                    pix[i * bpp + 1] = (byte)(now * 255f);
                }
            }
        }
        MarkDirty(x0, z0, x1, z1);
    }

    void MarkDirty(int x0, int z0, int x1, int z1)
    {
        dirtyX0 = Mathf.Min(dirtyX0, x0);
        dirtyZ0 = Mathf.Min(dirtyZ0, z0);
        dirtyX1 = Mathf.Max(dirtyX1, x1);
        dirtyZ1 = Mathf.Max(dirtyZ1, z1);
        dirty = true;
    }

    // Sends the changed part of the map to the graphics chip (all of it if the change is too big for a patch).
    void SendMap()
    {
        if (sendPatches && dirtyX1 - dirtyX0 < PatchN && dirtyZ1 - dirtyZ0 < PatchN)
        {
            int ox = Mathf.Clamp(dirtyX0, 0, N - PatchN), oz = Mathf.Clamp(dirtyZ0, 0, N - PatchN);
            for (int z = 0; z < PatchN; z++)
                System.Buffer.BlockCopy(pix, ((oz + z) * N + ox) * bpp, patchPix, z * PatchN * bpp, PatchN * bpp);
            patch.SetPixelData(patchPix, 0);
            patch.Apply(false);
            Graphics.CopyTexture(patch, 0, 0, 0, 0, PatchN, PatchN, mask, 0, 0, ox, oz);
        }
        else
        {
            mask.SetPixelData(pix, 0);
            mask.Apply(false);
        }
        dirtyX0 = dirtyZ0 = N;
        dirtyX1 = dirtyZ1 = -1;
    }

    // ------------------------------------------------------------------ your trench in the deep snow

    // Height of the snow above the ground here (m), as it is now (for things that must lie on top of it).
    public float SnowTop(Vector3 p)
    {
        if (!Active || cover == null) return 0f;
        float push = Sample(pushed, p), d = cover.DepthAt(p);
        float h = push < 0f ? Mathf.Max(0f, d * (1f + 1.15f * push)) : d + 0.32f * push * Mathf.Clamp01(d * 8f);
        return h * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.85f, Sample(snowMelt, p))));
    }

    float Reach => Mathf.Lerp(slowReach, fastReach, Mathf.InverseLerp(0.6f, 6.5f, speed));

    // Every frame on the ground: press the trench, move the wave of snow in front of you, throw snow.
    void UpdatePlough(float dt, Vector3 feet, float over)
    {
        if (cover == null) return;
        float quick = Mathf.InverseLerp(0.6f, 6.5f, speed);
        float half = Mathf.Lerp(slowTrench, fastTrench, quick);
        float reach = Reach;
        Vector3 front = feet + travel * reach;
        float left = Mathf.Clamp01(SnowTop(front + travel * (half * 0.7f + 0.4f)) / 0.1f); // snow still ahead of the bow
        bool ploughing = !flying && speed > 0.5f;
        if (ploughing) Plough(front, half, fast ? 1f : slowPress, Mathf.Lerp(0.55f, 1f, quick), dt * (5f + 3f * speed));
        float want = ploughing && !inWater ? bowWave * (0.35f + 0.65f * quick) * left : 0f;
        bow = Mathf.Lerp(bow, want, 1f - Mathf.Exp(-dt / 0.2f));
        Shader.SetGlobalVector("_ThawBow", new Vector4(front.x - travel.x * 0.35f, front.z - travel.z * 0.35f, bow, half + 0.2f));
        Shader.SetGlobalVector("_ThawBowDir", new Vector4(travel.x, travel.z, 0f, 0f));
        if (spray != null)
        {
            float top = SnowTop(front + travel * half);
            float pull = row != null && row.IsPulling && !flying ? row.PullSpeed : 0f;
            spray.Tick(dt, front, travel, ploughing ? speed : 0f, pull, row != null ? row.PullSide : 0, inWater ? 0f : left, half, top);
            if (wasFlying && !flying && pc != null && pc.parkourStart) spray.Landing(feet, inWater ? 0f : left, SnowTop(feet));
            spray.ShedTrees(p => Sample(snowMelt, p), feet);
        }
        wasFlying = flying;
    }

    // Presses the snow down across your path (`press` 0-1) and heaps it up along both sides (`heap` 0-1), in lumps.
    void Plough(Vector3 c, float half, float press, float heap, float step)
    {
        float px = (c.x - rectMin.x) / cell, pz = (c.z - rectMin.y) / cell, rp = half * 2f / cell;
        int x0 = Mathf.Max(1, Mathf.FloorToInt(px - rp)), x1 = Mathf.Min(N - 2, Mathf.CeilToInt(px + rp));
        int z0 = Mathf.Max(1, Mathf.FloorToInt(pz - rp)), z1 = Mathf.Min(N - 2, Mathf.CeilToInt(pz + rp));
        if (x0 > x1 || z0 > z1) return;
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x + 0.5f - px) * cell, dz = (z + 0.5f - pz) * cell;
                float along = dx * travel.x + dz * travel.z, across = Mathf.Abs(dx * travel.z - dz * travel.x);
                if (along < -half * 1.4f) continue;
                float forward = along > 0f ? along / (half * 0.9f) : 0f, sideways = across / half;
                float a = Mathf.Sqrt(forward * forward + sideways * sideways); // 1 = the edge of the trench, with a rounded front
                int i = z * N + x;
                if (a < 1f)
                {
                    float target = -press * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 1f, a)));
                    if (pushed[i] > target) pushed[i] = Mathf.MoveTowards(pushed[i], target, step);
                }
                else if (a < 1.9f && pushed[i] > -0.05f)
                {
                    float lumps = 0.55f + 0.9f * Mathf.PerlinNoise(x * 0.37f, z * 0.37f);
                    float target = heap * Mathf.Sin(Mathf.PI * (a - 1f) / 0.9f) * lumps;
                    if (pushed[i] < target) pushed[i] = Mathf.MoveTowards(pushed[i], Mathf.Min(1f, target), step * 0.6f);
                }
                pix[i * bpp + 2] = (byte)Mathf.RoundToInt(128f + 127f * Mathf.Clamp(pushed[i], -1f, 1f));
            }
        MarkDirty(x0, z0, x1, z1);
    }

    float Sample(float[] a, Vector3 p)
    {
        int x = Mathf.FloorToInt((p.x - rectMin.x) / cell), z = Mathf.FloorToInt((p.z - rectMin.y) / cell);
        if (x < 0 || z < 0 || x >= N || z >= N) return 0f;
        return a[z * N + x];
    }


    // ------------------------------------------------------------------ rivers, launches, the finish

    // On a river: open water drags as usual; unmelted ice is slush and drags more.
    public float RiverDragFactor(Vector3 feet)
    {
        if (!Active) return 1f;
        float open = Mathf.Max(Sample(iceMelt, feet), Sample(iceMelt, feet + travel * 1.5f));
        return open >= 0.5f ? 1f : Mathf.Lerp(slushDrag, 1f, open / 0.5f);
    }

    // A chord for a launch; fullness (0-1): how much of a full charge it used. (The flight itself melts along its path.)
    public void OnLaunch(float fullness)
    {
        if (!Active) return;
        fullness = Mathf.Clamp01(fullness);
        if (fullness >= 0.15f) sfx.PlayOneShot(swellClip, 0.25f + 0.4f * fullness);
    }

    public void OnFinish()
    {
        if (!Active || finished) return;
        finished = true;
        bloomTarget = Mathf.Clamp01(runEffort / bloomEffort); // the tree blooms; the ground around it stays as you left it
        sfx.PlayOneShot(swellClip, 0.8f);
        hud.Flash($"YOUR WARMTH: the tree is {bloomTarget * 100f:0}% in bloom", 6f);
        hud.Log("thaw_finish", bloomTarget * 100f, meltedPercent);
    }

    void UpdateFinish(float dt)
    {
        if (!finished) return;
        bloom = Mathf.MoveTowards(bloom, bloomTarget, dt / 4f);
        if (blossomMat != null) blossomMat.SetFloat("_ThawBloom", bloom);
        if (petals != null)
        {
            var em = petals.emission;
            em.rateOverTime = 30f * bloom;
        }
    }

    // Fade to black (before the scene is loaded again for the next round).
    public IEnumerator FadeOut(float seconds) => Fade(0f, 1f, seconds);
    IEnumerator Fade(float from, float to, float seconds)
    {
        if (fadeSphere == null) yield break;
        fadeSphere.gameObject.SetActive(true);
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            fadeMat.color = new Color(0f, 0f, 0f, Mathf.Lerp(from, to, t / seconds));
            yield return null;
        }
        fadeMat.color = new Color(0f, 0f, 0f, to);
        if (to <= 0f) fadeSphere.gameObject.SetActive(false);
    }

    void MakeFade()
    {
        fadeSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        Destroy(fadeSphere.GetComponent<Collider>());
        fadeSphere.name = "ThawFade";
        fadeSphere.SetParent(head, false);
        fadeSphere.localScale = Vector3.one * 0.5f;
        fadeMat = new Material(Shader.Find("Sprites/Default")) { color = new Color(0f, 0f, 0f, 0f), renderQueue = 4000 };
        Renderer r = fadeSphere.GetComponent<Renderer>();
        r.sharedMaterial = fadeMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        fadeSphere.gameObject.SetActive(false);
    }
}
