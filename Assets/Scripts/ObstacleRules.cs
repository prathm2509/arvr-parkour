using UnityEngine;

// The rules of the ice obstacles, without any scene objects, so they can be tested on a laptop
// (Tools/obstacle_tests). ObstacleCourse draws the obstacles and applies these rules.
public static class ObstacleRules
{
    public enum Kind { Beam, WallLeft, WallRight, Block }   // WallLeft = ice on your left, so lean right
    public enum Verdict { Pending, Cleared, Hit, Missed }

    // The line a player really rides through part 1 (x, z), from the start banner to the first banner: the middle of
    // five recorded runs (11, 13 and 29 Dec), a point every 3 m. Riders cut the curves between the coins, so obstacles
    // placed on straight lines between coins were met 2 m off centre (median); on this line it is 0.5 m
    // (each run predicted from the other four).
    public static readonly Vector2[] Path =
    {
        new(-0.7f, 13.1f), new(-0.6f, 16.1f), new(-0.6f, 19.1f), new(-0.5f, 22.1f), new(-0.5f, 25.1f), new(-0.5f, 28.1f),
        new(-0.5f, 31.1f), new(-0.6f, 34.1f), new(-0.6f, 37.1f), new(-0.6f, 40.1f), new(-0.5f, 43.1f), new(0.0f, 46.1f),
        new(1.3f, 48.8f), new(3.2f, 51.1f), new(5.7f, 52.7f), new(8.5f, 53.9f), new(11.3f, 54.9f), new(14.2f, 55.8f),
        new(17.0f, 56.8f), new(19.8f, 58.0f), new(22.4f, 59.4f), new(24.9f, 61.0f), new(27.1f, 63.1f), new(28.7f, 65.6f),
        new(29.4f, 68.5f), new(29.4f, 71.5f), new(29.1f, 74.5f), new(28.8f, 77.5f), new(28.1f, 80.4f), new(25.9f, 82.4f),
        new(23.2f, 83.5f), new(20.3f, 84.4f), new(17.4f, 85.2f), new(14.5f, 86.2f), new(11.7f, 87.1f), new(8.8f, 88.0f),
        new(6.0f, 89.0f), new(3.3f, 90.3f), new(0.8f, 92.0f), new(-0.5f, 94.6f), new(-0.7f, 97.6f), new(-0.3f, 100.6f),
        new(0.4f, 103.5f), new(1.4f, 106.3f), new(2.6f, 109.1f), new(4.1f, 111.7f), new(6.2f, 113.8f), new(8.9f, 115.2f),
        new(11.8f, 116.1f), new(14.7f, 116.6f), new(17.7f, 117.1f), new(20.6f, 117.8f), new(23.3f, 119.0f), new(25.7f, 120.8f),
        new(27.3f, 123.3f), new(28.3f, 126.2f), new(28.7f, 129.1f), new(28.7f, 132.1f), new(28.2f, 135.1f), new(27.4f, 138.0f),
        new(26.1f, 140.7f), new(24.2f, 143.0f), new(21.7f, 144.7f), new(19.1f, 146.1f), new(16.5f, 147.6f), new(13.8f, 149.0f),
        new(11.2f, 150.5f), new(8.8f, 152.3f), new(6.7f, 154.4f), new(4.6f, 156.6f), new(2.3f, 158.5f), new(-0.2f, 160.1f),
    };

    // Where each obstacle stands (moved onto the line above). Kept off the hills, the launch pads and the station's 5 m
    // zone. The first two and the fifth are under jump arcs: if you launch from the pad you fly over them (skipped).
    public static readonly (Kind kind, Vector2 at)[] Spots =
    {
        (Kind.Block,     new Vector2(-0.5f, 25f)),     // first straight, after the jump pad
        (Kind.Beam,      new Vector2(-0.6f, 35f)),
        (Kind.WallLeft,  new Vector2(1.2f, 48.7f)),    // in the first river
        (Kind.Beam,      new Vector2(9.5f, 54.2f)),
        (Kind.Block,     new Vector2(20.5f, 84.3f)),   // after the second jump pad
        (Kind.WallRight, new Vector2(10f, 87.6f)),
        (Kind.Beam,      new Vector2(-0.6f, 96f)),     // in the second river
        (Kind.Block,     new Vector2(1.9f, 107.4f)),
        (Kind.Beam,      new Vector2(28.1f, 135.7f)),  // after the hills
        (Kind.WallLeft,  new Vector2(22.7f, 144.1f)),  // just before the station
        (Kind.Block,     new Vector2(5.5f, 155.6f)),   // between the station and the first banner
    };

    // Shape (m), measured from the obstacle's centre line. All obstacles are 7 m wide: going around one is a miss.
    public const float HalfWidth = 3.5f;
    public const float BlockHalf = 0.6f;
    public const float GapCentre = 0.65f, GapHalf = 0.45f;   // a side wall leaves this gap: you must move over 0.3 m or more
    public const float HeadRadius = 0.1f;
    public const float HeadAboveEyes = 0.12f;
    public const float HalfDepth = 0.3f;                     // how long (each way along the path) your head is under a beam

    // The nearest point on the path: how far along it you are (m), the path's direction there, and how far to the
    // side of it you ride (m, + = right).
    public static float Project(Vector2 p, out Vector2 dir, out Vector2 onPath, out float side)
    {
        float best = float.MaxValue, bestS = 0f, s = 0f;
        dir = Vector2.up;
        onPath = Path[0];
        for (int i = 0; i + 1 < Path.Length; i++)
        {
            Vector2 a = Path[i], ab = Path[i + 1] - a;
            float len = ab.magnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / (len * len));
            Vector2 q = a + ab * t;
            float d = (p - q).sqrMagnitude;
            if (d < best) { best = d; bestS = s + len * t; dir = ab / len; onPath = q; }
            s += len;
        }
        side = Vector2.Dot(p - onPath, new Vector2(dir.y, -dir.x));
        return bestS;
    }

    // Your eyes must come down to this height (m above the floor) to pass under a beam.
    public static float BeamEyeLimit(float standingEyes, float share) => standingEyes * share;

    // along: head position past the obstacle's plane (m, negative = before it). lateral: + = right of its centre line.
    // Call every frame while the obstacle stands; a verdict other than Pending is final.
    public static Verdict Judge(Kind kind, float along, float lateral, float eyes, float eyeLimit, bool smashed)
    {
        if (kind == Kind.Block && smashed) return Verdict.Cleared;
        float reach = kind == Kind.Block ? 0.35f : HalfDepth; // the block is judged as you run into its front
        if (along < -reach) return Verdict.Pending;
        if (Mathf.Abs(lateral) > HalfWidth) return Verdict.Missed;
        switch (kind)
        {
            case Kind.Block:
                return Verdict.Hit;
            case Kind.Beam:
                if (eyes > eyeLimit + 0.03f) return Verdict.Hit;
                return along > HalfDepth ? Verdict.Cleared : Verdict.Pending;
            default:
                if (along < 0f) return Verdict.Pending;
                float side = kind == Kind.WallLeft ? 1f : -1f;
                return Mathf.Abs(lateral - side * GapCentre) <= GapHalf - HeadRadius ? Verdict.Cleared : Verdict.Hit;
        }
    }

    // A punch: the free (not gripping) stone hand moves away from your head, forward, faster than the forward
    // swing between two rowing pulls. In six recorded runs that swing stayed under 2.4 m/s 97% of the time.
    // Positions are relative to the head in the real room, so the ride itself never counts as a punch.
    public class Punch
    {
        public float minSpeed = 2.8f;
        public float freeSeconds = 0.12f;             // the grip must have been open this long
        public float Speed { get; private set; }      // forward speed now (m/s), lightly smoothed
        Vector3 prev, vel;
        bool has;
        float free;

        public bool Step(float dt, Vector3 handFromHead, Vector3 forward, bool grip)
        {
            if (!has) { prev = handFromHead; has = true; return false; }
            Vector3 raw = (handFromHead - prev) / Mathf.Max(dt, 1e-4f);
            prev = handFromHead;
            vel = Vector3.Lerp(vel, raw, 1f - Mathf.Exp(-dt / 0.03f));
            free = grip ? 0f : free + dt;
            Speed = Vector3.Dot(vel, forward);
            return free >= freeSeconds && Speed >= minSpeed;
        }

        public void Lost() { has = false; vel = Vector3.zero; Speed = 0f; }
    }

    // Is the block in reach of the punch? Up close it must nearly touch; at speed it counts a little early (about a
    // quarter of a second of travel), or the window at 6 m/s would be too short for anyone to hit.
    public static bool InReach(float handAlong, float handLateral, float handHeight, float speed)
    {
        float ahead = -handAlong; // metres from the hand to the block's plane
        return ahead < Mathf.Max(0.45f, 0.45f + speed * 0.25f) && ahead > -0.5f
            && Mathf.Abs(handLateral) < BlockHalf + 0.3f && handHeight > 0.5f && handHeight < 2.1f;
    }

    // The streak: up by one per obstacle cleared; back to zero when you hit or go around one, or stop for too long.
    public class Streak
    {
        public float graceSeconds = 4f;
        public int Now { get; private set; }
        public int Best { get; private set; }
        float still;

        public void Clear() { Now++; Best = Mathf.Max(Best, Now); }
        public bool Break() { bool had = Now > 0; Now = 0; return had; }

        // excused: curling, aiming, flying or at a station. Those are part of the workout, not stopping.
        public bool Tick(float dt, float speed, bool excused)
        {
            still = excused || speed > 0.5f ? 0f : still + dt;
            return still > graceSeconds && Break();
        }
    }
}
