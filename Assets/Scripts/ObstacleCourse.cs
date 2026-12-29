using System;
using System.Collections.Generic;
using UnityEngine;
using Kind = ObstacleRules.Kind;
using Verdict = ObstacleRules.Verdict;

// Ice obstacles (29 Dec 2026): the course as a workout you play, in the spirit of Beat Saber, but your rowing sets the
// pace: row harder and they come faster. Part 1 only for now.
//   beam       squat under it (its height follows how tall you are)
//   side wall  lean or step through the gap on the other side
//   block      smash it with a punch of your stone hand (grip released)
// Each obstacle rises out of the ground as you come near and slides into your line, so steering early can't avoid it.
// About 7 m before you it locks and its bright edges light up: now move.
// Hitting ice never stops or slows you (a sudden stop is a sickness trigger): it shatters and your streak is lost.
// The obstacles have no colliders, so they can't block the ground checks, the slingshot or the coins.
// The rules are in ObstacleRules.cs. LocomotionTechnique adds this component and calls Tick every frame.
public class ObstacleCourse : MonoBehaviour
{
    public const string PrefKey = "ice_obstacles";
    // On or off is remembered between starts. Before the run, flick a thumbstick UP to switch.
    public static bool Wanted
    {
        get => PlayerPrefs.GetInt(PrefKey, 1) == 1;
        set { PlayerPrefs.SetInt(PrefKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    [Tooltip("To pass a beam, your eyes must come down to this share of their standing height (0.78 = about 35 cm lower).")]
    [Range(0.55f, 0.95f)] public float beamEyeShare = 0.78f;
    [Tooltip("Forward hand speed (m/s) that counts as a punch. The swing between rowing pulls stays under about 2.4.")]
    public float punchSpeed = 2.8f;
    [Tooltip("An obstacle rises when you are this far away (m along the path).")]
    public float riseDistance = 18f;
    [Tooltip("Closer than this it isn't raised any more: too sudden (e.g. right after landing from a jump).")]
    public float minRiseDistance = 8f;
    [Tooltip("At this distance (m) it stops sliding into your line and its edges light up.")]
    public float lockDistance = 7f;
    [Tooltip("The most an obstacle slides sideways from the usual line (m).")]
    public float maxSlide = 3f;
    [Range(0f, 1f)] public float volume = 0.6f;

    public bool Active { get; private set; }
    // A moving player close to an obstacle: curls are off, because standing up from a squat or punching looks like
    // the start of a curl, and starting a curl brakes.
    public bool HandsBusy { get; private set; }
    public string Status { get; private set; } = "";

    class Obstacle
    {
        public Kind kind;
        public Vector3 centre, fwd, right;   // centre: on the path (y = ground); right: across it
        public float s, slide, rise;         // s: metres along the path
        public bool up, done, locked, told;
        public float maxPunch;
        public Transform root;
        public readonly List<Renderer> ice = new(), cues = new();
    }

    struct Shard { public Transform t; public Vector3 vel, spin; public float age, size; }

    readonly List<Obstacle> obstacles = new();
    readonly ObstacleRules.Punch punch = new();
    readonly ObstacleRules.Streak streak = new();
    readonly Shard[] shards = new Shard[28];
    readonly HashSet<Kind> explained = new();
    int nextShard, cleared, hit, missed, skipped;
    bool summed;
    float standingEyes, smoothEyes, punchedAt = -10f;
    Transform rig, head;
    StoneCharger stone;
    WorkoutHud hud;
    Func<Vector3, float> groundAt;
    Material iceMat, blockMat, cueOff, cueOn;
    AudioSource audioSource;
    AudioClip crunch, chime;

    // ground: the height of the ground at a point (LocomotionTechnique's own ground check).
    public void Init(Transform rigRoot, Transform headTransform, StoneCharger charger, WorkoutHud workoutHud, Func<Vector3, float> ground)
    {
        rig = rigRoot; head = headTransform; stone = charger; hud = workoutHud; groundAt = ground;
        Active = Wanted;
        hud.Log("obstacles", Active ? ObstacleRules.Spots.Length : 0f, beamEyeShare);
        if (!Active) return;

        Shader ice = Resources.Load<Shader>("Thaw/ThawIce");
        if (ice == null) ice = Shader.Find("Sprites/Default");
        iceMat = new Material(ice) { color = new Color(0.08f, 0.32f, 0.72f, 0.8f) };   // deep blue: pale ice vanished against the white snow
        blockMat = new Material(ice) { color = new Color(0.9f, 0.25f, 0.03f, 0.9f) };  // deep orange = hit this one
        cueOff = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.3f, 0.08f, 0.25f, 0.9f) };
        cueOn = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.05f, 0.6f, 1f) };        // lit: magenta, on nothing else in the course

        foreach (var (kind, at) in ObstacleRules.Spots)
        {
            float s = ObstacleRules.Project(at, out Vector2 dir, out Vector2 on, out _);
            var fwd = new Vector3(dir.x, 0f, dir.y);
            obstacles.Add(new Obstacle
            {
                kind = kind, s = s, fwd = fwd, right = Vector3.Cross(Vector3.up, fwd), centre = new Vector3(on.x, 0f, on.y),
            });
        }
        for (int i = 0; i < shards.Length; i++)
        {
            Transform t = Box(null, "IceShard", Vector3.zero, Vector3.one * 0.1f, iceMat).transform;
            t.gameObject.SetActive(false);
            shards[i].t = t;
        }
        MakeSounds();
        Debug.Log($"ObstacleCourse: {obstacles.Count} ice obstacles in part 1");
    }

    // Call once per frame, after the movement.
    //   feet: your feet in the world; hand: your real stone hand (the drawn stone lags too much to measure a punch)
    //   velocity: how you move across the ground (rowing or flying)
    //   excused: standing still is part of the workout now (station, aiming); curls are checked here
    public void Tick(float dt, Vector3 feet, Vector3 hand, Vector3 velocity, bool flying, bool excused, bool grip, int section, bool picked)
    {
        if (!Active) return;
        TickShards(dt);
        HandsBusy = false;
        MeasureHeight(dt, picked);

        Vector3 rel = rig.InverseTransformPoint(hand) - rig.InverseTransformPoint(head.position);
        punch.minSpeed = punchSpeed;

        if (section != 1)
        {
            if (section > 1 && !summed) Summarise();
            foreach (Obstacle o in obstacles) if (o.up) Remove(o);
            return;
        }

        velocity.y = 0f;
        float speed = velocity.magnitude;
        if (streak.Tick(dt, speed, excused || flying || stone.CurlingRecently || stone.IsLifting))
        {
            hud.Flash("streak lost: keep moving", 2f);
            hud.Log("streak_stop", streak.Best);
        }

        float me = ObstacleRules.Project(new Vector2(feet.x, feet.z), out _, out _, out float side);
        Obstacle nearest = null;
        foreach (Obstacle o in obstacles)
        {
            float distance = o.s - me;
            if (!o.up && !o.done)
            {
                if (distance < minRiseDistance) { if (distance < 0f) Skip(o); }
                else if (distance < riseDistance && !flying) Raise(o);
            }
            if (!o.up) continue;

            if (flying && feet.y > o.centre.y + 2.5f && distance < 1f) { Skip(o); Remove(o); continue; }

            o.rise = Mathf.MoveTowards(o.rise, 1f, dt / 0.6f);
            Vector3 fromCentre = head.position - Middle(o); fromCentre.y = 0f;
            float along = Vector3.Dot(fromCentre, o.fwd);
            float lateral = Vector3.Dot(fromCentre, o.right);
            if (o.done)
            {
                if (along > 8f || distance < -20f) Remove(o); else Place(o);
                continue;
            }

            if (!o.locked)
            {
                Follow(o, side, dt);
                if (along > -lockDistance) Lock(o);
            }
            Place(o);

            if (speed > 0.8f && along > -lockDistance) HandsBusy = true;
            if (o.kind == Kind.Block && (nearest == null || o.s < nearest.s)) nearest = o;

            float eyes = head.position.y - feet.y;
            Verdict v = ObstacleRules.Judge(o.kind, along, lateral, eyes, EyeLimit, false);
            if (v != Verdict.Pending) Finish(o, v, o.kind == Kind.Beam ? EyeLimit - eyes : lateral, speed);
        }
        // Standing up again after a beam: keep curls off for a moment.
        foreach (Obstacle o in obstacles)
            if (o.done && o.up && speed > 0.8f && Vector3.Dot(head.position - Middle(o), o.fwd) < 4f) HandsBusy = true;

        TickPunch(dt, hand, rel, nearest, speed, grip);
        Status = $"<color=#8FD3FF>ICE</color> {cleared} of {cleared + hit + missed}   streak <color=#FFD54A>{streak.Now}</color>  best {streak.Best}";
    }

    float EyeLimit => ObstacleRules.BeamEyeLimit(standingEyes > 0f ? standingEyes : 1.55f, beamEyeShare);

    // Your standing eye height: the highest smoothed head height so far (a quick hop doesn't count).
    void MeasureHeight(float dt, bool picked)
    {
        float y = rig.InverseTransformPoint(head.position).y;
        if (y < 0.7f || y > 2.2f) return;
        smoothEyes = smoothEyes <= 0f ? y : Mathf.Lerp(smoothEyes, y, 1f - Mathf.Exp(-dt / 0.4f));
        if (picked) standingEyes = Mathf.Max(standingEyes, smoothEyes);
    }

    Vector3 Middle(Obstacle o) => o.centre + o.right * o.slide;

    // Slide smoothly to where you'll cross: as far to the side of the usual line as you ride now. (Straight-line
    // prediction was 2 m off on the recorded runs, because the course curves almost everywhere.)
    void Follow(Obstacle o, float side, float dt) =>
        o.slide = Mathf.Lerp(o.slide, Mathf.Clamp(side, -maxSlide, maxSlide), 1f - Mathf.Exp(-dt / 0.35f));

    void Raise(Obstacle o)
    {
        o.up = true;
        o.centre.y = groundAt(o.centre);
        Build(o);
        Place(o);
    }

    void Lock(Obstacle o)
    {
        o.locked = true;
        o.centre.y = groundAt(Middle(o));
        foreach (Renderer r in o.cues) r.sharedMaterial = cueOn;
        if (explained.Add(o.kind == Kind.WallRight ? Kind.WallLeft : o.kind)) // the first of each kind says what to do
            hud.Flash(o.kind switch
            {
                Kind.Beam => "SQUAT under the ice!",
                Kind.Block => "PUNCH the block (let go of the grip)!",
                _ => "LEAN into the gap!",
            }, 2.5f);
    }

    void Place(Obstacle o)
    {
        float up = 1f - (1f - o.rise) * (1f - o.rise); // fast, then easing out
        o.root.position = Middle(o) + Vector3.down * (2.6f * (1f - up));
    }

    void TickPunch(float dt, Vector3 handWorld, Vector3 handFromHead, Obstacle block, float speed, bool grip)
    {
        Vector3 forward = rig.InverseTransformDirection(block != null ? block.fwd : head.forward);
        forward.y = 0f;
        bool punched = punch.Step(dt, handFromHead, forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward, grip);
        if (punched) punchedAt = Time.time;
        if (block == null) return;
        Vector3 hand = handWorld - Middle(block);
        float along = Vector3.Dot(hand, block.fwd);
        if (along > -4f) block.maxPunch = Mathf.Max(block.maxPunch, punch.Speed);
        // A punch still counts for a moment after its fastest point (the arm slows as it stretches out).
        if (Time.time - punchedAt < 0.12f && block.locked && ObstacleRules.InReach(along, Vector3.Dot(hand, block.right), hand.y, speed))
        {
            punchedAt = -10f;
            Finish(block, Verdict.Cleared, 0f, speed);
        }
    }

    // margin: beam = how far under the limit your eyes were (m); wall = your sideways position (m).
    void Finish(Obstacle o, Verdict v, float margin, float speed)
    {
        o.done = true;
        if (v == Verdict.Cleared)
        {
            cleared++;
            streak.Clear();
            if (audioSource != null)
            {
                audioSource.pitch = Mathf.Pow(2f, Mathf.Min(streak.Now - 1, 12) / 12f); // a semitone higher each time
                audioSource.PlayOneShot(chime, volume * 0.6f);
            }
        }
        else
        {
            if (v == Verdict.Hit) hit++; else missed++;
            bool lost = streak.Break();
            hud.Flash((v == Verdict.Hit ? "hit the ice" : "went around it") + (lost ? ": streak lost" : ""), 1.5f);
        }

        bool shatter = v == Verdict.Hit || (o.kind == Kind.Block && v == Verdict.Cleared);
        if (shatter)
        {
            Shatter(o, speed, v == Verdict.Cleared);
            stone.Buzz(v == Verdict.Cleared ? 0.9f : 0.5f, v == Verdict.Cleared ? 0.12f : 0.2f);
        }
        string kind = o.kind.ToString().ToLowerInvariant();
        hud.Log($"obstacle_{v.ToString().ToLowerInvariant()}:{kind}", o.kind == Kind.Block ? o.maxPunch : margin, streak.Now);
    }

    void Skip(Obstacle o)
    {
        o.done = true;
        skipped++;
        hud.Log("obstacle_skipped:" + o.kind.ToString().ToLowerInvariant(), 0f);
    }

    void Remove(Obstacle o)
    {
        o.up = false;
        o.done = true;
        if (o.root != null) Destroy(o.root.gameObject);
    }

    void Summarise()
    {
        summed = true;
        HandsBusy = false;
        int met = cleared + hit + missed;
        hud.Log("obstacles_done", cleared, met);
        hud.Log("obstacles_streak", streak.Best, skipped);
        Status = $"<color=#8FD3FF>ICE</color> {cleared} of {met} cleared, best streak {streak.Best}";
        hud.Flash($"ICE: {cleared} of {met} cleared, best streak {streak.Best}", 6f);
    }

    // ------------------------------------------------------------------ building the ice

    void Build(Obstacle o)
    {
        o.root = new GameObject("Ice" + o.kind).transform;
        o.root.rotation = Quaternion.LookRotation(o.fwd, Vector3.up);
        const float W = ObstacleRules.HalfWidth, tall = 2.3f;
        switch (o.kind)
        {
            case Kind.Beam:
                float under = EyeLimit + ObstacleRules.HeadAboveEyes;
                Ice(o, new Vector3(0f, under + 0.2f, 0f), new Vector3(2f * W, 0.4f, 0.4f));
                foreach (float x in new[] { -W, W }) Ice(o, new Vector3(x, (under + 0.4f) * 0.5f, 0f), new Vector3(0.35f, under + 0.4f, 0.45f));
                Cue(o, new Vector3(0f, under - 0.01f, -0.2f), new Vector3(2f * W - 0.4f, 0.05f, 0.05f)); // the edge to stay under
                break;
            case Kind.Block:
                Ice(o, new Vector3(0f, 1.15f, 0f), new Vector3(2f * ObstacleRules.BlockHalf - 0.1f, 0.9f, 0.35f), blockMat);
                Ice(o, new Vector3(0f, 0.35f, 0f), new Vector3(0.5f, 0.7f, 0.3f));
                foreach (float side in new[] { -1f, 1f }) Slab(o, side * ObstacleRules.BlockHalf, side * W, 1.3f);
                foreach (float a in new[] { -35f, 25f, 80f }) // crack lines: this one breaks
                    Cue(o, new Vector3(0f, 1.15f, -0.19f), new Vector3(0.5f, 0.025f, 0.02f), a);
                break;
            default:
                float sign = o.kind == Kind.WallLeft ? 1f : -1f;
                float near = sign * (ObstacleRules.GapCentre - ObstacleRules.GapHalf), far = sign * (ObstacleRules.GapCentre + ObstacleRules.GapHalf);
                Slab(o, near, -sign * W, tall);
                Slab(o, far, sign * W, tall);
                foreach (float x in new[] { near, far }) // the gap's two edges
                    Cue(o, new Vector3(x, tall * 0.5f, -0.18f), new Vector3(0.05f, tall, 0.05f));
                break;
        }
    }

    void Slab(Obstacle o, float from, float to, float height) =>
        Ice(o, new Vector3((from + to) * 0.5f, height * 0.5f, 0f), new Vector3(Mathf.Abs(to - from), height, 0.3f));

    void Ice(Obstacle o, Vector3 at, Vector3 size, Material m = null) => o.ice.Add(Box(o.root, "Ice", at, size, m != null ? m : iceMat));

    void Cue(Obstacle o, Vector3 at, Vector3 size, float tilt = 0f)
    {
        Renderer r = Box(o.root, "Cue", at, size, cueOff);
        r.transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
        o.cues.Add(r);
    }

    static Renderer Box(Transform parent, string name, Vector3 at, Vector3 size, Material m)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Collider c = go.GetComponent<Collider>();
        c.enabled = false; // at once: Destroy only takes effect at the end of the frame
        Destroy(c);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        go.transform.localScale = size;
        Renderer r = go.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return r;
    }

    // ------------------------------------------------------------------ shattering

    void Shatter(Obstacle o, float speed, bool smashed)
    {
        foreach (Renderer r in o.cues) r.enabled = false;
        // A smashed block opens the way; anything you run into breaks as a whole, so nothing passes through your face.
        for (int i = 0; i < o.ice.Count; i++) if (!smashed || i < 2) o.ice[i].enabled = false;

        Vector3 middle = Middle(o) + Vector3.up * 1.2f;
        for (int i = 0; i < 14; i++)
        {
            ref Shard s = ref shards[nextShard];
            nextShard = (nextShard + 1) % shards.Length;
            float x = UnityEngine.Random.Range(-0.7f, 0.7f);
            s.size = UnityEngine.Random.Range(0.06f, 0.2f);
            s.age = 0f;
            // Away from you and out to the sides, faster than you travel, so the pieces never fly at your face.
            s.vel = o.fwd * (speed + UnityEngine.Random.Range(1.5f, 4f)) + o.right * (x * 4f) + Vector3.up * UnityEngine.Random.Range(0f, 2.5f);
            s.spin = UnityEngine.Random.insideUnitSphere * 400f;
            s.t.SetPositionAndRotation(middle + o.right * x + o.fwd * 0.4f + Vector3.up * UnityEngine.Random.Range(-0.5f, 0.4f), UnityEngine.Random.rotation);
            s.t.GetComponent<Renderer>().sharedMaterial = o.kind == Kind.Block ? blockMat : iceMat;
            s.t.gameObject.SetActive(true);
        }
        if (audioSource != null) { audioSource.pitch = 1f; audioSource.PlayOneShot(crunch, volume); }
    }

    void TickShards(float dt)
    {
        const float life = 1.1f;
        for (int i = 0; i < shards.Length; i++)
        {
            ref Shard s = ref shards[i];
            if (s.t == null || !s.t.gameObject.activeSelf) continue;
            s.age += dt;
            if (s.age > life) { s.t.gameObject.SetActive(false); continue; }
            s.vel += Vector3.down * (6f * dt);
            s.t.position += s.vel * dt;
            s.t.Rotate(s.spin * dt, Space.World);
            s.t.localScale = Vector3.one * (s.size * (1f - s.age / life));
        }
    }

    // Sounds made in code: ice cracking (bright clicks over noise) and a soft bell.
    void MakeSounds()
    {
        const int rate = 22050;
        var rng = new System.Random(7);
        var c = new float[rate / 2];
        float prev = 0f;
        for (int i = 0; i < c.Length; i++)
        {
            float t = i / (float)rate;
            float white = (float)rng.NextDouble() * 2f - 1f;
            float bright = white - prev; prev = white;
            float click = rng.NextDouble() < 0.02 * Math.Exp(-6 * t) ? white * 2f : 0f;
            c[i] = Mathf.Clamp(bright * 0.35f * Mathf.Exp(-14f * t) + click * Mathf.Exp(-5f * t), -1f, 1f);
        }
        crunch = AudioClip.Create("IceCrunch", c.Length, 1, rate, false);
        crunch.SetData(c, 0);
        var b = new float[rate / 2];
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)rate;
            b[i] = (Mathf.Sin(2f * Mathf.PI * 660f * t) + 0.4f * Mathf.Sin(2f * Mathf.PI * 1320f * t)) * 0.45f * Mathf.Exp(-8f * t) * Mathf.Min(1f, t * 200f);
        }
        chime = AudioClip.Create("IceChime", b.Length, 1, rate, false);
        chime.SetData(b, 0);
        audioSource = head.gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }
}
