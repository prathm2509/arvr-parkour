using System;
using System.Collections.Generic;
using UnityEngine;
using Kind = ObstacleRules.Kind;
using Verdict = ObstacleRules.Verdict;

// Ice obstacles (29 Dec 2026): the course as a workout you play, in the spirit of Beat Saber, but your rowing sets the
// pace: row harder and they come faster. All three parts since the evening of 29 Dec (the first version had 11 in part 1,
// of which the player met 5: too few to matter).
//   beam       squat under it (its height follows how tall you are)
//   tunnel     squat and stay down until you're out; row harder and you're out sooner. Where you stand up, that piece of the
//              roof breaks. One broken piece is forgiven
//   side wall  lean or step through the gap on the other side
//   block      smash it with a punch of your stone hand, at 4 m/s or more; a slower one is shown but doesn't count
//   high wall  three behind every jump pad, solid and as wide as the road and its pavements: you can only get past by
//              jumping. Squats charge the jump (every squat counts, also the ones under beams), then you really jump, on
//              the pad or right in front of a wall; or curl and use the slingshot. More charge = more walls.
// Coins stand in the gaps, so you collect them by dodging well.
// Each obstacle rises out of the ground as you come near and slides into your line, so steering early can't avoid it.
// About 7 m before you it locks and its bright edges light up: now move.
// Hitting the other ice never stops you: it shatters and your streak is lost. Before a high wall you slow down gently (a
// sudden stop is a sickness trigger).
// The obstacles have no colliders, so they can't block the ground checks, the slingshot or the coins.
// The rules are in ObstacleRules.cs. LocomotionTechnique adds this component and calls Tick every frame.
public class ObstacleCourse : MonoBehaviour
{
    WorkoutPlan.Level level = WorkoutPlan.For(WorkoutPlan.Routine.AllRound, 1); // this round of the chosen routine (WorkoutPlan)

    [Tooltip("Set by the routine. To pass a beam, your eyes must come down to this share of their standing height (0.78 = about 35 cm lower).")]
    [Range(0.55f, 0.95f)] public float beamEyeShare = 0.78f;
    [Tooltip("Forward hand speed (m/s) that counts as a punch. The swing between rowing pulls stays under about 2.5, "
           + "the real punches of 29 Dec reached 3 to 4.5.")]
    public float punchSpeed = 4f;
    [Tooltip("An obstacle rises when you are this far away (m along the path).")]
    public float riseDistance = 18f;
    [Tooltip("Closer than this it isn't raised any more: too sudden (e.g. right after landing from a jump).")]
    public float minRiseDistance = 8f;
    [Tooltip("At this distance (m) it stops sliding into your line and its edges light up.")]
    public float lockDistance = 7f;
    [Tooltip("The most an obstacle slides sideways from the usual line (m).")]
    public float maxSlide = 3f;
    [Range(0f, 1f)] public float volume = 0.6f;

    // A moving player close to an obstacle: curls are off, because standing up from a squat or punching looks like
    // the start of a curl, and starting a curl brakes.
    public bool HandsBusy { get; private set; }
    public string Status { get; private set; } = "";

    class Obstacle
    {
        public Kind kind;
        public int part;                     // of the course, 1-3
        public readonly List<(Transform t, float along)> coins = new();
        public Vector3 centre, fwd, right;   // centre: on the path (y = ground); right: across it
        public float s, slide, rise;         // s: metres along the path
        public bool up, done, locked;
        public float maxPunch;
        public Transform root;
        public GameObject word;
        public float left, right_;           // high walls: how far they reach to each side (m)
        public float before = -1f;           // the side of it you were on last (- before it, + behind it)
        public float weak;                   // the fastest punch at it that was too slow
        public float length, along, held;    // tunnels: how long; all: metres past it; tunnels: seconds you stayed down
        public int broken;                   // tunnels: the roof panels you broke, one bit each
        public readonly List<Renderer> panels = new();
        public readonly List<Renderer> ice = new(), cues = new();
    }

    struct Shard { public Transform t; public Vector3 vel, spin; public float age, size; }

    readonly List<Obstacle> obstacles = new();
    readonly ObstacleRules.Punch punch = new();
    readonly ObstacleRules.Streak streak = new();
    readonly ObstacleRules.Body bodyRules = new();
    readonly Shard[] shards = new Shard[28];
    readonly HashSet<Kind> explained = new();
    int nextShard, cleared, hit, missed, skipped;
    bool summed;
    float punchedAt = -10f, weakUntil = -10f;
    bool padSeen;
    Transform rig, head;
    StoneCharger stone;
    WorkoutHud hud;
    Func<Vector3, float> groundAt;
    Material iceMat, tunnelMat, blockMat, cueOff, cueOn;
    AudioSource audioSource;
    Font font;
    AudioClip crunch, chime;

    // Set by LocomotionTechnique: you stand on a jump pad or in front of a high wall and could take off.
    public bool OnPad { get; set; }
    public int Squats => bodyRules.Charge;
    public float SquatReach => ObstacleRules.ReachFor(bodyRules.Charge, level.squatsPerWall, level.oneByOne);  // how far a real jump would carry you now (m)
    public float MostReach => level.oneByOne ? ObstacleRules.SquatReach[2] : 99f; // Power, Endurance: one wall per jump, also with the slingshot
    public bool TookOff => bodyRules.TookOff;                               // you really jumped, this frame
    public int SpendSquats() { jumps++; return bodyRules.Spend(level.oneByOne ? level.squatsPerWall : 99); } // one by one: extra squats stay saved
    public void CountSling() => jumps++;
    int jumps, punches;

    // What you did in this round (for the rest and result screens).
    public WorkoutPlan.Work Done(int pulls, int curls, float seconds) => new()
    {
        pulls = pulls, curls = curls, seconds = seconds, squats = bodyRules.Total, jumps = jumps, punches = punches,
        cleared = cleared, met = obstacles.Count
    };

    // ---- the solid high walls (LocomotionTechnique asks, for rowing, walking and flying)

    bool Beside(Obstacle o, float lateral) => lateral > -o.left - 0.3f && lateral < o.right_ + 0.3f;

    static void Where(Obstacle o, Vector3 p, out float along, out float lateral)
    {
        Vector3 d = p - o.centre;
        along = d.x * o.fwd.x + d.z * o.fwd.z;
        lateral = d.x * o.right.x + d.z * o.right.z;
    }

    // Rowing: slow down in front of a high wall and stop there. Returns the velocity you may keep.
    public Vector3 Hold(Vector3 feet, Vector3 velocity)
    {
        foreach (Obstacle o in obstacles)
        {
            if (!o.up || o.kind != Kind.High || feet.y - o.centre.y > ObstacleRules.HighTop) continue;
            Where(o, feet, out float along, out float lateral);
            if (!Beside(o, lateral)) continue;
            float side = Mathf.Sign(along), toward = -side * Vector3.Dot(velocity, o.fwd);
            float most = ObstacleRules.SpeedToward(Mathf.Abs(along));
            if (toward > most) velocity += o.fwd * (side * (toward - most));
        }
        return velocity;
    }

    // Walking or leaning in the real room: how far to shift you back so you never get into or through a wall.
    public Vector3 PushOut(Vector3 feet)
    {
        Vector3 shift = Vector3.zero;
        foreach (Obstacle o in obstacles)
        {
            if (!o.up || o.kind != Kind.High) continue;
            Where(o, feet, out float along, out float lateral);
            if (feet.y - o.centre.y > ObstacleRules.HighTop || !Beside(o, lateral)) { o.before = Mathf.Sign(along); continue; }
            const float stop = ObstacleRules.Stop - 0.05f;
            float past = along * o.before; // metres from the wall on the side you came from
            if (past < stop) shift += o.fwd * (o.before * (stop - past));
        }
        return shift;
    }

    // Flying: held in front of a wall until your feet are above it.
    public Vector3 Fly(Vector3 from, Vector3 to)
    {
        foreach (Obstacle o in obstacles)
        {
            if (!o.up || o.kind != Kind.High) continue;
            Where(o, from, out float a, out float lateral);
            Where(o, to, out float b, out _);
            if (!Beside(o, lateral)) continue;
            to += o.fwd * (ObstacleRules.PassOver(a, b, to.y - o.centre.y) - b);
        }
        return to;
    }

    // In front of a standing high wall, close enough to jump it? aim: the way over it.
    public bool AtWall(Vector3 feet, out Vector3 aim)
    {
        aim = default;
        foreach (Obstacle o in obstacles)
        {
            if (!o.up || o.done || o.kind != Kind.High) continue;
            Where(o, feet, out float along, out float lateral);
            if (along > 0f || along < -4.5f || !Beside(o, lateral)) continue;
            aim = o.fwd;
            return true;
        }
        return false;
    }

    // How many of the walls ahead a real jump would clear from here.
    public int WallsAhead(Vector3 feet)
    {
        var distances = new List<float>();
        foreach (Obstacle o in obstacles)
        {
            if (!o.up || o.done || o.kind != Kind.High) continue;
            Where(o, feet, out float along, out float lateral);
            if (along < 0f && along > -26f && Beside(o, lateral)) distances.Add(-along);
        }
        distances.Sort();
        wallsLeft = distances.Count;
        return wallsNow = ObstacleRules.WallsCleared(SquatReach, distances.ToArray());
    }
    int wallsNow, wallsLeft;
    public (int cleared, int total) Result => (cleared, obstacles.Count);

    // ground: the height of the ground at a point whose y is a guess (LocomotionTechnique's own ground check).
    public void Init(Transform rigRoot, Transform headTransform, StoneCharger charger, WorkoutHud workoutHud, ParkourCounter counter, Func<Vector3, float> ground)
    {
        rig = rigRoot; head = headTransform; stone = charger; hud = workoutHud; groundAt = ground;

        Shader ice = Resources.Load<Shader>("Thaw/ThawIce");
        if (ice == null) ice = Shader.Find("Sprites/Default");
        iceMat = new Material(ice) { color = new Color(0.08f, 0.32f, 0.72f, 0.8f) };   // deep blue: pale ice vanished against the white snow
        tunnelMat = new Material(ice) { color = new Color(0.25f, 0.55f, 0.85f, 0.45f) }; // lighter: you're inside it, so you must see out
        blockMat = new Material(ice) { color = new Color(0.9f, 0.25f, 0.03f, 0.9f) };  // deep orange = hit this one
        cueOff = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.3f, 0.08f, 0.25f, 0.9f) };
        cueOn = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.05f, 0.6f, 1f) };        // lit: magenta, on nothing else in the course

        pcounter = counter;
        Lay(WorkoutPlan.Now);
        for (int i = 0; i < shards.Length; i++)
        {
            Transform t = Box(null, "IceShard", Vector3.zero, Vector3.one * 0.1f, iceMat).transform;
            t.gameObject.SetActive(false);
            shards[i].t = t;
        }
        MakeSounds();
    }

    ParkourCounter pcounter;

    // Set up the course for a round of a routine. Called at the start, and again when you pick one in the menu.
    public void Lay(WorkoutPlan.Level round)
    {
        foreach (Obstacle o in obstacles) if (o.root != null) Destroy(o.root.gameObject);
        obstacles.Clear();
        level = round;
        beamEyeShare = level.beam;
        bodyRules.most = ObstacleRules.MostSquats(level.squatsPerWall);
        foreach (var (part, kind, at, length) in ObstacleRules.Lay(level))
        {
            float s = ObstacleRules.Project(part, at, out Vector2 dir, out Vector2 on, out _);
            Add(part, kind, s, on, dir, length);
        }
        foreach (var (part, pad, towards) in ObstacleRules.Pads)
            for (int k = 0; k < level.wallsPerPad; k++)
            {
                Vector2 dir = (towards - pad).normalized, on = pad + dir * ObstacleRules.HighAt[k];
                Add(part, Kind.High, ObstacleRules.Project(part, on, out _, out _, out _), on, dir);
            }
        PlaceCoins(pcounter);
        hud.Log("obstacles", obstacles.Count, beamEyeShare);
        Debug.Log($"ObstacleCourse: {obstacles.Count} ice obstacles, {placedCoins} coins in the gaps");
    }

    void Add(int part, Kind kind, float s, Vector2 on, Vector2 dir, float length = 0f)
    {
        var fwd = new Vector3(dir.x, 0f, dir.y);
        var o = new Obstacle { part = part, kind = kind, s = s, length = length, fwd = fwd, right = Vector3.Cross(Vector3.up, fwd) };
        o.centre = new Vector3(on.x, SnowCover.PathHeight(on.x, on.y), on.y);
        o.centre.y = groundAt(o.centre);
        if (kind == Kind.High) { o.left = Reach(o.centre, -o.right); o.right_ = Reach(o.centre, o.right); }
        obstacles.Add(o);
    }

    // How far a high wall must reach to this side: over the road and the pavement, up to a building or a drop (at most 14 m).
    static float Reach(Vector3 centre, Vector3 way)
    {
        const float step = 0.5f;
        for (float x = step; x <= 14f; x += step)
        {
            Vector3 before = centre + way * (x - step);
            if (Physics.Raycast(before + Vector3.up, way, out RaycastHit side, step, ~0, QueryTriggerInteraction.Ignore)
                && !side.collider.CompareTag("coin") && Mathf.Max(side.collider.bounds.size.x, side.collider.bounds.size.z) > 1.5f) // not a lamp post
                return x - step + side.distance;
            if (!Physics.Raycast(centre + way * x + Vector3.up * 2.5f, Vector3.down, 3.7f, ~0, QueryTriggerInteraction.Ignore)) return x;
        }
        return 14f;
    }

    // ------------------------------------------------------------------ coins

    int placedCoins;
    bool coinsShrunk;

    // The course's coins (all of them, still in their own parts) are lined up through the gaps: one in the middle of the gap
    // and the rest just behind it. They are smaller, so they fit, and lose their glow, which hid the gap.
    void PlaceCoins(ParkourCounter pc)
    {
        placedCoins = 0;
        if (pc == null) return;
        GameObject[] sets = { pc.firstCoins, pc.secondCoins, pc.finalCoins };
        for (int part = 1; part <= 3; part++)
        {
            List<Obstacle> through = obstacles.FindAll(o => o.part == part && o.kind != Kind.High);
            if (sets[part - 1] == null || through.Count == 0) continue;
            int n = 0;
            foreach (Transform t in sets[part - 1].GetComponentsInChildren<Transform>(true))
            {
                if (!t.CompareTag("coin")) continue;
                Obstacle o = through[n % through.Count];
                int k = n / through.Count; // its first, second ... coin
                o.coins.Add((t, o.kind == Kind.Tunnel ? 3f + 3f * k : k * 1.2f + (o.kind == Kind.Block ? 1f : 0f))); // a block's coins are behind it
                if (!coinsShrunk) t.localScale *= 0.55f;
                if (t.GetComponent("Halo") is Behaviour glow) glow.enabled = false;
                n++;
            }
            placedCoins += n;
            foreach (Obstacle o in through) MoveCoins(o);
        }
        coinsShrunk = true;
    }

    void MoveCoins(Obstacle o)
    {
        float across = o.kind == Kind.WallLeft ? ObstacleRules.GapCentre : o.kind == Kind.WallRight ? -ObstacleRules.GapCentre : 0f;
        float high = o.kind == Kind.Beam || o.kind == Kind.Tunnel ? 0.9f : 1.15f; // there you squat
        foreach (var (t, along) in o.coins)
            if (t != null) t.position = (o.kind == Kind.Tunnel ? Inside(o, along) + o.right * o.slide : Middle(o) + o.right * across + o.fwd * along) + Vector3.up * high;
    }

    // The ground on the usual line, `along` metres into a tunnel (it follows the road).
    Vector3 Inside(Obstacle o, float along)
    {
        Vector2 p = ObstacleRules.At(o.part, o.s + along, out _);
        var at = new Vector3(p.x, SnowCover.PathHeight(p.x, p.y), p.y);
        at.y = groundAt(at);
        return at;
    }

    // Call once per frame, after the movement.
    //   feet: your feet in the world; hand: your real stone hand (the drawn stone lags too much to measure a punch)
    //   velocity: how you move across the ground (rowing or flying)
    //   excused: standing still is part of the workout now (station, aiming); curls are checked here
    public void Tick(float dt, Vector3 feet, Vector3 hand, Vector3 velocity, bool flying, bool excused, int section, bool picked)
    {
        TickShards(dt);
        HandsBusy = false;
        if (picked && !flying) MeasureBody(dt);

        Vector3 rel = rig.InverseTransformPoint(hand) - rig.InverseTransformPoint(head.position);
        punch.minSpeed = punchSpeed;

        foreach (Obstacle o in obstacles) if (o.up && o.part != section) Remove(o);
        if (section < 1 || section > 3)
        {
            if (section > 3 && !summed) Summarise();
            return;
        }

        velocity.y = 0f;
        float speed = velocity.magnitude;
        if (streak.Tick(dt, speed, excused || flying || OnPad || stone.CurlingRecently || stone.IsLifting))
        {
            hud.Flash("streak lost: keep moving", 2f);
            hud.Log("streak_stop", streak.Best);
        }

        float me = ObstacleRules.Project(section, new Vector2(feet.x, feet.z), out _, out _, out float side);
        AnnouncePad(section, me);
        Obstacle nearest = null;
        foreach (Obstacle o in obstacles)
        {
            if (o.part != section) continue;
            bool high = o.kind == Kind.High;
            float distance = o.s - me;
            if (!o.up && !o.done)
            {
                // The high walls must stand before you reach the pad, all three; they are 5 to 20 m behind it.
                if (distance < (high ? 2.5f : minRiseDistance)) { if (distance < 0f) Skip(o); }
                else if (distance < (high ? 28f : riseDistance) && !flying) Raise(o);
            }
            if (!o.up) continue;

            if (!high && flying && feet.y > o.centre.y + 2.5f && distance < 1f) { Skip(o); Remove(o); continue; }

            o.rise = Mathf.MoveTowards(o.rise, 1f, dt / 0.6f);
            Vector3 fromCentre = head.position - Middle(o); fromCentre.y = 0f;
            float along = Vector3.Dot(fromCentre, o.fwd);
            float lateral = Vector3.Dot(fromCentre, o.right);
            if (o.kind == Kind.Tunnel) // follows the road, so measure along the road
            {
                along = ObstacleRules.Project(section, new Vector2(head.position.x, head.position.z), out _, out _, out float headSide) - o.s;
                lateral = headSide - o.slide;
            }
            o.along = along;
            if (o.done)
            {
                if (along > o.length + 8f || distance < -20f - o.length) Remove(o); else Place(o);
                continue;
            }

            if (!o.locked)
            {
                if (!high) Follow(o, side, dt); // the high walls stand still, across the pad's direction
                if (along > -lockDistance) Lock(o);
            }
            Place(o);

            if (speed > 0.8f && along > -lockDistance && !high) HandsBusy = true;
            if (o.kind == Kind.Block && (nearest == null || o.s < nearest.s)) nearest = o;

            float eyes = head.position.y - feet.y;
            Verdict v = o.kind == Kind.Tunnel ? StayDown(o, lateral, eyes, dt, speed) : ObstacleRules.Judge(o.kind, along, lateral, eyes, EyeLimit, false);
            if (high && v == Verdict.Cleared && !Beside(o, lateral)) v = Verdict.Missed; // around the far end
            if (v != Verdict.Pending) Finish(o, v, o.kind == Kind.Beam ? EyeLimit - eyes : o.kind == Kind.Tunnel ? o.held : high ? feet.y - o.centre.y - ObstacleRules.HighTop : lateral, speed);
        }
        // Standing up again after a beam: keep curls off for a moment.
        foreach (Obstacle o in obstacles)
            if (o.done && o.up && o.kind != Kind.High && speed > 0.8f && o.along < o.length + 4f) HandsBusy = true;

        TickPunch(dt, hand, rel, nearest, speed);
        Status = $"<color=#8FD3FF>ICE</color> {cleared} of {cleared + hit + missed}   streak <color=#FFD54A>{streak.Now}</color>  best {streak.Best}";
        if (Squats > 0 || OnPad)
            Status += $"\nSQUATS <color=#FF8C1A>{new string('|', Squats)}{new string('.', Mathf.Max(0, bodyRules.most - Squats))}</color>  " + JumpText();
    }

    // In a tunnel: where you're too high, that piece of the roof breaks.
    Verdict StayDown(Obstacle o, float lateral, float eyes, float dt, float speed)
    {
        int had = o.broken;
        Verdict v = ObstacleRules.JudgeTunnel(o.along, lateral, eyes, EyeLimit, o.length, ref o.broken);
        if (o.along > 0f && o.along < o.length && eyes <= EyeLimit + 0.03f) o.held += dt;
        for (int i = 0; i < o.panels.Count; i++)
        {
            if (((o.broken & ~had) >> i & 1) == 0) continue;
            Burst(o, o.panels[i].bounds.center + Vector3.up * 0.6f, 5, speed);
            o.panels[i].enabled = false;
            hud.Flash("STAY DOWN", 1f);
            stone.Buzz(0.5f, 0.1f);
        }
        return v;
    }

    float EyeLimit => ObstacleRules.BeamEyeLimit(bodyRules.Standing > 0f ? bodyRules.Standing : 1.55f, beamEyeShare);

    // What a real jump from a pad would do now.
    string JumpText()
    {
        if (Squats < level.squatsPerWall) return $"squat {level.squatsPerWall - Squats} more to jump a wall";
        return OnPad ? $"JUMP: clears {wallsNow} of {wallsLeft}" : "ready to jump a wall";
    }

    void MeasureBody(float dt)
    {
        bodyRules.Step(dt, rig.InverseTransformPoint(head.position).y);
        if (!bodyRules.Squatted) return;
        hud.Log("squat", Squats, bodyRules.Total);
        stone.Buzz(0.35f, 0.06f);
        if (audioSource != null)
        {
            audioSource.pitch = 0.6f + 0.12f * Squats; // higher with every squat saved up
            audioSource.PlayOneShot(chime, volume * 0.35f);
        }
    }

    // Say what a pad is for before you reach it (once per approach).
    void AnnouncePad(int section, float me)
    {
        bool near = false;
        foreach (var (part, pad, _) in ObstacleRules.Pads)
        {
            if (part != section) continue;
            float ahead = ObstacleRules.Project(part, pad, out _, out _, out _) - me;
            if (ahead > 0f && ahead < 16f) near = true;
        }
        if (near && !padSeen) hud.Flash($"JUMP PAD: squat at least {level.squatsPerWall} times, then really JUMP", 4f);
        padSeen = near;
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
        MoveCoins(o);
        Place(o);
    }

    void Lock(Obstacle o)
    {
        o.locked = true;
        o.centre.y = groundAt(Middle(o));
        MoveCoins(o);
        foreach (Renderer r in o.cues) r.sharedMaterial = cueOn;
        if (o.kind != Kind.High && explained.Add(o.kind == Kind.WallRight ? Kind.WallLeft : o.kind)) // the first of each kind says what to do
            hud.Flash(o.kind switch
            {
                Kind.Beam => "SQUAT under the ice!",
                Kind.Tunnel => "SQUAT and STAY DOWN to the end!",
                Kind.Block => "PUNCH the block!",
                _ => "LEAN into the gap!",
            }, 2.5f);
    }

    void Place(Obstacle o)
    {
        float up = 1f - (1f - o.rise) * (1f - o.rise); // fast, then easing out
        o.root.position = Middle(o) + Vector3.down * (2.6f * (1f - up));
        if (!o.locked && o.coins.Count > 0) MoveCoins(o);
    }

    void TickPunch(float dt, Vector3 handWorld, Vector3 handFromHead, Obstacle block, float speed)
    {
        Vector3 forward = rig.InverseTransformDirection(block != null ? block.fwd : head.forward);
        forward.y = 0f;
        bool punched = punch.Step(dt, handFromHead, forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward);
        if (punched) punchedAt = Time.time;
        if (block == null) return;
        Vector3 hand = handWorld - Middle(block);
        float along = Vector3.Dot(hand, block.fwd);
        if (along > -4f) block.maxPunch = Mathf.Max(block.maxPunch, punch.Speed);
        // Faster than any rowing swing but not fast enough: say so (once per punch, when the hand slows again).
        if (block.locked && !block.done && along > -3f)
        {
            if (punch.Speed > 2.7f) block.weak = Mathf.Max(block.weak, punch.Speed);
            else if (block.weak > 0f && punch.Speed < 1f && Time.time > weakUntil && block.weak < punchSpeed)
            {
                weakUntil = Time.time + 0.6f;
                hud.Flash($"HARDER: {block.weak:0.0} of {punchSpeed:0} m/s", 1.5f);
                hud.Log("punch_weak", block.weak, punchSpeed);
                stone.Buzz(0.25f, 0.05f);
            }
        }
        // A punch still counts for a moment after its fastest point (the arm slows as it stretches out).
        if (Time.time - punchedAt < 0.12f && block.locked && ObstacleRules.InReach(along, Vector3.Dot(hand, block.right), hand.y, speed))
        {
            punchedAt = -10f;
            Finish(block, Verdict.Cleared, 0f, speed);
        }
    }

    // margin: beam = how far under the limit your eyes were (m); wall = your sideways position (m); tunnel = seconds you stayed down.
    void Finish(Obstacle o, Verdict v, float margin, float speed)
    {
        o.done = true;
        if (o.word != null) o.word.SetActive(false);
        if (v == Verdict.Cleared)
        {
            cleared++;
            if (o.kind == Kind.Block) punches++;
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
            hud.Flash((v != Verdict.Hit ? "went around it" : o.kind == Kind.Tunnel ? "you stood up in the tunnel" : o.kind == Kind.Block ? (o.weak > 0f ? $"punch too slow: {o.weak:0.0} of {punchSpeed:0} m/s" : "PUNCH the block") : "hit the ice") + (lost ? ": streak lost" : ""), 1.5f);
        }

        bool shatter = (v == Verdict.Hit && o.kind != Kind.Tunnel) || (o.kind == Kind.Block && v == Verdict.Cleared);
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
        foreach (Renderer r in o.panels) if (r != null) Destroy(r.GetComponent<MeshFilter>().sharedMesh);
        o.panels.Clear();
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
            case Kind.High:
                float mid = (o.right_ - o.left) * 0.5f, wide = o.left + o.right_;
                Ice(o, new Vector3(mid, ObstacleRules.HighTop * 0.5f, 0f), new Vector3(wide, ObstacleRules.HighTop, 0.35f));
                Cue(o, new Vector3(mid, ObstacleRules.HighTop, -0.18f), new Vector3(wide, 0.06f, 0.06f)); // the edge to fly over
                Say(o, "JUMP", new Vector3(0f, 1.1f, -0.2f));
                break;
            case Kind.Beam:
                float under = EyeLimit + ObstacleRules.HeadAboveEyes;
                Ice(o, new Vector3(0f, under + 0.2f, 0f), new Vector3(2f * W, 0.4f, 0.4f));
                foreach (float x in new[] { -W, W }) Ice(o, new Vector3(x, (under + 0.4f) * 0.5f, 0f), new Vector3(0.35f, under + 0.4f, 0.45f));
                Cue(o, new Vector3(0f, under - 0.01f, -0.2f), new Vector3(2f * W - 0.4f, 0.05f, 0.05f)); // the edge to stay under
                Say(o, "SQUAT", new Vector3(0f, under + 0.75f, 0f));
                break;
            case Kind.Tunnel:
                BuildTunnel(o);
                break;
            case Kind.Block:
                Ice(o, new Vector3(0f, 1.15f, 0f), new Vector3(2f * ObstacleRules.BlockHalf - 0.1f, 0.9f, 0.35f), blockMat);
                Ice(o, new Vector3(0f, 0.35f, 0f), new Vector3(0.5f, 0.7f, 0.3f));
                foreach (float side in new[] { -1f, 1f }) Slab(o, side * ObstacleRules.BlockHalf, side * W, 1.3f);
                foreach (float a in new[] { -35f, 25f, 80f }) // crack lines: this one breaks
                    Cue(o, new Vector3(0f, 1.15f, -0.19f), new Vector3(0.5f, 0.025f, 0.02f), a);
                Say(o, "PUNCH", new Vector3(0f, 1.95f, 0f));
                break;
            default:
                float sign = o.kind == Kind.WallLeft ? 1f : -1f;
                float near = sign * (ObstacleRules.GapCentre - ObstacleRules.GapHalf), far = sign * (ObstacleRules.GapCentre + ObstacleRules.GapHalf);
                Slab(o, near, -sign * W, tall);
                Slab(o, far, sign * W, tall);
                foreach (float x in new[] { near, far }) // the gap's two edges
                    Cue(o, new Vector3(x, tall * 0.5f, -0.18f), new Vector3(0.05f, tall, 0.05f));
                Say(o, "LEAN", new Vector3(sign * ObstacleRules.GapCentre, tall + 0.3f, 0f));
                break;
        }
    }

    // A long, low hall of ice that follows the road, in panels (roof and both walls in one piece). Deep blue from outside, so
    // you see from far away how long it is; light from inside, so you can see out. The surfaces are plain on purpose: a
    // pattern rushing past close to your eyes would make you sick.
    void BuildTunnel(Obstacle o)
    {
        const float W = ObstacleRules.HalfWidth, thick = 0.15f, foot = -0.4f;
        float under = EyeLimit + ObstacleRules.HeadAboveEyes, top = under + thick;
        Quaternion local = Quaternion.Inverse(o.root.rotation);
        int n = ObstacleRules.Panels(o.length);
        var at = new Vector3[n + 1];
        var right = new Vector3[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float s = o.s + i * ObstacleRules.Panel;
            Vector2 way = ObstacleRules.At(o.part, s + 1.5f, out _) - ObstacleRules.At(o.part, s - 1.5f, out _);
            right[i] = local * new Vector3(way.y, 0f, -way.x).normalized;
            at[i] = local * (Inside(o, i * ObstacleRules.Panel) - o.centre);
        }
        Vector3 P(int i, float x, float y) => at[i] + right[i] * x + Vector3.up * y;

        for (int i = 0; i < n; i++)
        {
            var v = new List<Vector3>(); var normals = new List<Vector3>(); var tangents = new List<Vector4>();
            List<int> inside = new(), outside = new();
            void Quad(List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                if (Vector3.Dot(normal, facing) < 0f) { (b, d) = (d, b); normal = -normal; }
                int k = v.Count;
                Vector3 t = (b - a).normalized;
                foreach (Vector3 p in new[] { a, b, c, d }) { v.Add(p); normals.Add(normal); tangents.Add(new Vector4(t.x, t.y, t.z, -1f)); }
                tris.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }
            void Side(List<int> tris, float x, float y0, float x1, float y1, Vector3 facing) => Quad(tris, P(i, x, y0), P(i, x1, y1), P(i + 1, x1, y1), P(i + 1, x, y0), facing);
            Side(inside, -W, under, W, under, Vector3.down);
            Side(outside, -W - thick, top, W + thick, top, Vector3.up);
            foreach (float e in new[] { -1f, 1f })
            {
                Side(inside, e * W, foot, e * W, under, right[i] * -e);
                Side(outside, e * (W + thick), foot, e * (W + thick), top, right[i] * e);
            }
            var mesh = new Mesh { name = "TunnelPanel" };
            mesh.SetVertices(v); mesh.SetNormals(normals); mesh.SetTangents(tangents);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(inside, 0);
            mesh.SetTriangles(outside, 1);
            var go = new GameObject("Panel");
            go.transform.SetParent(o.root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { tunnelMat, iceMat };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            o.panels.Add(r);
        }
        // The entrance: a solid edge you can see from far away, lit when it's time to squat. The end has the same edge.
        Ice(o, new Vector3(0f, top + 0.1f, 0f), new Vector3(2f * W + 2f * thick, 0.35f, 0.25f));
        foreach (float x in new[] { -W, W }) Ice(o, new Vector3(x, top * 0.5f, 0f), new Vector3(0.35f, top, 0.35f));
        Cue(o, new Vector3(0f, under - 0.01f, -0.13f), new Vector3(2f * W - 0.4f, 0.05f, 0.05f));
        Cue(o, P(n, 0f, under), new Vector3(2f * W, 0.05f, 0.05f));
        o.cues[^1].transform.localRotation = Quaternion.LookRotation(Vector3.Cross(right[n], Vector3.up), Vector3.up);
        Say(o, "STAY LOW", new Vector3(0f, top + 0.75f, 0f));
    }

    // One word on the obstacle itself: the label above your hand can't be read while you row (test 18: no block was punched).
    void Say(Obstacle o, string word, Vector3 at)
    {
        var text = new GameObject("Word").AddComponent<TextMesh>();
        text.transform.SetParent(o.root, false);
        text.transform.localPosition = at;
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.font = font;
        text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        text.text = word;
        text.fontSize = 72;
        text.characterSize = 0.045f;
        text.fontStyle = FontStyle.Bold;
        text.anchor = TextAnchor.MiddleCenter;
        text.color = cueOn.color;
        o.word = text.gameObject;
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

        Burst(o, Middle(o) + Vector3.up * 1.2f, 14, speed);
    }

    void Burst(Obstacle o, Vector3 middle, int pieces, float speed)
    {
        for (int i = 0; i < pieces; i++)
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
