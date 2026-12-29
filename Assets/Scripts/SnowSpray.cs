using System.Collections.Generic;
using UnityEngine;

// What your rowing does to the snow, right now (29 Dec 2026): every pull throws lumps and powder to both sides, a harder
// pull throws more, and at speed the bow keeps spraying. Snow also drops off trees when the ground under them thaws, and
// landing in deep snow kicks up a ring of it. With sounds: a crunch per pull and a rushing plough.
// Comfort: everything starts at your sides (never in front of your face), flies outwards and stays at least belowHead
// (0.5 m) under your eyes, also when you squat under an ice beam (29 Dec: before, it reached 11 cm above squatting eyes).
// Speed on the headset: most of it is solid little lumps, which are cheap; the see-through powder is kept to a few dozen.
// Thaw adds this component and calls Tick every frame.
public class SnowSpray : MonoBehaviour
{
    [Tooltip("Lumps per second at top speed without pulling.")]
    public float bowRate = 45f;
    [Tooltip("Extra lumps per second during a strong pull (hand speed 1.5 m/s or more).")]
    public float pullRate = 110f;
    [Tooltip("Share of see-through powder puffs per lump. Lower this first if the headset drops frames.")]
    [Range(0f, 1f)] public float powderShare = 0.45f;
    [Tooltip("Thrown snow stays at least this far below your eyes (m), wherever your head is.")]
    public float belowHead = 0.5f;
    public int maxLumps = 200;
    public int maxPuffs = 70;
    [Range(0f, 1f)] public float crunchVolume = 0.5f;
    [Range(0f, 1f)] public float ploughVolume = 0.3f;

    const float LumpGravity = 0.55f; // share of real gravity: slower, so you have time to see it
    const float PuffDrag = 2.2f;

    ParticleSystem lumps, puffs;
    ParticleSystem.Particle[] live;
    Transform eyes;
    AudioSource voice, rush;
    readonly AudioClip[] crunches = new AudioClip[3];
    float owed;
    bool wasPulling;
    int side = 1;

    class SnowyTree { public Vector3 at; public float top, radius; public bool bare; }
    readonly List<SnowyTree> trees = new();
    int nextTree;
    public int TreeCount => trees.Count;

    public void Init(Shader lumpShader, Texture2D softDot, Transform head, Transform decorations)
    {
        eyes = head;
        live = new ParticleSystem.Particle[Mathf.Max(maxLumps, maxPuffs)];
        lumps = MakeLumps(lumpShader);
        puffs = MakePuffs(softDot);
        FindTrees(decorations);
        MakeSounds(head);
    }

    // bow, dir: where your trench opens (1.4-2.4 m ahead of you) and where you're heading. speed: m/s. pull: hand speed of the current pull (0 = none).
    // pullSide: -1 only the left hand pulls, 1 only the right, 0 both. snow: 0-1, how much snow is left under the bow.
    // half: half the width of your trench (m). top: snow depth here (m).
    public void Tick(float dt, Vector3 bow, Vector3 dir, float speed, float pull, int pullSide, float snow, float half, float top)
    {
        KeepLow(lumps);
        KeepLow(puffs);
        bool pulling = pull > 0.1f;
        float fast = Mathf.InverseLerp(0.8f, 6.5f, speed), hard = Mathf.Clamp01(pull / 1.5f);
        if (snow > 0.12f && speed > 0.4f)
        {
            owed += dt * snow * (bowRate * fast * fast + pullRate * hard * (0.35f + 0.65f * fast));
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            while (owed >= 1f)
            {
                owed -= 1f;
                side = pulling && pullSide != 0 && Random.value < 0.7f ? pullSide : -side;
                Vector3 from = bow + dir * Random.Range(-0.7f, 0.35f) + right * (side * half * Random.Range(0.8f, 1.1f)) + Vector3.up * top * 0.8f;
                Vector3 go = right * (side * (0.9f + 2.1f * fast) * Random.Range(0.5f, 1.2f))
                           + Vector3.up * ((1.3f + 1.0f * fast + 0.9f * hard) * Random.Range(0.5f, 1f))
                           + dir * (speed * Random.Range(0.3f, 0.65f));
                if (from.y > Ceiling) continue; // steep uphill, or a very deep squat: the snow ahead is at eye level itself
                Lump(from, LowThrow(from, go), Random.Range(0.05f, 0.13f) * (1f + 0.4f * hard), 0.9f);
                if (Random.value < powderShare) LowPuff(from, go * 0.6f, Random.Range(0.28f, 0.55f));
            }
        }
        else owed = 0f;

        if (pulling && !wasPulling && snow > 0.12f)
            voice.PlayOneShot(crunches[Random.Range(0, crunches.Length)], crunchVolume * snow * (0.45f + 0.55f * Mathf.Max(fast, hard)));
        wasPulling = pulling;
        float want = ploughVolume * snow * fast;
        rush.volume = Mathf.Lerp(rush.volume, want, 1f - Mathf.Exp(-dt / 0.15f));
        rush.pitch = 0.8f + 0.5f * fast;
    }

    // Landing from a jump in deep snow: a low ring of it, outwards.
    public void Landing(Vector3 feet, float snow, float top)
    {
        if (snow < 0.2f) return;
        for (int i = 0; i < 34; i++)
        {
            float a = i / 34f * Mathf.PI * 2f + Random.value * 0.15f;
            Vector3 way = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 from = feet + way * 0.8f + Vector3.up * top * 0.7f;
            if (from.y > Ceiling) continue;
            Lump(from, LowThrow(from, way * Random.Range(1.4f, 2.8f) + Vector3.up * Random.Range(1.2f, 2.4f)), Random.Range(0.04f, 0.09f));
            if (i % 3 == 0) LowPuff(from, way * 1.3f + Vector3.up * 0.4f, 0.4f);
        }
        voice.PlayOneShot(crunches[0], crunchVolume);
    }

    // Trees lose their snow when the ground under them thaws (a few are checked per frame). melt: 0-1 at a place.
    public void ShedTrees(System.Func<Vector3, float> melt, Vector3 feet)
    {
        for (int k = 0; k < 6 && trees.Count > 0; k++)
        {
            nextTree = (nextTree + 1) % trees.Count;
            SnowyTree t = trees[nextTree];
            if (t.bare || melt(t.at) < 0.35f) continue;
            t.bare = true;
            float away = new Vector2(t.at.x - feet.x, t.at.z - feet.z).magnitude;
            if (away > 30f || away < 4f + t.radius) continue; // too far away to see it fall, or it would fall past your face
            for (int i = 0; i < 12; i++)
            {
                Vector2 r = Random.insideUnitCircle * t.radius;
                Vector3 from = new(t.at.x + r.x, t.top - Random.Range(0.1f, 0.35f) * (t.top - t.at.y), t.at.z + r.y);
                Lump(from, new Vector3(r.x * 0.3f, -0.3f, r.y * 0.3f), Random.Range(0.08f, 0.2f), 1.6f);
                if (i % 4 == 0) Puff(from, new Vector3(r.x * 0.3f, -0.8f, r.y * 0.3f), 0.7f);
            }
        }
    }

    // The highest snow may go now (world height), with a little to spare because a squat is quick.
    const float Spare = 0.1f;
    float Ceiling => eyes.position.y - belowHead - Spare;

    // The same throw, but no steeper than what peaks at the ceiling.
    Vector3 LowThrow(Vector3 from, Vector3 velocity)
    {
        float room = Mathf.Max(0f, Ceiling - from.y - 0.09f); // 0.09: half of the biggest lump
        velocity.y = Mathf.Min(velocity.y, Mathf.Sqrt(2f * -Physics.gravity.y * LumpGravity * room));
        return velocity;
    }

    // Powder grows while it rises, so its top edge counts, and air drag stops it after about velocity / drag metres.
    void LowPuff(Vector3 from, Vector3 velocity, float size)
    {
        float room = Mathf.Max(0f, Ceiling - from.y - size * 0.85f);
        velocity.y = Mathf.Min(velocity.y, room * PuffDrag);
        Puff(from, velocity, size);
    }

    // You may squat while snow is already in the air: near you, what gets too high is pushed down, and what is still
    // too high then (or falls from a tree you've just reached) disappears.
    void KeepLow(ParticleSystem ps)
    {
        int n = ps.GetParticles(live);
        float ceiling = Ceiling;
        bool changed = false;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = live[i].position;
            float top = p.y + live[i].GetCurrentSize(ps) * 0.5f;
            if (top <= ceiling) continue;
            float dx = p.x - eyes.position.x, dz = p.z - eyes.position.z;
            if (dx * dx + dz * dz > 16f) continue;
            if (top > ceiling + Spare) live[i].remainingLifetime = 0f;
            else
            {
                Vector3 v = live[i].velocity;
                v.y = Mathf.Min(v.y, -1.8f);
                live[i].velocity = v;
            }
            changed = true;
        }
        if (changed) ps.SetParticles(live, n);
    }

    void Lump(Vector3 from, Vector3 velocity, float size, float life = 1.0f)
    {
        float shade = Random.Range(0.9f, 1f);
        var p = new ParticleSystem.EmitParams
        {
            position = from,
            velocity = velocity,
            startSize = size,
            startLifetime = life * Random.Range(0.8f, 1.1f),
            startColor = new Color(shade, shade, 1f, 1f),
            rotation3D = Random.insideUnitSphere * 180f,
            angularVelocity3D = Random.insideUnitSphere * 240f
        };
        lumps.Emit(p, 1);
    }

    void Puff(Vector3 from, Vector3 velocity, float size)
    {
        var p = new ParticleSystem.EmitParams { position = from, velocity = velocity, startSize = size, startLifetime = Random.Range(0.45f, 0.8f) };
        puffs.Emit(p, 1);
    }

    ParticleSystem NewSystem(string name, int max, float gravity)
    {
        var go = new GameObject(name);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.maxParticles = max;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.startSpeed = 0f;
        main.playOnAwake = false;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var em = ps.emission;
        em.enabled = false; // only what Tick asks for
        var shape = ps.shape;
        shape.enabled = false;
        return ps;
    }

    ParticleSystem MakeLumps(Shader shader)
    {
        ParticleSystem ps = NewSystem("SnowLumps", maxLumps, LumpGravity);
        var main = ps.main;
        main.startRotation3D = true;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.7f, 0.9f), new Keyframe(1f, 0f)));
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = LumpMesh();
        r.alignment = ParticleSystemRenderSpace.World;
        r.material = new Material(shader) { name = "SnowLump" };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }

    ParticleSystem MakePuffs(Texture2D softDot)
    {
        ParticleSystem ps = NewSystem("SnowPowder", maxPuffs, 0.12f);
        var main = ps.main;
        main.startColor = new Color(0.93f, 0.96f, 1f, 0.42f);
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 1.7f));
        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        var drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.limit = 100f;
        drag.drag = PuffDrag;
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = softDot };
        r.maxParticleSize = 0.35f; // never fills the view, even up close
        ps.Play();
        return ps;
    }

    // A lumpy little snowball: a roughly round shape of 32 faces with an uneven surface and soft light.
    static Mesh LumpMesh()
    {
        Vector3[] c = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        int[] f = { 0, 2, 4, 4, 2, 1, 1, 2, 5, 5, 2, 0, 4, 3, 0, 1, 3, 4, 5, 3, 1, 0, 3, 5 };
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var t = new List<int>();

        // Same direction, same bump: neighbouring faces still meet.
        Vector3 Corner(Vector3 d) => d * (0.5f * (0.82f + 0.36f * Mathf.PerlinNoise(d.x * 1.9f + 5.3f, d.y * 1.9f + d.z * 1.3f + 8.1f)));
        void Face(Vector3 p, Vector3 q, Vector3 r)
        {
            if (Vector3.Dot(Vector3.Cross(q - p, r - p), p + q + r) < 0f) (q, r) = (r, q); // face outwards
            foreach (Vector3 d in new[] { p, q, r })
            {
                t.Add(v.Count);
                v.Add(Corner(d));
                n.Add(d);
            }
        }

        for (int i = 0; i < f.Length; i += 3)
        {
            Vector3 p = c[f[i]], q = c[f[i + 1]], r = c[f[i + 2]];
            Vector3 pq = (p + q).normalized, qr = (q + r).normalized, rp = (r + p).normalized;
            Face(p, pq, rp);
            Face(pq, q, qr);
            Face(rp, qr, r);
            Face(pq, qr, rp);
        }
        var mesh = new Mesh { name = "SnowLump" };
        mesh.SetVertices(v);
        mesh.SetNormals(n);
        mesh.SetTriangles(t, 0);
        return mesh;
    }

    void FindTrees(Transform decorations)
    {
        if (decorations == null) return;
        foreach (Transform t in decorations)
        {
            string name = t.name.ToLowerInvariant();
            if (!name.Contains("tree") || name.Contains("dead")) continue;
            Renderer[] parts = t.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0) continue;
            Bounds b = parts[0].bounds;
            foreach (Renderer r in parts) b.Encapsulate(r.bounds);
            if (b.size.y > 25f) continue; // a whole forest in one piece
            trees.Add(new SnowyTree { at = new Vector3(b.center.x, b.min.y, b.center.z), top = b.max.y, radius = Mathf.Min(b.extents.x, b.extents.z) * 0.8f });
        }
    }

    void MakeSounds(Transform head)
    {
        const int rate = 22050;
        // A crunch: many tiny crackles, dense at first, over a soft hiss.
        for (int c = 0; c < crunches.Length; c++)
        {
            var rng = new System.Random(40 + c);
            var buf = new float[rate * 32 / 100];
            for (int k = 0; k < 95; k++)
            {
                float at = Mathf.Pow((float)rng.NextDouble(), 1.6f) * 0.27f;
                int start = (int)(at * rate), len = 30 + rng.Next(90);
                float amp = 0.4f * (1f - at / 0.32f) * (0.3f + 0.7f * (float)rng.NextDouble()), low = 0f;
                float soft = 0.25f + 0.35f * (float)rng.NextDouble();
                for (int i = 0; i < len && start + i < buf.Length; i++)
                {
                    low += ((float)rng.NextDouble() * 2f - 1f - low) * soft;
                    buf[start + i] += amp * low * (1f - i / (float)len);
                }
            }
            Normalise(buf, 0.8f);
            crunches[c] = Clip("SnowCrunch" + c, buf, rate);
        }

        // Ploughing: a soft rushing noise that swells and fades a little, made so its end meets its start.
        var noise = new System.Random(77);
        int n = rate * 2, extra = rate / 4;
        var raw = new float[n + extra];
        float a1 = 0f, a2 = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float white = (float)noise.NextDouble() * 2f - 1f;
            a1 += (white - a1) * 0.22f;
            a2 += (a1 - a2) * 0.03f; // take the rumble out
            raw[i] = (a1 - a2) * (0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 3f * i / n) * Mathf.Sin(2f * Mathf.PI * 7f * i / n));
        }
        var loop = new float[n];
        for (int i = 0; i < n; i++) loop[i] = i < extra ? Mathf.Lerp(raw[n + i], raw[i], i / (float)extra) : raw[i];
        Normalise(loop, 0.7f);

        voice = head.gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 0f;
        rush = head.gameObject.AddComponent<AudioSource>();
        rush.clip = Clip("SnowRush", loop, rate);
        rush.loop = true;
        rush.volume = 0f;
        rush.spatialBlend = 0f;
        rush.Play();
    }

    static void Normalise(float[] buf, float peak)
    {
        float max = 1e-4f;
        foreach (float s in buf) max = Mathf.Max(max, Mathf.Abs(s));
        for (int i = 0; i < buf.Length; i++) buf[i] *= peak / max;
    }

    static AudioClip Clip(string name, float[] data, int rate)
    {
        var clip = AudioClip.Create(name, data.Length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
