using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Thaw (13 Dec 2026): the course starts in deep winter, and your effort melts it back into spring.
//
//   SPEED:     (14 Dec, the developer's rule) the world only melts where you ROW FAST: faster than meltSpeed (4 m/s)
//              on land, waterMeltSpeed (2.4 m/s) in a river (water drag slows everyone), while you are rowing (a
//              stroke in the last 2.5 s) or flying from the slingshot. Standing, curling, rowing slowly or rolling
//              downhill without rowing melts nothing, and the ground you crossed slowly stays frozen.
//   SNOW:      (29 Dec) real depth now (SnowCover): any rowing presses a groove into it and heaps it up beside you, and
//              every pull throws snow (SnowSpray); only fast rowing ploughs down to the ground and melts it.
//   SPRING:    while you're fast, a strip of spring opens around you: 4 m to each side at the threshold, 12 m at top
//              speed. Snow melts into the course's own colours, flowers open, birds sing. What melts stays melted
//              (your fast stretches become a green trail through the white valley).
//   ICE:       rivers and coins melt the same way, and the melt reaches ahead of you, like an icebreaker. Unmelted
//              river ice is slush (more drag).
//   COINS:     each sits frozen in a block of ice and can only be collected once it has thawed: row fast into them.
//   FINISH:    a giant frozen tree blooms in proportion to the effort of your whole run (a body-heat ESTIMATE from
//              strokes and curls: a stroke = 1 point, a curl = 1 per 5 kg); then A or X takes you up to look down at
//              your trail (with a fade, and back again).
//   STUDY:     meltGain scales how wide the world melts for the same speed (honest 1, generous 1.5, stingy 0.67). Logged.
//
// How it works: one top-down "melt map" texture over the course (red = snow melted, green = ice melted, blue = snow
// pressed down or heaped up). The
// scenery gets a winter shader that reads it (Resources/Thaw). Only the scenery groups (Environment/terrain,
// Environment/decorations, the added hills) are changed; coins, banners and stations keep their look.
// LocomotionTechnique adds this component, calls Init once the course is built, asks it about coins and rivers, and
// tells it about launches and the finish. Comfort: nothing here moves your view, except the faded trip up to the
// trail view at the end, which you choose.
public class Thaw : MonoBehaviour
{
    public bool thawOn = true; // set from LocomotionTechnique.thawWorld

    [Header("Body heat (an estimate from strokes and curls)")]
    [Tooltip("Study setting: how much the world melts per unit of effort. 1 = honest, 1.5 = generous, 0.67 = stingy.")]
    public float meltGain = 1f;
    [Tooltip("Effort points per minute that count as full heat (a stroke = 1, a 5 kg curl = 1, a 10 kg curl = 2).")]
    public float fullEffortPerMinute = 40f;
    [Tooltip("How long heat lingers after you stop (s).")]
    public float heatSeconds = 6f;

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
    [Tooltip("Ice around the coins until you row fast near them. Off since 29 Dec: squatting and leaning slow you down, so "
           + "coins stayed frozen as you passed (9 in test 18), and collecting them felt like a chore.")]
    public bool frozenCoins = false;
    public bool snowfall = true;
    public bool flowers = true;
    public int flowerCount = 1500;
    [Range(0f, 1f)] public float birdVolume = 0.35f;

    [Header("Debug (read only)")]
    [SerializeField] float heat;
    [SerializeField] float radius;
    [SerializeField] float speed;
    [SerializeField] bool fast;
    [SerializeField] float meltedPercent;
    [SerializeField] float runEffort;

    public bool Active { get; private set; }
    public float Heat => heat;                   // 0-1
    public float MeltedPercent => meltedPercent; // share of the course area thawed
    public bool OverlookActive { get; private set; }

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
    float nextUpload, nextLog, nextCrack, nextClink, nextFrozenHint;

    // heat (for the finish tree and the log), speed and travel
    float heatStore;
    bool flying, inWater;
    Vector3 lastFeet, travel = Vector3.forward;
    bool hasLast;


    class FrozenCoin
    {
        public GameObject coin;
        public Transform shell;
        public Vector3 shellScale;
        public CoinRotator spin;
        public bool frozen = true;
        public float shatter = -1f;
    }
    readonly List<FrozenCoin> coins = new();
    readonly Dictionary<GameObject, FrozenCoin> coinIndex = new();

    // sky and light
    Light sun;
    Color sunColor0, skyTint0;
    float sunIntensity0, skyThick0, skyExp0, ambient0, shownSpring;
    Material sky;

    // look and sound
    ParticleSystem snow, petals;
    AudioSource birds, sfx;
    AudioClip crackClip, clinkClip, swellClip;

    // finish tree and the view from above
    Transform tree;
    Vector3 treeBase;
    Material blossomMat;
    float bloom, bloomTarget, finishTime;
    bool finished, prompted, fading, hasOverlook;
    Vector3 overlookFeet, overlookRigPos, returnPos;
    float overlookYaw;
    Quaternion returnRot;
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
        if (!thawOn) return;

        Shader winter = LoadShader("ThawWinter", "Thaw/Winter");
        Shader water = LoadShader("ThawWater", "Thaw/Water");
        Shader flower = LoadShader("ThawFlower", "Thaw/Flower");
        Shader ice = LoadShader("ThawIce", "Thaw/Ice");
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
        if (frozenCoins && ice != null) FreezeCoins(ice);
        int planted = flowers && flower != null ? PlantFlowers(course, flower) : 0;
        if (flower != null) BuildFinishTree(flower);
        FindOverlook(course);
        SetupSky();
        if (snowfall) MakeSnowfall();
        MakeSounds();
        MakeFade();

        stone.CurlCounted += joules => AddEffort(joules / (5f * 9.81f * 0.35f));
        row.StrokeFinished += (travelMetres, onBeat) => AddEffort(Mathf.Clamp(travelMetres / 0.32f, 0.4f, 1.5f));

        Shader.SetGlobalFloat("_ThawWinter", 1f);
        hud.Log("thaw_gain", meltGain);
        hud.Flash($"WINTER: row faster than {meltSpeed:0} m/s and the valley melts where you go. Slow ground stays frozen.", 6f);
        Debug.Log($"Thaw: winter on, {converted} materials, {coins.Count} frozen coins, {planted} flowers, " +
                  $"map {rectSize:0} m ({cell:0.00} m per pixel), melt gain {meltGain}, " +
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

    // A block of ice around every coin. Frozen coins stop spinning and can't be collected.
    void FreezeCoins(Shader ice)
    {
        if (pc == null) return;
        var iceMat = new Material(ice) { name = "CoinIce" };
        iceMat.SetColor("_Color", new Color(0.72f, 0.88f, 1f, 0.42f));
        var rng = new System.Random(21);
        foreach (GameObject g in new[] { pc.firstCoins, pc.secondCoins, pc.finalCoins })
        {
            if (g == null) continue;
            foreach (Collider c in g.GetComponentsInChildren<Collider>(true))
            {
                if (!c.CompareTag("coin") || coinIndex.ContainsKey(c.gameObject)) continue;
                Transform ct = c.transform;
                Vector3 centre = ct.position;
                float side = 1.3f;
                if (c is BoxCollider bc)
                {
                    Vector3 size = Vector3.Scale(bc.size, ct.lossyScale);
                    side = Mathf.Clamp(Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.y)) * 0.9f, 0.8f, 1.8f);
                    centre = ct.TransformPoint(bc.center);
                }
                Transform shell = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                Destroy(shell.GetComponent<Collider>());
                shell.name = "CoinIce";
                shell.SetPositionAndRotation(centre, Quaternion.Euler((float)rng.NextDouble() * 10f - 5f,
                    (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 10f - 5f));
                shell.localScale = Vector3.one * side;
                shell.SetParent(ct.parent, true);
                Renderer sr = shell.GetComponent<Renderer>();
                sr.sharedMaterial = iceMat;
                sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var fc = new FrozenCoin { coin = c.gameObject, shell = shell, shellScale = shell.localScale, spin = c.GetComponentInChildren<CoinRotator>(true) };
                if (fc.spin != null) fc.spin.enabled = false;
                coins.Add(fc);
                coinIndex[c.gameObject] = fc;
            }
        }
    }

    // ------------------------------------------------------------------ every frame

    void Update()
    {
        if (!Active) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        Vector3 feet = new(head.position.x, rig.position.y, head.position.z);

        // Heat (only for the finish tree and the log now): effort points fade over heatSeconds.
        heatStore *= Mathf.Exp(-dt / heatSeconds);
        float full = fullEffortPerMinute / 60f * heatSeconds;
        heat = Mathf.Clamp01(heatStore / full);

        // Melting needs speed: rowing (or a slingshot flight) faster than the threshold. The faster, the wider.
        float need = inWater ? waterMeltSpeed : meltSpeed;
        bool rowing = flying || (row != null && Time.time - row.LastStrokeTime < rowingWindow);
        fast = rowing && speed >= need;
        float over = Mathf.InverseLerp(need, need + 2.5f, speed);
        float targetRadius = fast ? Mathf.Lerp(minRadius, fullRadius, over) * meltGain : 0f;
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
        if (fast && !OverlookActive)
        {
            Vector3 ahead = feet + travel * (3f + 6f * over);
            float before = Sample(iceMelt, ahead);
            Paint(feet, radius, dt * 1.6f, false, true); // ice, as before
            Paint(ahead, (2f + 4f * over) * meltGain, dt * 1.6f, false, true);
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
        UpdateCoins(dt);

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
        heatStore += points;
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
        float left = OverlookActive ? 0f : Mathf.Clamp01(SnowTop(front + travel * (half * 0.7f + 0.4f)) / 0.1f); // snow still ahead of the bow
        bool ploughing = !flying && !OverlookActive && speed > 0.5f;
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


    // ------------------------------------------------------------------ coins and rivers (asked by LocomotionTechnique)

    public bool IsFrozen(GameObject coin) => Active && coinIndex.TryGetValue(coin, out FrozenCoin fc) && fc.frozen;

    public void OnFrozenCoinTouched(GameObject coin)
    {
        if (!Active) return;
        if (Time.time > nextClink)
        {
            sfx.PlayOneShot(clinkClip, 0.7f);
            nextClink = Time.time + 0.25f;
        }
        if (Time.time > nextFrozenHint)
        {
            hud.Flash($"FROZEN COIN: row faster than {meltSpeed:0} m/s to thaw the coins ahead", 2.5f);
            nextFrozenHint = Time.time + 6f;
        }
        hud.Log("coin_frozen", heat);
    }

    // On a river: open water drags as usual; unmelted ice is slush and drags more.
    public float RiverDragFactor(Vector3 feet)
    {
        if (!Active) return 1f;
        float open = Mathf.Max(Sample(iceMelt, feet), Sample(iceMelt, feet + travel * 1.5f));
        return open >= 0.5f ? 1f : Mathf.Lerp(slushDrag, 1f, open / 0.5f);
    }

    void UpdateCoins(float dt)
    {
        foreach (FrozenCoin fc in coins)
        {
            if (fc.frozen)
            {
                if (fc.coin == null || !fc.coin.activeInHierarchy) continue;
                if (Sample(iceMelt, fc.coin.transform.position) < 0.5f) continue;
                fc.frozen = false;
                fc.shatter = 0f;
                if (fc.spin != null) fc.spin.enabled = true;
                AudioSource.PlayClipAtPoint(crackClip, fc.coin.transform.position, 0.9f);
            }
            else if (fc.shatter >= 0f && fc.shell != null)
            {
                // The ice bursts outward a little, then vanishes.
                fc.shatter += dt;
                float t = fc.shatter;
                float s = t < 0.08f ? Mathf.Lerp(1f, 1.25f, t / 0.08f) : Mathf.Lerp(1.25f, 0f, (t - 0.08f) / 0.22f);
                fc.shell.localScale = fc.shellScale * Mathf.Max(0f, s);
                if (t >= 0.3f)
                {
                    fc.shell.gameObject.SetActive(false);
                    fc.shatter = -1f;
                }
            }
        }
    }

    // ------------------------------------------------------------------ launches and the finish

    // fullness: how much of a full set's power the launch used (0-1). Since 14 Dec a launch no longer melts an area by
    // itself (melting only happens where you're fast); the flight is fast, so it melts along its own path. A chord
    // still marks a full-power launch.
    public void OnLaunch(Vector3 feet, float fullness)
    {
        if (!Active) return;
        fullness = Mathf.Clamp01(fullness);
        if (fullness >= 0.15f) sfx.PlayOneShot(swellClip, 0.25f + 0.4f * fullness);
    }

    public void OnFinish()
    {
        if (!Active || finished) return;
        finished = true;
        finishTime = Time.time;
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

    // A or X after the finish: fade, go up to look down at your trail; A or X again: back down.
    // Returns true while you're up there (or fading), so LocomotionTechnique holds you still.
    public bool UpdateOverlook(bool stopPressed)
    {
        if (!Active || !finished || !hasOverlook || !allowOverlook) return OverlookActive || fading;
        if (!prompted && Time.time - finishTime > 5f)
        {
            prompted = true;
            hud.Flash("A or X: look down at your trail from above", 8f);
        }
        if (OverlookActive && (rig.position - overlookRigPos).sqrMagnitude > 400f) OverlookActive = false; // moved away
        if (stopPressed && !fading && Time.time - finishTime > 2f) StartCoroutine(SwitchOverlook(!OverlookActive));
        return OverlookActive || fading;
    }

    IEnumerator SwitchOverlook(bool up)
    {
        fading = true;
        yield return Fade(0f, 1f, 0.35f);
        if (up)
        {
            returnPos = rig.position;
            returnRot = rig.rotation;
            rig.RotateAround(head.position, Vector3.up, Mathf.DeltaAngle(head.eulerAngles.y, overlookYaw));
            Vector3 feet = new(head.position.x, rig.position.y, head.position.z);
            rig.position += overlookFeet - feet;
            overlookRigPos = rig.position;
            OverlookActive = true;
            hud.Flash($"Your trail: {meltedPercent:0}% of the valley thawed. A or X: back down", 7f);
            hud.Log("overlook", meltedPercent);
        }
        else
        {
            rig.SetPositionAndRotation(returnPos, returnRot);
            OverlookActive = false;
        }
        yield return Fade(1f, 0f, 0.35f);
        fading = false;
    }

    // Fade to black (before the scene is loaded again for the next round).
    public IEnumerator FadeOut(float seconds) => Fade(0f, 1f, seconds);
    [Tooltip("The view from above after the finish (off between two rounds).")]
    public bool allowOverlook = true;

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

    // A spot high above one side of the course, not inside a mountain and with nothing tall in the way.
    void FindOverlook(List<Vector3> pts)
    {
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        foreach (Vector3 p in pts)
        {
            lo = Vector2.Min(lo, new Vector2(p.x, p.z));
            hi = Vector2.Max(hi, new Vector2(p.x, p.z));
        }
        float y = rig.position.y;
        Vector3 centre = new((lo.x + hi.x) * 0.5f, y, (lo.y + hi.y) * 0.5f);
        var tall = new List<Bounds>();
        foreach (Transform root in new[] { terrainRoot, decorRoot })
        {
            if (root == null) continue;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
                if (r.bounds.size.y > 15f) tall.Add(r.bounds);
        }
        Vector3[] candidates =
        {
            new(centre.x, y + 55f, lo.y - 45f),
            new(hi.x + 50f, y + 55f, centre.z),
            new(lo.x - 50f, y + 55f, centre.z),
            new(centre.x, y + 55f, hi.y + 45f),
            new(centre.x, y + 95f, centre.z - 20f),
        };
        Vector3 pick = candidates[candidates.Length - 1];
        foreach (Vector3 cand in candidates)
        {
            Vector3 to = centre - cand;
            var ray = new Ray(cand, to.normalized);
            bool bad = false;
            foreach (Bounds b in tall)
            {
                if (b.Contains(cand) || (b.IntersectRay(ray, out float d) && d < to.magnitude - 30f)) { bad = true; break; }
            }
            if (!bad) { pick = cand; break; }
        }
        overlookFeet = pick;
        Vector3 look = centre - pick;
        overlookYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
        hasOverlook = true;

        // Something to stand on up there.
        Transform platform = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        Destroy(platform.GetComponent<Collider>());
        platform.name = "ThawOverlook";
        platform.position = pick - Vector3.up * 0.1f;
        platform.localScale = new Vector3(4f, 0.1f, 4f);
        platform.GetComponent<Renderer>().material.color = new Color(0.45f, 0.4f, 0.35f);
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
        treeBase = spot;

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

        // A frozen coin: a glassy clink.
        var clink = new float[rate / 4];
        for (int i = 0; i < clink.Length; i++)
        {
            float s = i / (float)rate;
            clink[i] = (0.5f * Mathf.Sin(2f * Mathf.PI * 2600f * s) + 0.3f * Mathf.Sin(2f * Mathf.PI * 3900f * s)) * Mathf.Exp(-25f * s);
        }
        clinkClip = MakeClip("IceClink", clink, rate);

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
